using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ThirdPartyTool
{
    public partial class WelcomeView : UserControl
    {
        public WelcomeView()
        {
            InitializeComponent();

            // Newest first. Add new releases at the top.
            timeline.SetReleases(new[]
            {
                new ReleaseNote("4.04", "12/17/2026",
                    "Close ticket: VOIDED and CANCELED tickets can be closed. Tickets already closed or in any other status are blocked, with the reason shown.",
                    "Close ticket: a closed ticket is no longer counted or shown on reports. Its payments are kept in the tool log."),
                new ReleaseNote("4.03", "12/09/2026",
                    "Apply token charge (Receipt › Apply Token Charge): move a token recharge onto the open ticket whose card payment was voided; the ticket finishes when fully paid.",
                    "Refund items: SVC fee, cash discount, service charges and settled card batches worked out like the POS.",
                    "Refund items on a card: untick \"Also refund the SVC fee\" to give back only price and tax.",
                    "Edit shift: change or add the shift's cash in / cash out entries."),
                new ReleaseNote("4.02", "12/02/2026",
                    "Close open tickets (Advanced › Close open tickets): close unpaid open tickets; tickets with a payment or card charge stay open.",
                    "Option to close dine-in tickets too and release their tables."),
                new ReleaseNote("2.00", "11/07/2025", "Update item type for tickets."),
                new ReleaseNote("1.03", "10/28/2025", "Close ticket by Ticket# (Receipt › Close Ticket)."),
                new ReleaseNote("1.00", "", "Adjust tip.", "Sync role for employee.", "Settle batch offline."),
            });
        }
    }

    public class ReleaseNote
    {
        public ReleaseNote(string version, string date, params string[] items)
        {
            Version = version;
            Date = date;
            Items = items;
        }

        public string Version { get; }
        public string Date { get; }
        public string[] Items { get; }
    }

    /// <summary>Vertical timeline of release notes, painted in one pass and scrollable.</summary>
    public class ReleaseTimeline : Panel
    {
        private static readonly Color Primary = Color.FromArgb(42, 108, 228);
        private static readonly Color PrimaryTint = Color.FromArgb(232, 240, 254);
        private static readonly Color LineColor = Color.FromArgb(224, 224, 224);
        private static readonly Color TitleColor = Color.FromArgb(33, 33, 33);
        private static readonly Color BodyColor = Color.FromArgb(66, 66, 66);
        private static readonly Color MutedColor = Color.FromArgb(117, 117, 117);
        private static readonly Font VersionFont = new Font("Roboto", 12F, FontStyle.Bold);
        private static readonly Font DateFont = new Font("Roboto", 9.75F);
        private static readonly Font ItemFont = new Font("Roboto", 10.5F);
        private static readonly Font BadgeFont = new Font("Roboto", 8F, FontStyle.Bold);

        private const int PadLeft = 24, PadTop = 24, PadRight = 24, PadBottom = 24;
        private const int DotX = PadLeft + 6;          // center of the timeline dot
        private const int TextX = PadLeft + 32;        // left edge of the entry text
        private const int TitleHeight = 24, ItemGap = 6, EntryGap = 28, CollapsedGap = 18, MaxTextWidth = 640;

        private const TextFormatFlags ItemFlags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top;

        private IList<ReleaseNote> releases = new ReleaseNote[0];
        // Only the latest release is open; older ones show their title and open on click.
        private bool[] expanded = new bool[0];
        // Clickable title rows of the older releases, in content coordinates (filled while painting).
        private readonly List<KeyValuePair<int, Rectangle>> toggleRows = new List<KeyValuePair<int, Rectangle>>();
        private int hoverRow = -1;

        public ReleaseTimeline()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        public void SetReleases(IList<ReleaseNote> notes)
        {
            releases = notes ?? new ReleaseNote[0];
            expanded = new bool[releases.Count];
            if (expanded.Length > 0)
                expanded[0] = true;
            UpdateScrollSize();
            Invalidate();
        }

        private bool IsOpen(int i)
        {
            return i < expanded.Length && expanded[i];
        }

        private int RowAt(Point client)
        {
            Point p = new Point(client.X - AutoScrollPosition.X, client.Y - AutoScrollPosition.Y);
            foreach (KeyValuePair<int, Rectangle> row in toggleRows)
                if (row.Value.Contains(p))
                    return row.Key;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int row = RowAt(e.Location);
            Cursor = row >= 0 ? Cursors.Hand : Cursors.Default;
            if (row != hoverRow)
            {
                hoverRow = row;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverRow >= 0)
            {
                hoverRow = -1;
                Invalidate();
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int row = RowAt(e.Location);
            if (e.Button != MouseButtons.Left || row < 0)
                return;
            expanded[row] = !expanded[row];
            UpdateScrollSize();
            Invalidate();
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            UpdateScrollSize();
        }

        protected override void OnScroll(ScrollEventArgs se)
        {
            base.OnScroll(se);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Invalidate();
        }

        private int TextWidth
        {
            get { return Math.Max(160, Math.Min(MaxTextWidth, ClientSize.Width - TextX - PadRight)); }
        }

        private int ItemHeight(Graphics g, string text, int width)
        {
            return TextRenderer.MeasureText(g, text, ItemFont, new Size(width, int.MaxValue), ItemFlags).Height;
        }

        private void UpdateScrollSize()
        {
            using (Graphics g = CreateGraphics())
            {
                int y = PadTop;
                int width = TextWidth - 14;
                int gap = 0;
                for (int i = 0; i < releases.Count; i++)
                {
                    if (!IsOpen(i))
                    {
                        y += TitleHeight + CollapsedGap;
                        gap = CollapsedGap;
                        continue;
                    }
                    y += TitleHeight + 8;
                    foreach (string item in releases[i].Items)
                        y += ItemHeight(g, item, width) + ItemGap;
                    y += EntryGap;
                    gap = EntryGap;
                }
                AutoScrollMinSize = new Size(0, y - gap + PadBottom);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);

            int width = TextWidth;
            int y = PadTop;
            List<int> dotYs = new List<int>();
            toggleRows.Clear();

            for (int i = 0; i < releases.Count; i++)
            {
                ReleaseNote note = releases[i];
                bool latest = i == 0;
                int titleTop = y;
                dotYs.Add(titleTop + TitleHeight / 2);

                string version = "Version " + note.Version;
                Size versionSize = TextRenderer.MeasureText(g, version, VersionFont);
                TextRenderer.DrawText(g, version, VersionFont, new Point(TextX, titleTop), TitleColor, TextFormatFlags.NoPrefix);
                int x = TextX + versionSize.Width + 4;

                if (latest)
                {
                    Size badgeSize = TextRenderer.MeasureText(g, "LATEST", BadgeFont);
                    Rectangle badge = new Rectangle(x, titleTop + 3, badgeSize.Width + 6, 18);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath path = RoundedRect(badge, 4))
                    using (SolidBrush brush = new SolidBrush(PrimaryTint))
                        g.FillPath(brush, path);
                    g.SmoothingMode = SmoothingMode.Default;
                    TextRenderer.DrawText(g, "LATEST", BadgeFont, badge, Primary, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    x = badge.Right + 8;
                }

                if (!string.IsNullOrEmpty(note.Date))
                {
                    Size dateSize = TextRenderer.MeasureText(g, note.Date, DateFont);
                    TextRenderer.DrawText(g, note.Date, DateFont, new Rectangle(x, titleTop, dateSize.Width, TitleHeight), MutedColor, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    x += dateSize.Width + 8;
                }

                bool open = IsOpen(i);
                if (!latest)
                {
                    // Older release: "▸ N changes" (closed) or "▾ Hide" (open); the whole title row toggles it.
                    string hint = open ? "Hide" : note.Items.Length + (note.Items.Length == 1 ? " change" : " changes");
                    Size hintSize = TextRenderer.MeasureText(g, hint, DateFont);
                    Color hintColor = hoverRow == i ? Primary : MutedColor;
                    DrawChevron(g, x + 5, titleTop + TitleHeight / 2, open, hintColor);
                    TextRenderer.DrawText(g, hint, DateFont, new Rectangle(x + 14, titleTop, hintSize.Width, TitleHeight), hintColor, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    int right = x + 14 + hintSize.Width;
                    toggleRows.Add(new KeyValuePair<int, Rectangle>(i, new Rectangle(DotX - 8, titleTop - 2, right - (DotX - 8) + 4, TitleHeight + 4)));
                }

                if (!open)
                {
                    y = titleTop + TitleHeight + CollapsedGap;
                    continue;
                }

                y = titleTop + TitleHeight + 8;
                foreach (string item in note.Items)
                {
                    int h = ItemHeight(g, item, width - 14);
                    using (SolidBrush bullet = new SolidBrush(MutedColor))
                        g.FillEllipse(bullet, TextX + 1, y + 8, 4, 4);
                    TextRenderer.DrawText(g, item, ItemFont, new Rectangle(TextX + 14, y, width - 14, h), BodyColor, ItemFlags);
                    y += h + ItemGap;
                }
                y += EntryGap;
            }

            // Timeline: a line through all dots, then the dots on top.
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (dotYs.Count > 1)
                using (Pen line = new Pen(LineColor, 2))
                    g.DrawLine(line, DotX, dotYs[0], DotX, dotYs[dotYs.Count - 1]);
            for (int i = 0; i < dotYs.Count; i++)
            {
                Rectangle dot = new Rectangle(DotX - 6, dotYs[i] - 6, 12, 12);
                using (SolidBrush fill = new SolidBrush(i == 0 ? Primary : Color.White))
                    g.FillEllipse(fill, dot);
                using (Pen ring = new Pen(i == 0 ? Primary : Color.FromArgb(189, 189, 189), 2))
                    g.DrawEllipse(ring, dot);
            }
        }

        private static void DrawChevron(Graphics g, int cx, int cy, bool down, Color color)
        {
            Point[] points = down
                ? new[] { new Point(cx - 4, cy - 2), new Point(cx, cy + 2), new Point(cx + 4, cy - 2) }
                : new[] { new Point(cx - 2, cy - 4), new Point(cx + 2, cy), new Point(cx - 2, cy + 4) };
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen pen = new Pen(color, 1.6f))
                g.DrawLines(pen, points);
            g.SmoothingMode = old;
        }

        private static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
