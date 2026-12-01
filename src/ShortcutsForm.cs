using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WinTabWidget
{
    // A cheat sheet of every shortcut, opened from the Settings window. Keys are drawn as little keycaps.
    internal sealed class ShortcutsForm : Form
    {
        // One line: the key combos that do it (any of them works) and what it does.
        private sealed class Line
        {
            public string[] Keys;
            public string Text;
            public Line(string text, params string[] keys) { Text = text; Keys = keys; }
        }

        private sealed class Group
        {
            public string Title;
            public Line[] Lines;
        }

        private static readonly Group[] Groups =
        {
            new Group { Title = "ANYWHERE", Lines = new[]
            {
                new Line("Open the widget (or what you picked in Settings). Press again to close it", "Win+Tab"),
                new Line("Open the normal Windows Task View", "Win+Shift+Tab"),
            }},
            new Group { Title = "IN THE WIDGET", Lines = new[]
            {
                new Line("Search: just start typing", "A–Z"),
                new Line("Pick the next / previous window (Tab and Shift+Tab work too)", "↓", "↑"),
                new Line("Switch to the picked window (or click it)", "Enter"),
                new Line("Close the picked window (or click its ×)", "Ctrl+W"),
                new Line("Open a pinned app", "Alt+1–9"),
                new Line("Hide the widget", "Esc"),
            }},
            new Group { Title = "WITH \"HOLD TO SWITCH\" ON", Lines = new[]
            {
                new Line("Hold Win and tap Tab to step down the list; let go of Win to switch", "Win+Tab"),
            }},
            new Group { Title = "VIRTUAL DESKTOPS (IN THE WIDGET)", Lines = new[]
            {
                new Line("Move the picked window to Desktop 1–9 (one past the last makes a new desktop)", "Ctrl+1–9"),
                new Line("Move the picked window one desktop left / right", "Ctrl+Shift+← →"),
                new Line("Make a new desktop without leaving this one", "Ctrl+N"),
                new Line("Move a window: drag it onto a desktop's group, or onto New desktop", "Drag"),
                new Line("Menu to move or close a window", "Right-click"),
                new Line("Rename a desktop: double-click its heading (or right-click it)", "Double-click"),
                new Line("Rename the picked window's desktop", "F2"),
            }},
            new Group { Title = "PINNED APPS", Lines = new[]
            {
                new Line("Reorder pinned apps", "Drag"),
                new Line("Open, move or unpin one", "Right-click"),
            }},
            new Group { Title = "IN SETTINGS", Lines = new[]
            {
                new Line("Save (in the pinned apps box: pin what you typed)", "Enter"),
                new Line("Cancel", "Esc"),
                new Line("Show this list", "F1"),
            }},
        };

        private readonly float scale;
        private readonly Font textFont = new Font("Segoe UI", 9.5f);
        private readonly Font keyFont = new Font("Segoe UI Semibold", 8.5f);
        private readonly Font titleFont = new Font("Segoe UI Semibold", 8.5f);
        private readonly Font orFont = new Font("Segoe UI", 8f);
        private readonly Color accent;

        private int S(int px) { return (int)Math.Round(px * scale); }
        // Two columns side by side, each with keys on the left and text on the right.
        private int KeyColumn { get { return S(185); } }
        private int Edge { get { return S(28); } }
        private int ColumnWidth { get { return S(500); } }
        private int ColumnGap { get { return S(44); } }
        private int ContentWidth { get { return ColumnWidth * 2 + ColumnGap; } }
        private const int FirstRightGroup = 3; // groups from here on go in the right column

        public ShortcutsForm(Color accent)
        {
            this.accent = accent;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            Text = "WinTab shortcuts";
            Icon = Ui.SmallLogo;
            BackColor = Ui.Bg;
            ForeColor = Ui.TextMain;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;
            DoubleBuffered = true;
            ClientSize = new Size(ContentWidth + Edge * 2, Draw(null) + Edge);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Ui.DarkTitleBar(Handle);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape || keyData == Keys.Enter || keyData == Keys.F1) { Close(); return true; }
            return base.ProcessDialogKey(keyData);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Draw(e.Graphics);
        }

        // Lays out (and, with a Graphics, draws) the sheet. Returns the bottom edge, used to size the window.
        private int Draw(Graphics g)
        {
            int top = S(20), y = top, bottom = 0;
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
            int colX = Edge;
            Graphics measure = g ?? CreateGraphics();
            try
            {
                for (int gi = 0; gi < Groups.Length; gi++)
                {
                    var group = Groups[gi];
                    if (gi == FirstRightGroup) { bottom = y; y = top; colX = Edge + ColumnWidth + ColumnGap; }
                    else if (gi > 0) y += S(14);
                    int textX = colX + KeyColumn;
                    int textW = ColumnWidth - KeyColumn;
                    if (g != null)
                    {
                        TextRenderer.DrawText(g, group.Title, titleFont, new Point(colX, y), accent, flags);
                        using (var pen = new Pen(Ui.Line))
                            g.DrawLine(pen, colX, y + titleFont.Height + S(6), colX + ColumnWidth, y + titleFont.Height + S(6));
                    }
                    y += titleFont.Height + S(14);

                    foreach (var line in group.Lines)
                    {
                        // Keys on the left (wrapping onto a second line if there are many), text on the right.
                        int keysBottom = DrawKeys(g, measure, line.Keys, colX, y, KeyColumn - S(14));
                        var size = TextRenderer.MeasureText(measure, line.Text, textFont, new Size(textW, 0), flags);
                        int keyH = KeyHeight;
                        int textTop = y + Math.Max(0, (keyH - textFont.Height) / 2);
                        if (g != null)
                            TextRenderer.DrawText(g, line.Text, textFont, new Rectangle(textX, textTop, textW, size.Height), Ui.TextMain, flags);
                        y = Math.Max(keysBottom, textTop + size.Height) + S(10);
                    }
                }
            }
            finally { if (g == null) measure.Dispose(); }
            // A faint line between the columns.
            if (g != null)
                using (var pen = new Pen(Ui.Line))
                    g.DrawLine(pen, Edge + ColumnWidth + ColumnGap / 2, top, Edge + ColumnWidth + ColumnGap / 2, Math.Max(bottom, y) - S(10));
            return Math.Max(bottom, y);
        }

        private int KeyHeight { get { return keyFont.Height + S(10); } }

        // Draws "Ctrl+Shift+←" as three keycaps, and several combos with a dim "or" between them.
        private int DrawKeys(Graphics g, Graphics measure, string[] combos, int x0, int y, int width)
        {
            int x = x0;
            int h = KeyHeight;
            int gap = S(5);
            for (int c = 0; c < combos.Length; c++)
            {
                var parts = SplitKeys(combos[c]);
                // Width of this whole combo, so it moves to the next line as one piece.
                int comboW = 0;
                foreach (var p in parts) comboW += CapWidth(measure, p) + gap;
                int orW = c > 0 ? TextRenderer.MeasureText(measure, "or", orFont).Width + gap * 2 : 0;
                if (x > x0 && x + orW + comboW > x0 + width) { x = x0; y += h + S(6); orW = 0; }
                else if (c > 0)
                {
                    if (g != null)
                        TextRenderer.DrawText(g, "or", orFont, new Rectangle(x + gap, y, orW - gap * 2, h), Ui.TextDim,
                            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                    x += orW;
                }
                for (int i = 0; i < parts.Count; i++)
                {
                    int w = CapWidth(measure, parts[i]);
                    if (g != null) DrawCap(g, parts[i], new Rectangle(x, y, w, h));
                    x += w;
                    if (i < parts.Count - 1)
                    {
                        // A small "+" between keys of the same combo.
                        if (g != null)
                            TextRenderer.DrawText(g, "+", orFont, new Rectangle(x, y, gap * 3, h), Ui.TextDim,
                                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                        x += gap * 3;
                    }
                }
            }
            return y + h;
        }

        // "Ctrl+Shift+←" → Ctrl, Shift, ←. "Alt+1–9" → Alt, 1–9.
        private static List<string> SplitKeys(string combo)
        {
            return new List<string>(combo.Split('+'));
        }

        private bool IsMouse(string key) { return key == "Drag" || key == "Right-click" || key == "Double-click"; }

        private int CapWidth(Graphics measure, string key)
        {
            int text = TextRenderer.MeasureText(measure, key, keyFont, Size.Empty, TextFormatFlags.NoPadding).Width;
            return Math.Max(KeyHeight, text + S(18));
        }

        private void DrawCap(Graphics g, string key, Rectangle r)
        {
            bool mouse = IsMouse(key);
            // A keycap: lighter top, darker "edge" along the bottom. Mouse actions get a flat, outlined pill instead.
            using (var path = Ui.Rounded(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), S(6)))
            {
                if (mouse)
                {
                    using (var pen = new Pen(Ui.Panel3)) g.DrawPath(pen, path);
                }
                else
                {
                    using (var edge = new SolidBrush(Color.FromArgb(30, 30, 38))) g.FillPath(edge, path);
                    using (var top = Ui.Rounded(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1 - S(2)), S(6)))
                    using (var b = new SolidBrush(Ui.Panel3))
                        g.FillPath(b, top);
                }
            }
            TextRenderer.DrawText(g, key, keyFont, new Rectangle(r.X, r.Y, r.Width, r.Height - (mouse ? 0 : S(2))),
                mouse ? Ui.TextDim : Ui.TextMain, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { textFont.Dispose(); keyFont.Dispose(); titleFont.Dispose(); orFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
