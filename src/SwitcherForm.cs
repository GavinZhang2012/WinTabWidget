using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WinTabWidget
{
    // The widget that pops up on Win+Tab: a searchable list of open windows, grouped by virtual desktop.
    // Drag a window onto another desktop's group (or onto "New desktop") to move it there.
    internal sealed class SwitcherForm : Form
    {
        private static readonly Color Bg = Ui.Bg;
        private static readonly Color Panel2 = Ui.Panel2;
        private static readonly Color TextMain = Ui.TextMain;
        private static readonly Color TextDim = Ui.TextDim;

        private const string HintText = "Enter switch  ·  Ctrl+W close  ·  Drag onto a desktop or Ctrl+1–9 to move  ·  Ctrl+N new desktop  ·  Esc hide";
        private readonly Label hint = new Label();
        private readonly Timer flashTimer = new Timer { Interval = 4000 };
        private readonly ContextMenuStrip moveMenu = new ContextMenuStrip();

        private readonly Settings settings;
        private readonly TextBox search = new TextBox();
        private readonly DragListBox list = new DragListBox();
        private readonly Label clock = new Label();
        private readonly Label count = new Label();
        private readonly Timer clockTimer = new Timer();
        private readonly Font titleFont = new Font("Segoe UI", 10.5f);
        private readonly Font smallFont = new Font("Segoe UI", 8.5f);
        private readonly Font headerFont = new Font("Segoe UI Semibold", 9f);
        private readonly Font buttonFont = new Font("Segoe UI", 9f);
        private readonly Font crossFont = new Font(Ui.IconFontName, 9f);
        private RoundButton newDesktopButton;
        private readonly ContextMenuStrip desktopMenu = new ContextMenuStrip();

        // Renaming a desktop: a small box that sits on top of its heading.
        private readonly RoundPanel renamePanel = new RoundPanel { Radius = 8, Visible = false };
        private readonly TextBox renameBox = new TextBox();
        private DesktopInfo renaming; // null when not renaming
        private const string RenameHint = "Type a name  ·  Enter save  ·  Esc cancel  ·  Leave it empty for the normal name";
        private readonly PinBar pinBar;
        private readonly Panel pinPanel = new Panel();
        private readonly ContextMenuStrip pinMenu = new ContextMenuStrip();

        // One line in the list: a desktop heading, a window, or the "no windows" line of an empty desktop.
        private sealed class Row
        {
            public DesktopInfo Desktop; // the group it belongs to (null when Windows won't list desktops)
            public WindowInfo Window;   // null for headings and empty lines
            public bool Empty;
            public bool IsHeader { get { return Window == null && !Empty; } }
        }

        private List<WindowInfo> all = new List<WindowInfo>();
        private List<DesktopInfo> desktops; // null if Windows won't say
        private readonly List<Row> rows = new List<Row>();
        private int lastWindowRow = -1;
        private bool fixingSelection;

        // Dragging a window to another desktop
        private WindowInfo dragWindow;   // the window being dragged (set on mouse down)
        private Point dragStart;
        private Guid dropTarget;         // desktop under the mouse, Guid.Empty for none
        private bool dropOnNew;          // over the New desktop button

        // Open/close animation: fade in + slide up, fade out + slide down.
        private readonly Timer anim = new Timer { Interval = 15 };
        private DateTime animStart;
        private int animMs;
        private bool closing;
        private double targetOpacity = 1;
        private Point restLocation;
        private const int OpenMs = 180, CloseMs = 130, SlidePx = 28;
        private const int BoxWidth = 820, BoxHeight = 600; // size of the small (not full-screen) box

        // True while the widget is up and not on its way out.
        public bool IsOpen { get { return open && !closing; } }
        private bool open; // on screen (while hidden it's parked off-screen, see Park)

        private DateTime shownAt;
        private int regrabs; // how many times focus was taken back since opening
        private DateTime winReleasedAt;

        // TrayApp calls this when the Win key is let go (Start can try to open at that moment).
        public void NoteWinReleased() { winReleasedAt = DateTime.UtcNow; }

        public bool OpenedWithWinHeld { get; private set; }
        public event EventHandler SettingsRequested;
        public event EventHandler PinRequested;                 // the "Pin app" tile: TrayApp shows the app list
        public event Action<string, string> PinLaunchFailed;   // app name, what went wrong

        private readonly float scale = 1f; // 1.5 on a 150% display

        // Scales a size in pixels to match the display scaling.
        private int S(int px) { return (int)Math.Round(px * scale); }

        public SwitcherForm(Settings settings)
        {
            this.settings = settings;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;

            Text = "WinTab Widget";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = Bg;
            ForeColor = TextMain;
            Size = new Size(S(BoxWidth), S(BoxHeight));
            Padding = new Padding(1);

            // Header: title, window count, clock
            var header = new Panel { Dock = DockStyle.Top, Height = S(54), Padding = new Padding(S(18), S(12), S(18), 0) };
            var title = new Label
            {
                Text = "WinTab", Dock = DockStyle.Left, AutoSize = true,
                Font = new Font("Segoe UI Semibold", 15f), ForeColor = TextMain,
            };
            int logoSize = S(28);
            var logo = new PictureBox
            {
                Dock = DockStyle.Left, Width = logoSize + S(10), SizeMode = PictureBoxSizeMode.Normal,
                Padding = new Padding(0, S(3), S(10), 0),
            };
            using (var ico = Ui.Logo(logoSize)) logo.Image = ico.ToBitmap();
            count.Dock = DockStyle.Left; count.AutoSize = true; count.ForeColor = TextDim;
            count.Font = smallFont; count.Padding = new Padding(S(8), S(10), 0, 0);
            clock.Dock = DockStyle.Right; clock.AutoSize = true; clock.ForeColor = TextDim;
            clock.Font = new Font("Segoe UI", 13f);
            header.Controls.Add(count);
            header.Controls.Add(title);
            header.Controls.Add(logo);
            header.Controls.Add(clock);

            // Search box
            var searchPanel = new Panel { Dock = DockStyle.Top, Height = search.PreferredHeight + S(30), Padding = new Padding(S(16), S(6), S(16), S(6)) };
            var searchInner = new RoundPanel { Dock = DockStyle.Fill, BackColor = Bg, Fill = Panel2, Padding = new Padding(S(14), S(9), S(18), S(4)) };
            var searchIcon = new Label
            {
                Text = Ui.GlyphSearch, Dock = DockStyle.Left, Width = S(28), BackColor = Panel2, ForeColor = TextDim,
                Font = new Font(Ui.IconFontName, 10f), TextAlign = ContentAlignment.TopLeft,
            };
            search.Dock = DockStyle.Fill;
            search.BorderStyle = BorderStyle.None;
            search.BackColor = Panel2;
            search.ForeColor = TextMain;
            search.Font = titleFont;
            search.TextChanged += delegate { ApplyFilter(0); };
            search.GotFocus += delegate { searchInner.Border = settings.Accent; searchInner.Invalidate(); };
            search.LostFocus += delegate { searchInner.Border = Color.Empty; searchInner.Invalidate(); };
            searchInner.Controls.Add(search);
            searchInner.Controls.Add(searchIcon);
            searchPanel.Controls.Add(searchInner);

            // Window list, grouped by desktop
            list.Dock = DockStyle.Fill;
            list.BorderStyle = BorderStyle.None;
            list.BackColor = Bg;
            list.DrawMode = DrawMode.OwnerDrawVariable;
            list.IntegralHeight = false;
            list.HandleCreated += delegate { NativeMethods.SetWindowTheme(list.Handle, "DarkMode_Explorer", null); }; // dark scrollbar
            list.MeasureItem += MeasureRow;
            list.DrawItem += DrawItem;
            list.SelectedIndexChanged += delegate { KeepSelectionOnWindows(); };
            list.MouseDown += ListMouseDown;
            list.MouseMove += ListMouseMove;
            list.MouseUp += ListMouseUp;
            list.MouseClick += delegate (object s, MouseEventArgs e)
            {
                // The ListBox reports the click *before* the mouse-up, so a click that ends a drag
                // arrives while Dragging is still true. Ignore it; ListMouseUp does the drop.
                if (list.Dragging || e.Button != MouseButtons.Left) return;
                int i = list.IndexFromPoint(e.Location);
                if (i < 0 || i >= rows.Count || rows[i].Window == null) return;
                if (CloseRect(list.GetItemRectangle(i)).Contains(e.Location)) CloseWindow(rows[i].Window); // the ×
                else SwitchToSelected();
            };
            list.MouseLeave += delegate { SetHover(-1, false); };
            list.MouseDoubleClick += delegate (object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                int i = list.IndexFromPoint(e.Location);
                if (i >= 0 && i < rows.Count && rows[i].IsHeader && rows[i].Desktop != null) StartRename(rows[i].Desktop);
            };
            list.MouseWheel += delegate { if (renaming != null) FinishRename(true); }; // the box doesn't scroll with the list

            renameBox.BorderStyle = BorderStyle.None;
            renameBox.BackColor = Panel2;
            renameBox.ForeColor = TextMain;
            renameBox.Font = titleFont;
            renameBox.MaxLength = VirtualDesktops.MaxNameLength;
            renameBox.Dock = DockStyle.Fill;
            renameBox.LostFocus += delegate
            {
                // Clicking somewhere else saves, like renaming a file in Explorer.
                BeginInvoke((Action)delegate { if (renaming != null && !renameBox.Focused) FinishRename(true); });
            };
            renamePanel.Fill = Panel2;
            renamePanel.BackColor = Bg;
            renamePanel.Padding = new Padding(S(10), S(6), S(10), S(2));
            renamePanel.Controls.Add(renameBox);
            list.Controls.Add(renamePanel);
            closeWatch.Tick += delegate { WatchClosing(); };
            var listPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(S(8), S(4), S(8), S(4)) };
            listPanel.Controls.Add(list);

            // Pinned apps: a row of tiles under the search box. Click or Alt+1–9 opens one.
            pinBar = new PinBar(buttonFont, scale) { Dock = DockStyle.Fill, BackColor = Bg, Accent = settings.Accent, Pins = settings.Pins };
            pinBar.PinClicked += delegate (int i, Point at, MouseButtons button)
            {
                if (button == MouseButtons.Right) ShowPinMenu(i, at);
                else LaunchPin(i);
            };
            pinBar.AddClicked += delegate { HideWidget(); if (PinRequested != null) PinRequested(this, EventArgs.Empty); };
            pinBar.PinMoved += delegate (int from, int to) { MovePin(from, to); };
            pinPanel.Dock = DockStyle.Top;
            pinPanel.Padding = new Padding(S(16), S(2), S(16), S(8));
            pinPanel.Controls.Add(pinBar);
            pinPanel.Resize += delegate { SizePins(); };

            // Quick buttons, all the same width and spread evenly across the bottom
            var buttons = new SpreadPanel { Dock = DockStyle.Bottom, Height = S(58), Padding = new Padding(S(16), S(10), S(16), S(14)), Gap = S(10) };
            buttons.Controls.Add(MakeButton(Ui.GlyphTaskView, "Task View", delegate { HideWidget(); NativeMethods.SendWinCombo(NativeMethods.VK_TAB); }));
            newDesktopButton = MakeButton(Ui.GlyphAdd, "New desktop", delegate { NewDesktop(); });
            buttons.Controls.Add(newDesktopButton);
            buttons.Controls.Add(MakeButton(Ui.GlyphSettings, "Settings", delegate
            {
                HideWidget();
                if (SettingsRequested != null) SettingsRequested(this, EventArgs.Empty);
            }));

            hint.Dock = DockStyle.Bottom;
            hint.Height = S(26);
            hint.ForeColor = TextDim;
            hint.Font = smallFont;
            hint.TextAlign = ContentAlignment.MiddleCenter;
            hint.Text = HintText;
            flashTimer.Tick += delegate { flashTimer.Stop(); hint.Text = HintText; hint.ForeColor = TextDim; };

            moveMenu.Font = buttonFont;
            moveMenu.ShowImageMargin = false;
            moveMenu.ShowCheckMargin = true;
            moveMenu.Closed += delegate { if (IsOpen) search.Focus(); };
            pinMenu.Closed += delegate { if (IsOpen) search.Focus(); };
            desktopMenu.Font = buttonFont;
            desktopMenu.Closed += delegate { if (IsOpen && renaming == null) search.Focus(); };

            // Docking order: the control added last is placed first.
            Controls.Add(listPanel);
            Controls.Add(pinPanel);
            Controls.Add(searchPanel);
            Controls.Add(header);
            Controls.Add(buttons);
            Controls.Add(hint);

            clockTimer.Interval = 1000;
            clockTimer.Tick += delegate { UpdateClock(); };
            anim.Tick += delegate { AnimStep(); };
            DoubleBuffered = true;
        }

        // Do the slow first-time work at startup instead of on the first Win+Tab:
        // create every control's window and load the window list (and icons) once.
        public void Prewarm()
        {
            CreateHandles(this);
            LoadWindows();
            ApplyFilter(0);
            PlaceOnScreen(Screen.PrimaryScreen);

            // Draw the whole widget once into a hidden picture, so all the drawing code is ready.
            try
            {
                using (var bmp = new Bitmap(Width, Height))
                    DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
            }
            catch (Exception) { }

            // Show it once, invisible and off-screen, so opening never has to wait for Show().
            Park();
            Show();
        }

        private static void CreateHandles(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                IntPtr unused = c.Handle;
                CreateHandles(c);
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW; // never in Alt+Tab or the taskbar, even while parked
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2; // Windows 11 rounded corners (ignored on Windows 10)
            NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);
        }

        private RoundButton MakeButton(string glyph, string text, EventHandler onClick)
        {
            var b = new RoundButton(glyph, text, buttonFont, scale) { TextColor = TextMain };
            b.Click += onClick;
            return b;
        }

        // Called on Win+Tab. If the widget is already open, Win+Tab closes it again.
        // (With "Hold to switch" on and Win still held since opening, it moves down the list instead.)
        public void ShowOrCycle(bool backwards, bool winHeld)
        {
            if (IsOpen)
            {
                bool holdCycling = settings.HoldToSwitch && OpenedWithWinHeld && winReleasedAt < shownAt && NativeMethods.IsWinDown();
                if (holdCycling) Step(backwards ? -1 : 1);
                else HideWidget();
                return;
            }

            // Pressed again while the close animation runs: open it fresh.
            anim.Stop();
            closing = false;

            OpenedWithWinHeld = winHeld;
            // Stop just under 100%: at exactly 100% Windows rebuilds the window, which flickers.
            targetOpacity = Math.Min(settings.OpacityPercent / 100.0, 0.996);
            Opacity = 0; // invisible until it's fully drawn
            clock.Visible = settings.ShowClock;
            flashTimer.Stop();
            hint.Text = HintText;
            hint.ForeColor = TextDim;
            EndDrag();
            hoverRow = -1;
            LoadWindows();
            search.Text = "";
            ApplyFilter(1); // 1 = the window you used before this one

            PlaceOnScreen(Screen.FromPoint(Cursor.Position));
            RefreshPins(false);
            SetSlide(1);

            UpdateClock();
            clockTimer.Start();
            shownAt = DateTime.UtcNow;
            regrabs = 0;
            open = true;
            if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
            if (!Visible) Show(); // normally it's already shown, just parked off-screen
            Activate();
            NativeMethods.ForceForeground(Handle);
            search.Focus();
            // Draw only what changed (list, count, clock, search box) right now, while still
            // see-through. The rest is still drawn from last time, because the window was only parked.
            UpdateChanged(this);
            StartAnim(OpenMs);
        }

        // Paints any control waiting to be redrawn; controls that haven't changed cost nothing.
        private static void UpdateChanged(Control c)
        {
            c.Update();
            foreach (Control child in c.Controls) UpdateChanged(child);
        }

        public void HideWidget()
        {
            if (!open || closing) return;
            if (renaming != null) FinishRename(true);
            EndDrag();
            clockTimer.Stop();
            closing = true;
            StartAnim(CloseMs);
        }

        private void StartAnim(int ms)
        {
            animMs = ms;
            animStart = DateTime.MinValue; // the clock starts on the first frame, so a slow first draw doesn't skip frames
            anim.Start();
        }

        private void AnimStep()
        {
            if (animStart == DateTime.MinValue) animStart = DateTime.UtcNow;
            double p = Math.Min(1.0, (DateTime.UtcNow - animStart).TotalMilliseconds / animMs);
            if (!closing)
            {
                double e = 1 - Math.Pow(1 - p, 3); // ease out: fast start, soft landing
                Opacity = targetOpacity * e;
                SetSlide(1 - e);
            }
            else
            {
                double e = p * p; // ease in: speeds up as it leaves
                Opacity = targetOpacity * (1 - e);
                SetSlide(e * 0.6);
            }

            if (p < 1) return;
            anim.Stop();
            // Finish the fade-in at the real opacity. Setting 100% through WinForms would rebuild
            // the window (flicker), so at 100% ask Windows directly.
            if (!closing && settings.OpacityPercent >= 100)
                NativeMethods.SetLayeredWindowAttributes(Handle, 0, 255, NativeMethods.LWA_ALPHA);
            if (closing)
            {
                Park();
                closing = false;
                open = false;
            }
        }

        // Instead of hiding, the widget waits off-screen and invisible. Showing a full-screen
        // window from hidden takes Windows over 100 ms; moving it back on-screen is almost free.
        private void Park()
        {
            Opacity = 0;
            var screens = SystemInformation.VirtualScreen; // all monitors together
            Location = new Point(screens.Left - Width - S(200), screens.Top);
        }

        // Shown windows don't steal focus by themselves; ShowOrCycle takes focus on purpose.
        protected override bool ShowWithoutActivation { get { return true; } }

        // 0 = in place, 1 = pushed SlidePx down. Only the small box slides: moving a
        // full-screen window makes Windows redraw it every frame (about 80 ms each), so
        // full screen just fades, which stays smooth.
        private void SetSlide(double amount)
        {
            if (settings.FullScreen) amount = 0;
            int off = (int)Math.Round(S(SlidePx) * amount);
            var loc = new Point(restLocation.X, restLocation.Y + off);
            if (Location != loc) Location = loc;
        }

        // Full screen: cover the whole monitor (taskbar too) and keep the content in a centred column.
        // Otherwise: a small box in the middle of the screen.
        private void PlaceOnScreen(Screen screen)
        {
            int corners;
            if (settings.FullScreen)
            {
                Bounds = screen.Bounds;
                restLocation = screen.Bounds.Location;
                int column = Math.Min(screen.Bounds.Width - S(48), S(1000));
                int side = (Width - column) / 2;
                int vertical = Math.Max(S(24), Height / 10);
                Padding = new Padding(side, vertical, side, vertical);
                corners = 1; // square corners
            }
            else
            {
                Padding = new Padding(1);
                Size = new Size(S(BoxWidth), S(BoxHeight));
                var area = screen.WorkingArea;
                restLocation = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
                Location = restLocation;
                corners = 2; // Windows 11 rounded corners
            }
            NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corners, 4);
        }

        // True for the hidden Windows shell parts (Search, Start, Action Center) that sometimes grab focus.
        private static bool IsShellHost(IntPtr hWnd)
        {
            uint pid;
            NativeMethods.GetWindowThreadProcessId(hWnd, out pid);
            try
            {
                string name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
                return name == "SearchHost" || name == "SearchApp" || name == "StartMenuExperienceHost" || name == "ShellExperienceHost";
            }
            catch (Exception) { return false; }
        }

        // ---- The list ----

        private void LoadWindows()
        {
            all = WindowList.Get(Handle, settings.AllDesktops, out desktops);

            // Windows reuses icon numbers once an app closes, so a cached picture could end up showing
            // the wrong app's icon. Keep only the pictures for icons that are in use right now.
            var inUse = new HashSet<IntPtr>();
            foreach (var w in all) if (w.Icon != null) inUse.Add(w.Icon.Handle);
            var stale = new List<IntPtr>();
            foreach (var key in iconPictures.Keys) if (!inUse.Contains(key)) stale.Add(key);
            foreach (var key in stale) { iconPictures[key].Dispose(); iconPictures.Remove(key); }
        }

        private bool Matches(WindowInfo w, DesktopInfo d, string q)
        {
            return q.Length == 0
                || w.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || w.ProcessName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || (d != null && d.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private bool IsKnownDesktop(Guid id)
        {
            if (desktops != null)
                foreach (var d in desktops) if (d.Id == id) return true;
            return false;
        }

        // Builds the rows: this desktop first, then the others in order. Each gets a heading;
        // an empty desktop gets a "no windows" line so you can still drop windows on it.
        // pick = which window to select, counting windows only (0 = the first).
        private void ApplyFilter(int pick)
        {
            string q = search.Text.Trim();
            rows.Clear();

            if (desktops == null)
            {
                foreach (var w in all) if (Matches(w, null, q)) rows.Add(new Row { Window = w });
            }
            else
            {
                var order = new List<DesktopInfo>();
                foreach (var d in desktops) if (d.IsCurrent) order.Add(d);
                if (settings.AllDesktops)
                    foreach (var d in desktops) if (!d.IsCurrent) order.Add(d);

                foreach (var d in order)
                {
                    var group = new List<Row>();
                    foreach (var w in all)
                    {
                        // Windows Windows won't place go with this desktop.
                        bool inGroup = w.DesktopId == d.Id || (d.IsCurrent && !IsKnownDesktop(w.DesktopId));
                        if (inGroup && Matches(w, d, q)) group.Add(new Row { Desktop = d, Window = w });
                    }
                    if (group.Count == 0 && q.Length > 0) continue; // searching: hide desktops with no matches
                    rows.Add(new Row { Desktop = d });
                    if (group.Count == 0) rows.Add(new Row { Desktop = d, Empty = true });
                    rows.AddRange(group);
                }
            }

            list.BeginUpdate();
            list.Items.Clear();
            foreach (var r in rows) list.Items.Add(r.Window != null ? r.Window.Title : "");
            list.EndUpdate();

            int windows = 0, select = -1, lastWindow = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Window == null) continue;
                if (windows == pick) select = i;
                lastWindow = i;
                windows++;
            }
            if (select < 0) select = lastWindow;
            lastWindowRow = -1;
            if (select >= 0) list.SelectedIndex = select;
            count.Text = windows + (windows == 1 ? " window" : " windows");
            if (renaming != null) PlaceRenameBox(); // rows may have moved
        }

        // Headings and empty lines can't be selected: clicking one puts the selection back.
        private void KeepSelectionOnWindows()
        {
            if (fixingSelection) return;
            int i = list.SelectedIndex;
            if (i >= 0 && i < rows.Count && rows[i].Window == null)
            {
                fixingSelection = true;
                if (lastWindowRow >= 0 && lastWindowRow < rows.Count && rows[lastWindowRow].Window != null) list.SelectedIndex = lastWindowRow;
                else list.SelectedIndex = NextWindowRow(i, 1);
                fixingSelection = false;
                return;
            }
            lastWindowRow = i;
        }

        private int NextWindowRow(int from, int dir)
        {
            for (int n = 0; n < rows.Count; n++)
            {
                from += dir;
                if (from < 0) from = rows.Count - 1;
                if (from >= rows.Count) from = 0;
                if (rows[from].Window != null) return from;
            }
            return -1;
        }

        private void Step(int by)
        {
            int i = NextWindowRow(list.SelectedIndex, by < 0 ? -1 : 1);
            if (i >= 0) list.SelectedIndex = i;
        }

        private WindowInfo SelectedWindow()
        {
            int i = list.SelectedIndex;
            return i >= 0 && i < rows.Count ? rows[i].Window : null;
        }

        public void SwitchToSelected()
        {
            if (closing) return;
            var w = SelectedWindow();
            if (w == null) { HideWidget(); return; }
            HideWidget(); // starts the close animation first, so losing focus below doesn't make us grab it back
            NativeMethods.ForceForeground(w.Handle); // we're still the active window, so Windows allows this
        }

        private void UpdateClock()
        {
            clock.Text = DateTime.Now.ToString("h:mm tt");
        }

        // ---- Pinned apps ----

        // Call after the pinned apps change (Settings, or a pin added from the tray).
        public void RefreshPins(bool reloadIcons)
        {
            pinBar.Pins = settings.Pins;
            pinBar.Accent = settings.Accent;
            pinBar.AddText = settings.Pins.Count == 0 ? "Pin an app (Alt+1–9 opens it)" : "Pin app";
            pinBar.Reload(reloadIcons);
            SizePins();
        }

        // The row grows to two lines when the tiles don't fit on one.
        private void SizePins()
        {
            int inner = pinPanel.ClientSize.Width - pinPanel.Padding.Horizontal;
            if (inner <= 0) return;
            int h = pinBar.PreferredHeightFor(inner) + pinPanel.Padding.Vertical;
            if (pinPanel.Height != h) pinPanel.Height = h;
        }

        private void LaunchPin(int i)
        {
            if (i < 0) return;
            if (i >= settings.Pins.Count)
            {
                Flash("Nothing is pinned at Alt+" + (i + 1) + ". Use \"Pin app\" to add one.");
                return;
            }
            var pin = settings.Pins[i];
            HideWidget(); // first, so the new app's window can come to the front
            string error = Launcher.Run(pin.Command);
            if (error != null && PinLaunchFailed != null) PinLaunchFailed(pin.Name, error);
        }

        private void MovePin(int from, int to)
        {
            if (from < 0 || from >= settings.Pins.Count || to < 0 || to >= settings.Pins.Count || from == to) return;
            var p = settings.Pins[from];
            settings.Pins.RemoveAt(from);
            settings.Pins.Insert(to, p);
            settings.Save();
            RefreshPins(false);
            Flash(p.Name + " is now Alt+" + (to + 1));
        }

        private void ShowPinMenu(int i, Point at)
        {
            var pin = settings.Pins[i];
            MenuStyle.Apply(pinMenu, settings.Accent, scale);
            pinMenu.Items.Clear();
            MenuStyle.Heading(pinMenu, pin.Name + "   Alt+" + (i + 1), pinBar.IconAt(i));
            MenuStyle.Item(pinMenu, "", "Open", delegate { LaunchPin(i); });
            MenuStyle.Line(pinMenu);
            MenuStyle.Item(pinMenu, "", "Move left", delegate { MovePin(i, i - 1); }, i > 0);
            MenuStyle.Item(pinMenu, "", "Move right", delegate { MovePin(i, i + 1); }, i < settings.Pins.Count - 1);
            MenuStyle.Item(pinMenu, "", "Edit pinned apps…", delegate
            {
                HideWidget();
                if (SettingsRequested != null) SettingsRequested(this, EventArgs.Empty);
            });
            MenuStyle.Line(pinMenu);
            MenuStyle.Item(pinMenu, "", "Unpin", delegate
            {
                settings.Pins.RemoveAt(i);
                settings.Save();
                RefreshPins(false);
                Flash("Unpinned " + pin.Name);
            }, true, true);
            pinMenu.Show(pinBar, new Point(pinBar.TileBounds(i).Left, pinBar.TileBounds(i).Bottom + S(4)));
        }

        // ---- Moving windows between desktops ----

        public void ShowMessage(string message) { Flash(message); }

        // Shows a short message in place of the hint line for a few seconds.
        private void Flash(string message)
        {
            hint.Text = message;
            hint.ForeColor = TextMain;
            flashTimer.Stop();
            flashTimer.Start();
        }

        // Reloads the list and keeps the same window selected.
        private void Reload(IntPtr keep)
        {
            hoverRow = -1; // row numbers change
            LoadWindows();
            ApplyFilter(0);
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Window != null && rows[i].Window.Handle == keep) { list.SelectedIndex = i; break; }
        }

        private string NameOf(Guid id)
        {
            if (desktops != null)
                foreach (var d in desktops) if (d.Id == id) return d.Name;
            return "the new desktop";
        }

        // Makes a new desktop without leaving this one; it shows up in the list straight away, ready to drop windows on.
        private void NewDesktop()
        {
            Guid id = VirtualDesktops.Create();
            if (id == Guid.Empty)
            {
                // This Windows version doesn't have the hidden API: use the normal shortcut (it switches to the new desktop).
                HideWidget();
                NativeMethods.SendWinCtrlCombo(NativeMethods.VK_D);
                return;
            }
            var keep = SelectedWindow();
            Reload(keep != null ? keep.Handle : IntPtr.Zero);
            Flash("Made " + NameOf(id) + ". Drag windows onto it to move them there.");
        }

        private void MoveWindow(WindowInfo w, Guid target)
        {
            if (!VirtualDesktops.Move(w.Handle, target))
            {
                Flash("Windows wouldn't move that window.");
                return;
            }
            Reload(w.Handle);
            Flash("Moved " + Shorten(w.Title, 40) + " to " + NameOf(target));
        }

        private void MoveToNewDesktop(WindowInfo w)
        {
            Guid id = VirtualDesktops.Create();
            if (id == Guid.Empty) Flash("Windows wouldn't make a new desktop.");
            else MoveWindow(w, id);
        }

        private static string Shorten(string s, int max)
        {
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }

        // Right-click a window: a menu of every desktop, plus "New desktop".
        private void ShowMoveMenu(Control anchor, Point at)
        {
            var w = SelectedWindow();
            if (w == null) return;

            MenuStyle.Apply(moveMenu, settings.Accent, scale); // picks up a changed accent colour
            moveMenu.Items.Clear();
            Bitmap icon = null;
            try { if (w.Icon != null) icon = w.Icon.ToBitmap(); } catch (Exception) { }
            MenuStyle.Heading(moveMenu, "Move " + Shorten(w.Title, 34) + " to", icon);
            if (desktops != null)
            {
                for (int n = 0; n < desktops.Count; n++)
                {
                    var d = desktops[n];
                    var target = d.Id;
                    bool here = d.Id == w.DesktopId; // it's already there
                    string text = d.Name + (here ? "  ·  it's here" : d.IsCurrent ? "  ·  this desktop" : "");
                    var item = MenuStyle.Item(moveMenu, here ? "" : "", text, delegate { MoveWindow(w, target); }, !here);
                    if (n < 9) item.ShortcutKeyDisplayString = "Ctrl+" + (n + 1);
                    item.ShowShortcutKeys = n < 9;
                }
            }
            MenuStyle.Line(moveMenu);
            MenuStyle.Item(moveMenu, Ui.GlyphAdd, "New desktop", delegate { MoveToNewDesktop(w); });
            MenuStyle.Line(moveMenu);
            var close = MenuStyle.Item(moveMenu, Ui.GlyphClose, "Close window", delegate { CloseWindow(w); }, true, true);
            close.ShortcutKeyDisplayString = "Ctrl+W";
            close.ShowShortcutKeys = true;
            moveMenu.Show(anchor, at);
        }

        // Ctrl+Shift+← / →: move the selected window one desktop left or right.
        // Going right from the last desktop makes a new one.
        private void MoveBy(int step)
        {
            var w = SelectedWindow();
            if (w == null) return;
            if (desktops == null) { Flash("Windows wouldn't list the desktops."); return; }
            int i = desktops.FindIndex(d => d.Id == w.DesktopId);
            if (i < 0) { Flash("That window is on every desktop."); return; }
            int to = i + step;
            if (to < 0) { Flash("It's already on the first desktop."); return; }
            if (to >= desktops.Count) { MoveToNewDesktop(w); return; }
            MoveWindow(w, desktops[to].Id);
        }

        // Ctrl+1–9: move the selected window to that desktop. One past the last makes a new desktop.
        private void MoveToNumber(int n)
        {
            var w = SelectedWindow();
            if (w == null) return;
            if (desktops == null) { Flash("Windows wouldn't list the desktops."); return; }
            if (n == desktops.Count + 1) { MoveToNewDesktop(w); return; }
            if (n > desktops.Count) { Flash("There's no Desktop " + n + " yet. Ctrl+" + (desktops.Count + 1) + " makes a new one."); return; }
            var d = desktops[n - 1];
            if (d.Id == w.DesktopId) { Flash("It's already on " + d.Name + "."); return; }
            MoveWindow(w, d.Id);
        }

        // ---- Renaming desktops ----

        // Right-click a desktop heading.
        private void ShowDesktopMenu(DesktopInfo d, Point at)
        {
            MenuStyle.Apply(desktopMenu, settings.Accent, scale);
            desktopMenu.Items.Clear();
            MenuStyle.Heading(desktopMenu, d.Name, MenuStyle.Glyph(Ui.GlyphDesktop, TextMain, scale));
            var rename = MenuStyle.Item(desktopMenu, Ui.GlyphEdit, "Rename", delegate { StartRename(d); });
            rename.ShortcutKeyDisplayString = "F2";
            rename.ShowShortcutKeys = true;
            if (VirtualDesktops.CustomName(d.Id).Length > 0)
                MenuStyle.Item(desktopMenu, Ui.GlyphUndo, "Go back to \"Desktop " + (d.Index + 1) + "\"", delegate { ApplyRename(d, ""); });
            desktopMenu.Show(list, at);
        }

        // F2: rename the picked window's desktop (or this desktop if nothing is picked).
        private void RenameSelectedDesktop()
        {
            if (desktops == null) { Flash("Windows wouldn't list the desktops."); return; }
            var w = SelectedWindow();
            DesktopInfo d = null;
            if (w != null) d = desktops.Find(x => x.Id == w.DesktopId);
            if (d == null) d = desktops.Find(x => x.IsCurrent);
            if (d != null) StartRename(d);
        }

        private int HeaderRowOf(DesktopInfo d)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].IsHeader && rows[i].Desktop != null && rows[i].Desktop.Id == d.Id) return i;
            return -1;
        }

        private void StartRename(DesktopInfo d)
        {
            if (renaming != null) FinishRename(true);
            int i = HeaderRowOf(d);
            if (i < 0) return;
            list.TopIndex = Math.Min(list.TopIndex, i); // make sure the heading is on screen
            renaming = d;
            renameBox.Text = d.Name;
            PlaceRenameBox();
            renamePanel.Border = settings.Accent;
            renamePanel.Visible = true;
            renamePanel.BringToFront();
            hint.Text = RenameHint;
            hint.ForeColor = TextMain;
            flashTimer.Stop();
            // After any menu has finished closing, so it can't take the focus back.
            BeginInvoke((Action)delegate
            {
                if (renaming == null) return;
                renameBox.Focus();
                renameBox.SelectAll();
            });
        }

        private void PlaceRenameBox()
        {
            int i = HeaderRowOf(renaming);
            if (i < 0) { FinishRename(false); return; } // its heading is gone (e.g. the desktop was removed)
            var r = list.GetItemRectangle(i);
            int h = renameBox.PreferredHeight + S(10);
            renamePanel.Bounds = new Rectangle(r.X + S(8), r.Bottom - h - S(1), Math.Min(r.Width - S(16), S(380)), h);
        }

        private void FinishRename(bool save)
        {
            if (renaming == null) return;
            var d = renaming;
            string name = renameBox.Text.Trim();
            renaming = null;
            renamePanel.Visible = false;
            hint.Text = HintText;
            hint.ForeColor = TextDim;
            if (IsOpen && !closing) search.Focus();
            if (!save) return;
            if (name == d.Name || (name == "Desktop " + (d.Index + 1) && VirtualDesktops.CustomName(d.Id).Length == 0)) return; // unchanged
            ApplyRename(d, name);
        }

        private void ApplyRename(DesktopInfo d, string name)
        {
            if (!VirtualDesktops.Rename(d.Id, name))
            {
                Flash("Windows wouldn't rename that desktop.");
                return;
            }
            var keep = SelectedWindow();
            int top = list.TopIndex;
            Reload(keep != null ? keep.Handle : IntPtr.Zero);
            if (top < list.Items.Count) list.TopIndex = top; // stay where you were, so you can see the new name
            Flash(name.Length == 0 ? "Back to \"Desktop " + (d.Index + 1) + "\"." : "Renamed to \"" + name + "\". It shows in Task View too.");
        }

        // ---- Drag and drop ----

        private void ListMouseDown(object sender, MouseEventArgs e)
        {
            int i = list.IndexFromPoint(e.Location);
            bool onWindow = i >= 0 && i < rows.Count && rows[i].Window != null;
            if (e.Button == MouseButtons.Right)
            {
                if (i >= 0 && i < rows.Count && rows[i].IsHeader && rows[i].Desktop != null
                    && list.GetItemRectangle(i).Contains(e.Location))
                {
                    ShowDesktopMenu(rows[i].Desktop, e.Location);
                    return;
                }
                if (!onWindow) return;
                list.SelectedIndex = i;
                ShowMoveMenu(list, e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left || !onWindow) return;
            if (CloseRect(list.GetItemRectangle(i)).Contains(e.Location)) return; // pressing the × isn't a drag
            dragWindow = rows[i].Window;
            dragStart = e.Location;
        }

        private void ListMouseMove(object sender, MouseEventArgs e)
        {
            if (!list.Dragging)
            {
                int i = list.IndexFromPoint(e.Location);
                bool onWindow = i >= 0 && i < rows.Count && rows[i].Window != null
                    && list.GetItemRectangle(i).Contains(e.Location);
                SetHover(onWindow ? i : -1, onWindow && CloseRect(list.GetItemRectangle(i)).Contains(e.Location));
            }
            if (dragWindow == null || (Control.MouseButtons & MouseButtons.Left) == 0) return;
            if (!list.Dragging)
            {
                var size = SystemInformation.DragSize;
                if (Math.Abs(e.X - dragStart.X) < size.Width && Math.Abs(e.Y - dragStart.Y) < size.Height) return;
                list.Dragging = true; // from now on the list stops moving the selection itself
                list.Cursor = Cursors.Hand;
                hint.Text = "Drop " + Shorten(dragWindow.Title, 40) + " on a desktop, or on New desktop";
                hint.ForeColor = TextMain;
                flashTimer.Stop();
            }
            UpdateDropTarget(Cursor.Position);
        }

        private void ListMouseUp(object sender, MouseEventArgs e)
        {
            if (!list.Dragging) { dragWindow = null; return; }
            var w = dragWindow;
            Guid target = dropTarget;
            bool toNew = dropOnNew;
            EndDrag();
            hint.Text = HintText;
            hint.ForeColor = TextDim;
            if (toNew) MoveToNewDesktop(w);
            else if (target != Guid.Empty) MoveWindow(w, target);
        }

        // Works out which desktop group (or the New desktop button) is under the mouse and lights it up.
        private void UpdateDropTarget(Point screen)
        {
            bool overNew = newDesktopButton.RectangleToScreen(newDesktopButton.ClientRectangle).Contains(screen);
            Guid target = Guid.Empty;
            if (!overNew)
            {
                var p = list.PointToClient(screen);
                if (list.ClientRectangle.Contains(p))
                {
                    int i = list.IndexFromPoint(p);
                    if (i >= 0 && i < rows.Count && rows[i].Desktop != null) target = rows[i].Desktop.Id;
                }
            }
            if (target == dragWindow.DesktopId) target = Guid.Empty; // its own desktop: nothing to do

            newDesktopButton.HighlightFill = settings.Accent;
            newDesktopButton.Highlighted = overNew;
            if (target != dropTarget)
            {
                dropTarget = target;
                list.Invalidate();
            }
            dropOnNew = overNew;
        }

        private void EndDrag()
        {
            bool was = list.Dragging || dropTarget != Guid.Empty;
            list.Dragging = false;
            list.Cursor = Cursors.Default;
            dragWindow = null;
            dropTarget = Guid.Empty;
            dropOnNew = false;
            if (newDesktopButton != null) newDesktopButton.Highlighted = false;
            if (was) list.Invalidate();
        }

        // ---- Keys and focus ----

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (closing) { e.Handled = true; e.SuppressKeyPress = true; return; }
            if (renaming != null)
            {
                // Typing goes into the rename box; only Enter and Esc mean something here.
                if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Escape) return;
                FinishRename(e.KeyCode == Keys.Enter);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            switch (e.KeyCode)
            {
                case Keys.Escape: HideWidget(); break;
                case Keys.F2: RenameSelectedDesktop(); break;
                case Keys.Enter: SwitchToSelected(); break;
                case Keys.Down: Step(1); break;
                case Keys.Up: Step(-1); break;
                case Keys.Tab: Step(e.Shift ? -1 : 1); break;
                case Keys.N:
                    if (!e.Control) return;
                    NewDesktop();
                    break;
                case Keys.W:
                    if (!e.Control) return; // plain W is typed into the search box
                    CloseWindow(SelectedWindow());
                    break;
                case Keys.Left:
                case Keys.Right:
                    if (!e.Control || !e.Shift) return; // plain arrows still move the cursor in the search box
                    MoveBy(e.KeyCode == Keys.Right ? 1 : -1);
                    break;
                default:
                    int n = 0;
                    if (e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D9) n = e.KeyCode - Keys.D0;
                    if (e.KeyCode >= Keys.NumPad1 && e.KeyCode <= Keys.NumPad9) n = e.KeyCode - Keys.NumPad0;
                    if (n == 0) return;
                    if (e.Alt && !e.Control) LaunchPin(n - 1);        // Alt+1–9: open a pinned app
                    else if (e.Control && !e.Alt) MoveToNumber(n);   // Ctrl+1–9: move the window
                    else return;
                    break;
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
        }

        // Stop Tab moving focus between controls; we use it to pick windows.
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if ((keyData & Keys.KeyCode) == Keys.Tab)
            {
                if (renaming != null) return true; // Tab does nothing while naming a desktop
                Step((keyData & Keys.Shift) != 0 ? -1 : 1);
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!IsOpen) return; // already closing (e.g. you just switched to a window)

            // Right after opening, Windows (or the shell reacting to the Win key) sometimes
            // grabs focus for a moment. That used to hide the widget straight away, so it
            // flashed and vanished. Take focus back instead of hiding.
            bool justOpened = (DateTime.UtcNow - shownAt).TotalMilliseconds < 800;
            bool winKeyMoment = NativeMethods.IsWinDown() || (DateTime.UtcNow - winReleasedAt).TotalMilliseconds < 600;
            // Windows Search / Start sometimes takes focus by itself a second or two later, too.
            bool shellStole = IsShellHost(NativeMethods.GetForegroundWindow());
            if ((justOpened || winKeyMoment || shellStole) && regrabs < 8)
            {
                regrabs++;
                BeginInvoke((Action)delegate
                {
                    if (!IsOpen) return;
                    NativeMethods.ForceForeground(Handle);
                    search.Focus();
                });
                return;
            }
            HideWidget(); // clicked somewhere else
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (settings.FullScreen)
            {
                // A thin accent line above the search box instead of a border round the screen.
                using (var pen = new Pen(settings.Accent, S(2)))
                    e.Graphics.DrawLine(pen, Padding.Left + S(16), Padding.Top - S(10), Width - Padding.Right - S(16), Padding.Top - S(10));
                return;
            }
            using (var pen = new Pen(settings.Accent))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        // ---- Drawing the rows ----

        private void MeasureRow(object sender, MeasureItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= rows.Count) return;
            var r = rows[e.Index];
            if (r.IsHeader) e.ItemHeight = e.Index == 0 ? S(30) : S(40); // extra space above every group but the first
            else if (r.Empty) e.ItemHeight = S(40);
            else e.ItemHeight = Math.Min(255, titleFont.Height + smallFont.Height + S(14));
        }

        // Resizing an icon every time a row is drawn is slow, so each icon is turned into a
        // ready-sized picture once and kept.
        private static readonly Dictionary<IntPtr, Bitmap> iconPictures = new Dictionary<IntPtr, Bitmap>();

        private static Bitmap IconPicture(Icon ico, int size)
        {
            Bitmap pic;
            if (iconPictures.TryGetValue(ico.Handle, out pic) && pic.Width == size) return pic;
            try
            {
                pic = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(pic))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawIcon(ico, new Rectangle(0, 0, size, size));
                }
                iconPictures[ico.Handle] = pic;
                return pic;
            }
            catch (Exception) { return null; }
        }

        // Draws the row in memory, then copies it to the screen in one go.
        // Drawing smooth shapes straight onto the screen is slow and can be seen happening.
        private void DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
            using (var buffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds))
            {
                DrawRow(new DrawItemEventArgs(buffer.Graphics, e.Font, e.Bounds, e.Index, e.State));
                buffer.Render(e.Graphics);
            }
        }

        private void DrawRow(DrawItemEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var bg = new SolidBrush(Bg)) g.FillRectangle(bg, e.Bounds);
            if (e.Index < 0 || e.Index >= rows.Count) return;
            var row = rows[e.Index];
            bool target = row.Desktop != null && row.Desktop.Id == dropTarget;
            var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
                | TextFormatFlags.PreserveGraphicsTranslateTransform; // the row is drawn in a shifted memory copy
            Color tint = Ui.Mix(Bg, settings.Accent, 0.18f);

            // While a window is dragged over a desktop, that whole group is tinted.
            if (target)
            {
                var r = new Rectangle(e.Bounds.X + S(2), e.Bounds.Y, e.Bounds.Width - S(4), e.Bounds.Height);
                using (var b = new SolidBrush(tint)) g.FillRectangle(b, r);
            }

            if (row.IsHeader)
            {
                var d = row.Desktop;
                int textTop = e.Bounds.Bottom - S(28);
                var box = new Rectangle(e.Bounds.X + S(16), textTop, e.Bounds.Width - S(32), S(26));
                Color fg = target ? Color.White : TextDim;
                TextRenderer.DrawText(g, d.Name.ToUpperInvariant(), headerFont, box, fg, target ? tint : Bg, flags);
                int nameW = TextRenderer.MeasureText(g, d.Name.ToUpperInvariant(), headerFont, Size.Empty, TextFormatFlags.NoPadding).Width;
                string extra = d.IsCurrent ? "this desktop" : "";
                if (extra.Length > 0)
                {
                    var extraBox = new Rectangle(box.X + nameW + S(14), box.Y, box.Width - nameW - S(14), box.Height);
                    TextRenderer.DrawText(g, "·  " + extra, smallFont, extraBox, Ui.Mix(TextDim, Bg, 0.25f), target ? tint : Bg, flags);
                }
                string right = target ? "Drop to move here" : "Ctrl+" + (d.Index + 1);
                TextRenderer.DrawText(g, right, smallFont, box, target ? Color.White : Ui.Mix(TextDim, Bg, 0.35f), target ? tint : Bg,
                    flags | TextFormatFlags.Right);
                using (var pen = new Pen(Ui.Line)) g.DrawLine(pen, box.X, e.Bounds.Bottom - 1, box.Right, e.Bounds.Bottom - 1);
                return;
            }

            if (row.Empty)
            {
                var box = new Rectangle(e.Bounds.X + S(16), e.Bounds.Y, e.Bounds.Width - S(32), e.Bounds.Height);
                TextRenderer.DrawText(g, "No windows here. Drag one in to move it.", smallFont, box,
                    Ui.Mix(TextDim, Bg, 0.3f), target ? tint : Bg, flags);
                return;
            }

            var w = row.Window;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            bool dragged = list.Dragging && w == dragWindow;
            if (selected)
            {
                var r = Rectangle.Inflate(e.Bounds, -S(4), -S(3));
                using (var path = Ui.Rounded(r, S(10)))
                using (var brush = new SolidBrush(dragged ? Ui.Mix(settings.Accent, Bg, 0.5f) : settings.Accent))
                    g.FillPath(brush, path);
            }

            bool shutting = closingWindows.ContainsKey(w.Handle); // asked to close, waiting for it to go
            int icon = S(28);
            int x = e.Bounds.X + S(16);
            if (w.Icon != null)
            {
                var pic = IconPicture(w.Icon, icon);
                if (pic != null) g.DrawImageUnscaled(pic, x, e.Bounds.Y + (e.Bounds.Height - icon) / 2);
            }

            // The × at the end of the row. Faint until you point at the row; red when you point at it.
            var cross = CloseRect(e.Bounds);
            Color back = selected ? (dragged ? Ui.Mix(settings.Accent, Bg, 0.5f) : settings.Accent) : (target ? tint : Bg);
            bool rowHot = e.Index == hoverRow || selected;
            bool crossHot = e.Index == hoverRow && hoverCross;
            if (crossHot)
            {
                using (var path = Ui.Rounded(cross, S(8)))
                using (var b = new SolidBrush(Color.FromArgb(196, 43, 28))) // Windows' close-button red
                    g.FillPath(b, path);
            }
            Color crossColour = crossHot ? Color.White
                : selected ? Color.FromArgb(225, 225, 255)
                : rowHot ? TextMain
                : Ui.Mix(TextDim, Bg, 0.45f);
            if (!shutting)
                TextRenderer.DrawText(g, Ui.GlyphClose, crossFont, cross, crossColour, crossHot ? Color.FromArgb(196, 43, 28) : back,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding
                    | TextFormatFlags.PreserveGraphicsTranslateTransform);

            // Title on top, app name underneath, both centred in the row.
            int textX = x + icon + S(14);
            int textW = cross.X - textX - S(10);
            int top = e.Bounds.Y + (e.Bounds.Height - titleFont.Height - smallFont.Height) / 2;
            TextRenderer.DrawText(g, w.Title, titleFont, new Rectangle(textX, top, textW, titleFont.Height),
                selected ? Color.White : shutting ? TextDim : TextMain, back, flags);
            TextRenderer.DrawText(g, shutting ? "Closing…" : w.ProcessName, smallFont, new Rectangle(textX, top + titleFont.Height, textW, smallFont.Height),
                selected ? Color.FromArgb(225, 225, 255) : TextDim, back, flags);
        }

        // Redraws only the rows whose hover look changed.
        private void SetHover(int row, bool cross)
        {
            if (row == hoverRow && cross == hoverCross) return;
            int old = hoverRow;
            hoverRow = row;
            hoverCross = cross;
            if (old >= 0 && old < rows.Count) list.Invalidate(list.GetItemRectangle(old));
            if (row >= 0 && row < rows.Count && row != old) list.Invalidate(list.GetItemRectangle(row));
            else if (row == old && row >= 0) list.Invalidate(list.GetItemRectangle(row));
            toolTip.SetToolTip(list, cross ? "Close (Ctrl+W)" : null);
        }

        private readonly ToolTip toolTip = new ToolTip { InitialDelay = 500 };

        // Where a row's × sits.
        private Rectangle CloseRect(Rectangle row)
        {
            int size = S(32);
            return new Rectangle(row.Right - S(12) - size, row.Y + (row.Height - size) / 2, size, size);
        }

        // ---- Closing windows ----

        private readonly Dictionary<IntPtr, DateTime> closingWindows = new Dictionary<IntPtr, DateTime>();
        private readonly Timer closeWatch = new Timer { Interval = 100 };
        private IntPtr selectAfterClose;
        private int hoverRow = -1;      // the window row under the mouse
        private bool hoverCross;        // and whether it's over that row's ×

        // Asks the window to close, the same as clicking its own ×. The app can still ask to save first.
        private void CloseWindow(WindowInfo w)
        {
            if (w == null || closingWindows.ContainsKey(w.Handle)) return;
            if (!NativeMethods.PostMessage(w.Handle, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero))
            {
                Flash("Windows won't let WinTab close " + Shorten(w.Title, 40) + " (it's probably running as admin).");
                return;
            }
            // Pick what to select once it's gone: the next window down, or the one above at the end.
            int i = rows.FindIndex(r => r.Window == w);
            int next = -1;
            for (int n = i + 1; n < rows.Count && next < 0; n++) if (rows[n].Window != null) next = n;
            for (int n = i - 1; n >= 0 && next < 0; n--) if (rows[n].Window != null) next = n;
            selectAfterClose = next >= 0 ? rows[next].Window.Handle : IntPtr.Zero;
            closingWindows[w.Handle] = DateTime.UtcNow;
            list.Invalidate();
            closeWatch.Start();
        }

        // Checks the windows we asked to close: gone ones leave the list, and ones still there after
        // 3 seconds are probably asking a question (like "Save changes?").
        private void WatchClosing()
        {
            bool changed = false;
            foreach (var h in new List<IntPtr>(closingWindows.Keys))
            {
                bool gone = !NativeMethods.IsWindow(h) || !NativeMethods.IsWindowVisible(h);
                if (gone) { closingWindows.Remove(h); changed = true; continue; }
                if ((DateTime.UtcNow - closingWindows[h]).TotalSeconds > 3)
                {
                    closingWindows.Remove(h);
                    var w = all.Find(x => x.Handle == h);
                    Flash((w != null ? Shorten(w.Title, 40) : "That window") + " didn't close. It may be asking you something; Enter switches to it.");
                    list.Invalidate();
                }
            }
            if (closingWindows.Count == 0) closeWatch.Stop();
            if (changed && IsOpen)
            {
                var keep = selectAfterClose;
                var sel = SelectedWindow();
                if (sel != null && NativeMethods.IsWindow(sel.Handle) && !closingWindows.ContainsKey(sel.Handle) && NativeMethods.IsWindowVisible(sel.Handle))
                    keep = sel.Handle; // you've moved on to another window meanwhile: stay there
                Reload(keep);
            }
        }
    }
}
