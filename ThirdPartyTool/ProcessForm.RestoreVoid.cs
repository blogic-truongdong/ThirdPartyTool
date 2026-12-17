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
    /// Restoring a ticket the store voided by mistake and charged again by token: everything the restore needs,
    /// read in the caller's transaction. <see cref="Stop"/> is set (and nothing may be written) when a rule is not met.
    /// </summary>
    public sealed class RestoreVoidPlan
    {
        public string Stop;
        public DataRow Voided;
        public DataRow Revoi;
        public DataRow Recharge;
        public DataRow Payment;
        public DataRow RechargePayment;
        public DataRow OldSale;
        public DataRow NewSale;
        public DataTable Lines;
        public decimal Paid;
        public decimal Tip;
        public decimal MerchantFee;
        public decimal MerchantFeeForTip;
        public DateTime OriginalDate;
        public DateTime OrderTime;

        public string Describe()
        {
            if (Stop != null)
                return Stop;
            string money(decimal v) => Utility.ConvertDecimalToMoneyString(v);
            StringBuilder text = new StringBuilder();
            text.AppendLine($"Ticket #{Voided["SaleReceiptNumber"]}: VOID -> FINISHED, back to {OriginalDate:M/d/yyyy h:mm:ss tt}.");
            text.AppendLine($"Its payment {money(Paid)} is moved to the token charge #{NewSale["Number"]} ({NewSale["CardNumber"]}, ref {NewSale["RefNo"]}, auth {NewSale["AuthCode"]}) of {money(Paid + Tip)}"
                + (Tip != 0 ? $", the {money(Tip)} above the ticket becomes tip." : "."));
            text.AppendLine($"Void copy #{Revoi["SaleReceiptNumber"]} and token ticket #{Recharge["SaleReceiptNumber"]} are set to CLOSED (kept for tracking).");
            text.Append("The voided card sale and its VoidSale stay in Merchant as they are.");
            return text.ToString();
        }
    }

    public partial class ProcessForm
    {
        /// <summary>The "credit" open price item the token charge puts on its ticket (SaleReceiptService.CreditItemId).</summary>
        public const string TokenChargeItemID = "22222222-2222-2222-2222-222222222222";

        public string RestoreRechargeSaleReceiptID = string.Empty;

        public void InitRestoreVoidedTicket(string voidedSaleReceiptID, string voidedSaleReceiptNumber, string rechargeSaleReceiptID)
        {
            CurrentProcessName = ProcessNameEnum.RestoreVoidedTicket;
            SaleReceiptID = voidedSaleReceiptID;
            SaleReceiptNumber = voidedSaleReceiptNumber;
            RestoreRechargeSaleReceiptID = rechargeSaleReceiptID;
        }

        private static DataTable Rows(SqlCommand cmd, string sql, params SqlParameter[] parameters)
        {
            DataTable table = new DataTable();
            cmd.Parameters.Clear();
            cmd.CommandText = sql;
            cmd.Parameters.AddRange(parameters);
            using (SqlDataReader reader = cmd.ExecuteReader())
                table.Load(reader);
            cmd.Parameters.Clear();
            return table;
        }

        private static decimal Money(DataRow row, string column)
        {
            return row != null && row.Table.Columns.Contains(column) ? Utility.GetDecimalFromRow(column, row) : 0;
        }

        private static string Cell(DataRow row, string column)
        {
            return row != null && row.Table.Columns.Contains(column) ? Utility.GetStringFromRow(column, row).Trim() : string.Empty;
        }

        /// <summary>FINISHED token-charge tickets with this number, newest first (all lines are the token charge item).</summary>
        public static DataTable FindTokenChargeTickets(SqlCommand cmd, string ticketNumber)
        {
            return Rows(cmd, "select s.SaleReceiptID, s.SaleReceiptNumber, s.DateCreated, s.TotalAmount from SaleReceipts s " +
                "where s.SaleReceiptNumber = @n and s.TransactionStatusID = 'FIN' " +
                "and exists (select 1 from SaleReceiptDetails d where d.SaleReceiptID = s.SaleReceiptID) " +
                "and not exists (select 1 from SaleReceiptDetails d where d.SaleReceiptID = s.SaleReceiptID and d.ItemID <> @item) " +
                "order by s.DateCreated desc",
                new SqlParameter("@n", ticketNumber), new SqlParameter("@item", TokenChargeItemID));
        }

        /// <summary>
        /// Reads and checks everything. With <paramref name="lockRows"/> the rows are locked for the update that follows.
        /// </summary>
        public static RestoreVoidPlan PlanRestoreVoid(SqlCommand cmd, string merchantDb, string voidedID, string rechargeID, bool lockRows)
        {
            RestoreVoidPlan plan = new RestoreVoidPlan();
            string hint = lockRows ? " with (UPDLOCK, ROWLOCK)" : "";
            Func<string, RestoreVoidPlan> stop = message => { plan.Stop = message; return plan; };

            plan.Voided = Rows(cmd, $"select * from SaleReceipts{hint} where SaleReceiptID = @id", new SqlParameter("@id", voidedID)).Rows.Cast<DataRow>().FirstOrDefault();
            if (plan.Voided == null)
                return stop("The voided ticket was not found.");
            string number = Cell(plan.Voided, "SaleReceiptNumber");
            if (Cell(plan.Voided, "TransactionStatusID") != "VOID")
                return stop($"Ticket #{number} is not VOID.");
            if (Cell(plan.Voided, "CustomerID") != "")
                return stop($"Ticket #{number} has a customer: the void took back the customer's points and the tool cannot give them back exactly.");
            if (plan.Voided.Table.Columns.Contains("IsOpenTab") && Utility.GetBoolFromRow("IsOpenTab", plan.Voided))
                return stop($"Ticket #{number} is an open tab.");

            DataTable revoi = Rows(cmd, $"select * from SaleReceipts{hint} where RefSaleReceiptID = @id and TransactionStatusID = 'REVOI'", new SqlParameter("@id", voidedID));
            if (revoi.Rows.Count != 1)
                return stop($"Ticket #{number} has {revoi.Rows.Count} void copies (REVOI); expected exactly one made by the POS void.");
            plan.Revoi = revoi.Rows[0];
            if (Money(plan.Revoi, "TotalAmount") != Money(plan.Voided, "TotalAmount"))
                return stop($"The void copy #{Cell(plan.Revoi, "SaleReceiptNumber")} does not match ticket #{number}.");
            plan.OriginalDate = Utility.GetDateTimeFromRow("DateCreated", plan.Revoi);

            DataTable payments = Rows(cmd, $"select * from SaleReceiptPaymentDetails{hint} where SaleReceiptID = @id", new SqlParameter("@id", voidedID));
            if (payments.Rows.Count != 1)
                return stop($"Ticket #{number} has {payments.Rows.Count} payments; only a ticket paid with one card payment can be restored.");
            plan.Payment = payments.Rows[0];
            string oldCardID = Cell(plan.Payment, "CreditCardTransactionID");
            if (oldCardID == "")
                return stop($"The payment of ticket #{number} is not a card payment.");
            foreach (string column in new[] { "SVCFeeAmount", "SVCFeeTaxAmount", "CashDiscountAmount", "CoinDiscountAmount", "AmountReturn" })
                if (Money(plan.Payment, column) != 0)
                    return stop($"The payment of ticket #{number} has {column} {Utility.ConvertDecimalToMoneyString(Money(plan.Payment, column))}; the tool does not restore that case.");
            plan.Paid = Money(plan.Payment, "AmountTendered");
            if (plan.Paid != Money(plan.Voided, "TotalAmount"))
                return stop($"The payment {Utility.ConvertDecimalToMoneyString(plan.Paid)} is not the ticket total {Utility.ConvertDecimalToMoneyString(Money(plan.Voided, "TotalAmount"))}.");

            plan.OldSale = Rows(cmd, $"select * from {merchantDb}.dbo.TransactionDetail{hint} where ID = @id", new SqlParameter("@id", oldCardID)).Rows.Cast<DataRow>().FirstOrDefault();
            if (plan.OldSale == null)
                return stop($"The voided card sale of ticket #{number} is not in Merchant.");
            if (Cell(plan.OldSale, "TranStatus") != "VOIDED")
                return stop($"The card sale #{Cell(plan.OldSale, "Number")} of ticket #{number} is {Cell(plan.OldSale, "TranStatus")}, not VOIDED.");
            if (Money(plan.OldSale, "Amount") != plan.Paid || Money(plan.OldSale, "SVCFee") != 0)
                return stop($"The voided card sale #{Cell(plan.OldSale, "Number")} does not match the ticket payment.");

            plan.Recharge = Rows(cmd, $"select * from SaleReceipts{hint} where SaleReceiptID = @id", new SqlParameter("@id", rechargeID)).Rows.Cast<DataRow>().FirstOrDefault();
            if (plan.Recharge == null)
                return stop("The token charge ticket was not found.");
            string rechargeNumber = Cell(plan.Recharge, "SaleReceiptNumber");
            if (Cell(plan.Recharge, "TransactionStatusID") != "FIN")
                return stop($"The token charge ticket #{rechargeNumber} is not FINISHED.");
            if (Utility.GetDateTimeFromRow("DateCreated", plan.Recharge) < Utility.GetDateTimeFromRow("DateCreated", plan.Voided))
                return stop($"Ticket #{rechargeNumber} was made before ticket #{number} was voided.");
            DataTable rechargeLines = Rows(cmd, $"select * from SaleReceiptDetails{hint} where SaleReceiptID = @id", new SqlParameter("@id", rechargeID));
            if (rechargeLines.Rows.Count == 0 || rechargeLines.Rows.Cast<DataRow>().Any(r => !string.Equals(Cell(r, "ItemID"), TokenChargeItemID, StringComparison.OrdinalIgnoreCase)))
                return stop($"Ticket #{rechargeNumber} is not a token charge ticket (it has other items).");
            if (Rows(cmd, "select 1 from SaleReceipts where RefSaleReceiptID = @id", new SqlParameter("@id", rechargeID)).Rows.Count > 0)
                return stop($"Another ticket refers to ticket #{rechargeNumber}.");

            DataTable rechargePayments = Rows(cmd, $"select * from SaleReceiptPaymentDetails{hint} where SaleReceiptID = @id", new SqlParameter("@id", rechargeID));
            if (rechargePayments.Rows.Count != 1 || Cell(rechargePayments.Rows[0], "CreditCardTransactionID") == "")
                return stop($"Ticket #{rechargeNumber} must have exactly one card payment.");
            plan.RechargePayment = rechargePayments.Rows[0];
            plan.NewSale = Rows(cmd, $"select * from {merchantDb}.dbo.TransactionDetail{hint} where ID = @id", new SqlParameter("@id", Cell(plan.RechargePayment, "CreditCardTransactionID"))).Rows.Cast<DataRow>().FirstOrDefault();
            if (plan.NewSale == null)
                return stop($"The card charge of ticket #{rechargeNumber} is not in Merchant.");
            if (Cell(plan.NewSale, "TranType") != "Sale" || Cell(plan.NewSale, "TranStatus") != "ACTIVE" || Cell(plan.NewSale, "Result") != "Approved")
                return stop($"The card charge #{Cell(plan.NewSale, "Number")} is not an approved, active sale.");
            if (Rows(cmd, "select 1 from SaleReceiptPaymentDetails where CreditCardTransactionID = @c and SaleReceiptID <> @id",
                    new SqlParameter("@c", Cell(plan.NewSale, "ID")), new SqlParameter("@id", rechargeID)).Rows.Count > 0)
                return stop($"The card charge #{Cell(plan.NewSale, "Number")} is already used by another ticket.");
            if (Cell(plan.NewSale, "CardNumber") != Cell(plan.OldSale, "CardNumber"))
                return stop($"The token charge was made on card {Cell(plan.NewSale, "CardNumber")}, not on the card of ticket #{number} ({Cell(plan.OldSale, "CardNumber")}).");
            if (Cell(plan.NewSale, "Token") != "" && Cell(plan.OldSale, "Token") != "" && Cell(plan.NewSale, "Token") != Cell(plan.OldSale, "Token"))
                return stop("The token charge was made with another card token.");
            if (Money(plan.NewSale, "SVCFee") != 0 || Money(plan.RechargePayment, "SVCFeeAmount") != 0)
                return stop("The token charge has an SVC fee; the tool does not restore that case.");
            if (Money(plan.NewSale, "Total") != Money(plan.NewSale, "Amount") + Money(plan.NewSale, "Gratuity"))
                return stop($"The card charge #{Cell(plan.NewSale, "Number")} total does not add up.");

            plan.Tip = Money(plan.NewSale, "Total") - plan.Paid;
            if (plan.Tip < 0)
                return stop($"The token charge {Utility.ConvertDecimalToMoneyString(Money(plan.NewSale, "Total"))} is less than ticket #{number} ({Utility.ConvertDecimalToMoneyString(plan.Paid)}).");

            // Merchant fee the way the POS works it out on a tip adjust (payment amount + tip, store rate, RoundUp);
            // it has to give back what the POS already put on the token charge for the same amount.
            decimal chargedFee = Money(plan.NewSale, "MerchantFee");
            if (Money(plan.Payment, "MerchantFee") == 0 && chargedFee == 0)
            {
                plan.MerchantFee = 0;
                plan.MerchantFeeForTip = 0;
            }
            else
            {
                decimal rate = ConfigNumber(cmd, "CreditCardConfigValue.MerchantFee");
                plan.MerchantFee = Utility.RoundUp((plan.Paid + plan.Tip) * rate / 100);
                plan.MerchantFeeForTip = Utility.RoundUp(plan.Tip * rate / 100);
                if (rate <= 0 || plan.MerchantFee != chargedFee)
                    return stop($"Merchant fee check failed: the store rate {rate}% gives {Utility.ConvertDecimalToMoneyString(plan.MerchantFee)} but the token charge has {Utility.ConvertDecimalToMoneyString(chargedFee)}.");
            }

            plan.Lines = Rows(cmd, $"select * from SaleReceiptDetails{hint} where SaleReceiptID = @id", new SqlParameter("@id", voidedID));
            object lastFire = Rows(cmd, "if object_id('SaleReceiptDetailFires') is not null select max(FiredDateTime) from SaleReceiptDetailFires where SaleReceiptID = @id else select null",
                new SqlParameter("@id", voidedID)).Rows[0][0];
            plan.OrderTime = lastFire is DateTime && (DateTime)lastFire <= plan.OriginalDate ? (DateTime)lastFire : plan.OriginalDate;
            return plan;
        }

        /// <summary>
        /// Puts back a ticket the store voided by mistake and then charged again by token: the ticket is FINISHED again and
        /// paid by the token charge (anything above the ticket is tip), the void copy and the token ticket are closed, and the
        /// token charge in Merchant now describes the ticket. Local data only, in one transaction.
        /// </summary>
        private void RestoreVoidedTicket()
        {
            RunTicketTransaction(AuditLog.ActionName("RestoreVoidedTicket"), (cmd, merchantDb) =>
            {
                RestoreVoidPlan plan = PlanRestoreVoid(cmd, merchantDb, SaleReceiptID, RestoreRechargeSaleReceiptID, true);
                if (plan.Stop != null)
                {
                    ErrorMessage = plan.Stop;
                    return null;
                }

                string voidedID = Cell(plan.Voided, "SaleReceiptID");
                string revoiID = Cell(plan.Revoi, "SaleReceiptID");
                string rechargeID = Cell(plan.Recharge, "SaleReceiptID");
                string paymentID = Cell(plan.Payment, "SaleReceiptPaymentDetailID");
                string batch = Cell(plan.NewSale, "BatchUnique");
                DataRow batchBefore = batch == "" ? null : Rows(cmd, $"select * from {merchantDb}.dbo.Batch where BatchUnique = @b", new SqlParameter("@b", batch)).Rows.Cast<DataRow>().FirstOrDefault();
                object before = Snapshot(cmd, merchantDb, plan, voidedID);

                // 1. The void copy and the token ticket are closed (kept for tracking, off every report). Both still have a
                //    payment of their own: left there, the reports would count the ticket again for each of them.
                ExecuteLogged(cmd, "update SaleReceipts with (ROWLOCK) set TransactionStatusID = 'CLO' where SaleReceiptID in (@a, @b)",
                    new SqlParameter("@a", revoiID), new SqlParameter("@b", rechargeID));
                ClosedTicketRows taken = TakeOffReports(cmd, revoiID, rechargeID);

                // 2. Ticket header back to what the void copy kept (the POS makes the copy before it changes the ticket).
                Dictionary<string, object> header = new Dictionary<string, object>
                {
                    { "TransactionStatusID", "FIN" },
                    { "DateCreated", plan.OriginalDate },
                    { "EmployeePaidID", plan.Revoi["EmployeePaidID"] },
                    { "ReasonCode", plan.Revoi.Table.Columns.Contains("ReasonCode") ? plan.Revoi["ReasonCode"] : DBNull.Value },
                    { "IsOpen", false },
                    { "IsHold", false },
                    { "InvoiceNum", plan.NewSale["InvoiceNo"] },
                    { "FinalGratuity", plan.Tip },
                };
                UpdateRow(cmd, "SaleReceipts", plan.Voided, header, "SaleReceiptID", voidedID,
                    plan.Voided.Table.Columns.Contains("Version") && plan.Voided["Version"] != DBNull.Value ? "Version = Version + 1" : null);

                // 3. Lines: the void moved them to Status 3 and stamped its time and employee on them.
                DateTime voidTime = Utility.GetDateTimeFromRow("DateCreated", plan.Voided);
                foreach (DataRow line in plan.Lines.Rows)
                {
                    bool touched = Utility.GetDateTimeFromRow("LastModifyTime", line) == voidTime;
                    if (!touched)
                        continue;
                    int salePerson = Utility.GetIntFromRow("SalePersonID", line);
                    object lineFire = Rows(cmd, "if object_id('SaleReceiptDetailFires') is not null select max(FiredDateTime) from SaleReceiptDetailFires where SaleReceiptDetailID = @id else select null",
                        new SqlParameter("@id", line["SaleReceiptDetailID"])).Rows[0][0];
                    Dictionary<string, object> values = new Dictionary<string, object>
                    {
                        { "LastModifyTime", lineFire is DateTime && (DateTime)lineFire <= plan.OriginalDate ? lineFire : plan.OrderTime },
                        { "OrderDateTime", plan.OrderTime },
                        { "EmployeeID", salePerson },
                        { "EmployeeName", EmployeeNameOnLines(cmd, salePerson, voidedID) },
                    };
                    if (Utility.GetIntFromRow("Status", line) == 3)
                        values["Status"] = (short)0;
                    if (Cell(line, "ReturnCode") != "" && Cell(line, "ReturnCode") == Cell(plan.Voided, "ReasonCode"))
                        values["ReturnCode"] = DBNull.Value;
                    UpdateRow(cmd, "SaleReceiptDetails", line, values, "SaleReceiptDetailID", line["SaleReceiptDetailID"], null);
                }

                // 4. The payment now points at the token charge; the amount above the ticket is tip.
                Dictionary<string, object> payment = new Dictionary<string, object>
                {
                    { "Gratuity", plan.Tip },
                    { "SVCFeeForGratuity", 0m },
                    { "MerchantFee", plan.MerchantFee },
                    { "MerchantFeeForTip", plan.MerchantFeeForTip },
                    { "CreditCardTransactionType", Cell(plan.NewSale, "BatchStatus") == "Closed" ? "Sale_Settled" : plan.RechargePayment["CreditCardTransactionType"] },
                };
                foreach (string column in new[] { "CreditCardTransactionID", "CreditCardTransactionNumber", "CreditCardTransactionCardNumber", "CreditCardRefNo",
                    "CreditCardAuthCode", "CreditCardTransactionMerchantID", "CardHolderName", "CreditCardCardType" })
                    if (plan.RechargePayment.Table.Columns.Contains(column))
                        payment[column] = plan.RechargePayment[column];
                UpdateRow(cmd, "SaleReceiptPaymentDetails", plan.Payment, payment, "SaleReceiptPaymentDetailID", plan.Payment["SaleReceiptPaymentDetailID"], null);

                // 5. The tip/service charge share row the void deleted.
                SavePaymentRole(cmd, plan, voidedID, paymentID);

                // 6. Merchant: the token charge now describes the ticket (amounts as the POS wrote them on the voided sale).
                Dictionary<string, object> sale = new Dictionary<string, object>
                {
                    { "Amount", plan.Paid },
                    { "Gratuity", plan.Tip },
                    { "MerchantFee", plan.MerchantFee },
                    { "MerchantFeeForTip", plan.MerchantFeeForTip },
                    { "SVCFeeForGratuity", 0m },
                    { "IsChecked", "1" },
                };
                foreach (string column in new[] { "TicketNumber", "TicketOrder", "SubTotal", "TaxAmount", "DiscountAmount", "ServiceCharge", "TotalAmount",
                    "PartyServiceFeeAmount", "AreaFeeAmount", "ServiceFee", "AutoGratuityAmount", "SVCFeeTaxAmount", "TableName", "ServerID", "ServerName", "CreditCardInfo" })
                    if (plan.OldSale.Table.Columns.Contains(column))
                        sale[column] = plan.OldSale[column];
                UpdateRow(cmd, merchantDb + ".dbo.TransactionDetail", plan.NewSale, sale, "ID", plan.NewSale["ID"], null);
                if (batch != "")
                    RecalculateBatch(cmd, merchantDb, batch);

                // 7. Check what was written.
                DataRow ticket = Rows(cmd, "select * from SaleReceipts where SaleReceiptID = @id", new SqlParameter("@id", voidedID)).Rows[0];
                DataRow paid = Rows(cmd, "select * from SaleReceiptPaymentDetails where SaleReceiptPaymentDetailID = @id", new SqlParameter("@id", plan.Payment["SaleReceiptPaymentDetailID"])).Rows[0];
                DataRow card = Rows(cmd, $"select * from {merchantDb}.dbo.TransactionDetail where ID = @id", new SqlParameter("@id", plan.NewSale["ID"])).Rows[0];
                List<string> errors = new List<string>();
                if (Cell(ticket, "TransactionStatusID") != "FIN") errors.Add("ticket status");
                if (Money(ticket, "TotalAmount") != Money(paid, "AmountTendered")) errors.Add("ticket total vs payment");
                if (Cell(paid, "CreditCardTransactionID") != Cell(card, "ID")) errors.Add("payment link");
                if (Money(paid, "AmountTendered") + Money(paid, "Gratuity") != Money(card, "Total")) errors.Add("payment vs card total");
                if (Money(card, "Amount") + Money(card, "Gratuity") != Money(card, "Total")) errors.Add("card total");
                if (Money(paid, "MerchantFee") != Money(card, "MerchantFee")) errors.Add("merchant fee");
                if (Rows(cmd, "select 1 from SaleReceipts where SaleReceiptID in (@a, @b) and TransactionStatusID = 'CLO'", new SqlParameter("@a", revoiID), new SqlParameter("@b", rechargeID)).Rows.Count != 2) errors.Add("closed tickets");
                if (Rows(cmd, "select 1 from SaleReceiptPaymentDetails where SaleReceiptID in (@a, @b)", new SqlParameter("@a", revoiID), new SqlParameter("@b", rechargeID)).Rows.Count > 0) errors.Add("closed tickets still have payments");
                if (Rows(cmd, "select 1 from SaleReceiptDetails where SaleReceiptID = @id and Status = 3", new SqlParameter("@id", voidedID)).Rows.Count > 0) errors.Add("line status");
                DataRow batchAfter = batch == "" ? null : Rows(cmd, $"select * from {merchantDb}.dbo.Batch where BatchUnique = @b", new SqlParameter("@b", batch)).Rows.Cast<DataRow>().FirstOrDefault();
                if (batchBefore != null && (batchAfter == null || Money(batchAfter, "Total") != Money(batchBefore, "Total") || Money(batchAfter, "DepositAmount") != Money(batchBefore, "DepositAmount")
                    || Money(batchAfter, "MerchantFeeAmount") != Money(batchBefore, "MerchantFeeAmount")))
                    errors.Add("batch total");
                if (errors.Count > 0)
                    throw new InvalidOperationException("Restore check failed (" + string.Join(", ", errors) + "), nothing was changed.");

                return new TxResult
                {
                    SaleReceiptID = voidedID,
                    SaleReceiptNumber = plan.Voided["SaleReceiptNumber"],
                    Summary = $"Restored voided ticket #{plan.Voided["SaleReceiptNumber"]} with token charge #{plan.NewSale["Number"]} " +
                        $"({Utility.ConvertDecimalToMoneyString(plan.Paid + plan.Tip)}, tip {Utility.ConvertDecimalToMoneyString(plan.Tip)}); " +
                        $"closed void copy #{plan.Revoi["SaleReceiptNumber"]} and token ticket #{plan.Recharge["SaleReceiptNumber"]}",
                    Before = new { Changed = before, ClosedTickets = taken },
                    After = Snapshot(cmd, merchantDb, plan, voidedID),
                };
            });
        }

        /// <summary>Name the POS writes on lines for this employee (as found on their other lines).</summary>
        private static object EmployeeNameOnLines(SqlCommand cmd, int employeeID, string exceptSaleReceiptID)
        {
            DataTable name = Rows(cmd, "select top 1 EmployeeName from SaleReceiptDetails where EmployeeID = @e and SaleReceiptID <> @id and isnull(EmployeeName, '') <> '' order by LastModifyTime desc",
                new SqlParameter("@e", employeeID), new SqlParameter("@id", exceptSaleReceiptID));
            if (name.Rows.Count > 0)
                return name.Rows[0][0];
            name = Rows(cmd, "select ltrim(rtrim(isnull(EmployeeFirstName, '') + ' ' + isnull(EmployeeLastName, ''))) from Employees where EmployeeID = @e", new SqlParameter("@e", employeeID));
            return name.Rows.Count > 0 ? name.Rows[0][0] : DBNull.Value;
        }

        /// <summary>The PaymentRoleDetails row the POS keeps per payment (the void deletes it): cashier, role, tip and service charge shares.</summary>
        private static void SavePaymentRole(SqlCommand cmd, RestoreVoidPlan plan, string voidedID, string paymentID)
        {
            if (Rows(cmd, "select object_id('PaymentRoleDetails')").Rows[0][0] == DBNull.Value)
                return;
            if (Rows(cmd, "select 1 from PaymentRoleDetails where SaleReceiptPaymentDetailID = @p", new SqlParameter("@p", paymentID)).Rows.Count > 0)
                return;

            DataRow paid = Rows(cmd, "select a.*, b.PaymentMethodType from SaleReceiptPaymentDetails a left join PaymentMethods b on a.PaymentMethodID = b.PaymentMethodID " +
                "where a.SaleReceiptPaymentDetailID = @p", new SqlParameter("@p", paymentID)).Rows[0];
            object cashier = plan.Voided["CashierID"];
            cmd.Parameters.Clear();
            EmployeeClockInInfoEntity clock = Helper.GetEmployeeClockInInfoEntity(cmd, cashier, plan.OriginalDate);
            cmd.Parameters.Clear();
            DateTime created = Utility.GetDateTimeFromRow("CreatedDate", paid);

            Dictionary<string, object> role = new Dictionary<string, object>
            {
                { "ID", Guid.NewGuid() },
                { "SaleReceiptID", voidedID },
                { "SaleReceiptPaymentDetailID", paymentID },
                { "PaymentMethodID", paid["PaymentMethodID"] },
                { "PaymentMethodType", paid["PaymentMethodType"] },
                { "EmployeeID", cashier },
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
                role[column] = paid.Table.Columns.Contains(column) ? paid[column] : (object)0m;

            HashSet<string> existing = new HashSet<string>(Rows(cmd, "select name from sys.columns where object_id = object_id('PaymentRoleDetails')").Rows.Cast<DataRow>().Select(r => r[0].ToString()), StringComparer.OrdinalIgnoreCase);
            List<KeyValuePair<string, object>> columns = role.Where(c => existing.Contains(c.Key)).ToList();
            ExecuteLogged(cmd, $"insert into PaymentRoleDetails ({string.Join(", ", columns.Select(c => "[" + c.Key + "]"))}) values ({string.Join(", ", columns.Select((c, i) => "@v" + i))})",
                columns.Select((c, i) => new SqlParameter("@v" + i, c.Value ?? DBNull.Value)).ToArray());
        }

        /// <summary>Updates the given columns that the table has (judged by a "select *" row of it).</summary>
        private static void UpdateRow(SqlCommand cmd, string table, DataRow existing, Dictionary<string, object> values, string keyColumn, object key, string extraSet)
        {
            List<KeyValuePair<string, object>> columns = values.Where(c => existing.Table.Columns.Contains(c.Key)).ToList();
            List<string> sets = columns.Select((c, i) => $"[{c.Key}] = @v{i}").ToList();
            if (!string.IsNullOrEmpty(extraSet))
                sets.Add(extraSet);
            if (sets.Count == 0)
                return;
            string target = table.Contains(".") ? table : "[" + table + "]";
            List<SqlParameter> parameters = columns.Select((c, i) => new SqlParameter("@v" + i, c.Value ?? DBNull.Value)).ToList();
            parameters.Add(new SqlParameter("@key", key));
            ExecuteLogged(cmd, $"update {target} with (ROWLOCK) set {string.Join(", ", sets)} where [{keyColumn}] = @key", parameters.ToArray());
        }

        private static object Snapshot(SqlCommand cmd, string merchantDb, RestoreVoidPlan plan, string voidedID)
        {
            DataRow ticket = Rows(cmd, "select * from SaleReceipts where SaleReceiptID = @id", new SqlParameter("@id", voidedID)).Rows.Cast<DataRow>().FirstOrDefault();
            DataRow payment = Rows(cmd, "select * from SaleReceiptPaymentDetails where SaleReceiptPaymentDetailID = @id", new SqlParameter("@id", plan.Payment["SaleReceiptPaymentDetailID"])).Rows.Cast<DataRow>().FirstOrDefault();
            DataRow card = Rows(cmd, $"select * from {merchantDb}.dbo.TransactionDetail where ID = @id", new SqlParameter("@id", plan.NewSale["ID"])).Rows.Cast<DataRow>().FirstOrDefault();
            DataTable lines = Rows(cmd, "select * from SaleReceiptDetails where SaleReceiptID = @id", new SqlParameter("@id", voidedID));
            DataTable others = Rows(cmd, "select SaleReceiptNumber, TransactionStatusID from SaleReceipts where SaleReceiptID in (@a, @b)",
                new SqlParameter("@a", plan.Revoi["SaleReceiptID"]), new SqlParameter("@b", plan.Recharge["SaleReceiptID"]));
            return new
            {
                Ticket = AuditLog.Pick(ticket, "SaleReceiptNumber", "TransactionStatusID", "DateCreated", "EmployeePaidID", "ReasonCode", "IsOpen", "InvoiceNum", "FinalGratuity", "Version", "TotalAmount"),
                Lines = lines.Rows.Cast<DataRow>().Select(r => AuditLog.Pick(r, "SaleReceiptDetailID", "Status", "ReturnCode", "LastModifyTime", "OrderDateTime", "EmployeeID", "EmployeeName")).ToList(),
                Payment = AuditLog.Pick(payment, "SaleReceiptPaymentDetailID", "AmountTendered", "Gratuity", "MerchantFee", "MerchantFeeForTip", "CreditCardTransactionID",
                    "CreditCardTransactionNumber", "CreditCardRefNo", "CreditCardAuthCode", "CreditCardTransactionType"),
                CardTransaction = AuditLog.Pick(card, "ID", "Number", "TicketNumber", "TicketOrder", "Amount", "Gratuity", "Total", "MerchantFee", "MerchantFeeForTip",
                    "SubTotal", "TaxAmount", "TotalAmount", "AutoGratuityAmount", "BatchUnique", "BatchTotal"),
                VoidCopyAndTokenTicket = others.Rows.Cast<DataRow>().Select(r => AuditLog.Pick(r, "SaleReceiptNumber", "TransactionStatusID")).ToList(),
            };
        }
    }
}
