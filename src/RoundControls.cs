using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace WinTabWidget
{
    internal static class Ui
    {
        // Windows 11 has "Segoe Fluent Icons"; Windows 10 has "Segoe MDL2 Assets" with the same symbols.
        public static readonly string IconFontName = PickIconFont();

        // Symbol codes in the icon font
        public const string GlyphTaskView = "", GlyphDesktop = "", GlyphClose = "", GlyphSettings = "", GlyphSearch = "";

        public const string GlyphAdd = "", GlyphCheck = "", GlyphFolder = "", GlyphApps = "";

        public const string GlyphEdit = "", GlyphUndo = "";
        public const string GlyphPin ="", GlyphGlobe = "", GlyphApp = "";

        // Colours shared by the widget and the settings window.
        public static readonly Color Bg = Color.FromArgb(28, 28, 34);
        public static readonly Color Panel2 = Color.FromArgb(42, 42, 52);
        public static readonly Color Panel3 = Color.FromArgb(56, 56, 68);
        public static readonly Color Line = Color.FromArgb(50, 50, 60);
        public static readonly Color TextMain = Color.FromArgb(240, 240, 245);
        public static readonly Color TextDim = Color.FromArgb(150, 150, 165);

        // The app logo (packed into the exe by build.ps1) at the size asked for, e.g. 16 for a title bar.
        // Windows picks the closest size drawn in the .ico file.
        public static Icon Logo(int size)
        {
            using (var s = typeof(Ui).Assembly.GetManifestResourceStream("WinTabWidget.logo.ico"))
            {
                if (s == null) return SystemIcons.Application; // built without the logo
                return new Icon(s, size, size);
            }
        }

        // Title bars and the tray use the small icon size (16 px, or 24 at 150% scaling).
        public static Icon SmallLogo { get { return smallLogo ?? (smallLogo = Logo(SystemInformation.SmallIconSize.Width)); } }
        private static Icon smallLogo;

        // Dark title bar on Windows 10 20H1+ / 11.
        public static void DarkTitleBar(IntPtr hWnd)
        {
            int on = 1;
            NativeMethods.DwmSetWindowAttribute(hWnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref on, 4);
        }

        private static string PickIconFont()
        {
            using (var fonts = new InstalledFontCollection())
            {
                foreach (var f in fonts.Families)
                    if (f.Name == "Segoe Fluent Icons") return f.Name;
            }
            return "Segoe MDL2 Assets";
        }

        // A rectangle with round corners. radius = height / 2 makes a pill.
        public static GraphicsPath Rounded(Rectangle r, int radius)
        {
            int d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
    }

    // A pill-shaped button with an icon, like the buttons in Windows 11 quick settings.
    internal sealed class RoundButton : Control
    {
        public Color Fill = Color.FromArgb(48, 48, 58);
        public Color HoverFill = Color.FromArgb(64, 64, 78);
        public Color PressFill = Color.FromArgb(38, 38, 46);
        public Color TextColor = Color.FromArgb(240, 240, 245);
        public Color HoverTextColor = Color.Empty; // empty = same as TextColor
        public Color HighlightFill = Color.FromArgb(124, 92, 255);

        // Lit up in HighlightFill, e.g. while something is dragged over it.
        private bool highlighted;
        public bool Highlighted
        {
            get { return highlighted; }
            set { if (highlighted != value) { highlighted = value; Invalidate(); } }
        }

        private readonly string glyph;
        private readonly Font iconFont;
        private readonly float scale;
        private bool hover, pressed;

        public RoundButton(string glyph, string text, Font font, float scale)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false); // clicking it keeps typing in the search box
            this.glyph = glyph;
            this.scale = scale;
            Text = text;
            Font = font;
            TabStop = false;
            Cursor = Cursors.Hand;
            iconFont = new Font(Ui.IconFontName, font.SizeInPoints + 1f);

            Size = new Size(NaturalWidth, S(34));
        }

        private int S(int px) { return (int)Math.Round(px * scale); }

        private int GlyphPart { get { return string.IsNullOrEmpty(glyph) ? 0 : S(18) + S(8); } }
        private int TextWidth { get { return TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width + S(2); } }

        // Width that just fits the icon and text with padding.
        public int NaturalWidth { get { return S(18) + GlyphPart + TextWidth + S(18); } }

        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            bool on = Enabled;
            Color fill = !on ? Fill : highlighted ? HighlightFill : pressed ? PressFill : hover ? HoverFill : Fill;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Ui.Rounded(r, r.Height / 2))
            {
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                using (var pen = new Pen(Color.FromArgb(pressed ? 14 : 30, 255, 255, 255))) g.DrawPath(pen, path);
            }

            Color fg = highlighted ? Color.White : hover && on && !HoverTextColor.IsEmpty ? HoverTextColor : TextColor;
            if (pressed) fg = Color.FromArgb(200, fg);
            if (!on) fg = Ui.Mix(TextColor, fill, 0.6f);

            // Icon + text sit together in the middle, however wide the button is.
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            int textW = Math.Min(TextWidth, Width - S(16) - GlyphPart);
            int x = Math.Max(S(8), (Width - GlyphPart - textW) / 2);
            if (GlyphPart > 0)
            {
                TextRenderer.DrawText(g, glyph, iconFont, new Rectangle(x, 0, S(18), Height), fg, fill, flags | TextFormatFlags.HorizontalCenter);
                x += GlyphPart;
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x - S(8), Height), fg, fill,
                flags | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) iconFont.Dispose();
            base.Dispose(disposing);
        }
    }

    // A ListBox that can be told to ignore its own mouse-drag handling. While you drag a window
    // somewhere, the normal ListBox would keep moving the selection to whatever row is under the mouse.
    internal sealed class DragListBox : ListBox
    {
        public bool Dragging;

        protected override void WndProc(ref Message m)
        {
            if (Dragging && m.Msg == 0x0200 /* WM_MOUSEMOVE */)
            {
                long lp = m.LParam.ToInt64();
                OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, (short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF), 0));
                return;
            }
            if (Dragging && m.Msg == 0x0113 /* WM_TIMER: its auto-scroll would move the selection too */) return;
            base.WndProc(ref m);
        }
    }

    // A panel drawn as a rounded box (used behind the search box).
    internal sealed class RoundPanel : Panel
    {
        public Color Fill = Color.FromArgb(42, 42, 52);
        public Color Border = Color.Empty; // empty = no outline
        public int Radius = -1;             // -1 = pill

        public RoundPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Ui.Rounded(r, Radius < 0 ? r.Height / 2 : Radius))
            {
                using (var brush = new SolidBrush(Fill)) g.FillPath(brush, path);
                if (!Border.IsEmpty)
                    using (var pen = new Pen(Border, 1.5f)) g.DrawPath(pen, path);
            }
        }
    }

    // Lays its controls out in one row, all the same width, with an even gap between them.
    internal sealed class SpreadPanel : Panel
    {
        public int Gap = 10;

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            var r = DisplayRectangle; // inside the padding
            int n = 0;
            foreach (Control c in Controls) if (c.Visible) n++;
            if (n == 0) return;
            int w = (r.Width - Gap * (n - 1)) / n;
            int x = r.Left, i = 0;
            foreach (Control c in Controls)
            {
                if (!c.Visible) continue;
                i++;
                c.SetBounds(x, r.Top, i == n ? r.Right - x : w, r.Height); // the last one takes the rounding leftovers
                x += w + Gap;
            }
        }
    }

    // A Windows 11 style on/off switch.
    internal sealed class ToggleSwitch : Control
    {
        public Color Accent = Color.FromArgb(124, 92, 255);
        private bool on, hover;

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return on; }
            set
            {
                if (on == value) return;
                on = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        public ToggleSwitch(float scale)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            Size = new Size((int)Math.Round(40 * scale), (int)Math.Round(20 * scale));
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { if (Enabled) Checked = !Checked; base.OnClick(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) { Checked = !Checked; e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            Color track = on ? (hover ? Ui.Mix(Accent, Color.White, 0.12f) : Accent) : (hover ? Ui.Panel3 : Ui.Panel2);
            if (!Enabled) track = on ? Ui.Mix(Accent, Ui.Bg, 0.6f) : Ui.Panel2;
            using (var path = Ui.Rounded(r, r.Height / 2))
            {
                using (var b = new SolidBrush(track)) g.FillPath(b, path);
                if (!on)
                    using (var p = new Pen(Enabled ? Ui.TextDim : Ui.Panel3, 1.2f)) g.DrawPath(p, path);
                if (Focused)
                    using (var p = new Pen(Color.FromArgb(160, 255, 255, 255), 1f)) g.DrawPath(p, path);
            }
            int knob = r.Height - (int)(r.Height * (on ? 0.4f : 0.5f));
            int kx = on ? r.Right - (r.Height + knob) / 2 : r.Left + (r.Height - knob) / 2;
            int ky = r.Top + (r.Height - knob) / 2;
            Color k = on ? Color.White : (Enabled ? Ui.TextDim : Ui.Panel3);
            using (var b = new SolidBrush(k)) g.FillEllipse(b, kx, ky, knob, knob);
        }
    }

    // A flat slider in the accent colour.
    internal sealed class FlatSlider : Control
    {
        public Color Accent = Color.FromArgb(124, 92, 255);
        public int Minimum = 0, Maximum = 100;
        private int value;
        private bool dragging, hover;

        public event EventHandler ValueChanged;

        public int Value
        {
            get { return value; }
            set
            {
                int v = Math.Max(Minimum, Math.Min(Maximum, value));
                if (v == this.value) return;
                this.value = v;
                Invalidate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        public FlatSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
        }

        private int Knob { get { return Height * 3 / 5; } }

        private void SetFromMouse(int x)
        {
            int left = Knob / 2, width = Math.Max(1, Width - Knob);
            Value = Minimum + (int)Math.Round((x - left) * (double)(Maximum - Minimum) / width);
        }

        protected override void OnMouseDown(MouseEventArgs e) { if (Enabled && e.Button == MouseButtons.Left) { dragging = true; Focus(); SetFromMouse(e.X); } base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (dragging) SetFromMouse(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; base.OnMouseUp(e); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Value -= 1;
            if (e.KeyCode == Keys.Right) Value += 1;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int knob = Knob, track = Math.Max(2, Height / 7);
            int left = knob / 2, width = Width - knob;
            int cy = Height / 2;
            int kx = left + (int)Math.Round((value - Minimum) * (double)width / Math.Max(1, Maximum - Minimum));
            Color accent = Enabled ? Accent : Ui.Mix(Accent, Ui.Bg, 0.6f);
            using (var path = Ui.Rounded(new Rectangle(left, cy - track / 2, width, track), track / 2))
            using (var b = new SolidBrush(Ui.Panel3)) g.FillPath(b, path);
            using (var path = Ui.Rounded(new Rectangle(left, cy - track / 2, Math.Max(track, kx - left), track), track / 2))
            using (var b = new SolidBrush(accent)) g.FillPath(b, path);
            using (var b = new SolidBrush(Ui.Panel2)) g.FillEllipse(b, kx - knob / 2, cy - knob / 2, knob, knob);
            int dot = (int)(knob * (hover || dragging ? 0.6f : 0.45f));
            using (var b = new SolidBrush(accent)) g.FillEllipse(b, kx - dot / 2, cy - dot / 2, dot, dot);
            if (Focused)
                using (var p = new Pen(Color.FromArgb(160, 255, 255, 255))) g.DrawEllipse(p, kx - knob / 2, cy - knob / 2, knob, knob);
        }
    }

    // A round colour dot to click on. Shows a tick when it's the chosen colour.
    internal sealed class Swatch : Control
    {
        public Color Colour { get; set; }
        public bool Selected { get; set; }
        private bool hover;

        public Swatch(Color c, int size)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Colour = c;
            Size = new Size(size, size);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int ring = Math.Max(2, Width / 12);
            if (Selected || hover)
                using (var p = new Pen(Selected ? Color.White : Ui.TextDim, ring)) g.DrawEllipse(p, ring / 2f, ring / 2f, Width - ring - 1, Height - ring - 1);
            int pad = ring * 2;
            using (var b = new SolidBrush(Colour)) g.FillEllipse(b, pad, pad, Width - pad * 2 - 1, Height - pad * 2 - 1);
            if (Selected)
            {
                Color tick = Colour.GetBrightness() > 0.65f ? Color.Black : Color.White;
                using (var f = new Font(Ui.IconFontName, Height * 0.4f, GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g, Ui.GlyphCheck, f, ClientRectangle, tick, Colour,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    // A dark drop-down: a rounded box showing the choice, which opens a menu of all the choices.
    // (The normal ComboBox draws a bright white arrow button that can't be recoloured.)
    internal sealed class DarkDropDown : Control
    {
        public Color Accent = Color.FromArgb(124, 92, 255);
        public readonly List<string> Items = new List<string>();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly Font iconFont;
        private readonly float scale;
        private int selected = -1;
        private bool hover;

        public event EventHandler SelectedIndexChanged;

        public DarkDropDown(Font font, float scale)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            this.scale = scale;
            Font = font;
            iconFont = new Font(Ui.IconFontName, font.SizeInPoints - 1f);
            Cursor = Cursors.Hand;
            Height = (int)Math.Round(36 * scale);
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (value == selected) return;
                selected = value;
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        private void Open()
        {
            if (!Enabled) return;
            MenuStyle.Apply(menu, Accent, scale);
            menu.Font = Font;
            menu.Items.Clear();
            for (int i = 0; i < Items.Count; i++)
            {
                int index = i;
                // The chosen one gets a tick; the rest an empty space so the text lines up.
                MenuStyle.Item(menu, i == selected ? "" : " ", Items[i], delegate { SelectedIndex = index; });
            }
            menu.MinimumSize = new Size(Width, 0);
            menu.Show(this, new Point(0, Height + (int)Math.Round(4 * scale)));
        }

        protected override void OnClick(EventArgs e) { Focus(); Open(); base.OnClick(e); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || (e.Alt && e.KeyCode == Keys.Down)) Open();
            else if (e.KeyCode == Keys.Down && selected < Items.Count - 1) SelectedIndex = selected + 1;
            else if (e.KeyCode == Keys.Up && selected > 0) SelectedIndex = selected - 1;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = hover && Enabled ? Ui.Panel3 : Ui.Panel2;
            using (var path = Ui.Rounded(r, (int)Math.Round(8 * scale)))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(Focused ? Accent : Color.FromArgb(30, 255, 255, 255), Focused ? 1.5f : 1f)) g.DrawPath(p, path);
            }
            int pad = (int)Math.Round(12 * scale), arrow = (int)Math.Round(22 * scale);
            Color fg = Enabled ? Ui.TextMain : Ui.TextDim;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            if (selected >= 0 && selected < Items.Count)
                TextRenderer.DrawText(g, Items[selected], Font, new Rectangle(pad, 0, Width - pad * 2 - arrow, Height), fg, fill, flags);
            TextRenderer.DrawText(g, "", iconFont, new Rectangle(Width - pad - arrow, 0, arrow, Height), Ui.TextDim, fill,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { iconFont.Dispose(); menu.Dispose(); }
            base.Dispose(disposing);
        }
    }

    // Dark colours for right-click menus.
    internal sealed class DarkMenuColors : ProfessionalColorTable
    {
        private readonly Color accent;
        public DarkMenuColors(Color accent) { this.accent = accent; UseSystemColors = false; }
        public override Color ToolStripDropDownBackground { get { return Ui.Panel2; } }
        public override Color ImageMarginGradientBegin { get { return Ui.Panel2; } }
        public override Color ImageMarginGradientMiddle { get { return Ui.Panel2; } }
        public override Color ImageMarginGradientEnd { get { return Ui.Panel2; } }
        public override Color MenuBorder { get { return Ui.Panel3; } }
        public override Color MenuItemBorder { get { return accent; } }
        public override Color MenuItemSelected { get { return accent; } }
        public override Color MenuItemSelectedGradientBegin { get { return accent; } }
        public override Color MenuItemSelectedGradientEnd { get { return accent; } }
        public override Color SeparatorDark { get { return Ui.Panel3; } }
        public override Color SeparatorLight { get { return Ui.Panel3; } }
        public override Color CheckBackground { get { return Ui.Panel3; } }
        public override Color CheckSelectedBackground { get { return Ui.Mix(accent, Color.White, 0.2f); } }
        public override Color CheckPressedBackground { get { return accent; } }
    }

    // Windows 11 style menus: rounded window, roomy rows with an icon each, a soft rounded highlight
    // instead of a hard accent bar, a thin inset line between groups, and red for "remove" items.
    internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public static readonly Color Danger = Color.FromArgb(255, 110, 100);
        private readonly Color accent;

        public DarkMenuRenderer(Color accent) : base(new DarkMenuColors(accent)) { RoundedEdges = false; this.accent = accent; }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(Ui.Panel2)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        // Windows draws the rounded border itself (see MenuStyle.Apply).
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled || Equals(e.Item.Tag, "heading")) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int inset = Math.Max(3, e.Item.Height / 9);
            // The item can be wider than what's visible, so measure against the menu itself.
            int visible = Math.Min(e.Item.Width, e.ToolStrip.ClientSize.Width - e.Item.Bounds.X * 2);
            var r = new Rectangle(inset, 1, visible - inset * 2 - 1, e.Item.Height - 3);
            bool danger = Equals(e.Item.Tag, "danger");
            var fill = danger ? Color.FromArgb(72, 40, 44) : Ui.Panel3;
            using (var path = Ui.Rounded(r, inset + 2))
            using (var b = new SolidBrush(fill))
                g.FillPath(b, path);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (e.Item is ToolStripLabel || Equals(e.Item.Tag, "heading")) e.TextColor = Ui.TextDim; // headings
            else if (!e.Item.Enabled) e.TextColor = Color.FromArgb(95, 95, 108);
            else if (Equals(e.Item.Tag, "danger")) e.TextColor = Danger;
            else if (e.Item is ToolStripMenuItem && e.Text == ((ToolStripMenuItem)e.Item).ShortcutKeyDisplayString) e.TextColor = Ui.TextDim; // "Ctrl+2"
            else e.TextColor = Ui.TextMain;
            if (e.Item is ToolStripMenuItem)
            {
                // Centre the text on the row so it lines up with the icon.
                var t = e.TextRectangle;
                e.TextRectangle = new Rectangle(t.X, 0, t.Width, e.Item.Height);
                e.TextFormat = (e.TextFormat & ~(TextFormatFlags.Top | TextFormatFlags.Bottom)) | TextFormatFlags.VerticalCenter;
            }
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            int inset = e.Item.Height;
            using (var pen = new Pen(Ui.Line)) e.Graphics.DrawLine(pen, inset, y, e.Item.Width - inset, y);
        }

        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if (e.Image == null) return;
            // Dim the icon of a disabled item instead of the default grey wash.
            if (!e.Item.Enabled)
            {
                using (var attrs = new System.Drawing.Imaging.ImageAttributes())
                {
                    var m = new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.35f };
                    attrs.SetColorMatrix(m);
                    var r = e.ImageRectangle;
                    e.Graphics.DrawImage(e.Image, r, 0, 0, e.Image.Width, e.Image.Height, GraphicsUnit.Pixel, attrs);
                }
                return;
            }
            base.OnRenderItemImage(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Ui.TextMain;
            base.OnRenderArrow(e);
        }
    }

    // Builds and styles menus so they all look the same.
    internal static class MenuStyle
    {
        // Call once per menu, before adding items.
        public static void Apply(ContextMenuStrip menu, Color accent, float scale)
        {
            menu.Renderer = new DarkMenuRenderer(accent);
            menu.Font = new Font("Segoe UI", 9.5f);
            menu.ShowImageMargin = true;
            menu.ShowCheckMargin = false;
            menu.DropShadowEnabled = false; // Windows adds its own soft shadow to the rounded window
            menu.ImageScalingSize = new Size((int)(16 * scale), (int)(16 * scale));
            menu.Padding = new Padding(0, (int)(5 * scale), 0, (int)(5 * scale));
            menu.Opened -= RoundCorners;
            menu.Opened += RoundCorners;
            menu.Tag = scale;
        }

        private static void RoundCorners(object sender, EventArgs e)
        {
            var menu = (ToolStripDropDown)sender;
            int round = 2; // DWMWCP_ROUND
            NativeMethods.DwmSetWindowAttribute(menu.Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);
            int border = ColorTranslator.ToWin32(Ui.Panel3);
            NativeMethods.DwmSetWindowAttribute(menu.Handle, 34 /* DWMWA_BORDER_COLOR */, ref border, 4);
        }

        private static float ScaleOf(ContextMenuStrip menu) { return menu.Tag is float ? (float)menu.Tag : 1f; }

        // A row with an icon from the Windows icon font. danger = shown in red (Remove, Unpin).
        public static ToolStripMenuItem Item(ContextMenuStrip menu, string glyph, string text, EventHandler click, bool enabled = true, bool danger = false)
        {
            float s = ScaleOf(menu);
            var item = new ToolStripMenuItem(text, glyph != null ? Glyph(glyph, danger ? DarkMenuRenderer.Danger : Ui.TextMain, s) : null, click)
            {
                Enabled = enabled,
                Tag = danger ? "danger" : null,
                Padding = new Padding((int)(4 * s), (int)(7 * s), (int)(14 * s), (int)(7 * s)),
            };
            menu.Items.Add(item);
            return item;
        }

        // A dim heading at the top, optionally with a picture (e.g. the app's icon).
        public static void Heading(ContextMenuStrip menu, string text, Image image)
        {
            // A menu row (so its icon sits in the same column as the others) that doesn't light up or act.
            float s = ScaleOf(menu);
            var heading = new ToolStripMenuItem(text, image)
            {
                Font = new Font("Segoe UI Semibold", 9f),
                Tag = "heading",
                Padding = new Padding((int)(4 * s), (int)(3 * s), (int)(14 * s), (int)(3 * s)),
            };
            menu.Items.Add(heading);
        }

        public static void Line(ContextMenuStrip menu)
        {
            menu.Items.Add(new ToolStripSeparator { AutoSize = false, Height = (int)(9 * ScaleOf(menu)) });
        }

        private static readonly Dictionary<string, Bitmap> glyphs = new Dictionary<string, Bitmap>();

        // Draws an icon-font symbol into a small picture for a menu row.
        public static Bitmap Glyph(string glyph, Color colour, float scale)
        {
            int size = (int)(16 * scale);
            string key = glyph + colour.ToArgb() + "_" + size;
            Bitmap bmp;
            if (glyphs.TryGetValue(key, out bmp)) return bmp;
            bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            using (var font = new Font(Ui.IconFontName, size * 0.72f, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(colour))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.DrawString(glyph, font, brush, new RectangleF(0, 0, size, size), fmt);
            }
            glyphs[key] = bmp;
            return bmp;
        }
    }
}
