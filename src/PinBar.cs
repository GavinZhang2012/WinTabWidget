using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WinTabWidget
{
    // A row of pinned-app tiles (icon, name, "Alt+1"), plus a "Pin app" tile at the end.
    // Tiles wrap onto more rows when they don't fit; ask PreferredHeightFor(width) for the height needed.
    // Used by the widget (click opens the app) and by the settings window (click shows a menu).
    internal sealed class PinBar : Control
    {
        public List<PinnedApp> Pins = new List<PinnedApp>();
        public Color Accent = Color.FromArgb(124, 92, 255);
        public Color Fill = Ui.Panel2, HoverFill = Ui.Panel3;
        public bool ShowShortcuts = true;   // the dim "Alt+1" on each tile
        public string AddText = "Pin app";  // empty = no add tile

        public event Action<int, Point, MouseButtons> PinClicked; // index, where (for menus), which button
        public event EventHandler AddClicked;
        public event Action<int, int> PinMoved;            // dragged from one place to another

        private readonly float scale;
        private readonly Font nameFont, keyFont, iconFont;
        private readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Rectangle> tiles = new List<Rectangle>(); // pins, then the add tile
        private int hover = -1, pressed = -1, dropAt = -1;
        private Point pressPoint;
        private bool dragging;

        private int S(int px) { return (int)Math.Round(px * scale); }
        private int TileHeight { get { return S(40); } }
        private int Gap { get { return S(8); } }
        private int IconSize { get { return S(22); } }

        public PinBar(Font font, float scale)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false); // clicking a tile keeps typing in the search box
            this.scale = scale;
            nameFont = font;
            keyFont = new Font(font.FontFamily, font.Size * 0.85f);
            iconFont = new Font(Ui.IconFontName, font.Size * 1.2f);
        }

        // Call after changing Pins.
        public void Reload(bool reloadIcons)
        {
            if (reloadIcons) ClearIcons();
            Arrange(Width);
            Invalidate();
        }

        public int PreferredHeightFor(int width)
        {
            var r = Arrange(width);
            int bottom = 0;
            foreach (var t in r) bottom = Math.Max(bottom, t.Bottom);
            return bottom;
        }

        private int TileWidth(int i)
        {
            if (i >= Pins.Count)
                return S(12) + S(20) + S(6) + TextRenderer.MeasureText(AddText, nameFont).Width + S(12);
            int name = Math.Min(S(120), TextRenderer.MeasureText(Pins[i].Name, nameFont).Width);
            int key = ShowShortcuts && i < Settings.MaxPins ? S(8) + TextRenderer.MeasureText("Alt+" + (i + 1), keyFont).Width : 0;
            return S(10) + IconSize + S(8) + name + key + S(12);
        }

        // Places the tiles left to right, wrapping when a row is full. Returns (and keeps) their rectangles.
        private List<Rectangle> Arrange(int width)
        {
            tiles.Clear();
            int count = Pins.Count + (AddText.Length > 0 && Pins.Count < Settings.MaxPins ? 1 : 0);
            int x = 0, y = 0;
            for (int i = 0; i < count; i++)
            {
                int w = Math.Min(TileWidth(i), Math.Max(S(60), width));
                if (x > 0 && x + w > width) { x = 0; y += TileHeight + Gap; }
                tiles.Add(new Rectangle(x, y, w, TileHeight));
                x += w + Gap;
            }
            return new List<Rectangle>(tiles);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Arrange(Width);
        }

        private Bitmap IconOf(PinnedApp p)
        {
            Bitmap b;
            if (!icons.TryGetValue(p.Command, out b)) icons[p.Command] = b = Launcher.IconFor(p.Command, IconSize);
            return b;
        }

        public Rectangle TileBounds(int i) { return i >= 0 && i < tiles.Count ? tiles[i] : Rectangle.Empty; }

        // The tile's icon (for menu headings). Owned by the bar, so don't dispose it.
        public Bitmap IconAt(int i) { return i >= 0 && i < Pins.Count ? IconOf(Pins[i]) : null; }

        public void ClearIcons()
        {
            foreach (var b in icons.Values) if (b != null) b.Dispose();
            icons.Clear();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (tiles.Count == 0 && (Pins.Count > 0 || AddText.Length > 0)) Arrange(Width);

            for (int i = 0; i < tiles.Count; i++)
            {
                var r = tiles[i];
                bool isAdd = i >= Pins.Count;
                bool lit = (i == hover && !dragging) || (dragging && i == pressed);
                Color back = lit ? HoverFill : Fill;
                if (i == pressed && !dragging) back = Ui.Mix(Fill, Color.Black, 0.15f);
                using (var path = Ui.Rounded(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), S(10)))
                {
                    using (var brush = new SolidBrush(back)) g.FillPath(brush, path);
                    if (isAdd)
                        using (var pen = new Pen(Ui.Line) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, path);
                }

                if (isAdd)
                {
                    var iconBox = new Rectangle(r.X + S(12), r.Y, S(20), r.Height);
                    TextRenderer.DrawText(g, Ui.GlyphAdd, iconFont, iconBox, Ui.TextDim, back, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                    var textBox = new Rectangle(iconBox.Right + S(6), r.Y, r.Right - iconBox.Right - S(6), r.Height);
                    TextRenderer.DrawText(g, AddText, nameFont, textBox, Ui.TextDim, back, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    continue;
                }

                var p = Pins[i];
                var icon = IconOf(p);
                var iconRect = new Rectangle(r.X + S(10), r.Y + (r.Height - IconSize) / 2, IconSize, IconSize);
                if (icon != null) g.DrawImage(icon, iconRect);
                else
                {
                    bool web = p.Command.StartsWith("http", StringComparison.OrdinalIgnoreCase);
                    TextRenderer.DrawText(g, web ? Ui.GlyphGlobe : Ui.GlyphApp, iconFont, iconRect, Ui.TextDim, back,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                }

                int textX = iconRect.Right + S(8);
                int right = r.Right - S(12);
                if (ShowShortcuts && i < Settings.MaxPins)
                {
                    string key = "Alt+" + (i + 1);
                    int kw = TextRenderer.MeasureText(key, keyFont).Width;
                    TextRenderer.DrawText(g, key, keyFont, new Rectangle(right - kw, r.Y, kw, r.Height), Ui.TextDim, back,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.Right);
                    right -= kw + S(8);
                }
                TextRenderer.DrawText(g, p.Name, nameFont, new Rectangle(textX, r.Y, Math.Max(0, right - textX), r.Height), Ui.TextMain, back,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }

            // While dragging: an accent bar where the tile will land.
            if (dragging && dropAt >= 0 && dropAt <= Pins.Count && Pins.Count > 0)
            {
                Rectangle at = dropAt < Pins.Count ? tiles[dropAt] : tiles[Pins.Count - 1];
                int x = dropAt < Pins.Count ? at.X - Gap / 2 : at.Right + Gap / 2;
                using (var brush = new SolidBrush(Accent)) g.FillRectangle(brush, x - S(2), at.Y + S(4), S(3), at.Height - S(8));
            }
        }

        private int HitTest(Point p)
        {
            for (int i = 0; i < tiles.Count; i++) if (tiles[i].Contains(p)) return i;
            return -1;
        }

        // Where a dragged tile would be dropped: before which pin (Pins.Count = at the end).
        private int DropIndex(Point p)
        {
            int best = Pins.Count;
            for (int i = 0; i < Pins.Count; i++)
            {
                var r = tiles[i];
                if (p.Y < r.Top - Gap || p.Y > r.Bottom + Gap) continue;
                if (p.X < r.Left + r.Width / 2) { best = i; break; }
            }
            return best;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (pressed >= 0 && pressed < Pins.Count && e.Button == MouseButtons.Left)
            {
                var size = SystemInformation.DragSize;
                if (!dragging && (Math.Abs(e.X - pressPoint.X) >= size.Width || Math.Abs(e.Y - pressPoint.Y) >= size.Height))
                {
                    dragging = true;
                    Cursor = Cursors.SizeWE;
                }
                if (dragging)
                {
                    int d = DropIndex(e.Location);
                    if (d != dropAt) { dropAt = d; Invalidate(); }
                    return;
                }
            }
            int h = HitTest(e.Location);
            if (h != hover)
            {
                hover = h;
                Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (dragging) return;
            hover = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            pressed = HitTest(e.Location);
            pressPoint = e.Location;
            dragging = false;
            dropAt = -1;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int was = pressed, drop = dropAt;
            bool dragged = dragging;
            pressed = -1;
            dragging = false;
            dropAt = -1;
            Cursor = Cursors.Default;
            Invalidate();

            if (dragged)
            {
                // Dropping "before itself" or "after itself" changes nothing.
                int to = drop > was ? drop - 1 : drop;
                if (drop >= 0 && to != was && PinMoved != null) PinMoved(was, to);
                return;
            }
            int now = HitTest(e.Location);
            if (now < 0 || now != was) return;
            if (now >= Pins.Count) { if (e.Button == MouseButtons.Left && AddClicked != null) AddClicked(this, EventArgs.Empty); }
            else if (PinClicked != null && (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)) PinClicked(now, e.Location, e.Button);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ClearIcons();
                keyFont.Dispose();
                iconFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
