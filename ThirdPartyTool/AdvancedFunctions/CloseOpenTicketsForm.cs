using BLogicSystems.XPos.ClientUtilities;
using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using ThirdPartyTool.CustomControl;
using ThirdPartyTool.Dialog;

namespace ThirdPartyTool.AdvancedFunctions
{
    /// <summary>
    /// Close unpaid open tickets (OPER -> CLO, data kept): Check shows what would be closed and what is held back
    /// (read only), Close changes exactly the checked tickets in one transaction. Dine-in tickets are closed only when
    /// the option is ticked, and their tables are then released. See <see cref="CloseOpenTicketsService"/>.
    /// </summary>
    public class CloseOpenTicketsForm : Form
    {
        private readonly CheckBox chkRange = new CheckBox();
        private readonly DateField dtFrom = new DateField();
        private readonly DateField dtTo = new DateField();
        private readonly CheckBox chkDineIn = new CheckBox();
        private readonly BLabel_Rounded btnCheck = new BLabel_Rounded();
        private readonly TextBox txtPlan = new TextBox();
        private readonly BLabel_Rounded btnCancel = new BLabel_Rounded();
        private readonly BLabel_Rounded btnClose = new BLabel_Rounded();

        private CloseOpenTicketsService.Plan checkedPlan;

        private static readonly Color Ink = Color.FromArgb(33, 33, 33);
        private static readonly Color Muted = Color.FromArgb(117, 117, 117);
        private static readonly Color Primary = Color.FromArgb(42, 108, 228);
        private static readonly Color Disabled = Color.FromArgb(229, 231, 235);
        private static readonly Color DisabledText = Color.FromArgb(156, 163, 175);

        private const string StartText = "Press Check to see which open tickets will be closed.";

        public CloseOpenTicketsForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.FromArgb(189, 189, 189);
            Padding = new Padding(1);
            ClientSize = new Size(680, 640);
            Text = "Close Open Tickets";

            Panel body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            Controls.Add(body);

            Label lblTitle = new Label
            {
                Font = new Font("Roboto", 14F, FontStyle.Bold),
                ForeColor = Ink,
                AutoSize = true,
                Location = new Point(24, 16),
                Text = "Close Open Tickets",
            };

            Label lblSubtitle = new Label
            {
                Font = new Font("Roboto", 9.75F),
                ForeColor = Muted,
                Location = new Point(25, 44),
                Size = new Size(580, 36),
                Text = "Closes unpaid open tickets; their data is kept for tracking. Tickets with a payment, a live " +
                       "card charge or on the wait list stay open.",
            };

            Label btnX = new Label
            {
                Image = Properties.Resources.icon_close,
                Size = new Size(40, 40),
                Location = new Point(628, 10),
                Cursor = Cursors.Hand,
            };
            btnX.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            NoticeBox notice = new NoticeBox
            {
                Title = "Before you close",
                Lines = new[]
                {
                    "Run it after the store has closed.",
                    "Make sure no station has one of these tickets open.",
                },
                Location = new Point(24, 86),
                Size = new Size(630, 70),
            };

            chkRange.Font = new Font("Roboto", 9.75F);
            chkRange.ForeColor = Ink;
            chkRange.AutoSize = true;
            chkRange.Location = new Point(24, 178);
            chkRange.Text = "Only tickets created from";
            chkRange.CheckedChanged += (s, e) => { dtFrom.Enabled = dtTo.Enabled = chkRange.Checked; ResetPlan(); };

            dtFrom.Location = new Point(210, 170);
            dtFrom.Size = new Size(150, 36);
            dtFrom.ValueChanged += (s, e) => ResetPlan();

            Label lblTo = new Label { Font = new Font("Roboto", 9.75F), ForeColor = Ink, AutoSize = true, Location = new Point(368, 179), Text = "to" };

            dtTo.Location = new Point(392, 170);
            dtTo.Size = new Size(150, 36);
            dtTo.ValueChanged += (s, e) => ResetPlan();

            chkDineIn.Font = new Font("Roboto", 9.75F);
            chkDineIn.ForeColor = Ink;
            chkDineIn.AutoSize = true;
            chkDineIn.Location = new Point(24, 216);
            chkDineIn.Text = "Also close dine-in tickets and release their tables";
            chkDineIn.CheckedChanged += (s, e) => ResetPlan();

            StyleButton(btnCheck, "Check", Color.White, Ink, Color.FromArgb(189, 189, 189));
            btnCheck.Location = new Point(554, 170);
            btnCheck.Size = new Size(100, 36);
            btnCheck.Click += (s, e) => CheckPlan();

            txtPlan.Font = new Font("Consolas", 9.75F);
            txtPlan.ForeColor = Ink;
            txtPlan.BackColor = Color.FromArgb(245, 247, 250);
            txtPlan.BorderStyle = BorderStyle.None;
            txtPlan.Multiline = true;
            txtPlan.ReadOnly = true;
            txtPlan.WordWrap = false;
            txtPlan.ScrollBars = ScrollBars.Both;
            txtPlan.Location = new Point(24, 250);
            txtPlan.Size = new Size(630, 300);

            Panel divider = new Panel { BackColor = Color.FromArgb(224, 224, 224), Location = new Point(0, 572), Size = new Size(678, 1) };

            StyleButton(btnCancel, "Cancel", Color.White, Color.FromArgb(66, 66, 66), Color.FromArgb(189, 189, 189));
            btnCancel.Location = new Point(374, 584);
            btnCancel.Size = new Size(100, 44);
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            StyleButton(btnClose, "Close tickets", Disabled, DisabledText, Disabled);
            btnClose.Location = new Point(484, 584);
            btnClose.Size = new Size(170, 44);
            btnClose.Click += (s, e) => CloseTickets();

            body.Controls.AddRange(new Control[] { lblTitle, lblSubtitle, btnX, notice, chkRange, dtFrom, lblTo, dtTo, btnCheck, chkDineIn, txtPlan, divider, btnCancel, btnClose });

            Load += (s, e) =>
            {
                // The notice sizes itself to its text: the option rows and the plan box follow it.
                int y = notice.Bottom + 14;
                chkRange.Top = y + 9;
                lblTo.Top = y + 9;
                dtFrom.Top = dtTo.Top = btnCheck.Top = y;
                chkDineIn.Top = y + 46;
                txtPlan.Top = y + 78;
                txtPlan.Height = divider.Top - 16 - txtPlan.Top;

                dtFrom.Value = new DateTime(DateTime.Today.Year, 1, 1);
                dtTo.Value = DateTime.Today;
                dtFrom.Enabled = dtTo.Enabled = false;
                txtPlan.Text = StartText;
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

        private void SetCloseEnabled(bool enabled)
        {
            if (enabled)
                SetColors(btnClose, Primary, Color.White, Primary);
            else
                SetColors(btnClose, Disabled, DisabledText, Disabled);
        }

        private void ResetPlan()
        {
            if (checkedPlan == null)
                return;
            checkedPlan = null;
            SetCloseEnabled(false);
            txtPlan.Text = StartText;
        }

        private DateTime? From => chkRange.Checked ? dtFrom.Value.Date : (DateTime?)null;
        private DateTime? To => chkRange.Checked ? dtTo.Value.Date.AddDays(1).AddMilliseconds(-3) : (DateTime?)null; // datetime keeps 1/300 s

        /// <summary>Read-only preview, the same plan Close runs.</summary>
        private void CheckPlan()
        {
            checkedPlan = null;
            SetCloseEnabled(false);
            if (chkRange.Checked && dtFrom.Value.Date > dtTo.Value.Date)
            {
                txtPlan.Text = "The From date is after the To date.";
                return;
            }
            Cursor = Cursors.WaitCursor;
            try
            {
                CloseOpenTicketsService.Plan plan = CloseOpenTicketsService.Preview(From, To, chkDineIn.Checked);
                txtPlan.Text = plan.Describe();
                if (plan.Tickets > 0)
                {
                    checkedPlan = plan;
                    SetCloseEnabled(true);
                }
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("CloseOpenTicketsForm.CheckPlan", ex);
                txtPlan.Text = "Something went wrong while checking: " + ex.Message;
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void CloseTickets()
        {
            CloseOpenTicketsService.Plan plan = checkedPlan;
            if (plan == null)
                return;

            string amount = plan.Amount.ToString("C", CultureInfo.GetCultureInfo("en-US"));
            string tables = plan.WithDineIn ? $"{Environment.NewLine}{plan.Release.Count} tables are released." : "";
            ConfirmDialogForm confirm = new ConfirmDialogForm(Const.ConfirmTitle,
                $"Close {plan.Tickets} open tickets ({amount})?{tables}{Environment.NewLine}Their data is kept. Held back: {plan.Held.Count}.");
            if (BLogicMessageBox.ShowPopUpFormWithDIMBackground(confirm, this) != DialogResult.Yes)
                return;

            Cursor = Cursors.WaitCursor;
            CloseOpenTicketsService.Result result;
            try
            {
                result = CloseOpenTicketsService.Apply(plan);
            }
            catch (Exception ex)
            {
                BLogicLogger.Exception("CloseOpenTicketsForm.CloseTickets", ex);
                string message = SqlSafety.IsBusy(ex) ? SqlSafety.BusyMessage : "The tickets were not closed - nothing was changed. " + ex.Message;
                BLogicMessageBox.ShowPopUpFormWithDIMBackground(new ErrorDialogForm(message), this);
                return;
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            if (result.Success)
            {
                BLogicMessageBox.ShowPopUpFormWithDIMBackground(new InformationDialogForm(result.Message), this);
                DialogResult = DialogResult.OK;
                Close();
            }
            else
            {
                BLogicMessageBox.ShowPopUpFormWithDIMBackground(new ErrorDialogForm(result.Message), this);
                ResetPlan();
            }
        }
    }
}
