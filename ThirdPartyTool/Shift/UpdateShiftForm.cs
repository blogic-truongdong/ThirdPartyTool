using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using ThirdPartyTool.Models;

namespace ThirdPartyTool.Shift
{
    /// <summary>
    /// Edit a shift: the cash counted at open / close, and the shift's cash in / cash out entries (POS DropPayout).
    /// A saved entry keeps its type and time (amount, reason of the same kind, note and recipient can change); a new
    /// entry is added with a type, a time inside the shift, a reason, an amount and a note.
    /// </summary>
    public partial class UpdateShiftForm : Form
    {
        private static readonly Color Ink = Color.FromArgb(33, 33, 33);
        private static readonly Color Muted = Color.FromArgb(117, 117, 117);
        private static readonly Color LabelText = Color.FromArgb(97, 97, 97);
        private static readonly Color Primary = Color.FromArgb(42, 108, 228);
        private static readonly Color HeaderBack = Color.FromArgb(245, 247, 250);
        private static readonly Color ChangedBack = Color.FromArgb(255, 248, 225);
        private static readonly Color NewBack = Color.FromArgb(232, 245, 233);
        private static readonly Color LockedText = Color.FromArgb(117, 117, 117);
        private static readonly Color CashInText = Color.FromArgb(46, 125, 50);
        private static readonly Color CashOutText = Color.FromArgb(198, 40, 40);
        private static readonly Color ErrorText = Color.FromArgb(198, 40, 40);

        private const int ContentLeft = 24, ContentWidth = 712, RowHeight = 36, MaxVisibleRows = 6;
        private const decimal MaxAmount = 999999.99m;
        private const string TimeFormat = "MM/dd/yy hh:mm tt";
        private const string CashInName = "Cash In", CashOutName = "Cash Out";
        private static readonly string[] TimeFormats = { "MM/dd/yy hh:mm tt", "M/d/yy h:mm tt", "MM/dd/yyyy hh:mm tt", "M/d/yyyy h:mm tt", "MM/dd/yy HH:mm", "M/d/yy H:mm", "MM/dd/yyyy HH:mm", "M/d/yyyy H:mm" };

        private readonly Label lblCashTitle = new Label();
        private readonly Label lnkAdd = new Label();
        private readonly Label lblCashHint = new Label();
        private readonly Label lblNoCash = new Label();
        private readonly Label lblCashError = new Label();
        private readonly Label lblRecordedBy = new Label();
        private readonly ComboBox cboRecordedBy = new ComboBox();
        private readonly DataGridView dgvCash = new DataGridView();

        private readonly DataGridViewTextBoxColumn colTime = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn colType = new DataGridViewTextBoxColumn();
        private readonly DataGridViewComboBoxColumn colReason = new DataGridViewComboBoxColumn();
        private readonly DataGridViewTextBoxColumn colAmount = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn colComment = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn colRecipient = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn colRemove = new DataGridViewTextBoxColumn();

        private readonly List<CashMoveEdit> moves = new List<CashMoveEdit>();
        private readonly Font changedFont = new Font("Roboto", 9.75F, FontStyle.Bold);
        private DataTable reasonTable;
        private DateTime shiftOpened = DateTime.MinValue;
        private DateTime? shiftClosed;

        /// <summary>A reason choice of one row: a PaidInOutDefine of the row's type, or the row's own reason as saved.</summary>
        private sealed class ReasonChoice
        {
            public string Id { get; set; }
            public string Text { get; set; }
        }

        public UpdateShiftForm()
        {
            InitializeComponent();
            bTextBox1.Visible = false; // unused designer leftover that sits over the title

            this.btnCancel.Click += BtnCancel_Click;
            this.btnOK.Click += BtnOK_Click;

            // Clicking the box focuses the amount inside it.
            pnlBLogicPOS7.Click += (s, e) => txtOpeningAmount.Focus();
            pnlMerchant.Click += (s, e) => txtClosingAmount.Focus();

            KeyPreview = true;
            KeyDown += UpdateShiftForm_KeyDown;

            BuildCashSection();
            ArrangeLayout();
        }

        /// <summary>Shown under the title, e.g. "Register 1 · Opened 11/11/2026 08:02 AM".</summary>
        public string ShiftDescription
        {
            get { return lblSubtitle.Text; }
            set { if (!string.IsNullOrWhiteSpace(value)) lblSubtitle.Text = value; }
        }

        #region Cash in / out

        private void BuildCashSection()
        {
            lblCashTitle.AutoSize = true;
            lblCashTitle.Font = new Font("Roboto", 9.75F, FontStyle.Bold);
            lblCashTitle.ForeColor = LabelText;
            lblCashTitle.Text = "Cash in / out";

            lnkAdd.AutoSize = true;
            lnkAdd.Font = new Font("Roboto", 9.75F, FontStyle.Bold);
            lnkAdd.ForeColor = Primary;
            lnkAdd.Cursor = Cursors.Hand;
            lnkAdd.Text = "+ Add cash in / out";
            lnkAdd.Click += (s, e) => AddNewEntry();

            lblCashHint.AutoSize = false;
            lblCashHint.Font = new Font("Roboto", 9F);
            lblCashHint.ForeColor = Muted;
            lblCashHint.Text = "Saved entries: amount, reason and note can be changed; type and time stay as entered on the POS.";

            lblNoCash.AutoSize = false;
            lblNoCash.Font = new Font("Roboto", 9.75F);
            lblNoCash.ForeColor = Muted;
            lblNoCash.Text = "No cash in / out in this shift.";

            lblCashError.AutoSize = false;
            lblCashError.Font = new Font("Roboto", 9F);
            lblCashError.ForeColor = ErrorText;
            lblCashError.TextAlign = ContentAlignment.MiddleLeft;

            lblRecordedBy.AutoSize = true;
            lblRecordedBy.Font = new Font("Roboto", 9.75F, FontStyle.Bold);
            lblRecordedBy.ForeColor = LabelText;
            lblRecordedBy.Text = "New entries recorded by";
            cboRecordedBy.DropDownStyle = ComboBoxStyle.DropDownList;
            cboRecordedBy.Font = new Font("Roboto", 9.75F);
            cboRecordedBy.Width = 260;
            cboRecordedBy.DisplayMember = "Text";
            cboRecordedBy.ValueMember = "Id";
            cboRecordedBy.SelectedIndexChanged += (s, e) => ShowCashError("");

            colTime.HeaderText = "Time";
            colTime.ReadOnly = true;
            colTime.Width = 128;
            colType.HeaderText = "Type";
            colType.ReadOnly = true;
            colType.Width = 92;
            colReason.HeaderText = "Reason";
            colReason.Width = 140;
            colReason.DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing;
            colReason.FlatStyle = FlatStyle.Flat;
            colAmount.HeaderText = "Amount";
            colAmount.Width = 92;
            colAmount.ValueType = typeof(decimal);
            colAmount.DefaultCellStyle.Format = "c2";
            colAmount.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            colAmount.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
            colComment.HeaderText = "Note";
            colComment.Width = 110;
            colComment.MaxInputLength = 200;   // DropPayout.Comment nvarchar(200)
            colRecipient.HeaderText = "Recipient";
            colRecipient.Width = 94;
            colRecipient.MaxInputLength = 50;  // DropPayout.Recipient nvarchar(50)
            colRemove.HeaderText = "";
            colRemove.ReadOnly = true;
            colRemove.Width = 30;
            colRemove.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            colRemove.DefaultCellStyle.Padding = new Padding(0);
            colRemove.DefaultCellStyle.ForeColor = Muted;
            foreach (DataGridViewColumn c in new DataGridViewColumn[] { colTime, colType, colReason, colAmount, colComment, colRecipient, colRemove })
                c.SortMode = DataGridViewColumnSortMode.NotSortable;

            dgvCash.AllowUserToAddRows = false;
            dgvCash.AllowUserToDeleteRows = false;
            dgvCash.AllowUserToResizeColumns = false;
            dgvCash.AllowUserToResizeRows = false;
            dgvCash.AutoGenerateColumns = false;
            dgvCash.BackgroundColor = Color.White;
            dgvCash.BorderStyle = BorderStyle.FixedSingle;
            dgvCash.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            dgvCash.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            dgvCash.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            dgvCash.ColumnHeadersHeight = RowHeight;
            dgvCash.EnableHeadersVisualStyles = false;
            dgvCash.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                Alignment = DataGridViewContentAlignment.MiddleLeft,
                BackColor = HeaderBack,
                ForeColor = LabelText,
                SelectionBackColor = HeaderBack,
                SelectionForeColor = LabelText,
                Font = new Font("Roboto", 9.75F, FontStyle.Bold),
                Padding = new Padding(6, 0, 6, 0),
            };
            dgvCash.DefaultCellStyle = new DataGridViewCellStyle
            {
                Alignment = DataGridViewContentAlignment.MiddleLeft,
                BackColor = Color.White,
                ForeColor = Ink,
                SelectionBackColor = Color.FromArgb(232, 240, 254),
                SelectionForeColor = Ink,
                Font = new Font("Roboto", 9.75F),
                Padding = new Padding(6, 0, 6, 0),
                WrapMode = DataGridViewTriState.False,
            };
            dgvCash.GridColor = Color.FromArgb(235, 235, 235);
            dgvCash.RowHeadersVisible = false;
            dgvCash.RowTemplate.Height = RowHeight;
            dgvCash.MultiSelect = false;
            dgvCash.SelectionMode = DataGridViewSelectionMode.CellSelect;
            dgvCash.EditMode = DataGridViewEditMode.EditOnEnter;
            dgvCash.ScrollBars = ScrollBars.Vertical;
            dgvCash.ShowCellErrors = true;
            dgvCash.Columns.AddRange(colTime, colType, colReason, colAmount, colComment, colRecipient, colRemove);

            dgvCash.CellParsing += DgvCash_CellParsing;
            dgvCash.CellValidating += DgvCash_CellValidating;
            dgvCash.CellEndEdit += (s, e) => { dgvCash.Rows[e.RowIndex].Cells[e.ColumnIndex].ErrorText = ""; ShowCashError(""); };
            dgvCash.CellFormatting += DgvCash_CellFormatting;
            dgvCash.CellClick += DgvCash_CellClick;
            dgvCash.CellValueChanged += DgvCash_CellValueChanged;
            dgvCash.CurrentCellDirtyStateChanged += (s, e) =>
            {
                // A pick in a drop-down counts at once (so a new entry's reasons follow its type).
                if (dgvCash.IsCurrentCellDirty && dgvCash.CurrentCell is DataGridViewComboBoxCell)
                    dgvCash.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            dgvCash.DataError += (s, e) => { e.ThrowException = false; };
            dgvCash.EditingControlShowing += DgvCash_EditingControlShowing;

            panel1.Controls.Add(lblCashTitle);
            panel1.Controls.Add(lnkAdd);
            panel1.Controls.Add(lblCashHint);
            panel1.Controls.Add(lblNoCash);
            panel1.Controls.Add(lblCashError);
            panel1.Controls.Add(lblRecordedBy);
            panel1.Controls.Add(cboRecordedBy);
            panel1.Controls.Add(dgvCash);
        }

        private sealed class EmployeeChoice
        {
            public int Id { get; set; }
            public string Text { get; set; }
        }

        /// <summary>
        /// Employees a new entry can be recorded under (EmployeeID, EmployeeName); <paramref name="defaultEmployeeID"/>
        /// (the shift's employee, 0 when it has none) is picked first.
        /// </summary>
        public void SetEmployees(DataTable employees, int defaultEmployeeID)
        {
            List<EmployeeChoice> list = new List<EmployeeChoice> { new EmployeeChoice { Id = 0, Text = "Pick an employee" } };
            if (employees != null)
            {
                foreach (DataRow r in employees.Rows)
                    list.Add(new EmployeeChoice { Id = Convert.ToInt32(r["EmployeeID"]), Text = $"{Convert.ToString(r["EmployeeName"]).Trim()}  (#{r["EmployeeID"]})" });
            }
            cboRecordedBy.DataSource = list;
            cboRecordedBy.SelectedValue = list.Any(e => e.Id == defaultEmployeeID) ? defaultEmployeeID : 0;
        }

        private int RecordedByID
        {
            get { return cboRecordedBy.SelectedValue is int id ? id : 0; }
        }

        /// <summary>
        /// Shows the shift's cash in / out entries (DropPayout rows: DropPayoutID, Type, Amount, Reason, PaidInOutDefineID,
        /// Comment, Recipient, DateCreated) and the reasons that can be picked (PaidInOutDefine: ID, TransID, Description).
        /// A new entry must be timed between <paramref name="openingTime"/> and <paramref name="closingTime"/> (now while open).
        /// </summary>
        public void SetCashMoves(DataTable cashMoves, DataTable reasons, DateTime openingTime, DateTime? closingTime)
        {
            reasonTable = reasons;
            shiftOpened = openingTime;
            shiftClosed = closingTime;
            moves.Clear();
            dgvCash.Rows.Clear();

            if (cashMoves != null)
            {
                foreach (DataRow r in cashMoves.Rows)
                {
                    CashMoveEdit m = new CashMoveEdit
                    {
                        DropPayoutID = Convert.ToString(r["DropPayoutID"]),
                        Type = Convert.ToInt16(r["Type"]),
                        DateCreated = r["DateCreated"] == DBNull.Value ? DateTime.MinValue : Convert.ToDateTime(r["DateCreated"]),
                        OldAmount = r["Amount"] == DBNull.Value ? 0m : Convert.ToDecimal(r["Amount"]),
                        OldReason = r["Reason"] == DBNull.Value ? "" : Convert.ToString(r["Reason"]),
                        OldDefineID = r["PaidInOutDefineID"] == DBNull.Value ? "" : Convert.ToString(r["PaidInOutDefineID"]),
                        OldComment = r["Comment"] == DBNull.Value ? "" : Convert.ToString(r["Comment"]),
                        OldRecipient = r["Recipient"] == DBNull.Value ? "" : Convert.ToString(r["Recipient"]),
                    };
                    m.NewAmount = m.OldAmount;
                    m.NewReason = m.OldReason;
                    m.NewDefineID = m.OldDefineID;
                    m.NewComment = m.OldComment;
                    m.NewRecipient = m.OldRecipient;
                    moves.Add(m);
                    AddSavedRow(m);
                }
            }

            ArrangeLayout();
            dgvCash.ClearSelection();
        }

        /// <summary>Reasons of one kind (PaidInOutDefine.TransID 1 = cash in, 2 = cash out).</summary>
        private List<ReasonChoice> ReasonsOf(int transID)
        {
            List<ReasonChoice> choices = new List<ReasonChoice>();
            if (reasonTable == null || transID == 0)
                return choices;
            foreach (DataRow d in reasonTable.Rows)
            {
                if (Convert.ToInt32(d["TransID"]) == transID)
                    choices.Add(new ReasonChoice { Id = Convert.ToString(d["ID"]).ToUpperInvariant(), Text = Convert.ToString(d["Description"]) });
            }
            return choices;
        }

        private static void SetReasonChoices(DataGridViewComboBoxCell cell, List<ReasonChoice> choices, string value)
        {
            cell.DisplayMember = "Text";
            cell.ValueMember = "Id";
            cell.DataSource = choices;
            cell.Value = value;
        }

        private void AddSavedRow(CashMoveEdit m)
        {
            int i = dgvCash.Rows.Add();
            DataGridViewRow row = dgvCash.Rows[i];
            row.Tag = m;
            row.Cells[colTime.Index].Value = m.DateCreated == DateTime.MinValue ? "" : m.DateCreated.ToString(TimeFormat, CultureInfo.InvariantCulture);
            row.Cells[colType.Index].Value = CashMoveEdit.TypeName(m.Type);
            row.Cells[colAmount.Index].Value = m.OldAmount;
            row.Cells[colComment.Index].Value = m.OldComment;
            row.Cells[colRecipient.Index].Value = m.OldRecipient;

            // Reasons of the same kind only, plus the saved reason when it is not one of them (old entry or deleted
            // reason), so the cell always shows what is saved.
            int transID = CashMoveEdit.ReasonTransID(m.Type);
            List<ReasonChoice> choices = ReasonsOf(transID);
            ReasonChoice current = choices.FirstOrDefault(c => string.Equals(c.Id, m.OldDefineID, StringComparison.OrdinalIgnoreCase) && c.Text == m.OldReason);
            if (current == null)
            {
                current = new ReasonChoice { Id = "SAVED:" + m.OldDefineID, Text = m.OldReason };
                choices.Insert(0, current);
            }
            DataGridViewComboBoxCell reasonCell = (DataGridViewComboBoxCell)row.Cells[colReason.Index];
            SetReasonChoices(reasonCell, choices, current.Id);

            if (transID == 0 || choices.Count < 2)
                reasonCell.ReadOnly = true;
            // The POS keeps a recipient only for cash out.
            if (m.Type != 2)
                row.Cells[colRecipient.Index].ReadOnly = true;
        }

        /// <summary>Kinds a new entry can have: those with at least one reason.</summary>
        private List<string> NewEntryTypes()
        {
            List<string> types = new List<string>();
            if (ReasonsOf(2).Count > 0) types.Add(CashOutName);
            if (ReasonsOf(1).Count > 0) types.Add(CashInName);
            return types;
        }

        /// <summary>Time a new entry gets first: the shift's close (now while open), never before the shift opened.</summary>
        private DateTime DefaultNewTime()
        {
            DateTime t = shiftClosed ?? DateTime.Now;
            t = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);
            return t < shiftOpened ? shiftOpened : t;
        }

        private void AddNewEntry()
        {
            List<string> types = NewEntryTypes();
            if (types.Count == 0)
                return;
            if (dgvCash.IsCurrentCellInEditMode && !dgvCash.EndEdit())
                return;

            CashMoveEdit m = new CashMoveEdit { IsNew = true, DropPayoutID = "", OldReason = "", OldDefineID = "", OldComment = "", OldRecipient = "" };
            m.DateCreated = DefaultNewTime();
            m.Type = types[0] == CashInName ? (short)3 : (short)2;
            moves.Add(m);

            int i = dgvCash.Rows.Add();
            DataGridViewRow row = dgvCash.Rows[i];
            row.Tag = m;

            DataGridViewTextBoxCell timeCell = new DataGridViewTextBoxCell { Value = m.DateCreated.ToString(TimeFormat, CultureInfo.InvariantCulture) };
            row.Cells[colTime.Index] = timeCell;
            timeCell.ReadOnly = false;

            DataGridViewComboBoxCell typeCell = new DataGridViewComboBoxCell { DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing, FlatStyle = FlatStyle.Flat };
            typeCell.Items.AddRange(types.Cast<object>().ToArray());
            row.Cells[colType.Index] = typeCell;
            typeCell.Value = types[0];
            typeCell.ReadOnly = types.Count < 2;

            ApplyNewEntryType(row, m);
            row.Cells[colAmount.Index].Value = null;
            row.Cells[colRemove.Index].Value = "✕";
            row.Cells[colRemove.Index].ToolTipText = "Remove this new entry";

            ArrangeLayout();
            dgvCash.FirstDisplayedScrollingRowIndex = i;
            dgvCash.CurrentCell = row.Cells[colAmount.Index];
            dgvCash.BeginEdit(true);
        }

        /// <summary>A new entry's reasons and recipient follow its type.</summary>
        private void ApplyNewEntryType(DataGridViewRow row, CashMoveEdit m)
        {
            List<ReasonChoice> choices = ReasonsOf(CashMoveEdit.ReasonTransID(m.Type));
            DataGridViewComboBoxCell reasonCell = (DataGridViewComboBoxCell)row.Cells[colReason.Index];
            // One reason: taken as is. Several: the user picks one (no silent default that could file it wrong).
            SetReasonChoices(reasonCell, choices, choices.Count == 1 ? choices[0].Id : null);
            reasonCell.ReadOnly = choices.Count < 2;

            DataGridViewCell recipient = row.Cells[colRecipient.Index];
            recipient.ReadOnly = m.Type != 2;
            if (m.Type != 2)
                recipient.Value = "";
        }

        private void DgvCash_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != colType.Index)
                return;
            DataGridViewRow row = dgvCash.Rows[e.RowIndex];
            if (!(row.Tag is CashMoveEdit m) || !m.IsNew)
                return;
            short type = Convert.ToString(row.Cells[colType.Index].Value) == CashInName ? (short)3 : (short)2;
            if (type == m.Type)
                return;
            m.Type = type;
            ApplyNewEntryType(row, m);
            dgvCash.InvalidateRow(e.RowIndex);
        }

        private void DgvCash_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != colRemove.Index)
                return;
            DataGridViewRow row = dgvCash.Rows[e.RowIndex];
            if (!(row.Tag is CashMoveEdit m) || !m.IsNew)
                return;
            dgvCash.CancelEdit();
            dgvCash.CurrentCell = null;
            moves.Remove(m);
            dgvCash.Rows.Remove(row);
            ShowCashError("");
            ArrangeLayout();
        }

        private void ArrangeLayout()
        {
            ClientSize = new Size(ContentWidth + ContentLeft * 2 + 2, ClientSize.Height);

            lblSubtitle.Width = ContentWidth;
            label1.Location = new Point(ContentLeft, 82);
            pnlBLogicPOS7.Location = new Point(ContentLeft, 104);
            pnlBLogicPOS7.Width = (ContentWidth - 24) / 2;
            label2.Location = new Point(ContentLeft + pnlBLogicPOS7.Width + 24, 82);
            pnlMerchant.Location = new Point(label2.Left, 104);
            pnlMerchant.Width = pnlBLogicPOS7.Width;

            lblCashTitle.Location = new Point(ContentLeft, 166);
            lnkAdd.Visible = NewEntryTypes().Count > 0;
            lnkAdd.Location = new Point(ContentLeft + ContentWidth - lnkAdd.PreferredWidth, 166);
            lblCashHint.SetBounds(ContentLeft, 188, ContentWidth, 18);

            int top = 214, bottom;
            bool any = moves.Count > 0;
            dgvCash.Visible = any;
            lblNoCash.Visible = !any;
            if (any)
            {
                int visible = Math.Min(moves.Count, MaxVisibleRows);
                dgvCash.SetBounds(ContentLeft, top, ContentWidth, RowHeight * (visible + 1) + 2);
                int others = colTime.Width + colType.Width + colReason.Width + colAmount.Width + colRecipient.Width + colRemove.Width;
                // The note takes what is left, leaving room for the scroll bar when not every row fits.
                colComment.Width = Math.Max(60, ContentWidth - 2 - others - (moves.Count > MaxVisibleRows ? SystemInformation.VerticalScrollBarWidth : 0));
                bottom = dgvCash.Bottom;
            }
            else
            {
                lblNoCash.SetBounds(ContentLeft, top, ContentWidth, 24);
                bottom = lblNoCash.Bottom;
            }

            bool anyNew = moves.Any(m => m.IsNew);
            lblRecordedBy.Visible = anyNew;
            cboRecordedBy.Visible = anyNew;
            if (anyNew)
            {
                cboRecordedBy.Location = new Point(ContentLeft + lblRecordedBy.PreferredWidth + 12, bottom + 14);
                lblRecordedBy.Location = new Point(ContentLeft, cboRecordedBy.Top + (cboRecordedBy.Height - lblRecordedBy.PreferredHeight) / 2);
                bottom = cboRecordedBy.Bottom;
            }

            btnOK.Location = new Point(ContentLeft + ContentWidth - btnOK.Width, bottom + 24);
            btnCancel.Location = new Point(btnOK.Left - 10 - btnCancel.Width, btnOK.Top);
            lblCashError.SetBounds(ContentLeft, btnOK.Top, btnCancel.Left - ContentLeft - 12, btnOK.Height);
            ClientSize = new Size(ClientSize.Width, btnOK.Bottom + 24 + 2);
        }

        private void ShowCashError(string message)
        {
            lblCashError.Text = message ?? "";
        }

        private static bool TryParseAmount(object value, out decimal amount)
        {
            string text = Convert.ToString(value, CultureInfo.CurrentCulture)?.Trim() ?? "";
            return decimal.TryParse(text, NumberStyles.Currency, CultureInfo.CurrentCulture, out amount)
                || decimal.TryParse(text, NumberStyles.Currency, CultureInfo.InvariantCulture, out amount);
        }

        private static bool TryParseTime(object value, out DateTime time)
        {
            string text = (Convert.ToString(value, CultureInfo.InvariantCulture) ?? "").Trim();
            return DateTime.TryParseExact(text, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out time);
        }

        /// <summary>Why a new entry's time cannot be used, or null when it is inside the shift.</summary>
        private string TimeProblem(DateTime time)
        {
            DateTime last = shiftClosed ?? DateTime.Now;
            if (time < shiftOpened.AddSeconds(-shiftOpened.Second).AddMilliseconds(-shiftOpened.Millisecond) || time > last)
                return $"The time must be within the shift: {shiftOpened.ToString(TimeFormat, CultureInfo.InvariantCulture)} - " +
                       (shiftClosed.HasValue ? shiftClosed.Value.ToString(TimeFormat, CultureInfo.InvariantCulture) : "now") + ".";
            return null;
        }

        private void DgvCash_CellParsing(object sender, DataGridViewCellParsingEventArgs e)
        {
            if (e.ColumnIndex == colAmount.Index && TryParseAmount(e.Value, out decimal amount))
            {
                e.Value = Math.Round(amount, 2);
                e.ParsingApplied = true;
            }
        }

        private void DgvCash_CellValidating(object sender, DataGridViewCellValidatingEventArgs e)
        {
            if (!dgvCash.IsCurrentCellInEditMode)
                return;
            DataGridViewCell cell = dgvCash.Rows[e.RowIndex].Cells[e.ColumnIndex];
            string problem = null;
            if (e.ColumnIndex == colAmount.Index)
            {
                string text = Convert.ToString(e.FormattedValue)?.Trim() ?? "";
                bool isNew = (dgvCash.Rows[e.RowIndex].Tag as CashMoveEdit)?.IsNew == true;
                if (isNew && text.Length == 0)
                    return; // a new entry's amount can be filled in later; Save checks it
                if (!TryParseAmount(text, out decimal amount) || amount <= 0 || amount > MaxAmount)
                    problem = "Enter an amount greater than $0.00.";
            }
            else if (e.ColumnIndex == colTime.Index)
            {
                if (!TryParseTime(e.FormattedValue, out DateTime time))
                    problem = $"Enter the time as {TimeFormat.ToLowerInvariant().Replace("tt", "AM/PM")}, e.g. {DefaultNewTime().ToString(TimeFormat, CultureInfo.InvariantCulture)}.";
                else
                    problem = TimeProblem(time);
            }
            if (problem != null)
            {
                cell.ErrorText = problem;
                ShowCashError(problem);
                e.Cancel = true;
            }
        }

        private void DgvCash_EditingControlShowing(object sender, DataGridViewEditingControlShowingEventArgs e)
        {
            if (e.Control is ComboBox combo)
            {
                combo.DropDownStyle = ComboBoxStyle.DropDownList;
                combo.Font = dgvCash.DefaultCellStyle.Font;
                // No reason picked yet: show none instead of the first one, which looks picked but is not.
                if (dgvCash.CurrentCell != null && dgvCash.CurrentCell.Value == null)
                    combo.BeginInvoke(new Action(() =>
                    {
                        if (!combo.IsDisposed && combo.SelectedIndex >= 0 && dgvCash.CurrentCell?.Value == null)
                            combo.SelectedIndex = -1;
                    }));
            }
        }

        private void DgvCash_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0)
                return;
            DataGridViewRow row = dgvCash.Rows[e.RowIndex];
            CashMoveEdit m = row.Tag as CashMoveEdit;
            if (m == null)
                return;

            if (e.ColumnIndex == colType.Index)
            {
                e.CellStyle.ForeColor = m.Type == 3 ? CashInText : CashOutText;
                e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
            }
            else if (row.Cells[e.ColumnIndex].ReadOnly && e.ColumnIndex != colReason.Index && e.ColumnIndex != colRemove.Index)
            {
                e.CellStyle.ForeColor = LockedText;
                e.CellStyle.SelectionForeColor = LockedText;
            }

            if (m.IsNew)
            {
                e.CellStyle.BackColor = NewBack;
                if (e.ColumnIndex == colReason.Index && row.Cells[e.ColumnIndex].Value == null)
                {
                    e.Value = "Pick a reason";
                    e.CellStyle.ForeColor = Muted;
                    e.CellStyle.SelectionForeColor = Muted;
                    e.FormattingApplied = true;
                }
                return;
            }

            ReadRow(row, m);
            bool changed = (e.ColumnIndex == colAmount.Index && m.AmountChanged)
                || (e.ColumnIndex == colReason.Index && m.ReasonChanged)
                || (e.ColumnIndex == colComment.Index && m.CommentChanged)
                || (e.ColumnIndex == colRecipient.Index && m.RecipientChanged);
            if (changed)
            {
                e.CellStyle.BackColor = ChangedBack;
                e.CellStyle.Font = changedFont;
            }
        }

        /// <summary>Copies the row's cells into its entry's New* values (and a new entry's type and time).</summary>
        private void ReadRow(DataGridViewRow row, CashMoveEdit m)
        {
            if (m.IsNew)
            {
                m.Type = Convert.ToString(row.Cells[colType.Index].Value) == CashInName ? (short)3 : (short)2;
                if (TryParseTime(row.Cells[colTime.Index].Value, out DateTime time))
                    m.DateCreated = time;
                m.EmployeeID = RecordedByID;
            }

            object amount = row.Cells[colAmount.Index].Value;
            m.NewAmount = amount is decimal ? (decimal)amount : TryParseAmount(amount, out decimal a) ? a : (m.IsNew ? 0m : m.OldAmount);

            DataGridViewComboBoxCell reasonCell = (DataGridViewComboBoxCell)row.Cells[colReason.Index];
            string id = Convert.ToString(reasonCell.Value) ?? "";
            ReasonChoice choice = (reasonCell.DataSource as List<ReasonChoice>)?.FirstOrDefault(c => c.Id == id);
            if (choice == null || id.StartsWith("SAVED:", StringComparison.Ordinal))
            {
                m.NewDefineID = m.OldDefineID;
                m.NewReason = m.OldReason;
            }
            else
            {
                m.NewDefineID = choice.Id;
                m.NewReason = choice.Text;
            }

            m.NewComment = (Convert.ToString(row.Cells[colComment.Index].Value) ?? "").Trim();
            m.NewRecipient = m.Type == 2 ? (Convert.ToString(row.Cells[colRecipient.Index].Value) ?? "").Trim() : m.OldRecipient;
            // A note that was only trimmed is not a change.
            if (m.NewComment == (m.OldComment ?? "").Trim()) m.NewComment = m.OldComment;
            if (m.NewRecipient == (m.OldRecipient ?? "").Trim()) m.NewRecipient = m.OldRecipient;
        }

        /// <summary>The cash in / out entries that were changed or added, with their loaded (Old*) and new values.</summary>
        public List<CashMoveEdit> ChangedCashMoves()
        {
            foreach (DataGridViewRow row in dgvCash.Rows)
            {
                if (row.Tag is CashMoveEdit m)
                    ReadRow(row, m);
            }
            return moves.Where(m => m.Changed).ToList();
        }

        /// <summary>First problem of the entries (marks the cell and selects it), or null when all can be saved.</summary>
        private string CheckEntries()
        {
            foreach (DataGridViewRow row in dgvCash.Rows)
            {
                if (!(row.Tag is CashMoveEdit m))
                    continue;
                ReadRow(row, m);
                string problem = null;
                int column = colAmount.Index;
                if (m.NewAmount <= 0 || m.NewAmount > MaxAmount)
                    problem = "Enter an amount greater than $0.00.";
                else if (m.IsNew && !TryParseTime(row.Cells[colTime.Index].Value, out DateTime _))
                {
                    problem = $"Enter the time as {TimeFormat.ToLowerInvariant().Replace("tt", "AM/PM")}.";
                    column = colTime.Index;
                }
                else if (m.IsNew && TimeProblem(m.DateCreated) != null)
                {
                    problem = TimeProblem(m.DateCreated);
                    column = colTime.Index;
                }
                else if (m.IsNew && string.IsNullOrEmpty(m.NewDefineID))
                {
                    problem = "Pick a reason.";
                    column = colReason.Index;
                }

                if (problem != null)
                {
                    row.Cells[column].ErrorText = problem;
                    dgvCash.CurrentCell = row.Cells[column];
                    return problem;
                }
            }
            if (moves.Any(m => m.IsNew) && RecordedByID == 0)
            {
                cboRecordedBy.Focus();
                return "Pick the employee the new entries are recorded under.";
            }
            return null;
        }

        #endregion

        private void UpdateShiftForm_KeyDown(object sender, KeyEventArgs e)
        {
            // Inside the cash list Enter / Escape finish or cancel the cell being edited, not the form.
            if (dgvCash.ContainsFocus && (e.KeyCode == Keys.Enter || (e.KeyCode == Keys.Escape && dgvCash.IsCurrentCellInEditMode)))
                return;
            if (e.KeyCode == Keys.Escape)
                BtnCancel_Click(sender, e);
            else if (e.KeyCode == Keys.Enter)
                BtnOK_Click(sender, e);
        }

        private void BtnOK_Click(object sender, EventArgs e)
        {
            // Finish the cell being edited; an invalid value keeps the form open on that cell.
            if (dgvCash.IsCurrentCellInEditMode && !dgvCash.EndEdit())
                return;
            string problem = CheckEntries();
            if (problem != null)
            {
                ShowCashError(problem);
                return;
            }
            DialogResult = DialogResult.OK;
            this.Close();
        }

        private void BtnCancel_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            this.Close();
        }
    }
}
