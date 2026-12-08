using BLogicSystems.XPos.ClientUtilities;
using BLogicSystems.XPos.Utilites;
using Microsoft.Practices.CompositeUI.Utility;
using System;
using System.Data;
using System.Data.SqlClient;
using System.Drawing;
using System.Windows.Forms;
using ThirdPartyTool.Dialog;
using ThirdPartyTool.Models;

namespace ThirdPartyTool.SaleReceipt
{
    public partial class PartialRefundItemForm : Form
    {
        public string MainSaleReceiptNumber { get; set; }
        public string MainSaleReceiptPaymentDetailID { get; set; }
        public string MainSaleReceiptID { get; set; }
        public PartialRefundItemForm()
        {
            InitializeComponent();

            this.Load += PartialRefundItemForm_Load;

            btnProcessRefundPartialItem.Click += BtnProcessRefundPartialItem_Click;

            btnClose.Click += BtnClose_Click;
            btnCancel.Click += BtnClose_Click;

            chkAll.Click += ChkAll_Click;
            pnlRefundItemContainer.Layout += (s, e) => AlignColumnHeaders();

            lblTotalRefundItem_Fees = new Label
            {
                AutoSize = true,
                Font = lblTotalRefundItem_Tax.Font,
                ForeColor = lblTotalRefundItem_Tax.ForeColor,
                Margin = new Padding(16, 0, 0, 0),
                Visible = false,
            };
            flpBreakdown.Controls.Add(lblTotalRefundItem_Fees);

            // Shown only for a ticket with an SVC fee on a card: ticked = the SVC fee on the items goes back too (as the POS
            // does); unticked = only price and tax go back, the SVC fee stays on the ticket.
            chkRefundSvcFee = new CheckBox
            {
                AutoSize = true,
                Checked = true,
                Cursor = Cursors.Hand,
                Font = lblTotalRefundItem_Tax.Font,
                ForeColor = Color.FromArgb(66, 66, 66),
                Location = new Point(24, 88),
                Text = "Also refund the SVC fee",
                Visible = false,
            };
            chkRefundSvcFee.CheckedChanged += (s, e) => UpdateSummary();
            panel3.Controls.Add(chkRefundSvcFee);
            previewTimer.Tick += PreviewTimer_Tick;
            FormClosed += (s, e) => { previewTimer.Stop(); previewTimer.Dispose(); previewer?.Dispose(); };
        }

        /// <summary>SVC fee / service charges that go back with the items (from the preview).</summary>
        private readonly Label lblTotalRefundItem_Fees;
        /// <summary>Unticked: a card refund gives back only price and tax, the SVC fee is kept.</summary>
        private readonly CheckBox chkRefundSvcFee;
        private bool KeepSvcFee => chkRefundSvcFee.Visible && !chkRefundSvcFee.Checked;
        private readonly ToolTip previewTip = new ToolTip();
        /// <summary>Waits for the clicks to settle before the refund is worked out against the database.</summary>
        private readonly Timer previewTimer = new Timer { Interval = 300 };
        private ProcessForm previewer;
        private int previewRound;
        /// <summary>The refund worked out for the current selection; null while it is not (yet) known.</summary>
        private ProcessForm.RefundPreview lastPreview;
        private DataTable ticketPayments;

        /// <summary>Comp lines keep their price on the row but are not paid for: refunding them gives no money back.</summary>
        private readonly System.Collections.Generic.HashSet<string> compDetailIDs = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Color RefundRed = Color.FromArgb(220, 38, 38);
        private static readonly Color DisabledBack = Color.FromArgb(229, 231, 235);
        private static readonly Color DisabledText = Color.FromArgb(156, 163, 175);

        /// <summary>Header checkbox: select every item (modifiers follow their item).</summary>
        private void ChkAll_Click(object sender, EventArgs e)
        {
            bool target = chkAll.Checked;
            foreach (System.Windows.Forms.Control item in pnlRefundItemContainer.Controls)
            {
                RefundItemRow refundItem = item as RefundItemRow;
                if (refundItem != null && refundItem.IsSelectedItem != target)
                    refundItem.ToggleSelection();
            }
            UpdateSummary();
        }

        /// <summary>Keeps the Qty/Amount headers above their columns when the list shows a scrollbar.</summary>
        private void AlignColumnHeaders()
        {
            int scroll = pnlRefundItemContainer.VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0;
            label3.Left = pnlColumns.Width - scroll - label3.Width;
            label2.Left = label3.Left - label2.Width;
        }

        private void UpdateSummary()
        {
            decimal totalAmount = 0;
            decimal amount = 0;
            decimal tax = 0;
            int items = 0;
            int selectedItems = 0;

            foreach (System.Windows.Forms.Control item in pnlRefundItemContainer.Controls)
            {
                RefundItemRow refundItem = item as RefundItemRow;
                RefundModiferRow refundModifier = item as RefundModiferRow;

                if (refundItem != null)
                {
                    items++;
                    if (refundItem.IsSelectedItem)
                    {
                        selectedItems++;
                        if (compDetailIDs.Contains(refundItem.SaleReceiptDetailID?.ToString() ?? ""))
                            continue;
                        totalAmount += refundItem.RefundExtendedPrice + refundItem.RefundTaxAmount;
                        amount += refundItem.RefundExtendedPrice;
                        tax += refundItem.RefundTaxAmount;
                    }
                }
                else if (refundModifier != null && refundModifier.IsSelectedItem && !compDetailIDs.Contains(refundModifier.SaleReceiptDetailID?.ToString() ?? ""))
                {
                    totalAmount += refundModifier.RefundExtendedPrice + refundModifier.RefundTaxAmount;
                    amount += refundModifier.RefundExtendedPrice;
                    tax += refundModifier.RefundTaxAmount;
                }
            }

            lblTotalRefundItem_Amount.Text = $"Subtotal {Utility.ConvertDecimalToMoneyString(amount)}";
            lblTotalRefundItem_Tax.Text = $"Tax {Utility.ConvertDecimalToMoneyString(tax)}";
            lblTotalRefundItem_TotalAmount.Text = Utility.ConvertDecimalToMoneyString(totalAmount);

            chkAll.Checked = items > 0 && selectedItems == items;
            chkAll.Enabled = items > 0;

            bool hasSelection = HasSelection();
            Color back = hasSelection ? RefundRed : DisabledBack;
            btnProcessRefundPartialItem.BackColor = btnProcessRefundPartialItem.BackgroundColor = btnProcessRefundPartialItem.BorderColor = back;
            btnProcessRefundPartialItem.ForeColor = btnProcessRefundPartialItem.TextColor = hasSelection ? Color.White : DisabledText;
            btnProcessRefundPartialItem.Cursor = hasSelection ? Cursors.Hand : Cursors.Default;
            btnProcessRefundPartialItem.Text = hasSelection ? $"Refund {Utility.ConvertDecimalToMoneyString(totalAmount)}" : "Refund";
            btnProcessRefundPartialItem.Invalidate();

            // The items' own amounts show at once; what really goes back (tax rounding, SVC fee, service charges)
            // is worked out against the database once the clicks settle.
            lastPreview = null;
            previewRound++;
            lblTotalRefundItem_Fees.Visible = false;
            lblTotalCaption.Text = "Refund total";
            previewTip.SetToolTip(lblTotalCaption, null);
            previewTimer.Stop();
            if (hasSelection)
                previewTimer.Start();
        }

        private async void PreviewTimer_Tick(object sender, EventArgs e)
        {
            previewTimer.Stop();
            int round = previewRound;
            RequestModel request = BuildRequest();
            if (string.IsNullOrWhiteSpace(request.SaleReceiptPaymentDetailID) || request.objectValues.Count == 0)
                return;
            try
            {
                if (previewer == null)
                    previewer = new ProcessForm();
                ProcessForm worker = previewer;
                ProcessForm.RefundPreview preview = await System.Threading.Tasks.Task.Run(() =>
                {
                    lock (worker)
                    {
                        worker.requestModel = request;
                        return worker.PreviewPartialRefund();
                    }
                });
                if (round != previewRound || IsDisposed)
                    return; // the selection changed meanwhile
                ShowPreview(preview);
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("PreviewTimer_Tick", ex);
            }
        }

        private void ShowPreview(ProcessForm.RefundPreview preview)
        {
            if (preview.Problem != null)
            {
                // The items' own amounts stay; the reason shows when the mouse is on the caption (and again on Refund).
                lblTotalCaption.Text = "Refund total (items only) ⓘ";
                previewTip.SetToolTip(lblTotalCaption, preview.Problem);
                return;
            }

            lastPreview = preview;
            lblTotalCaption.Text = preview.IsCard ? "Card refund total" : "Refund total";
            lblTotalRefundItem_Amount.Text = $"Subtotal {Utility.ConvertDecimalToMoneyString(preview.Items)}";
            lblTotalRefundItem_Tax.Text = $"Tax {Utility.ConvertDecimalToMoneyString(preview.Tax)}";
            lblTotalRefundItem_Fees.Text = $"{(preview.IsCard ? "SVC fee" : "Fees")} {Utility.ConvertDecimalToMoneyString(preview.Fees)}";
            lblTotalRefundItem_Fees.Visible = preview.Fees != 0;
            lblTotalRefundItem_TotalAmount.Text = Utility.ConvertDecimalToMoneyString(preview.Total);
            btnProcessRefundPartialItem.Text = $"Refund {Utility.ConvertDecimalToMoneyString(preview.Total)}";
            btnProcessRefundPartialItem.Invalidate();
        }

        /// <summary>The refund request for the rows picked now (modifiers carry their share of a partly refunded item).</summary>
        private RequestModel BuildRequest()
        {
            RequestModel requestModel = new RequestModel();
            requestModel.SaleReceiptID = MainSaleReceiptID;
            requestModel.KeepSvcFee = KeepSvcFee;
            requestModel.SaleReceiptPaymentDetailID = ticketPayments?.Rows.Count == 1
                ? Utility.GetStringFromRow("SaleReceiptPaymentDetailID", ticketPayments.Rows[0])
                : MainSaleReceiptPaymentDetailID;

            foreach (System.Windows.Forms.Control item in pnlRefundItemContainer.Controls)
            {
                RefundModiferRow refundModifier = item as RefundModiferRow;
                if (refundModifier != null && refundModifier.IsSelectedItem)
                {
                    requestModel.objectValues.Add(new ObjectValues()
                    {
                        SaleReceiptDetailID = refundModifier.SaleReceiptDetailID,
                        Quantity = refundModifier.Quantity,
                        ExtendedPrice = refundModifier.ExtendedPrice,
                        RefundQuantity = refundModifier.RefundQuantity,
                        RefundExtendedPrice = refundModifier.RefundExtendedPrice,
                        RefundTaxAmount = refundModifier.RefundTaxAmount,
                        RefundPart = refundModifier.PortionPart,
                        RefundWhole = refundModifier.PortionWhole,
                    });
                    requestModel.TotalAmount += refundModifier.RefundExtendedPrice + refundModifier.RefundTaxAmount;
                    requestModel.TaxAmount += refundModifier.RefundTaxAmount;
                }

                RefundItemRow refundItem = item as RefundItemRow;
                if (refundItem != null && refundItem.IsSelectedItem)
                {
                    requestModel.objectValues.Add(new ObjectValues()
                    {
                        SaleReceiptDetailID = refundItem.SaleReceiptDetailID,
                        Quantity = refundItem.Quantity,
                        ExtendedPrice = refundItem.ExtendedPrice,
                        RefundQuantity = refundItem.RefundQuantity,
                        RefundExtendedPrice = refundItem.RefundExtendedPrice,
                        RefundTaxAmount = refundItem.RefundTaxAmount,
                        RefundPart = refundItem.RefundQuantity,
                        RefundWhole = refundItem.Quantity,
                    });
                    requestModel.TotalAmount += refundItem.RefundExtendedPrice + refundItem.RefundTaxAmount;
                    requestModel.TaxAmount += refundItem.RefundTaxAmount;
                }
            }
            return requestModel;
        }

        private bool HasSelection()
        {
            foreach (System.Windows.Forms.Control item in pnlRefundItemContainer.Controls)
            {
                if ((item as RefundItemRow)?.IsSelectedItem == true || (item as RefundModiferRow)?.IsSelectedItem == true)
                    return true;
            }
            return false;
        }

        private void BtnClose_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            this.Close();
        }

        private void PartialRefundItemForm_Load(object sender, EventArgs e)
        {
            BindingPartialRefundItems();
        }

        private void BindingPartialRefundItems()
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(MainSaleReceiptNumber))
                    lblSubtitle.Text = $"Ticket #{MainSaleReceiptNumber}  ·  Modifiers follow their item  ·  Use − to refund only part of a quantity.";

                DataTable dtSaleReceiptDetails = new DataTable("SaleReceiptDetails");
                DataTable dtSaleReceiptPaymentDetails = new DataTable("SaleReceiptPaymentDetails");

                string sql = "";
                using (SqlCommand sqlCommand = new SqlCommand())
                using (var conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    sql = $"select * from SaleReceiptDetails where SaleReceiptID = '{MainSaleReceiptID}' and ISNULL(ReturnCode,'') = '' and Status <> '2' order by Range desc";

                    sqlCommand.CommandText = sql;
                    var reader = sqlCommand.ExecuteReader();
                    dtSaleReceiptDetails.Load(reader);
                    reader.Close();

                    sqlCommand.CommandText = $"select a.*, b.PaymentMethodName " +
                        $" from SaleReceiptPaymentDetails a " +
                        $" left join PaymentMethods b on a.PaymentMethodID = b.PaymentMethodID " +
                        $" where SaleReceiptID in (select a.SaleReceiptID from SaleReceipts a where a.SaleReceiptID = '{MainSaleReceiptID}')";
                    reader = sqlCommand.ExecuteReader();
                    dtSaleReceiptPaymentDetails.Load(reader);
                    reader.Close();
                }

                ticketPayments = dtSaleReceiptPaymentDetails;
                // The SVC fee choice only matters for a card payment that carries one.
                bool cardSvcFee = false;
                foreach (DataRow payment in dtSaleReceiptPaymentDetails.Rows)
                    if (Utility.GetIntFromRow("PaymentMethodID", payment) == 2 && dtSaleReceiptPaymentDetails.Columns.Contains("SVCFeeAmount")
                        && Utility.GetDecimalFromRow("SVCFeeAmount", payment) != 0)
                        cardSvcFee = true;
                chkRefundSvcFee.Visible = cardSvcFee;
                panel3.Height = cardSvcFee ? 120 : 96;
                pnlRefundItemContainer.Controls.Clear();
                compDetailIDs.Clear();

                foreach (DataRow item in dtSaleReceiptDetails.Rows)
                {
                    if (dtSaleReceiptDetails.Columns.Contains("IsCompItem") && item["IsCompItem"] != DBNull.Value && Convert.ToBoolean(item["IsCompItem"]))
                        compDetailIDs.Add(Utility.GetStringFromRow("SaleReceiptDetailID", item));

                    var PriceInitial = Utility.GetStringFromRow("PriceInitial", item);
                    if (string.IsNullOrWhiteSpace(PriceInitial) || PriceInitial == "P")
                    {
                        RefundItemRow refundItem = new RefundItemRow();
                        refundItem.SelectedItemChanges += RefundItem_SelectedItemChanges;
                        refundItem.RefundQuantityChanged += (s, e) => SyncGroup(((RefundItemRow)s).GroupID, true);
                        refundItem.Dock = DockStyle.Top;
                        refundItem.BindingValue(
                            Utility.GetStringFromRow("SaleReceiptDetailID", item),
                            Utility.GetStringFromRow("Description", item),
                            Utility.GetDecimalFromRow("Price", item),
                            Utility.GetDecimalFromRow("Quantity", item),
                            Utility.GetDecimalFromRow("ExtendedPrice", item),
                             Utility.GetDecimalFromRow("TaxAmount", item),
                             Utility.GetStringFromRow("GroupID", item));
                        pnlRefundItemContainer.Controls.Add(refundItem);
                    }
                    else
                    {
                        RefundModiferRow refundModifier = new RefundModiferRow();
                        refundModifier.SelectedItemChanges += RefundItem_SelectedItemChanges;
                        refundModifier.Dock = DockStyle.Top;
                        refundModifier.BindingValue(
                            Utility.GetStringFromRow("SaleReceiptDetailID", item),
                            Utility.GetStringFromRow("Description", item),
                            Utility.GetDecimalFromRow("Price", item),
                            Utility.GetDecimalFromRow("Quantity", item),
                            Utility.GetDecimalFromRow("ExtendedPrice", item),
                             Utility.GetDecimalFromRow("TaxAmount", item),
                             Utility.GetStringFromRow("GroupID", item));
                        pnlRefundItemContainer.Controls.Add(refundModifier);
                    }

                }

                if (pnlRefundItemContainer.Controls.Count == 0)
                {
                    pnlRefundItemContainer.Controls.Add(new Label
                    {
                        Dock = DockStyle.Fill,
                        Text = "No items left to refund on this ticket.",
                        TextAlign = ContentAlignment.MiddleCenter,
                        Font = new Font("Roboto", 11F),
                        ForeColor = Color.FromArgb(117, 117, 117),
                    });
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("BindingPartialRefundItems", ex);
            }
            UpdateSummary();
            AlignColumnHeaders();
        }

        private void RefundItem_SelectedItemChanges(object sender, DataEventArgs<RequestModel> e)
        {
            try
            {
                SyncGroup(e.Data.GroupID, e.Data.IsSelectedItem);
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("RefundItem_SelectedItemChanges", ex);
            }
        }

        /// <summary>
        /// Applies the selection to every row of the item group and passes the item's refund share
        /// (e.g. 2 of 3) to its modifiers, then refreshes the totals.
        /// </summary>
        private void SyncGroup(string groupID, bool selected)
        {
            RefundItemRow owner = null;
            foreach (System.Windows.Forms.Control item in pnlRefundItemContainer.Controls)
            {
                RefundItemRow refundItem = item as RefundItemRow;
                if (refundItem != null && refundItem.GroupID == groupID)
                {
                    if (refundItem.IsSelectedItem != selected)
                        refundItem.SetSelected(selected);
                    if (owner == null)
                        owner = refundItem;
                }
            }

            decimal part = owner != null && selected ? owner.RefundQuantity : 1;
            decimal whole = owner != null && selected ? owner.Quantity : 1;
            if (whole <= 0) { part = whole = 1; }

            foreach (System.Windows.Forms.Control item in pnlRefundItemContainer.Controls)
            {
                RefundModiferRow refundModifier = item as RefundModiferRow;
                if (refundModifier != null && refundModifier.GroupID == groupID)
                    refundModifier.SetSelected(selected, part, whole);
            }

            UpdateSummary();
        }

        private void BtnProcessRefundPartialItem_Click(object sender, EventArgs e)
        {
            try
            {
                // Nothing picked: don't query payments or ask which payment to refund.
                if (!HasSelection())
                    return;

                RequestModel requestModel = BuildRequest();
                requestModel.SaleReceiptPaymentDetailID = MainSaleReceiptPaymentDetailID;

                DataTable dtSaleReceiptPaymentDetails = new DataTable("SaleReceiptPaymentDetails");
                string sql = "";
                using (SqlCommand sqlCommand = new SqlCommand())
                using (var conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    if (conn.State == ConnectionState.Closed)
                        conn.Open();

                    sqlCommand.Connection = conn;
                    sqlCommand.CommandType = CommandType.Text;

                    sql = $"select *, b.PaymentMethodName " +
                        $"from SaleReceiptPaymentDetails a left join PaymentMethods b on a.PaymentMethodID = b.PaymentMethodID " +
                        $"where SaleReceiptID = '{MainSaleReceiptID}'";

                    sqlCommand.CommandText = sql;
                    var reader = sqlCommand.ExecuteReader();
                    dtSaleReceiptPaymentDetails.Load(reader);
                    reader.Close();
                }

                if (dtSaleReceiptPaymentDetails?.Rows.Count == 1)
                    requestModel.SaleReceiptPaymentDetailID = Utility.GetStringFromRow("SaleReceiptPaymentDetailID", dtSaleReceiptPaymentDetails.Rows[0]);

                if (dtSaleReceiptPaymentDetails?.Rows.Count > 1)
                {
                    SelectSaleReceiptPaymentDetailForm form = new SelectSaleReceiptPaymentDetailForm();
                    form.BindingData(dtSaleReceiptPaymentDetails);
                    if (BLogicMessageBox.ShowPopUpFormWithDIMBackground(form, Helper.MainForm) != DialogResult.OK)
                    {
                        return;
                    }
                    requestModel.SaleReceiptPaymentDetailID = form.SaleReceiptPaymentDetailID;
                }

                if (requestModel.objectValues.Count == 0)
                    return;

                // What the customer gets back for the items (comp lines were not paid for).
                decimal itemsMoney = 0;
                foreach (ObjectValues value in requestModel.objectValues)
                    if (!compDetailIDs.Contains(value.SaleReceiptDetailID?.ToString() ?? ""))
                        itemsMoney += value.RefundExtendedPrice + value.RefundTaxAmount;
                bool hasFees = false;
                foreach (DataRow payment in dtSaleReceiptPaymentDetails.Rows)
                    foreach (string column in new[] { "SVCFeeAmount", "CashDiscountAmount", "PaidServiceFee" })
                        if (dtSaleReceiptPaymentDetails.Columns.Contains(column) && Utility.GetDecimalFromRow(column, payment) != 0)
                            hasFees = true;
                string feeNote = requestModel.KeepSvcFee
                    ? Environment.NewLine + "The SVC fee is NOT refunded: only price and tax go back to the card, the SVC fee stays on the ticket."
                    : hasFees ? Environment.NewLine + "The SVC fee / cash discount / service charges on the ticket are worked out again the way the POS does." : "";
                if (IsCardBatchSettled(dtSaleReceiptPaymentDetails, requestModel.SaleReceiptPaymentDetailID))
                    feeNote += Environment.NewLine + "The card batch of this payment is already settled: the card transaction and the batch totals in Merchant " +
                        "go down too. Make sure the money was given back on the host / PAX.";
                // With one payment the preview is for this very payment: ask with what really goes back.
                string question = lastPreview != null && dtSaleReceiptPaymentDetails.Rows.Count == 1
                    ? $"Are you sure you want to refund {Utility.ConvertDecimalToMoneyString(lastPreview.Total)} on ticket #{MainSaleReceiptNumber}" +
                        (lastPreview.IsCard && lastPreview.Fees != 0 ? $" ({Utility.ConvertDecimalToMoneyString(lastPreview.Items + lastPreview.Tax)} of items + {Utility.ConvertDecimalToMoneyString(lastPreview.Fees)} SVC fee back to the card)?" : "?")
                    : $"Are you sure you want to refund {Utility.ConvertDecimalToMoneyString(itemsMoney)} of items on ticket #{MainSaleReceiptNumber}?";
                ConfirmDialogForm confirmFirmDialog = new ConfirmDialogForm(Const.ConfirmTitle, question + feeNote);
                var result = confirmFirmDialog.ShowDialog();
                if (result == DialogResult.No)
                    return;

                ProcessForm processForm = new ProcessForm();
                processForm.CurrentProcessName = ProcessNameEnum.PartialRefundItems;
                processForm.requestModel = requestModel;
                processForm.ShowDialog();

                if (processForm.IsSuccess)
                {
                    DialogResult = DialogResult.OK;
                    this.Close();
                }
                else
                {
                    string reason = string.IsNullOrWhiteSpace(processForm.ErrorMessage) ? "Please contact TruongDS." : processForm.ErrorMessage;
                    InformationDialogForm errorDialog = new InformationDialogForm("The refund was not done. " + reason);
                    errorDialog.ShowDialog();
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("BtnProcessRefundPartialItem_Click", ex);
            }
        }

        /// <summary>True when the chosen payment is a card whose transaction is in a closed (settled) batch in Merchant.</summary>
        private static bool IsCardBatchSettled(DataTable payments, string paymentDetailID)
        {
            try
            {
                DataRow payment = null;
                foreach (DataRow row in payments.Rows)
                    if (Utility.GetStringFromRow("SaleReceiptPaymentDetailID", row) == paymentDetailID)
                        payment = row;
                if (payment == null || Utility.GetIntFromRow("PaymentMethodID", payment) != 2)
                    return false;
                string cardID = Utility.GetStringFromRow("CreditCardTransactionID", payment);
                if (string.IsNullOrWhiteSpace(cardID))
                    return false;

                using (var conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                using (SqlCommand cmd = conn.CreateCommand())
                {
                    conn.Open();
                    cmd.CommandText = $"select BatchStatus from [{Helper.Merchant_Name.Replace("]", "]]")}].dbo.TransactionDetail where ID = @id";
                    cmd.Parameters.AddWithValue("@id", cardID);
                    return string.Equals(Convert.ToString(cmd.ExecuteScalar()), "Closed", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("IsCardBatchSettled", ex);
                return false;
            }
        }

    }
}
