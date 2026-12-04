using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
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
        private static readonly Color FrameBorder = Color.FromArgb(224, 224, 224);
        private static readonly Color GridLine = Color.FromArgb(238, 238, 238);
        private static readonly Color InputBorder = Color.FromArgb(206, 206, 206);
        private static readonly Color BoxBorder = Color.FromArgb(189, 189, 189);

        private const int ContentLeft = 24, ContentWidth = 772, RowHeight = 40, HeaderHeight = 34, MaxVisibleRows = 6;
        /// <summary>Text inset of every cell: an input box sits 4-5 px inside the cell, its text (and the editor) inside the box.</summary>
        private static readonly Padding CellPadding = new Padding(10, 6, 10, 6);
        private static readonly Padding PickPadding = new Padding(10, 6, 26, 6);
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
        private readonly PickerBox pickRecordedBy = new PickerBox();
        private readonly Panel pnlCashFrame = new Panel();
        private readonly DataGridView dgvCash = new DataGridView();
        private ContextMenuStrip choiceMenu;
        private int hoverRemoveRow = -1;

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
            pickRecordedBy.Font = new Font("Roboto", 9.75F);
            pickRecordedBy.Size = new Size(300, 36);
            pickRecordedBy.OpenChoices += (s, e) => ShowRecordedByChoices();

            // Time and type are locked per cell (saved entries), not per column: a column's ReadOnly would lock the
            // cells of a new entry too.
            colTime.HeaderText = "Time";
            colTime.Width = 138;
            colType.HeaderText = "Type";
            colType.Width = 104;
            colReason.HeaderText = "Reason";
            colReason.Width = 144;
            colReason.DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing;
            colReason.FlatStyle = FlatStyle.Flat;
            colReason.DefaultCellStyle.Padding = PickPadding;
            colAmount.HeaderText = "Amount";
            colAmount.Width = 100;
            colAmount.ValueType = typeof(decimal);
            colAmount.DefaultCellStyle.Format = "c2";
            colAmount.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            colAmount.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
            colComment.HeaderText = "Note";
            colComment.Width = 110;
            colComment.MaxInputLength = 200;   // DropPayout.Comment nvarchar(200)
            colRecipient.HeaderText = "Recipient";
            colRecipient.Width = 110;
            colRecipient.MaxInputLength = 50;  // DropPayout.Recipient nvarchar(50)
            colRemove.HeaderText = "";
            colRemove.ReadOnly = true;
            colRemove.Width = 34;
            foreach (DataGridViewColumn c in new DataGridViewColumn[] { colTime, colType, colReason, colAmount, colComment, colRecipient, colRemove })
                c.SortMode = DataGridViewColumnSortMode.NotSortable;

            dgvCash.AllowUserToAddRows = false;
            dgvCash.AllowUserToDeleteRows = false;
            dgvCash.AllowUserToResizeColumns = false;
            dgvCash.AllowUserToResizeRows = false;
            dgvCash.AutoGenerateColumns = false;
            dgvCash.BackgroundColor = Color.White;
            dgvCash.BorderStyle = BorderStyle.None;
            dgvCash.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            dgvCash.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            dgvCash.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            dgvCash.ColumnHeadersHeight = HeaderHeight;
            dgvCash.EnableHeadersVisualStyles = false;
            dgvCash.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                Alignment = DataGridViewContentAlignment.MiddleLeft,
                BackColor = HeaderBack,
                ForeColor = LabelText,
                SelectionBackColor = HeaderBack,
                SelectionForeColor = LabelText,
                Font = new Font("Roboto", 9F, FontStyle.Bold),
                Padding = CellPadding,
            };
            dgvCash.DefaultCellStyle = new DataGridViewCellStyle
            {
                Alignment = DataGridViewContentAlignment.MiddleLeft,
                BackColor = Color.White,
                ForeColor = Ink,
                // The current cell shows by its blue box, not by a selection colour.
                SelectionBackColor = Color.White,
                SelectionForeColor = Ink,
                Font = new Font("Roboto", 9.75F),
                Padding = CellPadding,
                WrapMode = DataGridViewTriState.False,
            };
            dgvCash.GridColor = GridLine;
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
            dgvCash.CellPainting += DgvCash_CellPainting;
            dgvCash.CellClick += DgvCash_CellClick;
            dgvCash.CellValueChanged += DgvCash_CellValueChanged;
            // Type and reason are picked from a list (see ShowCellChoices), never typed into a drop-down editor.
            dgvCash.CellBeginEdit += (s, e) => { if (dgvCash.Rows[e.RowIndex].Cells[e.ColumnIndex] is DataGridViewComboBoxCell) e.Cancel = true; };
            dgvCash.KeyDown += DgvCash_KeyDown;
            dgvCash.CellMouseEnter += (s, e) => SetRemoveHover(e.RowIndex >= 0 && e.ColumnIndex == colRemove.Index && IsNewRow(e.RowIndex) ? e.RowIndex : -1);
            dgvCash.CellMouseLeave += (s, e) => SetRemoveHover(-1);
            dgvCash.CurrentCellChanged += (s, e) => dgvCash.Invalidate();
            dgvCash.Enter += (s, e) => dgvCash.Invalidate();
            dgvCash.Leave += (s, e) => dgvCash.Invalidate();
            dgvCash.DataError += (s, e) => { e.ThrowException = false; };
            dgvCash.EditingControlShowing += DgvCash_EditingControlShowing;

            // A light 1 px frame around the list (the grid's own FixedSingle border is black).
            pnlCashFrame.BackColor = FrameBorder;
            pnlCashFrame.Padding = new Padding(1);
            dgvCash.Dock = DockStyle.Fill;
            pnlCashFrame.Controls.Add(dgvCash);

            panel1.Controls.Add(lblCashTitle);
            panel1.Controls.Add(lnkAdd);
            panel1.Controls.Add(lblCashHint);
            panel1.Controls.Add(lblNoCash);
            panel1.Controls.Add(lblCashError);
            panel1.Controls.Add(lblRecordedBy);
            panel1.Controls.Add(pickRecordedBy);
            panel1.Controls.Add(pnlCashFrame);
        }

        private bool IsNewRow(int rowIndex)
        {
            return rowIndex >= 0 && rowIndex < dgvCash.Rows.Count && (dgvCash.Rows[rowIndex].Tag as CashMoveEdit)?.IsNew == true;
        }

        private void SetRemoveHover(int rowIndex)
        {
            if (hoverRemoveRow == rowIndex)
                return;
            int old = hoverRemoveRow;
            hoverRemoveRow = rowIndex;
            dgvCash.Cursor = rowIndex >= 0 ? Cursors.Hand : Cursors.Default;
            if (old >= 0 && old < dgvCash.Rows.Count) dgvCash.InvalidateCell(colRemove.Index, old);
            if (rowIndex >= 0) dgvCash.InvalidateCell(colRemove.Index, rowIndex);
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
            employeeChoices = list;
            SetRecordedBy(list.FirstOrDefault(e => e.Id == defaultEmployeeID) ?? list[0]);
        }

        private List<EmployeeChoice> employeeChoices = new List<EmployeeChoice> { new EmployeeChoice { Id = 0, Text = "Pick an employee" } };
        private int recordedByID;

        private int RecordedByID
        {
            get { return recordedByID; }
        }

        private void SetRecordedBy(EmployeeChoice choice)
        {
            recordedByID = choice.Id;
            pickRecordedBy.Text = choice.Text;
            pickRecordedBy.IsPlaceholder = choice.Id == 0;
            ShowCashError("");
        }

        private void ShowRecordedByChoices()
        {
            ShowChoices(pickRecordedBy, new Rectangle(Point.Empty, pickRecordedBy.Size),
                employeeChoices.Where(e => e.Id != 0).Select(e => Tuple.Create(e.Text, e.Id == recordedByID, (Action)(() => SetRecordedBy(e)))));
        }

        /// <summary>
        /// Lists the choices under <paramref name="area"/> (in <paramref name="owner"/>'s coordinates); a click on one runs it.
        /// Used for the type and reason of an entry and for the employee, so they all look and work alike.
        /// </summary>
        private void ShowChoices(Control owner, Rectangle area, IEnumerable<Tuple<string, bool, Action>> choices)
        {
            choiceMenu?.Dispose();
            choiceMenu = new ContextMenuStrip
            {
                Font = new Font("Roboto", 9.75F),
                ShowImageMargin = false,
                ShowCheckMargin = true,
                MinimumSize = new Size(area.Width, 0),
            };
            foreach (Tuple<string, bool, Action> c in choices)
            {
                // "&&": a "&" in a name is shown, not taken as a mnemonic.
                ToolStripMenuItem item = new ToolStripMenuItem(c.Item1.Replace("&", "&&")) { Checked = c.Item2, Padding = new Padding(0, 3, 0, 3) };
                Action pick = c.Item3;
                item.Click += (s, e) => pick();
                choiceMenu.Items.Add(item);
            }
            if (choiceMenu.Items.Count > 0)
                choiceMenu.Show(owner, new Point(area.Left, area.Bottom + 2));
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
            row.Cells[colTime.Index].ReadOnly = true;   // type and time stay as entered on the POS
            row.Cells[colType.Index].ReadOnly = true;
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
            typeCell.Style.Padding = PickPadding;
            typeCell.Items.AddRange(types.Cast<object>().ToArray());
            row.Cells[colType.Index] = typeCell;
            typeCell.Value = types[0];
            typeCell.ReadOnly = types.Count < 2;

            ApplyNewEntryType(row, m);
            row.Cells[colAmount.Index].Value = null;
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
            if (e.RowIndex < 0 || e.ColumnIndex < 0)
                return;
            DataGridViewRow row = dgvCash.Rows[e.RowIndex];
            if (e.ColumnIndex != colRemove.Index)
            {
                if (row.Cells[e.ColumnIndex] is DataGridViewComboBoxCell)
                    ShowCellChoices(row.Cells[e.ColumnIndex]);
                return;
            }
            if (!(row.Tag is CashMoveEdit m) || !m.IsNew)
                return;
            dgvCash.CancelEdit();
            dgvCash.CurrentCell = null;
            moves.Remove(m);
            dgvCash.Rows.Remove(row);
            hoverRemoveRow = -1;
            dgvCash.Cursor = Cursors.Default;
            ShowCashError("");
            ArrangeLayout();
        }

        /// <summary>Space, F4 or Alt+Down on a type / reason cell lists its choices, as a click does.</summary>
        private void DgvCash_KeyDown(object sender, KeyEventArgs e)
        {
            if (dgvCash.CurrentCell is DataGridViewComboBoxCell cell
                && (e.KeyCode == Keys.Space || e.KeyCode == Keys.F4 || (e.Alt && e.KeyCode == Keys.Down)))
            {
                ShowCellChoices(cell);
                e.Handled = true;
            }
        }

        /// <summary>The type (new entry) or reason choices of a cell, listed under it; a pick goes straight into the cell.</summary>
        private void ShowCellChoices(DataGridViewCell cell)
        {
            if (!IsInputCell(cell))
                return;
            Rectangle area = InputBox(dgvCash.GetCellDisplayRectangle(cell.ColumnIndex, cell.RowIndex, false));
            List<Tuple<string, bool, Action>> choices = new List<Tuple<string, bool, Action>>();
            DataGridViewComboBoxCell combo = (DataGridViewComboBoxCell)cell;
            if (combo.DataSource is List<ReasonChoice> reasons)
            {
                foreach (ReasonChoice r in reasons)
                    choices.Add(Tuple.Create(r.Text, string.Equals(Convert.ToString(combo.Value), r.Id, StringComparison.Ordinal), (Action)(() => PickCellValue(combo, r.Id))));
            }
            else
            {
                foreach (object item in combo.Items)
                    choices.Add(Tuple.Create(Convert.ToString(item), Equals(combo.Value, item), (Action)(() => PickCellValue(combo, item))));
            }
            ShowChoices(dgvCash, area, choices);
        }

        private void PickCellValue(DataGridViewComboBoxCell cell, object value)
        {
            if (cell.DataGridView == null)
                return; // the row was removed while the list was open
            cell.Value = value;
            cell.ErrorText = "";
            ShowCashError("");
            dgvCash.InvalidateRow(cell.RowIndex);
        }

        /// <summary>A cell the user can change: drawn as an input box.</summary>
        private bool IsInputCell(DataGridViewCell cell)
        {
            return cell != null && cell.RowIndex >= 0 && cell.ColumnIndex != colRemove.Index && !cell.ReadOnly
                && dgvCash.Rows[cell.RowIndex].Tag is CashMoveEdit;
        }

        /// <summary>The input box inside a cell (cell bounds less 4 px around, the grid line kept clear).</summary>
        private static Rectangle InputBox(Rectangle cell)
        {
            return new Rectangle(cell.X + 4, cell.Y + 5, cell.Width - 9, cell.Height - 11);
        }

        private static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void DrawBox(Graphics g, Rectangle box, Color fill, Color border, int radius)
        {
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = RoundedRect(box, radius))
            using (SolidBrush b = new SolidBrush(fill))
            using (Pen p = new Pen(border))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            g.SmoothingMode = old;
        }

        private static void DrawChevron(Graphics g, int right, int centerY, Color color)
        {
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen p = new Pen(color, 1.6f))
                g.DrawLines(p, new[] { new Point(right - 14, centerY - 2), new Point(right - 10, centerY + 2), new Point(right - 6, centerY - 2) });
            g.SmoothingMode = old;
        }

        private bool CellChanged(DataGridViewRow row, CashMoveEdit m, int column)
        {
            if (m.IsNew)
                return false;
            ReadRow(row, m);
            return (column == colAmount.Index && m.AmountChanged)
                || (column == colReason.Index && m.ReasonChanged)
                || (column == colComment.Index && m.CommentChanged)
                || (column == colRecipient.Index && m.RecipientChanged);
        }

        private void DgvCash_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.ColumnIndex < 0)
                return;
            if (e.RowIndex < 0)
            {
                // Header: a line under it, like the lines between the rows.
                e.Paint(e.CellBounds, DataGridViewPaintParts.All & ~DataGridViewPaintParts.Focus);
                using (Pen p = new Pen(FrameBorder))
                    e.Graphics.DrawLine(p, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);
                e.Handled = true;
                return;
            }

            DataGridViewRow row = dgvCash.Rows[e.RowIndex];
            DataGridViewCell cell = row.Cells[e.ColumnIndex];
            CashMoveEdit m = row.Tag as CashMoveEdit;
            e.Paint(e.CellBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.Border);

            if (e.ColumnIndex == colRemove.Index)
            {
                if (m?.IsNew == true)
                {
                    bool hover = e.RowIndex == hoverRemoveRow;
                    int cx = e.CellBounds.Left + e.CellBounds.Width / 2 - 2, cy = e.CellBounds.Top + e.CellBounds.Height / 2;
                    SmoothingMode old = e.Graphics.SmoothingMode;
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    if (hover)
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(253, 236, 236)))
                            e.Graphics.FillEllipse(b, cx - 11, cy - 11, 22, 22);
                    using (Pen p = new Pen(hover ? CashOutText : Muted, 1.6f))
                    {
                        e.Graphics.DrawLine(p, cx - 4, cy - 4, cx + 4, cy + 4);
                        e.Graphics.DrawLine(p, cx + 4, cy - 4, cx - 4, cy + 4);
                    }
                    e.Graphics.SmoothingMode = old;
                }
                e.Handled = true;
                return;
            }

            if (m != null && IsInputCell(cell))
            {
                Rectangle box = InputBox(e.CellBounds);
                bool current = dgvCash.CurrentCell == cell && dgvCash.ContainsFocus;
                bool changed = CellChanged(row, m, e.ColumnIndex);
                DrawBox(e.Graphics, box, changed ? ChangedBack : Color.White, current ? Primary : changed ? Color.FromArgb(240, 200, 120) : InputBorder, 4);
                if (cell is DataGridViewComboBoxCell)
                    DrawChevron(e.Graphics, box.Right, box.Top + box.Height / 2, current ? Primary : Muted);
            }
            e.Paint(e.CellBounds, DataGridViewPaintParts.ContentForeground | DataGridViewPaintParts.ErrorIcon);
            e.Handled = true;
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

            lblCashTitle.Location = new Point(ContentLeft, 168);
            lnkAdd.Visible = NewEntryTypes().Count > 0;
            lnkAdd.Location = new Point(ContentLeft + ContentWidth - lnkAdd.PreferredWidth, 168);
            lblCashHint.SetBounds(ContentLeft, 190, ContentWidth, 18);

            int top = 216, bottom;
            bool any = moves.Count > 0;
            pnlCashFrame.Visible = any;
            lblNoCash.Visible = !any;
            if (any)
            {
                int visible = Math.Min(moves.Count, MaxVisibleRows);
                pnlCashFrame.SetBounds(ContentLeft, top, ContentWidth, HeaderHeight + RowHeight * visible + 2);
                int others = colTime.Width + colType.Width + colReason.Width + colAmount.Width + colRecipient.Width + colRemove.Width;
                // The note takes what is left, leaving room for the scroll bar when not every row fits.
                colComment.Width = Math.Max(60, ContentWidth - 2 - others - (moves.Count > MaxVisibleRows ? SystemInformation.VerticalScrollBarWidth : 0));
                bottom = pnlCashFrame.Bottom;
            }
            else
            {
                lblNoCash.SetBounds(ContentLeft, top, ContentWidth, 24);
                bottom = lblNoCash.Bottom;
            }

            bool anyNew = moves.Any(m => m.IsNew);
            lblRecordedBy.Visible = anyNew;
            pickRecordedBy.Visible = anyNew;
            if (anyNew)
            {
                pickRecordedBy.Location = new Point(ContentLeft + lblRecordedBy.PreferredWidth + 12, bottom + 14);
                lblRecordedBy.Location = new Point(ContentLeft, pickRecordedBy.Top + (pickRecordedBy.Height - lblRecordedBy.PreferredHeight) / 2);
                bottom = pickRecordedBy.Bottom;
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
            // The editor fills the cell less its padding, i.e. the inside of the input box CellPainting draws (blue,
            // as the current cell) around it: white, so box and editor read as one field.
            e.CellStyle.BackColor = Color.White;
            e.CellStyle.SelectionBackColor = Color.White;
            e.CellStyle.Font = dgvCash.DefaultCellStyle.Font;
            if (e.Control is TextBox text)
            {
                text.BorderStyle = BorderStyle.None;
                text.BackColor = Color.White;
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
            }
            else if (row.Cells[e.ColumnIndex].ReadOnly && e.ColumnIndex != colReason.Index && e.ColumnIndex != colRemove.Index)
            {
                e.CellStyle.ForeColor = LockedText;
            }

            // New entries are tinted green; a changed value of a saved entry is bold (its box is drawn yellow).
            e.CellStyle.BackColor = m.IsNew ? NewBack : Color.White;
            if (m.IsNew && e.ColumnIndex == colReason.Index && row.Cells[e.ColumnIndex].Value == null)
            {
                e.Value = "Pick a reason";
                e.CellStyle.ForeColor = Muted;
                e.FormattingApplied = true;
            }
            else if (CellChanged(row, m, e.ColumnIndex))
            {
                e.CellStyle.Font = changedFont;
            }
            e.CellStyle.SelectionBackColor = e.CellStyle.BackColor;
            e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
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
                pickRecordedBy.Focus();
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

        /// <summary>
        /// A drop-down drawn like the dialog's amount boxes (rounded, grey border, blue when focused): the picked text and
        /// a chevron. A click, Space, F4 or Alt+Down raises <see cref="OpenChoices"/>; the form lists the choices.
        /// </summary>
        private sealed class PickerBox : Control
        {
            public event EventHandler OpenChoices;
            private bool isPlaceholder;

            public PickerBox()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                    | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                TabStop = true;
                Cursor = Cursors.Hand;
                BackColor = Color.White;
            }

            /// <summary>The text is a prompt ("Pick an employee"), shown grey.</summary>
            public bool IsPlaceholder
            {
                get { return isPlaceholder; }
                set { isPlaceholder = value; Invalidate(); }
            }

            protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left)
                    return;
                Focus();
                OpenChoices?.Invoke(this, EventArgs.Empty);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.F4 || (e.Alt && e.KeyCode == Keys.Down))
                {
                    OpenChoices?.Invoke(this, EventArgs.Empty);
                    e.Handled = true;
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Parent?.BackColor ?? Color.White);
                Rectangle box = new Rectangle(0, 0, Width - 1, Height - 1);
                DrawBox(e.Graphics, box, Color.White, Focused ? Primary : BoxBorder, 5);
                TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(12, 0, Width - 40, Height), isPlaceholder ? Muted : Ink,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                DrawChevron(e.Graphics, Width - 8, Height / 2, Focused ? Primary : Muted);
            }
        }
    }
}
