using BLogicSystems.XPos.ClientUtilities;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ThirdPartyTool.AdvancedFunctions
{
    /// <summary>
    /// Closes the store's unpaid open tickets: OPER -> CLO, every row is kept so support can still trace them
    /// (PORTAL-436 "delete all unpaid transactions", done as CLO instead of a delete).
    ///  - every OPER ticket (optionally only those created in a date range) is a target, minus the ones held back:
    ///    PAID (PaidAmount or any payment row), CARD (Merchant has an ACTIVE non-void charge for that ticket number
    ///    within a day), WAITLIST (on the wait list), and DINE-IN (on a table: SaleReceipts.TableID, or a live table's
    ///    SaleReceiptID points at it) unless dine-in is chosen;
    ///  - with dine-in chosen, a dine-in ticket is still held when its table keeps another open ticket, so every table
    ///    touched ends up empty; those tables are then released the way the POS does it (Table.ReleaseTable /
    ///    ClearTableInfoInTable: Status 0, Description '', order type N/A), plus the pointer to the closed ticket and the
    ///    review / dynamic-session flags cleared (as the POS does when a table is moved off);
    ///  - Apply re-plans inside one transaction, refuses when the ticket list changed since the check, re-counts and
    ///    rolls back on any failed check, and writes one audit row.
    /// Merchant is read only.
    /// </summary>
    public static class CloseOpenTicketsService
    {
        public const string ActionName = "Close open tickets";

        private const string EmptyGuid = "00000000-0000-0000-0000-000000000000";

        public class HeldTicket
        {
            public string Number;
            public DateTime? DateCreated;
            public decimal TotalAmount;
            public decimal PaidAmount;
            public string Reason;
        }

        public class MonthRow
        {
            public string Month;
            public int Tickets;
            public decimal Amount;
        }

        public class ReleaseTable
        {
            public Guid TableID;
            public string TableName;
            public int Status;
        }

        public class Plan
        {
            public DateTime? From, To;
            public bool WithDineIn;
            public string MerchantDb;
            public int OpenTickets;          // every OPER ticket in the filter, before hold-backs
            public int Tickets;              // will be closed
            public int DineInTickets;        // of those, on a table
            public decimal Amount;
            public DateTime? Oldest, Newest;
            public int OperBefore;           // all OPER tickets in the database
            public int CloBefore;            // all CLO tickets in the database
            public int OtherBefore;          // all tickets neither OPER nor CLO
            public long LinesBefore;         // all SaleReceiptDetails rows (must not change)
            public long AutoIdsChecksum;
            public long TargetChecksum;      // identifies the exact ticket set the user checked
            public List<MonthRow> Months = new List<MonthRow>();
            public List<HeldTicket> Held = new List<HeldTicket>();
            public List<ReleaseTable> Release = new List<ReleaseTable>();

            /// <summary>Readable preview for the form (monospace).</summary>
            public string Describe()
            {
                CultureInfo us = CultureInfo.GetCultureInfo("en-US");
                StringBuilder sb = new StringBuilder();
                string filter = From.HasValue ? $"created {From:MM/dd/yyyy} - {To:MM/dd/yyyy}" : "all dates";
                sb.AppendLine($"Open tickets ({filter}): {OpenTickets}");
                if (Tickets == 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("NOTHING TO CLOSE - no open ticket can be closed.");
                }
                else
                {
                    sb.AppendLine($"WILL CLOSE: {Tickets} tickets  {Amount.ToString("C", us)}" +
                        (WithDineIn ? $"  ({DineInTickets} dine-in, {Tickets - DineInTickets} other)" : ""));
                    sb.AppendLine($"            created {Oldest:MM/dd/yyyy} - {Newest:MM/dd/yyyy}");
                    sb.AppendLine();
                    sb.AppendLine("By month");
                    foreach (MonthRow m in Months)
                        sb.AppendLine($"  {m.Month}  {m.Tickets,5} tickets  {m.Amount.ToString("C", us),12}");
                }
                if (WithDineIn)
                {
                    sb.AppendLine();
                    sb.AppendLine($"Tables released (set to available): {Release.Count}");
                    foreach (ReleaseTable t in Release)
                        sb.AppendLine($"  {t.TableName}");
                }
                sb.AppendLine();
                sb.AppendLine($"Held back (stay open): {Held.Count}");
                foreach (HeldTicket h in Held)
                    sb.AppendLine($"  #{h.Number,-8} {h.DateCreated:MM/dd/yyyy}  {h.TotalAmount.ToString("C", us),10}  {h.Reason}");
                if (Held.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("  PAID       has a payment");
                    sb.AppendLine("  CARD       live card charge on Merchant");
                    sb.AppendLine("  WAITLIST   on the wait list");
                    sb.AppendLine("  DINE-IN    on a table - tick the dine-in option to close it");
                    sb.AppendLine("  TABLE KEPT its table keeps another open ticket");
                }
                sb.AppendLine();
                sb.AppendLine($"Card charges checked on Merchant database [{MerchantDb}] (read only).");
                return sb.ToString();
            }
        }

        public class Result
        {
            public bool Success;
            public string Message;
            public List<Tuple<string, long, long>> Checks = new List<Tuple<string, long, long>>(); // name, expected, actual
        }

        // ---- SQL -------------------------------------------------------------------------------------------------

        /// <summary>
        /// Builds #t (targets), #tt (ticket -> table), #hold and #rel (tables to release). {NL} is "WITH (NOLOCK)" for
        /// the preview and empty inside the Apply transaction. Leaves the temp tables on the session for Apply.
        /// </summary>
        private const string PlanSql = @"
SET NOCOUNT ON;
IF OBJECT_ID('tempdb..#t')    IS NOT NULL DROP TABLE #t;
IF OBJECT_ID('tempdb..#tt')   IS NOT NULL DROP TABLE #tt;
IF OBJECT_ID('tempdb..#hold') IS NOT NULL DROP TABLE #hold;
IF OBJECT_ID('tempdb..#card') IS NOT NULL DROP TABLE #card;
IF OBJECT_ID('tempdb..#rel')  IS NOT NULL DROP TABLE #rel;

CREATE TABLE #t    (SaleReceiptID uniqueidentifier PRIMARY KEY, SaleReceiptNumber varchar(50), DateCreated datetime, TotalAmount money);
CREATE TABLE #tt   (SaleReceiptID uniqueidentifier NOT NULL, TableID uniqueidentifier NOT NULL, PRIMARY KEY (SaleReceiptID, TableID));
CREATE TABLE #hold (SaleReceiptID uniqueidentifier PRIMARY KEY, SaleReceiptNumber varchar(50),
                    DateCreated datetime, TotalAmount money, PaidAmount money, Reason varchar(300));
CREATE TABLE #card (TicketNumber varchar(50), TranType varchar(50), Total money, TranDate datetime, BatchID int);
CREATE TABLE #rel  (TableID uniqueidentifier PRIMARY KEY);

DECLARE @Empty uniqueidentifier = '" + EmptyGuid + @"';

DECLARE @sql nvarchar(max) = N'
INSERT #card (TicketNumber, TranType, Total, TranDate, BatchID)
SELECT CONVERT(varchar(50), TicketNumber), TranType, Total, [Date], BatchID
FROM ' + QUOTENAME(@MerchantDB) + N'.dbo.TransactionDetail {NL}
WHERE TranStatus = ''ACTIVE'' AND TranType NOT LIKE ''Void%'' AND ISNULL(TicketNumber, '''') <> '''';';
EXEC sp_executesql @sql;

INSERT #t (SaleReceiptID, SaleReceiptNumber, DateCreated, TotalAmount)
SELECT s.SaleReceiptID, s.SaleReceiptNumber, s.DateCreated, s.TotalAmount
FROM dbo.SaleReceipts s {NL}
WHERE s.TransactionStatusID = 'OPER'
  AND (@UseRange = 0 OR s.DateCreated BETWEEN @From AND @To);

DECLARE @OpenTickets int = (SELECT COUNT(*) FROM #t);

-- Dine-in: the ticket's own table, or a live table that points at it (the POS shows a table busy from either).
INSERT #tt (SaleReceiptID, TableID)
SELECT s.SaleReceiptID, s.TableID
FROM dbo.SaleReceipts s {NL}
WHERE s.SaleReceiptID IN (SELECT SaleReceiptID FROM #t) AND s.TableID IS NOT NULL AND s.TableID <> @Empty
UNION
SELECT x.SaleReceiptID, x.TableID
FROM dbo.Tables x {NL}
WHERE x.SaleReceiptID IN (SELECT SaleReceiptID FROM #t) AND x.isDeleted = 0;

INSERT #hold (SaleReceiptID, SaleReceiptNumber, DateCreated, TotalAmount, PaidAmount, Reason)
SELECT t.SaleReceiptID, t.SaleReceiptNumber, t.DateCreated, t.TotalAmount, s.PaidAmount,
       STUFF(
         CASE WHEN ISNULL(s.PaidAmount, 0) <> 0
                OR EXISTS (SELECT 1 FROM dbo.SaleReceiptPaymentDetails p {NL} WHERE p.SaleReceiptID = t.SaleReceiptID)
                OR EXISTS (SELECT 1 FROM dbo.PaymentReceiptDetails p {NL} WHERE p.SaleReceiptID = t.SaleReceiptID)
                OR EXISTS (SELECT 1 FROM dbo.PaymentRoleDetails p {NL} WHERE p.SaleReceiptID = t.SaleReceiptID)
              THEN ', PAID' ELSE '' END
       + ISNULL((SELECT TOP 1 ', CARD ' + c.TranType + ' ' + CONVERT(varchar(20), c.Total) + ' batch ' + CONVERT(varchar(10), c.BatchID)
                 FROM #card c WHERE c.TicketNumber = t.SaleReceiptNumber
                   AND c.TranDate BETWEEN DATEADD(DAY, -1, t.DateCreated) AND DATEADD(DAY, 1, t.DateCreated)), '')
       + CASE WHEN EXISTS (SELECT 1 FROM dbo.WaitLists x {NL} WHERE x.SaleReceiptID = t.SaleReceiptID)
              THEN ', WAITLIST' ELSE '' END
       + CASE WHEN @WithDineIn = 0 AND EXISTS (SELECT 1 FROM #tt a WHERE a.SaleReceiptID = t.SaleReceiptID)
              THEN ', DINE-IN ' + ISNULL((SELECT TOP 1 x.TableName FROM #tt a JOIN dbo.Tables x {NL} ON x.TableID = a.TableID
                                          WHERE a.SaleReceiptID = t.SaleReceiptID ORDER BY x.isDeleted), '(table removed)')
              ELSE '' END, 1, 2, '')
FROM #t t
JOIN dbo.SaleReceipts s {NL} ON s.SaleReceiptID = t.SaleReceiptID;

DELETE #hold WHERE Reason IS NULL;
DELETE #t WHERE SaleReceiptID IN (SELECT SaleReceiptID FROM #hold);

-- Dine-in chosen: a table must end up empty. Hold every ticket of a table that keeps another open ticket
-- (held above, outside the date range, or OPN), until nothing changes.
IF @WithDineIn = 1
BEGIN
    WHILE 1 = 1
    BEGIN
        INSERT #hold (SaleReceiptID, SaleReceiptNumber, DateCreated, TotalAmount, PaidAmount, Reason)
        SELECT t.SaleReceiptID, t.SaleReceiptNumber, t.DateCreated, t.TotalAmount, s.PaidAmount,
               'TABLE KEPT ' + ISNULL((SELECT TOP 1 x.TableName FROM #tt a JOIN dbo.Tables x {NL} ON x.TableID = a.TableID
                                       WHERE a.SaleReceiptID = t.SaleReceiptID ORDER BY x.isDeleted), '(table removed)')
               + ' keeps another open ticket'
        FROM #t t
        JOIN dbo.SaleReceipts s {NL} ON s.SaleReceiptID = t.SaleReceiptID
        WHERE EXISTS (SELECT 1 FROM #tt a
                      JOIN dbo.SaleReceipts r {NL} ON r.TableID = a.TableID
                      WHERE a.SaleReceiptID = t.SaleReceiptID AND r.TransactionStatusID IN ('OPER', 'OPN')
                        AND r.SaleReceiptID NOT IN (SELECT SaleReceiptID FROM #t))
           OR EXISTS (SELECT 1 FROM #tt a
                      JOIN dbo.Tables x {NL} ON x.TableID = a.TableID
                      JOIN dbo.SaleReceipts r {NL} ON r.SaleReceiptID = x.SaleReceiptID
                      WHERE a.SaleReceiptID = t.SaleReceiptID AND x.isDeleted = 0 AND r.TransactionStatusID IN ('OPER', 'OPN')
                        AND r.SaleReceiptID NOT IN (SELECT SaleReceiptID FROM #t));
        IF @@ROWCOUNT = 0 BREAK;
        DELETE #t WHERE SaleReceiptID IN (SELECT SaleReceiptID FROM #hold);
    END

    INSERT #rel (TableID)
    SELECT DISTINCT a.TableID
    FROM #tt a JOIN dbo.Tables x {NL} ON x.TableID = a.TableID
    WHERE a.SaleReceiptID IN (SELECT SaleReceiptID FROM #t) AND x.isDeleted = 0;
END

SELECT @OpenTickets AS OpenTickets,
       (SELECT COUNT(*) FROM #t) AS Tickets,
       (SELECT ISNULL(SUM(TotalAmount), 0) FROM #t) AS Amount,
       (SELECT MIN(DateCreated) FROM #t) AS Oldest,
       (SELECT MAX(DateCreated) FROM #t) AS Newest,
       (SELECT COUNT(*) FROM dbo.SaleReceipts {NL} WHERE TransactionStatusID = 'OPER') AS OperBefore,
       (SELECT COUNT(*) FROM dbo.SaleReceipts {NL} WHERE TransactionStatusID = 'CLO') AS CloBefore,
       (SELECT COUNT(*) FROM dbo.SaleReceipts {NL} WHERE TransactionStatusID NOT IN ('OPER', 'CLO')) AS OtherBefore,
       (SELECT COUNT_BIG(*) FROM dbo.SaleReceiptDetails {NL}) AS LinesBefore,
       CONVERT(bigint, ISNULL((SELECT CHECKSUM_AGG(CHECKSUM(*)) FROM dbo.AutoIDs {NL}), 0)) AS AutoIdsChecksum,
       CONVERT(bigint, ISNULL((SELECT CHECKSUM_AGG(CHECKSUM(SaleReceiptID)) FROM #t), 0)) AS TargetChecksum,
       (SELECT COUNT(DISTINCT a.SaleReceiptID) FROM #tt a WHERE a.SaleReceiptID IN (SELECT SaleReceiptID FROM #t)) AS DineInTickets;

SELECT CONVERT(char(7), DateCreated, 120) AS [Month], COUNT(*) AS Tickets, SUM(TotalAmount) AS Amount
FROM #t GROUP BY CONVERT(char(7), DateCreated, 120) ORDER BY [Month];

SELECT SaleReceiptNumber, DateCreated, TotalAmount, ISNULL(PaidAmount, 0) AS PaidAmount, Reason FROM #hold ORDER BY DateCreated;

SELECT x.TableID, x.TableName, CONVERT(int, x.Status) AS Status
FROM #rel r JOIN dbo.Tables x {NL} ON x.TableID = r.TableID ORDER BY x.TableName;
SET NOCOUNT OFF;   -- the UPDATEs that follow on this session report their row counts
";

        private const string CloseSql =
            "UPDATE dbo.SaleReceipts SET TransactionStatusID = 'CLO' WHERE SaleReceiptID IN (SELECT SaleReceiptID FROM #t) AND TransactionStatusID = 'OPER'";

        /// <summary>
        /// The canceled items lists of the POS and web reports take the items of a CLO ticket. With status 3 (as on a VOID
        /// ticket) no report lists them. The old statuses are kept in the audit row. The tickets have no payments (held back).
        /// </summary>
        private static readonly string ItemsSql =
            $"UPDATE dbo.SaleReceiptDetails SET Status = {ProcessForm.VoidedItemStatus} WHERE SaleReceiptID IN (SELECT SaleReceiptID FROM #t) AND ISNULL(Status, -1) <> {ProcessForm.VoidedItemStatus}";

        /// <summary>
        /// Releases the tables in #rel the way the POS does when a table has no open ticket left
        /// (Table.ReleaseTable -> UpdateTableStatus(AVAILABLE): Status 0, Description ''; ClearTableInfoInTable: order type N/A),
        /// clears the pointer to the closed ticket and the review / dynamic-session flags (as the POS does when a table is moved off).
        /// </summary>
        private const string ReleaseSql = @"
UPDATE x SET
    x.Status = 0,
    x.Description = '',
    x.SaleReceiptID = CASE WHEN x.SaleReceiptID IN (SELECT SaleReceiptID FROM #t) THEN '" + EmptyGuid + @"' ELSE x.SaleReceiptID END,
    x.DynamicSessionID = '',
    x.IsNeedToReviewOrder = 0,
    x.TableInfo = CASE WHEN ISJSON(x.TableInfo) = 1 AND ISNULL(JSON_VALUE(x.TableInfo, '$.OrderTypeID'), '0') <> '0'
                       THEN '{""OrderTypeID"":0,""OrderTypeName"":""N/A""}'   -- what the POS writes (TableInfoModel has only these two)
                       ELSE x.TableInfo END
FROM dbo.Tables x
WHERE x.TableID IN (SELECT TableID FROM #rel)
  AND NOT EXISTS (SELECT 1 FROM dbo.SaleReceipts r WHERE r.TableID = x.TableID AND r.TransactionStatusID IN ('OPER', 'OPN'))";

        /// <summary>
        /// The values are written into the batch, not passed as parameters: a parameterized command runs through
        /// sp_executesql and its temp tables would be gone before Apply updates from them.
        /// </summary>
        private static string Sql(string merchantDb, DateTime? from, DateTime? to, bool withDineIn, bool noLock)
        {
            string head =
                $"DECLARE @MerchantDB sysname = N'{merchantDb.Replace("'", "''")}';\r\n" +
                $"DECLARE @UseRange bit = {(from.HasValue ? 1 : 0)};\r\n" +
                $"DECLARE @From datetime = {DateLiteral(from)};\r\n" +
                $"DECLARE @To datetime = {DateLiteral(to)};\r\n" +
                $"DECLARE @WithDineIn bit = {(withDineIn ? 1 : 0)};\r\n";
            return head + PlanSql.Replace("{NL}", noLock ? "WITH (NOLOCK)" : "");
        }

        private static string DateLiteral(DateTime? value) =>
            value.HasValue ? "'" + value.Value.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture) + "'" : "NULL";

        private static Plan RunPlan(SqlCommand cmd, string merchantDb, DateTime? from, DateTime? to, bool withDineIn, bool noLock)
        {
            cmd.CommandText = Sql(merchantDb, from, to, withDineIn, noLock);
            cmd.CommandTimeout = 300;
            cmd.Parameters.Clear();

            Plan plan = new Plan { From = from, To = to, WithDineIn = withDineIn, MerchantDb = merchantDb };
            using (SqlDataReader r = cmd.ExecuteReader())
            {
                r.Read();
                plan.OpenTickets = r.GetInt32(0);
                plan.Tickets = r.GetInt32(1);
                plan.Amount = r.GetDecimal(2);
                plan.Oldest = r.IsDBNull(3) ? (DateTime?)null : r.GetDateTime(3);
                plan.Newest = r.IsDBNull(4) ? (DateTime?)null : r.GetDateTime(4);
                plan.OperBefore = r.GetInt32(5);
                plan.CloBefore = r.GetInt32(6);
                plan.OtherBefore = r.GetInt32(7);
                plan.LinesBefore = r.GetInt64(8);
                plan.AutoIdsChecksum = r.GetInt64(9);
                plan.TargetChecksum = r.GetInt64(10);
                plan.DineInTickets = r.GetInt32(11);

                r.NextResult();
                while (r.Read())
                    plan.Months.Add(new MonthRow { Month = r.GetString(0), Tickets = r.GetInt32(1), Amount = r.GetDecimal(2) });

                r.NextResult();
                while (r.Read())
                    plan.Held.Add(new HeldTicket
                    {
                        Number = r.IsDBNull(0) ? "" : r.GetString(0),
                        DateCreated = r.IsDBNull(1) ? (DateTime?)null : r.GetDateTime(1),
                        TotalAmount = r.IsDBNull(2) ? 0 : r.GetDecimal(2),
                        PaidAmount = r.GetDecimal(3),
                        Reason = r.IsDBNull(4) ? "" : r.GetString(4),
                    });

                r.NextResult();
                while (r.Read())
                    plan.Release.Add(new ReleaseTable
                    {
                        TableID = r.GetGuid(0),
                        TableName = r.IsDBNull(1) ? "" : r.GetString(1),
                        Status = r.IsDBNull(2) ? 0 : r.GetInt32(2),
                    });
            }
            cmd.Parameters.Clear();
            return plan;
        }

        /// <summary>Merchant database must exist on the same server: it is how tickets with a live card charge are held back.</summary>
        private static void CheckMerchant(SqlCommand cmd, string merchantDb)
        {
            if (string.IsNullOrWhiteSpace(merchantDb))
                throw new InvalidOperationException("No Merchant database is selected - log in again and pick the Merchant database.");
            cmd.CommandText = "SELECT DB_ID(@db)";
            cmd.Parameters.Clear();
            cmd.Parameters.Add("@db", SqlDbType.NVarChar, 128).Value = merchantDb;
            object id = cmd.ExecuteScalar();
            cmd.Parameters.Clear();
            if (id == null || id == DBNull.Value)
                throw new InvalidOperationException($"Merchant database [{merchantDb}] was not found on this server.");
        }

        /// <summary>Read-only preview (dirty reads, nothing is locked or written).</summary>
        public static Plan Preview(DateTime? from, DateTime? to, bool withDineIn)
        {
            using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
            using (SqlCommand cmd = conn.CreateCommand())
            {
                conn.Open();
                CheckMerchant(cmd, Helper.Merchant_Name);
                return RunPlan(cmd, Helper.Merchant_Name, from, to, withDineIn, noLock: true);
            }
        }

        /// <summary>
        /// Closes the checked tickets (and releases their tables) in one transaction, retried on deadlock / lock
        /// timeout. Refuses when the target set is no longer the one the user checked; rolls back when any after-check fails.
        /// </summary>
        public static Result Apply(Plan checkedPlan)
        {
            Result result = null;
            SqlSafety.RunWithRetry(() => result = ApplyOnce(checkedPlan));
            return result;
        }

        private static Result ApplyOnce(Plan checkedPlan)
        {
            Result result = new Result();
            if (!AuditLog.Enabled)
            {
                result.Message = "The tool's log table is not available, so the changes cannot be recorded - nothing was changed.";
                return result;
            }
            using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
            {
                conn.Open();
                SqlSafety.PrepareTransactionalSession(conn);
                using (SqlCommand set = conn.CreateCommand())
                {
                    set.CommandText = "SET XACT_ABORT ON;";
                    set.ExecuteNonQuery();
                }

                using (SqlTransaction tran = conn.BeginTransaction())
                using (SqlCommand cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tran;
                    CheckMerchant(cmd, checkedPlan.MerchantDb);
                    Plan plan = RunPlan(cmd, checkedPlan.MerchantDb, checkedPlan.From, checkedPlan.To, checkedPlan.WithDineIn, noLock: false);

                    if (plan.Tickets == 0)
                    {
                        tran.Rollback();
                        result.Message = "Nothing to close - no open ticket can be closed any more (already done?).";
                        return result;
                    }
                    if (plan.Tickets != checkedPlan.Tickets || plan.TargetChecksum != checkedPlan.TargetChecksum || plan.Amount != checkedPlan.Amount
                        || plan.Release.Count != checkedPlan.Release.Count)
                    {
                        tran.Rollback();
                        result.Message = $"The open tickets changed since the check ({checkedPlan.Tickets} then, {plan.Tickets} now). Nothing was changed - press Check again.";
                        return result;
                    }

                    // Before: the closed tickets and the tables as they were.
                    cmd.CommandText = "SELECT (SELECT s.SaleReceiptID, s.SaleReceiptNumber, s.DateCreated, s.TotalAmount, s.TableID, s.TransactionStatusID" +
                                      "  FROM dbo.SaleReceipts s WHERE s.SaleReceiptID IN (SELECT SaleReceiptID FROM #t) ORDER BY s.DateCreated FOR JSON PATH, INCLUDE_NULL_VALUES)," +
                                      " (SELECT x.TableID, x.TableName, x.Status, x.Description, x.SaleReceiptID, x.DynamicSessionID, x.IsNeedToReviewOrder, x.TableInfo" +
                                      "  FROM dbo.Tables x WHERE x.TableID IN (SELECT TableID FROM #rel) ORDER BY x.TableName FOR JSON PATH, INCLUDE_NULL_VALUES)," +
                                      " (SELECT d.SaleReceiptDetailID, d.Status" +
                                      $"  FROM dbo.SaleReceiptDetails d WHERE d.SaleReceiptID IN (SELECT SaleReceiptID FROM #t) AND ISNULL(d.Status, -1) <> {ProcessForm.VoidedItemStatus} FOR JSON PATH, INCLUDE_NULL_VALUES)";
                    string ticketsJson, tablesJson, itemsJson;
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        r.Read();
                        ticketsJson = r.IsDBNull(0) ? "[]" : r.GetString(0);
                        tablesJson = r.IsDBNull(1) ? "[]" : r.GetString(1);
                        itemsJson = r.IsDBNull(2) ? "[]" : r.GetString(2);
                    }

                    StringBuilder sqlText = new StringBuilder();
                    sqlText.AppendLine($"-- [{conn.Database}] {ActionName}: {plan.Tickets} tickets OPER -> CLO, filter " +
                        (plan.From.HasValue ? $"DateCreated {plan.From:yyyy-MM-dd HH:mm:ss} - {plan.To:yyyy-MM-dd HH:mm:ss}" : "all dates") +
                        $", dine-in {(plan.WithDineIn ? "included" : "held back")}, Merchant [{plan.MerchantDb}] read only." +
                        " #t = closed SaleReceiptIDs (see BeforeJson), #rel = tables released.");

                    cmd.CommandText = CloseSql;
                    int closed = cmd.ExecuteNonQuery();
                    sqlText.AppendLine().Append(CloseSql).AppendLine($";   -- {closed} tickets");

                    cmd.CommandText = ItemsSql;
                    int items = cmd.ExecuteNonQuery();
                    sqlText.AppendLine().Append(ItemsSql).AppendLine($";   -- {items} item lines");

                    int released = 0;
                    if (plan.Release.Count > 0)
                    {
                        cmd.CommandText = ReleaseSql;
                        released = cmd.ExecuteNonQuery();
                        sqlText.AppendLine().Append(ReleaseSql.Trim()).AppendLine($";   -- {released} tables");
                    }

                    cmd.CommandText = "SELECT (SELECT COUNT(*) FROM dbo.SaleReceipts WHERE SaleReceiptID IN (SELECT SaleReceiptID FROM #t) AND TransactionStatusID <> 'CLO')," +
                                      " (SELECT COUNT(*) FROM dbo.SaleReceipts WHERE TransactionStatusID = 'OPER')," +
                                      " (SELECT COUNT(*) FROM dbo.SaleReceipts WHERE TransactionStatusID = 'CLO')," +
                                      " (SELECT COUNT(*) FROM dbo.SaleReceipts WHERE TransactionStatusID NOT IN ('OPER', 'CLO'))," +
                                      " (SELECT COUNT_BIG(*) FROM dbo.SaleReceiptDetails)," +
                                      " CONVERT(bigint, ISNULL((SELECT CHECKSUM_AGG(CHECKSUM(*)) FROM dbo.AutoIDs), 0))," +
                                      " (SELECT COUNT(*) FROM dbo.Tables x WHERE x.TableID IN (SELECT TableID FROM #rel) AND x.Status = 0" +
                                      "    AND NOT EXISTS (SELECT 1 FROM dbo.SaleReceipts r WHERE r.TableID = x.TableID AND r.TransactionStatusID IN ('OPER', 'OPN'))" +
                                      "    AND x.SaleReceiptID NOT IN (SELECT SaleReceiptID FROM #t))," +
                                      " (SELECT COUNT(*) FROM dbo.Tables x WHERE x.SaleReceiptID IN (SELECT SaleReceiptID FROM #t) AND x.isDeleted = 0" +
                                      "    AND x.TableID IN (SELECT TableID FROM #rel))," +
                                      $" (SELECT COUNT(*) FROM dbo.SaleReceiptDetails WHERE SaleReceiptID IN (SELECT SaleReceiptID FROM #t) AND ISNULL(Status, -1) <> {ProcessForm.VoidedItemStatus})," +
                                      " (SELECT COUNT(*) FROM dbo.SaleReceiptPaymentDetails WHERE SaleReceiptID IN (SELECT SaleReceiptID FROM #t))";
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        r.Read();
                        result.Checks.Add(Tuple.Create("Target tickets not CLO", 0L, (long)r.GetInt32(0)));
                        result.Checks.Add(Tuple.Create("Open tickets left", (long)(plan.OperBefore - plan.Tickets), (long)r.GetInt32(1)));
                        result.Checks.Add(Tuple.Create("CLO tickets", (long)(plan.CloBefore + plan.Tickets), (long)r.GetInt32(2)));
                        result.Checks.Add(Tuple.Create("Other tickets untouched", (long)plan.OtherBefore, (long)r.GetInt32(3)));
                        result.Checks.Add(Tuple.Create("Item lines count unchanged", plan.LinesBefore, r.GetInt64(4)));
                        result.Checks.Add(Tuple.Create("AutoIDs unchanged (checksum)", plan.AutoIdsChecksum, r.GetInt64(5)));
                        result.Checks.Add(Tuple.Create("Tables released and empty", (long)plan.Release.Count, (long)r.GetInt32(6)));
                        result.Checks.Add(Tuple.Create("Released tables pointing at a closed ticket", 0L, (long)r.GetInt32(7)));
                        result.Checks.Add(Tuple.Create("Closed items still on reports", 0L, (long)r.GetInt32(8)));
                        result.Checks.Add(Tuple.Create("Payments on closed tickets", 0L, (long)r.GetInt32(9)));
                    }
                    result.Checks.Add(Tuple.Create("Tickets updated = tickets planned", (long)plan.Tickets, (long)closed));
                    result.Checks.Add(Tuple.Create("Tables updated = tables planned", (long)plan.Release.Count, (long)released));

                    var failed = result.Checks.Where(c => c.Item2 != c.Item3).ToList();
                    if (failed.Count > 0)
                    {
                        tran.Rollback();
                        result.Message = "A check failed - everything was rolled back, nothing was changed." + Environment.NewLine +
                            string.Join(Environment.NewLine, failed.Select(c => $"{c.Item1}: expected {c.Item2}, found {c.Item3}"));
                        BLogicLogger.Error($"{ActionName}: rolled back. {result.Message}");
                        return result;
                    }

                    CultureInfo us = CultureInfo.GetCultureInfo("en-US");
                    string tablesText = plan.WithDineIn ? $", {released} tables released" : "";
                    string summary = $"{ActionName} - {closed} tickets OPER -> CLO ({plan.Amount.ToString("C", us)}){tablesText}" +
                        (plan.From.HasValue ? $", created {plan.From:MM/dd/yyyy}-{plan.To:MM/dd/yyyy}" : ", all dates") +
                        $" - held back {plan.Held.Count}";
                    var before = new
                    {
                        Filter = plan.From.HasValue ? new { From = plan.From, To = plan.To } : null,
                        plan.WithDineIn,
                        plan.Tickets,
                        plan.DineInTickets,
                        plan.Amount,
                        HeldBack = plan.Held,
                        ClosedTickets = Newtonsoft.Json.Linq.JToken.Parse(ticketsJson),
                        TablesBeforeRelease = Newtonsoft.Json.Linq.JToken.Parse(tablesJson),
                        ItemStatuses = Newtonsoft.Json.Linq.JToken.Parse(itemsJson),
                    };
                    var after = result.Checks.Select(c => new { Check = c.Item1, Expected = c.Item2, Actual = c.Item3 }).ToList();
                    AuditLog.Write(cmd, ActionName, null, null, summary, before, after, sqlText.ToString());

                    tran.Commit();
                    result.Success = true;
                    result.Message = $"Closed {closed} open tickets ({plan.Amount.ToString("C", us)})" +
                        (plan.WithDineIn ? $" and released {released} tables" : "") + $". Held back: {plan.Held.Count}.";
                    return result;
                }
            }
        }
    }
}
