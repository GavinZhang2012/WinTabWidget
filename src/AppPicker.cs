using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WinTabWidget
{
    // An app from the Start menu's "All apps" list (Windows' shell:AppsFolder), Store apps included.
    internal sealed class InstalledApp
    {
        public string Name;
        public string Id;    // a file path for normal programs, an app id for Store apps
        public string Command { get { return Launcher.AppsFolderPrefix + Id; } }
        public bool IsFile { get { return Id.Length > 2 && Id[1] == ':'; } }
        public bool IsStoreApp { get { return Id.Contains("!"); } } // Store app ids look like "Package_id!App"
    }

    internal static class InstalledApps
    {
        // Reads the list through Windows' Shell.Application object (the same list as Start → All apps).
        public static List<InstalledApp> Load()
        {
            var apps = new List<InstalledApp>();
            try
            {
                var shellType = Type.GetTypeFromProgID("Shell.Application");
                object shell = Activator.CreateInstance(shellType);
                object folder = Call(shell, "NameSpace", "shell:AppsFolder");
                object items = Call(folder, "Items");
                int n = (int)Get(items, "Count");
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < n; i++)
                {
                    object item = Call(items, "Item", i);
                    string name = Get(item, "Name") as string;
                    string id = Get(item, "Path") as string;
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(id)) continue;
                    if (name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase)) continue; // nobody wants Win+Tab to uninstall things
                    if (!seen.Add(name + "|" + id)) continue;
                    apps.Add(new InstalledApp { Name = name, Id = id });
                }
                Marshal.ReleaseComObject(shell);
            }
            catch (Exception) { }
            apps.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return apps;
        }

        private static object Call(object o, string method, params object[] args)
        {
            return o.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, o, args);
        }

        private static object Get(object o, string property)
        {
            return o.GetType().InvokeMember(property, BindingFlags.GetProperty, null, o, null);
        }

        // ---- Icons ----

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr hBitmap);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeSize { public int cx, cy; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid, out IShellItemImageFactory item);

        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);

        // The app's icon, as Windows shows it in Start (keeps the see-through edges). Null if there isn't one.
        public static Bitmap Icon(InstalledApp app, int size)
        {
            // The Apps folder's ID form: "shell:AppsFolder\…" refuses the icon-only request.
            return ShellIcon(@"shell:::{4234d49b-0245-4df3-b780-3893943456e1}\" + app.Id, size);
        }

        // The icon Explorer shows for a file, folder or shell address. Null if there isn't one.
        public static Bitmap ShellIcon(string address, int size)
        {
            IShellItemImageFactory factory = null;
            IntPtr hbmp = IntPtr.Zero;
            try
            {
                var iid = typeof(IShellItemImageFactory).GUID;
                if (SHCreateItemFromParsingName(address, IntPtr.Zero, ref iid, out factory) != 0 || factory == null) return null;
                // Windows sometimes refuses the first request while it's still pulling the icon out of the app,
                // so fall back to the less picky options. (0x1 = resize to fit, 0x10 = icon only)
                var want = new NativeSize { cx = size, cy = size };
                if (factory.GetImage(want, 0x11, out hbmp) != 0 && factory.GetImage(want, 0x1, out hbmp) != 0) return null;
                return WithAlpha(hbmp);
            }
            catch (Exception) { return null; }
            finally
            {
                if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
                if (factory != null) Marshal.ReleaseComObject(factory);
            }
        }

        // Image.FromHbitmap drops the see-through part (it turns black), so copy the pixels across with it.
        private static Bitmap WithAlpha(IntPtr hbmp)
        {
            using (var raw = Image.FromHbitmap(hbmp))
            {
                var rect = new Rectangle(0, 0, raw.Width, raw.Height);
                var data = raw.LockBits(rect, ImageLockMode.ReadOnly, raw.PixelFormat);
                try
                {
                    using (var view = new Bitmap(raw.Width, raw.Height, data.Stride, PixelFormat.Format32bppPArgb, data.Scan0))
                        return new Bitmap(view); // copy, since 'view' points into memory we're about to unlock
                }
                finally { raw.UnlockBits(data); }
            }
        }
    }

    // A small dark window to pick an app from the Start menu's list.
    internal sealed class AppPicker : Form
    {
        private readonly float scale;
        private readonly Color accent;
        private readonly TextBox search = new TextBox();
        private readonly ListBox list = new ListBox();
        private readonly Label count = new Label();
        private readonly Font nameFont = new Font("Segoe UI", 10f);
        private readonly Font smallFont = new Font("Segoe UI", 8f);
        private readonly List<InstalledApp> all;
        private readonly List<InstalledApp> shown = new List<InstalledApp>();
        private readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>();
        private readonly Dictionary<string, int> tries = new Dictionary<string, int>();
        private readonly Timer retry = new Timer { Interval = 400 };

        private int Tries(string key) { int n; return tries.TryGetValue(key, out n) ? n : 0; }

        public InstalledApp Picked { get; private set; }

        private int S(int px) { return (int)Math.Round(px * scale); }

        public AppPicker(Color accent)
        {
            this.accent = accent;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            all = InstalledApps.Load();

            Text = "Pick an app";
            Icon = Ui.SmallLogo;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Ui.Bg;
            ForeColor = Ui.TextMain;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;
            ClientSize = new Size(S(440), S(520));
            Padding = new Padding(S(16));

            var searchBox = new RoundPanel { Dock = DockStyle.Top, Height = S(40), Fill = Ui.Panel2, BackColor = Ui.Bg, Padding = new Padding(S(14), 0, S(14), 0) };
            search.BorderStyle = BorderStyle.None;
            search.BackColor = Ui.Panel2;
            search.ForeColor = Ui.TextMain;
            search.Font = nameFont;
            search.Width = searchBox.Width - S(28);
            search.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            searchBox.Controls.Add(search);
            searchBox.Resize += delegate { search.SetBounds(S(14), (searchBox.Height - search.PreferredHeight) / 2, searchBox.Width - S(28), search.PreferredHeight); };
            search.TextChanged += delegate { Filter(); };
            search.GotFocus += delegate { searchBox.Border = accent; searchBox.Invalidate(); };
            search.LostFocus += delegate { searchBox.Border = Color.Empty; searchBox.Invalidate(); };

            count.Dock = DockStyle.Top;
            count.Height = S(30);
            count.ForeColor = Ui.TextDim;
            count.Font = smallFont;
            count.TextAlign = ContentAlignment.MiddleLeft;

            list.Dock = DockStyle.Fill;
            list.BorderStyle = BorderStyle.None;
            list.BackColor = Ui.Bg;
            list.DrawMode = DrawMode.OwnerDrawFixed;
            list.ItemHeight = Math.Min(255, S(44));
            list.IntegralHeight = false;
            list.DrawItem += DrawApp;
            list.DoubleClick += delegate { Choose(); };
            retry.Tick += delegate { retry.Stop(); list.Invalidate(); }; // redraw, which retries missing icons
            list.HandleCreated += delegate { NativeMethods.SetWindowTheme(list.Handle, "DarkMode_Explorer", null); };

            var hint = new Label
            {
                Dock = DockStyle.Bottom, Height = S(28), ForeColor = Ui.TextDim, Font = smallFont,
                TextAlign = ContentAlignment.BottomLeft, Text = "Type to search  ·  ↑ ↓ to pick  ·  Enter or double-click to choose  ·  Esc to cancel",
            };

            Controls.Add(list);
            Controls.Add(count);
            Controls.Add(searchBox);
            Controls.Add(hint);
            Filter();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Ui.DarkTitleBar(Handle);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            search.Focus();
        }

        private void Filter()
        {
            string q = search.Text.Trim();
            shown.Clear();
            foreach (var a in all)
                if (q.Length == 0 || a.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0) shown.Add(a);
            // Names that start with what you typed go first ("sp" → Spotify before Microsoft Sports).
            if (q.Length > 0)
                shown.Sort((a, b) =>
                {
                    bool sa = a.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase);
                    bool sb = b.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase);
                    if (sa != sb) return sa ? -1 : 1;
                    return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
                });
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var a in shown) list.Items.Add(a.Name);
            list.EndUpdate();
            if (shown.Count > 0) list.SelectedIndex = 0;
            count.Text = all.Count == 0 ? "Windows wouldn't list your apps. Use Browse instead."
                : shown.Count + (shown.Count == 1 ? " app" : " apps");
        }

        private void Choose()
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= shown.Count) return;
            Picked = shown[i];
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Escape: DialogResult = DialogResult.Cancel; Close(); return true;
                case Keys.Enter: Choose(); return true;
                case Keys.Down: if (list.SelectedIndex < shown.Count - 1) list.SelectedIndex++; return true;
                case Keys.Up: if (list.SelectedIndex > 0) list.SelectedIndex--; return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        private void DrawApp(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= shown.Count || e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
            using (var buffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds))
            {
                var g = buffer.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var app = shown[e.Index];
                bool selected = (e.State & DrawItemState.Selected) != 0;
                using (var b = new SolidBrush(Ui.Bg)) g.FillRectangle(b, e.Bounds);
                Color back = Ui.Bg;
                if (selected)
                {
                    back = accent;
                    using (var path = Ui.Rounded(Rectangle.Inflate(e.Bounds, -S(2), -S(2)), S(8)))
                    using (var b = new SolidBrush(accent)) g.FillPath(b, path);
                }

                // Icons are loaded the first time a row is drawn, then kept. One that isn't ready yet
                // is tried again a moment later (up to 3 times).
                int size = S(28);
                Bitmap icon;
                if (!icons.TryGetValue(app.Command, out icon) || (icon == null && Tries(app.Command) < 3))
                {
                    icons[app.Command] = icon = InstalledApps.Icon(app, size);
                    if (icon == null) { tries[app.Command] = Tries(app.Command) + 1; retry.Start(); }
                }
                int x = e.Bounds.X + S(12);
                if (icon != null) g.DrawImage(icon, new Rectangle(x, e.Bounds.Y + (e.Bounds.Height - size) / 2, size, size));

                var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
                    | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsTranslateTransform;
                int textX = x + size + S(12);
                int top = e.Bounds.Y + (e.Bounds.Height - nameFont.Height - smallFont.Height) / 2;
                int w = e.Bounds.Right - textX - S(10);
                TextRenderer.DrawText(g, app.Name, nameFont, new Rectangle(textX, top, w, nameFont.Height), selected ? Color.White : Ui.TextMain, back, flags);
                string sub = app.IsFile ? app.Id : app.IsStoreApp ? "Microsoft Store app" : "Installed app";
                TextRenderer.DrawText(g, sub, smallFont, new Rectangle(textX, top + nameFont.Height, w, smallFont.Height),
                    selected ? Color.FromArgb(225, 225, 255) : Ui.TextDim, back,
                    (flags & ~TextFormatFlags.EndEllipsis) | TextFormatFlags.PathEllipsis);
                buffer.Render(e.Graphics);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                retry.Dispose();
                foreach (var b in icons.Values) if (b != null) b.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
