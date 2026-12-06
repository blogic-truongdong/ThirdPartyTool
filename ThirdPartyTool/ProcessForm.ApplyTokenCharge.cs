using BLogicSystems.XPos.Utilites;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Text;
using ThirdPartyTool.Models;

namespace ThirdPartyTool
{
    /// <summary>
    /// Putting a token charge on the open ticket it was meant for: a card payment of the ticket was voided and the store
    /// charged the card again by token, which made a separate token charge ticket (only the token charge item). Everything
    /// the move needs, read in the caller's transaction. <see cref="Stop"/> is set (and nothing may be written) when a rule is not met.
    /// </summary>
    public sealed class ApplyTokenChargePlan
    {
        public string Stop;
        public DataRow Ticket;
        public DataRow TokenTicket;
        public DataRow Payment;
        public DataRow Sale;
        /// <summary>Another card transaction of the ticket in Merchant: the ticket columns of the token charge are copied from it (may be null).</summary>
        public DataRow TicketSale;
        /// <summary>A voided card sale of the ticket on the same card (shown only).</summary>
        public DataRow VoidedSale;
        public DataRow Table;
        public decimal TicketTotal;
        public decimal PaidBefore;
        public decimal Owed;
        public decimal Amount;
        public decimal Tip;
        public bool Finishes;
        public int TipEmployeeID;
        public string TipEmployeeName;
        public EmployeeClockInInfoEntity Clock;
        public bool HasPaymentRole;

        public decimal PaidAfter => PaidBefore + Amount;

        public string Describe()
        {
            if (Stop != null)
                return Stop;
            string money(decimal v) => Utility.ConvertDecimalToMoneyString(v);
            string cell(DataRow row, string column) => row != null && row.Table.Columns.Contains(column) ? Utility.GetStringFromRow(column, row).Trim() : "";
            string number = cell(Ticket, "SaleReceiptNumber");
            string token = cell(TokenTicket, "SaleReceiptNumber");
            StringBuilder text = new StringBuilder();
            text.AppendLine($"Ticket #{number} owes {money(Owed)} (total {money(TicketTotal)}, paid {money(PaidBefore)}).");
            text.AppendLine($"Token charge ticket #{token}: card {cell(Sale, "CardNumber")}, sale #{cell(Sale, "Number")}, ref {cell(Sale, "RefNo")}, auth {cell(Sale, "AuthCode")}, " +
                $"{money(Amount)}" + (Tip != 0 ? $" + tip {money(Tip)} = {money(Amount + Tip)}." : "."));
            text.AppendLine();
            text.AppendLine($"The payment moves to ticket #{number}: paid {money(PaidAfter)}" + (Tip != 0 ? $", tip {money(Tip)}" : "") +
                (Finishes ? " -> FINISHED." : $", still owes {money(Owed - Amount)} - the ticket stays OPEN."));
            text.AppendLine($"Payment and tip go to {TipEmployeeName} (#{TipEmployeeID}, role {Clock.RolesID})" +
                (HasPaymentRole ? "." : " - a tip share row is added, the token charge had none."));
            text.AppendLine($"Token charge ticket #{token} is set to CLOSED (kept for tracking).");
            if (Table != null)
                text.AppendLine($"{cell(Table, "TableName")} still shows this ticket and is released.");
            text.AppendLine($"Merchant: card sale #{cell(Sale, "Number")} now points at ticket #{number}; its amounts and batch are not changed.");
            text.AppendLine();
            if (VoidedSale != null)
                text.Append($"Card {cell(VoidedSale, "CardNumber")} was voided on this ticket: sale #{cell(VoidedSale, "Number")} at {Utility.GetDateTimeFromRow("Date", VoidedSale):M/d/yyyy h:mm tt}.");
            else
                text.Append($"NOTE: no voided card sale of this ticket matches card {cell(Sale, "CardNumber")} - make sure this is the right ticket.");
            return text.ToString();
        }
    }

    public partial class ProcessForm
    {
        public string ApplyTokenTicketID = string.Empty;

        /// <summary>Rows of the token charge ticket that stay with it; any other table holding it stops the move.</summary>
        private static readonly string[] TokenTicketTables = { "SaleReceipts", "SaleReceiptDetails", "SaleReceiptDetailTaxDetails", "SaleReceiptWaiters", "SaleReceiptPaymentDetails", "PaymentRoleDetails" };

        /// <summary>Tables that may hold rows of the moved payment; any other one (per item merchant fees...) stops the move.</summary>
        private static readonly string[] TokenPaymentTables = { "SaleReceiptPaymentDetails", "PaymentRoleDetails" };

        public void InitApplyTokenCharge(string ticketID, string ticketNumber, string tokenTicketID)
        {
            CurrentProcessName = ProcessNameEnum.ApplyTokenCharge;
            SaleReceiptID = ticketID;
            SaleReceiptNumber = ticketNumber;
            ApplyTokenTicketID = tokenTicketID;
        }

        /// <summary>
        /// Tables (other than <paramref name="known"/>) that have rows where <paramref name="column"/> = <paramref name="value"/>,
        /// with their row counts: every table of the database that has the column is looked at.
        /// </summary>
        private static List<string> OtherTablesHolding(SqlCommand cmd, string column, object value, string keyType, string[] known)
        {
            DataTable tables = Rows(cmd, "select t.name, ty.name from sys.columns c join sys.tables t on t.object_id = c.object_id join sys.types ty on ty.user_type_id = c.user_type_id " +
                "where c.name = @c and t.is_ms_shipped = 0 and schema_name(t.schema_id) = 'dbo' order by t.name", new SqlParameter("@c", column));
            List<string> found = new List<string>();
            foreach (DataRow row in tables.Rows)
            {
                string table = row[0].ToString();
                if (known.Contains(table, StringComparer.OrdinalIgnoreCase))
                    continue;
                // Same type: a plain compare (uses an index when there is one); text columns may hold anything, so they are converted safely.
                string type = row[1].ToString();
                bool sameKind = type == keyType || (keyType == "bigint" && (type == "int" || type == "smallint"));
                string where = sameKind ? $"[{column}] = @v" : $"try_convert({keyType}, [{column}]) = @v";
                object count = Rows(cmd, $"select count(*) from dbo.[{table.Replace("]", "]]")}] where {where}", new SqlParameter("@v", value)).Rows[0][0];
                if (Convert.ToInt32(count) > 0)
                    found.Add($"{table} ({count})");
            }
            return found;
        }

        /// <summary>
        /// Reads and checks everything. With <paramref name="lockRows"/> the rows are locked for the update that follows.
        /// </summary>
        public static ApplyTokenChargePlan PlanApplyTokenCharge(SqlCommand cmd, string merchantDb, string ticketID, string tokenID, bool lockRows)
        {
            ApplyTokenChargePlan plan = new ApplyTokenChargePlan();
            string hint = lockRows ? " with (UPDLOCK, ROWLOCK)" : "";
            Func<string, ApplyTokenChargePlan> stop = message => { plan.Stop = message; return plan; };
            string money(decimal v) => Utility.ConvertDecimalToMoneyString(v);

            // The open ticket.
            plan.Ticket = Rows(cmd, $"select * from SaleReceipts{hint} where SaleReceiptID = @id", new SqlParameter("@id", ticketID)).Rows.Cast<DataRow>().FirstOrDefault();
            if (plan.Ticket == null)
                return stop("The ticket was not found.");
            string number = Cell(plan.Ticket, "SaleReceiptNumber");
            if (Cell(plan.Ticket, "TransactionStatusID") != "OPER")
                return stop($"Ticket #{number} is not OPEN.");
            if (plan.Ticket.Table.Columns.Contains("IsOpenTab") && Utility.GetBoolFromRow("IsOpenTab", plan.Ticket))
                return stop($"Ticket #{number} is an open tab.");
            foreach (string column in new[] { "SVCFeeAmount", "CashDiscountAmount", "CoinDiscountAmount" })
                if (Money(plan.Ticket, column) != 0)
                    return stop($"Ticket #{number} has {column} {money(Money(plan.Ticket, column))}; the tool does not move a token charge onto that case.");

            DataTable paid = Rows(cmd, $"select * from SaleReceiptPaymentDetails{hint} where SaleReceiptID = @id", new SqlParameter("@id", ticketID));
            plan.PaidBefore = paid.Rows.Cast<DataRow>().Sum(r => Money(r, "AmountTendered") - Money(r, "AmountReturn"));
            if (Money(plan.Ticket, "PaidAmount") != plan.PaidBefore)
                return stop($"Ticket #{number} says it is paid {money(Money(plan.Ticket, "PaidAmount"))} but its payments add up to {money(plan.PaidBefore)}.");
            plan.TicketTotal = Money(plan.Ticket, "TotalAmount");
            plan.Owed = plan.TicketTotal - plan.PaidBefore;
            if (plan.Owed <= 0)
                return stop($"Ticket #{number} owes nothing (total {money(plan.TicketTotal)}, paid {money(plan.PaidBefore)}).");

            plan.TipEmployeeID = Utility.GetIntFromRow("CashierID", plan.Ticket);
            if (plan.TipEmployeeID <= 0)
                return stop($"Ticket #{number} has no server (CashierID {plan.TipEmployeeID}) to give the payment and tip to.");
            DataRow employee = Rows(cmd, "select ltrim(rtrim(isnull(EmployeeFirstName, '') + ' ' + isnull(EmployeeLastName, ''))) as Name from Employees where EmployeeID = @e",
                new SqlParameter("@e", plan.TipEmployeeID)).Rows.Cast<DataRow>().FirstOrDefault();
            if (employee == null)
                return stop($"The server #{plan.TipEmployeeID} of ticket #{number} is not in Employees.");
            plan.TipEmployeeName = Cell(employee, "Name");

            // The token charge ticket.
            plan.TokenTicket = Rows(cmd, $"select * from SaleReceipts{hint} where SaleReceiptID = @id", new SqlParameter("@id", tokenID)).Rows.Cast<DataRow>().FirstOrDefault();
            if (plan.TokenTicket == null)
                return stop("The token charge ticket was not found.");
            string token = Cell(plan.TokenTicket, "SaleReceiptNumber");
            if (string.Equals(Cell(plan.TokenTicket, "SaleReceiptID"), ticketID, StringComparison.OrdinalIgnoreCase))
                return stop("The token charge ticket is the ticket itself.");
            if (Cell(plan.TokenTicket, "TransactionStatusID") != "FIN")
                return stop($"The token charge ticket #{token} is not FINISHED.");
            if (Cell(plan.TokenTicket, "CustomerID") != "")
                return stop($"Ticket #{token} has a customer (points); the tool does not move that case.");
            if (Utility.GetDateTimeFromRow("DateCreated", plan.TokenTicket) < Utility.GetDateTimeFromRow("DateCreated", plan.Ticket))
                return stop($"Ticket #{token} was made before ticket #{number}.");
            DataTable tokenLines = Rows(cmd, $"select ItemID from SaleReceiptDetails{hint} where SaleReceiptID = @id", new SqlParameter("@id", tokenID));
            if (tokenLines.Rows.Count == 0 || tokenLines.Rows.Cast<DataRow>().Any(r => !string.Equals(Cell(r, "ItemID"), TokenChargeItemID, StringComparison.OrdinalIgnoreCase)))
                return stop($"Ticket #{token} is not a token charge ticket (it has other items).");
            if (Rows(cmd, "select 1 from SaleReceipts where RefSaleReceiptID = @id", new SqlParameter("@id", tokenID)).Rows.Count > 0)
                return stop($"Another ticket refers to ticket #{token}.");

            DataTable tokenPayments = Rows(cmd, $"select * from SaleReceiptPaymentDetails{hint} where SaleReceiptID = @id", new SqlParameter("@id", tokenID));
            if (tokenPayments.Rows.Count != 1 || Cell(tokenPayments.Rows[0], "CreditCardTransactionID") == "")
                return stop($"Ticket #{token} must have exactly one card payment.");
            plan.Payment = tokenPayments.Rows[0];
            foreach (string column in new[] { "AmountReturn", "SVCFeeAmount", "SVCFeeTaxAmount", "SVCFeeForGratuity", "CashDiscountAmount", "CoinDiscountAmount", "MerchantFee", "MerchantFeeForTip" })
                if (Money(plan.Payment, column) != 0)
                    return stop($"The payment of ticket #{token} has {column} {money(Money(plan.Payment, column))}; the tool does not move that case.");
            plan.Amount = Money(plan.Payment, "AmountTendered");
            plan.Tip = Money(plan.Payment, "Gratuity");
            if (plan.Amount <= 0 || plan.Tip < 0)
                return stop($"The payment of ticket #{token} is {money(plan.Amount)} (tip {money(plan.Tip)}).");
            if (plan.Amount != Money(plan.TokenTicket, "TotalAmount"))
                return stop($"The payment {money(plan.Amount)} is not the total {money(Money(plan.TokenTicket, "TotalAmount"))} of ticket #{token}.");
            if (plan.Amount > plan.Owed)
                return stop($"The token charge {money(plan.Amount)} (without tip) is more than ticket #{number} owes ({money(plan.Owed)}).");
            plan.Finishes = plan.Amount == plan.Owed;

            object paymentID = plan.Payment["SaleReceiptPaymentDetailID"];
            List<string> others = OtherTablesHolding(cmd, "SaleReceiptPaymentDetailID", Convert.ToInt64(paymentID), "bigint", TokenPaymentTables);
            if (others.Count > 0)
                return stop($"The payment of ticket #{token} also has rows in {string.Join(", ", others)}; the tool does not move that case.");
            others = OtherTablesHolding(cmd, "SaleReceiptID", new Guid(tokenID), "uniqueidentifier", TokenTicketTables);
            if (others.Count > 0)
                return stop($"Ticket #{token} also has rows in {string.Join(", ", others)}; the tool does not move that case.");
            int roles = Convert.ToInt32(Rows(cmd, $"select count(*) from PaymentRoleDetails{hint} where SaleReceiptPaymentDetailID = @p", new SqlParameter("@p", paymentID)).Rows[0][0]);
            if (roles > 1)
                return stop($"The payment of ticket #{token} has {roles} tip share rows (PaymentRoleDetails); expected at most one.");
            plan.HasPaymentRole = roles == 1;

            // The card charge in Merchant.
            plan.Sale = Rows(cmd, $"select * from {merchantDb}.dbo.TransactionDetail{hint} where ID = @id", new SqlParameter("@id", Cell(plan.Payment, "CreditCardTransactionID"))).Rows.Cast<DataRow>().FirstOrDefault();
            if (plan.Sale == null)
                return stop($"The card charge of ticket #{token} is not in Merchant.");
            string sale = Cell(plan.Sale, "Number");
            if (Cell(plan.Sale, "TranType") != "Sale" || Cell(plan.Sale, "TranStatus") != "ACTIVE" || (plan.Sale.Table.Columns.Contains("Result") && Cell(plan.Sale, "Result") != "Approved"))
                return stop($"The card charge #{sale} is not an approved, active sale.");
            if (Money(plan.Sale, "SVCFee") != 0)
                return stop($"The card charge #{sale} has an SVC fee; the tool does not move that case.");
            if (Money(plan.Sale, "Amount") != plan.Amount || Money(plan.Sale, "Gratuity") != plan.Tip || Money(plan.Sale, "Total") != plan.Amount + plan.Tip)
                return stop($"The card charge #{sale} ({money(Money(plan.Sale, "Amount"))} + tip {money(Money(plan.Sale, "Gratuity"))} = {money(Money(plan.Sale, "Total"))}) does not match the payment of ticket #{token}.");
            if (Rows(cmd, "select 1 from SaleReceiptPaymentDetails where CreditCardTransactionID = @c and SaleReceiptPaymentDetailID <> @p",
                    new SqlParameter("@c", Cell(plan.Sale, "ID")), new SqlParameter("@p", paymentID)).Rows.Count > 0)
                return stop($"The card charge #{sale} is also used by another payment.");

            // Other card transactions of the ticket: the newest active sale describes the ticket; a voided sale on the same card is shown.
            DateTime created = Utility.GetDateTimeFromRow("DateCreated", plan.Ticket);
            DataTable ticketSales = Rows(cmd, $"select * from {merchantDb}.dbo.TransactionDetail where TicketNumber = @n and ID <> @id and [Date] between @from and @to order by [Date] desc",
                new SqlParameter("@n", number), new SqlParameter("@id", Cell(plan.Sale, "ID")),
                new SqlParameter("@from", created.AddDays(-1)), new SqlParameter("@to", created.AddDays(2)));
            plan.TicketSale = ticketSales.Rows.Cast<DataRow>().FirstOrDefault(r => Cell(r, "TranType") == "Sale" && Cell(r, "TranStatus") == "ACTIVE")
                ?? ticketSales.Rows.Cast<DataRow>().FirstOrDefault(r => Cell(r, "TranType") == "Sale");
            string saleToken = Cell(plan.Sale, "Token");
            plan.VoidedSale = ticketSales.Rows.Cast<DataRow>().FirstOrDefault(r => Cell(r, "TranType") == "Sale" && Cell(r, "TranStatus") == "VOIDED"
                && ((saleToken != "" && Cell(r, "Token") == saleToken) || Cell(r, "CardNumber") == Cell(plan.Sale, "CardNumber")));

            // Who gets the payment and tip: the ticket's server, with the role they were clocked in with.
            cmd.Parameters.Clear();
            plan.Clock = Helper.GetEmployeeClockInInfoEntity(cmd, plan.TipEmployeeID, Utility.GetDateTimeFromRow("CreatedDate", plan.Payment));
            cmd.Parameters.Clear();
            if (plan.Clock == null || plan.Clock.RolesID <= 0)
                return stop($"No role was found for server #{plan.TipEmployeeID} (no clock in, no employee role).");

            // Finishing a dine-in ticket: its table is released when it still shows this ticket and has no other open ticket.
            string tableID = Cell(plan.Ticket, "TableID");
            if (plan.Finishes && tableID != "" && tableID != "00000000-0000-0000-0000-000000000000")
                plan.Table = Rows(cmd, $"select * from Tables{hint} where TableID = @t and isDeleted = 0 and SaleReceiptID = @id " +
                    "and not exists (select 1 from SaleReceipts r where r.TableID = @t and r.TransactionStatusID in ('OPER', 'OPN') and r.SaleReceiptID <> @id)",
                    new SqlParameter("@t", tableID), new SqlParameter("@id", ticketID)).Rows.Cast<DataRow>().FirstOrDefault();
            return plan;
        }

        /// <summary>
        /// Moves the token charge onto the open ticket it was meant for: the payment (and its tip share row) goes to the
        /// ticket and its server, the ticket is paid again (FINISHED when nothing is owed), the token charge ticket is closed,
        /// and the card charge in Merchant now names the ticket. Local data only, in one transaction.
        /// </summary>
        private void ApplyTokenCharge()
        {
            RunTicketTransaction(AuditLog.ActionName("ApplyTokenCharge"), (cmd, merchantDb) =>
            {
                ApplyTokenChargePlan plan = PlanApplyTokenCharge(cmd, merchantDb, SaleReceiptID, ApplyTokenTicketID, true);
                if (plan.Stop != null)
                {
                    ErrorMessage = plan.Stop;
                    return null;
                }

                string ticketID = Cell(plan.Ticket, "SaleReceiptID");
                string tokenID = Cell(plan.TokenTicket, "SaleReceiptID");
                object paymentID = plan.Payment["SaleReceiptPaymentDetailID"];
                object before = ApplyTokenChargeSnapshot(cmd, merchantDb, plan);

                // 1. The payment goes to the ticket and its server.
                int moved = ExecuteLoggedCount(cmd, "update SaleReceiptPaymentDetails with (ROWLOCK) set SaleReceiptID = @t, Cashier = @e where SaleReceiptPaymentDetailID = @p and SaleReceiptID = @r",
                    new SqlParameter("@t", ticketID), new SqlParameter("@e", plan.TipEmployeeID), new SqlParameter("@p", paymentID), new SqlParameter("@r", tokenID));
                if (moved != 1)
                    throw new InvalidOperationException($"The payment was not moved ({moved} rows), nothing was changed.");

                // 2. Its tip share row: moved with it, or added when the token charge had none.
                if (plan.HasPaymentRole)
                    ExecuteLogged(cmd, "update PaymentRoleDetails with (ROWLOCK) set SaleReceiptID = @t, EmployeeID = @e, RolesID = @role, TipRate = @rate, TipRateOT = @rateOT where SaleReceiptPaymentDetailID = @p",
                        new SqlParameter("@t", ticketID), new SqlParameter("@e", plan.TipEmployeeID), new SqlParameter("@role", plan.Clock.RolesID),
                        new SqlParameter("@rate", plan.Clock.TipRate), new SqlParameter("@rateOT", plan.Clock.TipRateOT), new SqlParameter("@p", paymentID));
                else
                    InsertPaymentRole(cmd, ticketID, paymentID, plan.TipEmployeeID, plan.Clock);

                // 3. The ticket: paid and tip worked out again from its payments, FINISHED when nothing is owed.
                bool hasFinalGratuity = plan.Ticket.Table.Columns.Contains("FinalGratuity");
                StringBuilder set = new StringBuilder("PaidAmount = (select sum(AmountTendered - isnull(AmountReturn, 0)) from SaleReceiptPaymentDetails where SaleReceiptID = @t)");
                if (hasFinalGratuity)
                    set.Append(", FinalGratuity = (select sum(isnull(Gratuity, 0)) from SaleReceiptPaymentDetails where SaleReceiptID = @t)");
                if (plan.Finishes)
                    set.Append(", TransactionStatusID = 'FIN', IsOpen = 0, IsHold = 0");
                if (plan.Ticket.Table.Columns.Contains("Version"))
                    set.Append(", Version = isnull(Version, 0) + 1");
                ExecuteLogged(cmd, $"update SaleReceipts with (ROWLOCK) set {set} where SaleReceiptID = @t and TransactionStatusID = 'OPER'", new SqlParameter("@t", ticketID));

                // 4. The token charge ticket is closed (kept as it is for tracking, out of the sales).
                ExecuteLogged(cmd, "update SaleReceipts with (ROWLOCK) set TransactionStatusID = 'CLO', IsOpen = 0, IsHold = 0 where SaleReceiptID = @r and TransactionStatusID = 'FIN'",
                    new SqlParameter("@r", tokenID));

                // 5. The table that still shows the finished ticket is released (as the POS does when its last ticket is paid).
                if (plan.Table != null)
                {
                    Dictionary<string, object> table = new Dictionary<string, object>
                    {
                        { "Status", 0 },
                        { "Description", "" },
                        { "SaleReceiptID", Guid.Empty },
                        { "DynamicSessionID", "" },
                        { "IsNeedToReviewOrder", false },
                        { "TableInfo", "{\"OrderTypeID\":0,\"OrderTypeName\":\"N/A\"}" },
                    };
                    UpdateRow(cmd, "Tables", plan.Table, table, "TableID", plan.Table["TableID"], null);
                }

                // 6. Merchant: the card charge names the ticket (copied from another card transaction of the ticket); amounts untouched.
                Dictionary<string, object> sale = new Dictionary<string, object>
                {
                    { "TicketNumber", plan.Ticket["SaleReceiptNumber"] },
                    { "TicketOrder", plan.Ticket.Table.Columns.Contains("SaleReceiptOrder") ? plan.Ticket["SaleReceiptOrder"] : DBNull.Value },
                    { "IsChecked", "1" },
                };
                if (plan.TicketSale != null)
                    foreach (string column in new[] { "SubTotal", "TaxAmount", "DiscountAmount", "ServiceCharge", "TotalAmount", "PartyServiceFeeAmount", "AreaFeeAmount",
                        "ServiceFee", "AutoGratuityAmount", "TableName", "ServerID", "ServerName" })
                        if (plan.TicketSale.Table.Columns.Contains(column))
                            sale[column] = plan.TicketSale[column];
                UpdateRow(cmd, merchantDb + ".dbo.TransactionDetail", plan.Sale, sale, "ID", plan.Sale["ID"], null);

                // 7. Check what was written.
                DataRow ticket = Rows(cmd, "select * from SaleReceipts where SaleReceiptID = @id", new SqlParameter("@id", ticketID)).Rows[0];
                DataRow tokenTicket = Rows(cmd, "select * from SaleReceipts where SaleReceiptID = @id", new SqlParameter("@id", tokenID)).Rows[0];
                DataTable payments = Rows(cmd, "select * from SaleReceiptPaymentDetails where SaleReceiptID = @id", new SqlParameter("@id", ticketID));
                DataTable roles = Rows(cmd, "select * from PaymentRoleDetails where SaleReceiptPaymentDetailID = @p", new SqlParameter("@p", paymentID));
                DataRow card = Rows(cmd, $"select * from {merchantDb}.dbo.TransactionDetail where ID = @id", new SqlParameter("@id", plan.Sale["ID"])).Rows[0];
                decimal paidSum = payments.Rows.Cast<DataRow>().Sum(r => Money(r, "AmountTendered") - Money(r, "AmountReturn"));
                decimal tipSum = payments.Rows.Cast<DataRow>().Sum(r => Money(r, "Gratuity"));
                List<string> errors = new List<string>();
                if (!payments.Rows.Cast<DataRow>().Any(r => r["SaleReceiptPaymentDetailID"].Equals(paymentID))) errors.Add("payment not on the ticket");
                if (Money(ticket, "PaidAmount") != paidSum || paidSum != plan.PaidAfter) errors.Add("ticket paid amount");
                if (hasFinalGratuity && Money(ticket, "FinalGratuity") != tipSum) errors.Add("ticket tip");
                if (Cell(ticket, "TransactionStatusID") != (plan.Finishes ? "FIN" : "OPER")) errors.Add("ticket status");
                if (Cell(tokenTicket, "TransactionStatusID") != "CLO") errors.Add("token ticket status");
                if (Rows(cmd, "select 1 from SaleReceiptPaymentDetails where SaleReceiptID = @id union all select 1 from PaymentRoleDetails where SaleReceiptID = @id",
                        new SqlParameter("@id", tokenID)).Rows.Count > 0) errors.Add("token ticket still has payment rows");
                if (roles.Rows.Count != 1 || !string.Equals(Cell(roles.Rows[0], "SaleReceiptID"), ticketID, StringComparison.OrdinalIgnoreCase)
                    || Utility.GetIntFromRow("EmployeeID", roles.Rows[0]) != plan.TipEmployeeID) errors.Add("tip share row");
                if (Money(card, "Amount") != Money(plan.Sale, "Amount") || Money(card, "Gratuity") != Money(plan.Sale, "Gratuity") || Money(card, "Total") != Money(plan.Sale, "Total")
                    || Cell(card, "BatchUnique") != Cell(plan.Sale, "BatchUnique") || Cell(card, "TranStatus") != "ACTIVE") errors.Add("card amounts changed");
                if (Cell(card, "TicketNumber") != Cell(plan.Ticket, "SaleReceiptNumber")) errors.Add("card ticket number");
                if (plan.Table != null && Rows(cmd, "select 1 from Tables where TableID = @t and Status = 0 and SaleReceiptID = @e",
                        new SqlParameter("@t", plan.Table["TableID"]), new SqlParameter("@e", Guid.Empty)).Rows.Count != 1) errors.Add("table");
                if (errors.Count > 0)
                    throw new InvalidOperationException("Check failed (" + string.Join(", ", errors) + "), nothing was changed.");

                return new TxResult
                {
                    SaleReceiptID = ticketID,
                    SaleReceiptNumber = plan.Ticket["SaleReceiptNumber"],
                    Summary = $"Token charge #{plan.Sale["Number"]} ({Utility.ConvertDecimalToMoneyString(plan.Amount)}, tip {Utility.ConvertDecimalToMoneyString(plan.Tip)}) " +
                        $"moved from ticket #{plan.TokenTicket["SaleReceiptNumber"]} to ticket #{plan.Ticket["SaleReceiptNumber"]} (" +
                        (plan.Finishes ? "now FINISHED" : $"still owes {Utility.ConvertDecimalToMoneyString(plan.Owed - plan.Amount)}") +
                        $", payment and tip to employee {plan.TipEmployeeID}); closed token ticket #{plan.TokenTicket["SaleReceiptNumber"]}",
                    Before = before,
                    After = ApplyTokenChargeSnapshot(cmd, merchantDb, plan),
                };
            });
        }

        /// <summary>The PaymentRoleDetails row the POS keeps per payment: employee, role, tip and service charge shares.</summary>
        private static void InsertPaymentRole(SqlCommand cmd, string ticketID, object paymentID, int employeeID, EmployeeClockInInfoEntity clock)
        {
            DataRow paid = Rows(cmd, "select a.*, b.PaymentMethodType from SaleReceiptPaymentDetails a left join PaymentMethods b on a.PaymentMethodID = b.PaymentMethodID " +
                "where a.SaleReceiptPaymentDetailID = @p", new SqlParameter("@p", paymentID)).Rows[0];
            DateTime created = Utility.GetDateTimeFromRow("CreatedDate", paid);
            Dictionary<string, object> role = new Dictionary<string, object>
            {
                { "ID", Guid.NewGuid() },
                { "SaleReceiptID", ticketID },
                { "SaleReceiptPaymentDetailID", paymentID },
                { "PaymentMethodID", paid["PaymentMethodID"] },
                { "PaymentMethodType", paid["PaymentMethodType"] },
                { "EmployeeID", employeeID },
                { "RolesID", clock.RolesID },
                { "TipRate", clock.TipRate },
                { "TipRateOT", clock.TipRateOT },
                { "DateCreated", created.AddTicks(-(created.Ticks % TimeSpan.TicksPerSecond)) },
            };
            foreach (string column in new[] { "Gratuity", "SVCFeeForGratuity", "MerchantFeeForTip",
                "PartyServiceFeeAmount", "PartyServiceFeeTaxAmount", "SVCFeeForPartyServiceFeeAmount", "MerchantFeeForPartyServiceFeeAmount",
                "AutoGratuityAmount", "AutoGratuityTaxAmount", "SVCFeeForAutoGratuityAmount", "MerchantFeeForAutoGratuityAmount",
                "AreaFeeAmount", "AreaFeeTaxAmount", "SVCFeeForAreaFeeAmount", "MerchantFeeForAreaFeeAmount",
                "ServiceFee", "ServiceFeeTaxAmount", "SVCFeeForServiceFee", "MerchantFeeForServiceFee" })
                role[column] = paid.Table.Columns.Contains(column) && paid[column] != DBNull.Value ? paid[column] : (object)0m;

            HashSet<string> existing = new HashSet<string>(Rows(cmd, "select name from sys.columns where object_id = object_id('PaymentRoleDetails')").Rows.Cast<DataRow>().Select(r => r[0].ToString()), StringComparer.OrdinalIgnoreCase);
            List<KeyValuePair<string, object>> columns = role.Where(c => existing.Contains(c.Key)).ToList();
            ExecuteLogged(cmd, $"insert into PaymentRoleDetails ({string.Join(", ", columns.Select(c => "[" + c.Key + "]"))}) values ({string.Join(", ", columns.Select((c, i) => "@v" + i))})",
                columns.Select((c, i) => new SqlParameter("@v" + i, c.Value ?? DBNull.Value)).ToArray());
        }

        private static object ApplyTokenChargeSnapshot(SqlCommand cmd, string merchantDb, ApplyTokenChargePlan plan)
        {
            object paymentID = plan.Payment["SaleReceiptPaymentDetailID"];
            DataTable tickets = Rows(cmd, "select * from SaleReceipts where SaleReceiptID in (@a, @b)",
                new SqlParameter("@a", plan.Ticket["SaleReceiptID"]), new SqlParameter("@b", plan.TokenTicket["SaleReceiptID"]));
            DataRow payment = Rows(cmd, "select * from SaleReceiptPaymentDetails where SaleReceiptPaymentDetailID = @p", new SqlParameter("@p", paymentID)).Rows.Cast<DataRow>().FirstOrDefault();
            DataTable roles = Rows(cmd, "select * from PaymentRoleDetails where SaleReceiptPaymentDetailID = @p", new SqlParameter("@p", paymentID));
            DataRow card = Rows(cmd, $"select * from {merchantDb}.dbo.TransactionDetail where ID = @id", new SqlParameter("@id", plan.Sale["ID"])).Rows.Cast<DataRow>().FirstOrDefault();
            DataRow table = plan.Table == null ? null
                : Rows(cmd, "select * from Tables where TableID = @t", new SqlParameter("@t", plan.Table["TableID"])).Rows.Cast<DataRow>().FirstOrDefault();
            return new
            {
                Tickets = tickets.Rows.Cast<DataRow>().Select(r => AuditLog.Pick(r, "SaleReceiptID", "SaleReceiptNumber", "TransactionStatusID", "TotalAmount", "PaidAmount",
                    "FinalGratuity", "IsOpen", "IsHold", "Version")).ToList(),
                Payment = AuditLog.Pick(payment, "SaleReceiptPaymentDetailID", "SaleReceiptID", "Cashier", "AmountTendered", "Gratuity", "CreditCardTransactionID",
                    "CreditCardTransactionCardNumber", "CreditCardRefNo", "CreditCardAuthCode", "CreditCardTransactionType"),
                PaymentRole = roles.Rows.Cast<DataRow>().Select(r => AuditLog.Pick(r, "ID", "SaleReceiptID", "EmployeeID", "RolesID", "TipRate", "TipRateOT", "Gratuity")).ToList(),
                CardTransaction = AuditLog.Pick(card, "ID", "Number", "TicketNumber", "TicketOrder", "IsChecked", "Amount", "Gratuity", "Total", "SubTotal", "TaxAmount",
                    "TotalAmount", "TableName", "ServerID", "ServerName", "BatchUnique", "BatchTotal"),
                Table = table == null ? null : AuditLog.Pick(table, "TableID", "TableName", "Status", "Description", "SaleReceiptID", "DynamicSessionID", "IsNeedToReviewOrder", "TableInfo"),
            };
        }
    }
}
