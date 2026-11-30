using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WinTabWidget
{
    // Lives in the system tray, owns the keyboard hook and runs the chosen Win+Tab action.
    internal sealed class TrayApp : ApplicationContext
    {
        private readonly Settings settings;
        private readonly SwitcherForm switcher;
        private readonly KeyboardHook hook;
        private readonly NotifyIcon tray;
        private readonly ToolStripMenuItem pauseItem;
        private bool paused;
        private SettingsForm settingsForm;

        public TrayApp(bool showNow, bool settingsNow)
        {
            settings = Settings.Load();
            switcher = new SwitcherForm(settings);
            IntPtr unused = switcher.Handle; // creating the handle lets BeginInvoke work before the widget is first shown
            switcher.Prewarm(); // so the first Win+Tab is as quick as the rest
            switcher.SettingsRequested += delegate { OpenSettings(); };
            switcher.PinRequested += delegate { PinFromList(); };
            switcher.PinLaunchFailed += delegate (string name, string error)
            {
                tray.ShowBalloonTip(4000, "Couldn't open " + name, error, ToolTipIcon.Warning);
            };

            var menu = new ContextMenuStrip();
            float scale;
            using (var g = switcher.CreateGraphics()) scale = g.DpiX / 96f;
            menu.Opening += delegate { menu.Renderer = new DarkMenuRenderer(settings.Accent); }; // follow accent changes
            MenuStyle.Apply(menu, settings.Accent, scale);
            MenuStyle.Item(menu, Ui.GlyphTaskView, "Open widget", delegate { switcher.ShowOrCycle(false, false); });
            MenuStyle.Item(menu, Ui.GlyphSettings, "Settings…", delegate { OpenSettings(); });
            pauseItem = MenuStyle.Item(menu, "", "Pause (use normal Win+Tab)", delegate
            {
                paused = !paused;
                // While paused the row offers to resume, with a play icon.
                pauseItem.Text = paused ? "Resume WinTab" : "Pause (use normal Win+Tab)";
                pauseItem.Image = MenuStyle.Glyph(paused ? "" : "", Ui.TextMain, scale);
                tray.Text = paused ? "WinTab Widget (paused)" : "WinTab Widget";
            });
            MenuStyle.Line(menu);
            MenuStyle.Item(menu, "", "Exit", delegate { ExitThread(); }, true, true);

            tray = new NotifyIcon
            {
                Icon = Ui.SmallLogo,
                Text = "WinTab Widget",
                ContextMenuStrip = menu,
                Visible = true,
            };
            tray.DoubleClick += delegate { OpenSettings(); };

            hook = new KeyboardHook();
            hook.ShouldIntercept = delegate { return !paused && settings.Action != WinTabAction.TaskView; };
            // The hook must return fast, so do the real work a moment later on the UI thread.
            hook.WinTabPressed += delegate
            {
                switcher.BeginInvoke((Action)delegate { RunAction(); });
            };
            // Win+Shift+Tab always opens the real Task View, whatever Win+Tab is set to.
            hook.WinShiftTabPressed += delegate
            {
                switcher.BeginInvoke((Action)delegate
                {
                    switcher.HideWidget();
                    NativeMethods.OpenTaskView();
                });
            };
            hook.WinReleased += delegate
            {
                switcher.NoteWinReleased(); // set straight away, before Start can grab focus
                switcher.BeginInvoke((Action)delegate
                {
                    if (settings.HoldToSwitch && switcher.IsOpen && switcher.OpenedWithWinHeld)
                        switcher.SwitchToSelected();
                });
            };

            // Keep Win+Tab working after long breaks: Windows can silently drop the hook, so put in a
            // fresh one every minute and straight after waking from sleep or unlocking the PC.
            NativeMethods.DisableProcessThrottling();
            rehookTimer = new System.Windows.Forms.Timer { Interval = 60 * 1000 };
            rehookTimer.Tick += delegate { hook.Reinstall(); };
            rehookTimer.Start();
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;

            if (settings.FirstRun)
            {
                settings.FirstRun = false;
                settings.Save();
                tray.ShowBalloonTip(5000, "WinTab Widget is running",
                    "Press Win+Tab to open it. Right-click the tray icon for settings.", ToolTipIcon.Info);
            }

            if (showNow) switcher.BeginInvoke((Action)delegate { switcher.ShowOrCycle(false, false); });
            if (settingsNow) switcher.BeginInvoke((Action)delegate { OpenSettings(); });

            // Another "WinTabWidget.exe --show" sets this to open the widget here.
            showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
            ThreadPool.RegisterWaitForSingleObject(showSignal, delegate
            {
                switcher.BeginInvoke((Action)delegate { switcher.ShowOrCycle(false, false); });
            }, null, -1, false);
        }

        private readonly System.Windows.Forms.Timer rehookTimer;

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) hook.Reinstall();
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.ConsoleConnect)
                hook.Reinstall();
        }

        public const string ShowSignalName = "WinTabWidget_Show";
        private readonly EventWaitHandle showSignal;

        private void RunAction()
        {
            switch (settings.Action)
            {
                case WinTabAction.Widget:
                    switcher.ShowOrCycle(false, NativeMethods.IsWinDown());
                    break;
                case WinTabAction.AltTab:
                    // Ctrl+Alt+Tab opens Alt+Tab and keeps it open
                    NativeMethods.ReleaseWin();
                    NativeMethods.KeyDown(NativeMethods.VK_CONTROL);
                    NativeMethods.KeyDown(NativeMethods.VK_MENU);
                    NativeMethods.Tap(NativeMethods.VK_TAB);
                    NativeMethods.KeyUp(NativeMethods.VK_MENU);
                    NativeMethods.KeyUp(NativeMethods.VK_CONTROL);
                    break;
                case WinTabAction.ShowDesktop:
                    NativeMethods.SendWinCombo(NativeMethods.VK_D);
                    break;
                case WinTabAction.Nothing:
                case WinTabAction.TaskView:
                    break;
            }
        }

        // The widget's "Pin app" tile: pick from the apps list, pin it, and open the widget again to show it.
        private AppPicker picker;
        private void PinFromList()
        {
            if (picker != null && !picker.IsDisposed) { picker.Activate(); return; }
            picker = new AppPicker(settings.Accent) { StartPosition = FormStartPosition.CenterScreen, ShowInTaskbar = true };
            picker.FormClosed += delegate
            {
                var app = picker.DialogResult == DialogResult.OK ? picker.Picked : null;
                picker.Dispose();
                picker = null;
                if (app == null || settings.Pins.Count >= Settings.MaxPins) return;
                settings.Pins.Add(new PinnedApp { Name = app.Name, Command = app.Command });
                settings.Save();
                switcher.RefreshPins(false);
                if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.ReloadPins();
                switcher.ShowOrCycle(false, false);
                switcher.ShowMessage("Pinned " + app.Name + ". Alt+" + settings.Pins.Count + " opens it.");
            };
            picker.Show();
            NativeMethods.ForceForeground(picker.Handle);
        }

        private void OpenSettings()
        {
            if (settingsForm != null && !settingsForm.IsDisposed)
            {
                settingsForm.Activate();
                return;
            }
            settingsForm = new SettingsForm(settings);
            settingsForm.TryItRequested += delegate
            {
                switcher.BeginInvoke((Action)delegate { RunAction(); });
            };
            settingsForm.FormClosed += delegate
            {
                switcher.RefreshPins(true); // pins may have changed
                switcher.Invalidate();      // redraw with the new accent colour
            };
            settingsForm.Show();
            NativeMethods.ForceForeground(settingsForm.Handle);
        }

        protected override void ExitThreadCore()
        {
            rehookTimer.Stop();
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            hook.Dispose();
            tray.Visible = false;
            tray.Dispose();
            switcher.Dispose();
            base.ExitThreadCore();
        }
    }

    internal static class Program
    {
        [STAThread]
        // WinTabWidget.exe --show       opens the widget straight away (handy for testing)
        // WinTabWidget.exe --settings   opens the settings window straight away
        private static void Main(string[] args)
        {
            bool isNew;
            using (new Mutex(true, "WinTabWidget_SingleInstance", out isNew))
            {
                if (!isNew)
                {
                    // WinTabWidget.exe --show while it's already running: ask the running copy to open the widget.
                    if (Array.IndexOf(args, "--show") >= 0)
                    {
                        EventWaitHandle signal;
                        if (EventWaitHandle.TryOpenExisting(TrayApp.ShowSignalName, out signal))
                            using (signal) signal.Set();
                        return;
                    }
                    MessageBox.Show("WinTab Widget is already running. Look for its icon in the system tray.", "WinTab Widget");
                    return;
                }
                NativeMethods.SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp(Array.IndexOf(args, "--show") >= 0, Array.IndexOf(args, "--settings") >= 0));
            }
        }
    }
}
