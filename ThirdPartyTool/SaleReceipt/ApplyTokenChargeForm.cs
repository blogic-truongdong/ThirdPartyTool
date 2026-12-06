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
    /// Put a token charge on the open ticket it was meant for: a card payment of the ticket was voided and the card was
    /// charged again by token, which made its own token charge ticket. Pick that ticket, check what will change, then
    /// apply (local POS and Merchant data only).
    /// </summary>
    public class ApplyTokenChargeForm : Form
    {
        public string TicketID = string.Empty;
        public string TicketNumber = string.Empty;

        private readonly Label lblTitle = new Label();
        private readonly Label lblSubtitle = new Label();
        private readonly Label btnClose = new Label();
        private readonly TextBox txtTokenTicket = new TextBox();
        private readonly BLabel_Rounded btnCheck = new BLabel_Rounded();
        private readonly TextBox txtPlan = new TextBox();
        private readonly BLabel_Rounded btnCancel = new BLabel_Rounded();
        private readonly BLabel_Rounded btnApply = new BLabel_Rounded();

        private string checkedTokenID = string.Empty;

        private static readonly Color Ink = Color.FromArgb(33, 33, 33);
        private static readonly Color Muted = Color.FromArgb(117, 117, 117);
        private static readonly Color Primary = Color.FromArgb(42, 108, 228);
        private static readonly Color Disabled = Color.FromArgb(229, 231, 235);
        private static readonly Color DisabledText = Color.FromArgb(156, 163, 175);

        private const string StartText = "Enter the token charge ticket number, then Check.";

        public ApplyTokenChargeForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.FromArgb(189, 189, 189);
            Padding = new Padding(1);
            ClientSize = new Size(640, 500);
            Text = "Apply Token Charge";

            Panel body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            Controls.Add(body);

            lblTitle.Font = new Font("Roboto", 14F, FontStyle.Bold);
            lblTitle.ForeColor = Ink;
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(24, 16);
            lblTitle.Text = "Apply Token Charge";

            lblSubtitle.Font = new Font("Roboto", 9.75F);
            lblSubtitle.ForeColor = Muted;
            lblSubtitle.Location = new Point(25, 44);
            lblSubtitle.Size = new Size(540, 36);
            lblSubtitle.Text = "A card payment of this ticket was voided and the card was charged again by token. " +
                "Enter the ticket number the token charge made.";

            btnClose.Image = Properties.Resources.icon_close;
            btnClose.Size = new Size(40, 40);
            btnClose.Location = new Point(588, 10);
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
            txtPlan.Size = new Size(590, 250);

            Panel divider = new Panel { BackColor = Color.FromArgb(224, 224, 224), Location = new Point(0, 428), Size = new Size(638, 1) };

            StyleButton(btnCancel, "Cancel", Color.White, Color.FromArgb(66, 66, 66), Color.FromArgb(189, 189, 189));
            btnCancel.Location = new Point(334, 440);
            btnCancel.Size = new Size(100, 44);
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            StyleButton(btnApply, "Apply", Disabled, DisabledText, Disabled);
            btnApply.Location = new Point(444, 440);
            btnApply.Size = new Size(170, 44);
            btnApply.Click += (s, e) => Apply();

            body.Controls.AddRange(new Control[] { lblTitle, lblSubtitle, btnClose, lblToken, txtTokenTicket, btnCheck, txtPlan, divider, btnCancel, btnApply });
            Load += (s, e) =>
            {
                lblTitle.Text = $"Apply Token Charge to #{TicketNumber}";
                txtPlan.Text = StartText;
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
            SetColors(btnApply, Disabled, DisabledText, Disabled);
            txtPlan.Text = StartText;
        }

        /// <summary>Runs the same checks the apply runs, read only, and shows what will change.</summary>
        private void CheckPlan()
        {
            checkedTokenID = string.Empty;
            SetColors(btnApply, Disabled, DisabledText, Disabled);
            string number = txtTokenTicket.Text.Trim();
            if (number == string.Empty)
                return;
            Cursor = Cursors.WaitCursor;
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

                        string merchantDb = "[" + Helper.Merchant_Name.Replace("]", "]]") + "]";
                        DataRow pick = null;
                        string why = string.Empty;
                        foreach (DataRow row in found.Rows)
                        {
                            ApplyTokenChargePlan candidate = ProcessForm.PlanApplyTokenCharge(cmd, merchantDb, TicketID, Utility.GetStringFromRow("SaleReceiptID", row), false);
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
                            txtPlan.Text = "Cannot apply: " + why;
                            return;
                        }
                        checkedTokenID = Utility.GetStringFromRow("SaleReceiptID", pick);
                        SetColors(btnApply, Primary, Color.White, Primary);
                    }
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("ApplyTokenChargeForm.CheckPlan", ex);
                txtPlan.Text = "Something went wrong while checking: " + ex.Message;
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void Apply()
        {
            if (checkedTokenID == string.Empty)
                return;
            try
            {
                ConfirmDialogForm confirm = new ConfirmDialogForm(Const.ConfirmTitle,
                    $"Move token charge ticket #{txtTokenTicket.Text.Trim()} onto ticket #{TicketNumber}?{Environment.NewLine}Only the local POS and Merchant data is changed.");
                if (confirm.ShowDialog() != DialogResult.Yes)
                    return;

                ProcessForm processForm = new ProcessForm();
                processForm.InitApplyTokenCharge(TicketID, TicketNumber, checkedTokenID);
                processForm.ShowDialog();

                if (processForm.IsSuccess)
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    string reason = string.IsNullOrWhiteSpace(processForm.ErrorMessage) ? "Please contact TruongDS." : processForm.ErrorMessage;
                    new InformationDialogForm("The token charge was not applied. " + reason).ShowDialog();
                    ResetPlan();
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("ApplyTokenChargeForm.Apply", ex);
            }
        }
    }
}
