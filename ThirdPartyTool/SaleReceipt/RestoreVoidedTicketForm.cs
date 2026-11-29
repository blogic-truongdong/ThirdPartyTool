using BLogicSystems.XPos.Utilites;
using BLogicSystems.XPos.Utilites.Logging;
using System;
using System.Data;
using System.Data.SqlClient;
using System.Drawing;
using System.Windows.Forms;
using ThirdPartyTool.CustomControl;
using ThirdPartyTool.Dialog;

namespace ThirdPartyTool.SaleReceipt
{
    /// <summary>
    /// Restore a ticket the store voided by mistake and then charged again by token: pick the token charge ticket,
    /// check what will change, then restore (local POS and Merchant data only).
    /// </summary>
    public class RestoreVoidedTicketForm : Form
    {
        public string VoidedSaleReceiptID = string.Empty;
        public string VoidedSaleReceiptNumber = string.Empty;

        private readonly Label lblTitle = new Label();
        private readonly Label lblSubtitle = new Label();
        private readonly Label btnClose = new Label();
        private readonly TextBox txtTokenTicket = new TextBox();
        private readonly BLabel_Rounded btnCheck = new BLabel_Rounded();
        private readonly TextBox txtPlan = new TextBox();
        private readonly BLabel_Rounded btnCancel = new BLabel_Rounded();
        private readonly BLabel_Rounded btnRestore = new BLabel_Rounded();

        private string checkedTokenID = string.Empty;

        private static readonly Color Ink = Color.FromArgb(33, 33, 33);
        private static readonly Color Muted = Color.FromArgb(117, 117, 117);
        private static readonly Color Primary = Color.FromArgb(42, 108, 228);
        private static readonly Color Disabled = Color.FromArgb(229, 231, 235);

        public RestoreVoidedTicketForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.FromArgb(189, 189, 189);
            Padding = new Padding(1);
            ClientSize = new Size(600, 440);
            Text = "Restore Voided Ticket";

            Panel body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            Controls.Add(body);

            lblTitle.Font = new Font("Roboto", 14F, FontStyle.Bold);
            lblTitle.ForeColor = Ink;
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(24, 16);
            lblTitle.Text = "Restore Voided Ticket";

            lblSubtitle.Font = new Font("Roboto", 9.75F);
            lblSubtitle.ForeColor = Muted;
            lblSubtitle.Location = new Point(25, 44);
            lblSubtitle.Size = new Size(500, 36);
            lblSubtitle.Text = "Ticket was voided by mistake and the card was charged again by token. " +
                "Enter the ticket number the token charge made.";

            btnClose.Image = Properties.Resources.icon_close;
            btnClose.Size = new Size(40, 40);
            btnClose.Location = new Point(548, 10);
            btnClose.Cursor = Cursors.Hand;
            btnClose.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            Label lblToken = new Label
            {
                Font = new Font("Roboto", 9.75F, FontStyle.Bold),
                ForeColor = Color.FromArgb(97, 97, 97),
                AutoSize = true,
                Location = new Point(24, 92),
                Text = "Token charge ticket #",
            };

            txtTokenTicket.Font = new Font("Roboto", 12F);
            txtTokenTicket.Location = new Point(24, 114);
            txtTokenTicket.Size = new Size(200, 27);
            txtTokenTicket.KeyUp += (s, e) => { if (e.KeyCode == Keys.Enter) CheckPlan(); else ResetPlan(); };

            StyleButton(btnCheck, "Check", Color.White, Ink, Color.FromArgb(189, 189, 189));
            btnCheck.Location = new Point(236, 110);
            btnCheck.Size = new Size(100, 36);
            btnCheck.Click += (s, e) => CheckPlan();

            txtPlan.Font = new Font("Roboto", 10F);
            txtPlan.ForeColor = Ink;
            txtPlan.BackColor = Color.FromArgb(245, 247, 250);
            txtPlan.BorderStyle = BorderStyle.None;
            txtPlan.Multiline = true;
            txtPlan.ReadOnly = true;
            txtPlan.ScrollBars = ScrollBars.Vertical;
            txtPlan.Location = new Point(24, 162);
            txtPlan.Size = new Size(550, 190);

            Panel divider = new Panel { BackColor = Color.FromArgb(224, 224, 224), Location = new Point(0, 368), Size = new Size(598, 1) };

            StyleButton(btnCancel, "Cancel", Color.White, Color.FromArgb(66, 66, 66), Color.FromArgb(189, 189, 189));
            btnCancel.Location = new Point(294, 380);
            btnCancel.Size = new Size(100, 44);
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            StyleButton(btnRestore, "Restore", Disabled, Color.FromArgb(156, 163, 175), Disabled);
            btnRestore.Location = new Point(404, 380);
            btnRestore.Size = new Size(170, 44);
            btnRestore.Click += (s, e) => Restore();

            body.Controls.AddRange(new Control[] { lblTitle, lblSubtitle, btnClose, lblToken, txtTokenTicket, btnCheck, txtPlan, divider, btnCancel, btnRestore });
            Load += (s, e) =>
            {
                lblTitle.Text = $"Restore Voided Ticket #{VoidedSaleReceiptNumber}";
                txtPlan.Text = "Enter the token charge ticket number, then Check.";
                txtTokenTicket.Focus();
            };
        }

        private static void StyleButton(BLabel_Rounded button, string text, Color back, Color fore, Color border)
        {
            button.Text = text;
            button.Font = new Font("Roboto", 11F, FontStyle.Bold);
            button.TextAlign = ContentAlignment.MiddleCenter;
            button.BorderRadius = 5;
            button.BorderSize = 1;
            button.Cursor = Cursors.Hand;
            SetColors(button, back, fore, border);
        }

        private static void SetColors(BLabel_Rounded button, Color back, Color fore, Color border)
        {
            button.BackColor = button.BackgroundColor = back;
            button.BorderColor = border;
            button.ForeColor = button.TextColor = fore;
            button.Invalidate();
        }

        private void ResetPlan()
        {
            if (checkedTokenID == string.Empty)
                return;
            checkedTokenID = string.Empty;
            SetColors(btnRestore, Disabled, Color.FromArgb(156, 163, 175), Disabled);
            txtPlan.Text = "Enter the token charge ticket number, then Check.";
        }

        /// <summary>Runs the same checks the restore runs, read only, and shows what will change.</summary>
        private void CheckPlan()
        {
            checkedTokenID = string.Empty;
            SetColors(btnRestore, Disabled, Color.FromArgb(156, 163, 175), Disabled);
            string number = txtTokenTicket.Text.Trim();
            if (number == string.Empty)
                return;
            try
            {
                using (SqlConnection conn = new SqlConnection(Helper.BLOGICPOS7_Connection))
                {
                    conn.Open();
                    using (SqlCommand cmd = conn.CreateCommand())
                    {
                        DataTable found = ProcessForm.FindTokenChargeTickets(cmd, number);
                        if (found.Rows.Count == 0)
                        {
                            txtPlan.Text = $"No FINISHED token charge ticket #{number} was found (a token charge ticket has only the token charge item).";
                            return;
                        }

                        DataRow pick = null;
                        string why = string.Empty;
                        foreach (DataRow row in found.Rows)
                        {
                            string merchantDb = "[" + Helper.Merchant_Name.Replace("]", "]]") + "]";
                            RestoreVoidPlan candidate = ProcessForm.PlanRestoreVoid(cmd, merchantDb, VoidedSaleReceiptID, Utility.GetStringFromRow("SaleReceiptID", row), false);
                            if (candidate.Stop == null)
                            {
                                if (pick != null)
                                {
                                    txtPlan.Text = $"More than one ticket #{number} matches; the tool cannot tell which one is the token charge.";
                                    return;
                                }
                                pick = row;
                                txtPlan.Text = candidate.Describe();
                            }
                            else if (why == string.Empty)
                                why = candidate.Stop;
                        }

                        if (pick == null)
                        {
                            txtPlan.Text = "Cannot restore: " + why;
                            return;
                        }
                        checkedTokenID = Utility.GetStringFromRow("SaleReceiptID", pick);
                        SetColors(btnRestore, Primary, Color.White, Primary);
                    }
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("RestoreVoidedTicketForm.CheckPlan", ex);
                txtPlan.Text = "Something went wrong while checking: " + ex.Message;
            }
        }

        private void Restore()
        {
            if (checkedTokenID == string.Empty)
                return;
            try
            {
                ConfirmDialogForm confirm = new ConfirmDialogForm(Const.ConfirmTitle,
                    $"Restore ticket #{VoidedSaleReceiptNumber} with token charge ticket #{txtTokenTicket.Text.Trim()}?{Environment.NewLine}Only the local POS and Merchant data is changed.");
                if (confirm.ShowDialog() != DialogResult.Yes)
                    return;

                ProcessForm processForm = new ProcessForm();
                processForm.InitRestoreVoidedTicket(VoidedSaleReceiptID, VoidedSaleReceiptNumber, checkedTokenID);
                processForm.ShowDialog();

                if (processForm.IsSuccess)
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    string reason = string.IsNullOrWhiteSpace(processForm.ErrorMessage) ? "Please contact TruongDS." : processForm.ErrorMessage;
                    new InformationDialogForm("The ticket was not restored. " + reason).ShowDialog();
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("RestoreVoidedTicketForm.Restore", ex);
            }
        }
    }
}
