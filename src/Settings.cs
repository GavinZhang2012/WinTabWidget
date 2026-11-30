using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using Microsoft.Win32;

namespace WinTabWidget
{
    // What Win+Tab does. Saved by name in settings.ini.
    // (LaunchApp is no longer offered: launching apps moved to pinned apps in the widget. Old settings
    // that still say LaunchApp are turned into a pinned app when loaded.)
    internal enum WinTabAction { Widget, TaskView, AltTab, ShowDesktop, LaunchApp, Nothing }

    // An app pinned to the widget. Command is anything Launcher understands (path, website, shell:AppsFolder\…).
    internal sealed class PinnedApp
    {
        public string Name;
        public string Command;
    }

    internal sealed class Settings
    {
        // The choices in the settings drop-down, in order.
        public static readonly WinTabAction[] ShownActions =
            { WinTabAction.Widget, WinTabAction.TaskView, WinTabAction.AltTab, WinTabAction.ShowDesktop, WinTabAction.Nothing };

        public static string ActionName(WinTabAction a)
        {
            switch (a)
            {
                case WinTabAction.Widget: return "Open the WinTab widget (window switcher)";
                case WinTabAction.TaskView: return "Windows Task View (normal Win+Tab)";
                case WinTabAction.AltTab: return "Windows Alt+Tab switcher";
                case WinTabAction.ShowDesktop: return "Show the desktop";
                default: return "Do nothing";
            }
        }

        public const int MaxPins = 9; // Alt+1 … Alt+9

        public WinTabAction Action = WinTabAction.Widget;
        public List<PinnedApp> Pins = new List<PinnedApp>();
        public Color Accent = Color.FromArgb(124, 92, 255);
        public int OpacityPercent = 100;
        public bool ShowClock = true;
        public bool HoldToSwitch = false;
        public bool AllDesktops = true;
        public bool FullScreen = true;
        public bool FirstRun = true;

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "WinTabWidget";

        public static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName); }
        }

        public static string FilePath
        {
            get { return Path.Combine(Folder, "settings.ini"); }
        }

        public static Settings Load()
        {
            var s = new Settings();
            if (!File.Exists(FilePath)) return s;
            string oldLaunchPath = "", oldLaunchName = "";
            try
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    switch (key)
                    {
                        case "Action":
                            WinTabAction a;
                            if (Enum.TryParse(val, out a)) s.Action = a;
                            break;
                        case "Pin":
                            // Pin=Name|Command
                            int bar = val.IndexOf('|');
                            if (bar > 0 && bar < val.Length - 1 && s.Pins.Count < MaxPins)
                                s.Pins.Add(new PinnedApp { Name = val.Substring(0, bar), Command = val.Substring(bar + 1) });
                            break;
                        case "LaunchPath": oldLaunchPath = val; break; // older versions
                        case "LaunchName": oldLaunchName = val; break;
                        case "Accent":
                            try { s.Accent = ColorTranslator.FromHtml(val); } catch (Exception) { }
                            break;
                        case "Opacity":
                            int o;
                            if (int.TryParse(val, out o)) s.OpacityPercent = Math.Max(50, Math.Min(100, o));
                            break;
                        case "ShowClock": s.ShowClock = val == "true"; break;
                        case "HoldToSwitch": s.HoldToSwitch = val == "true"; break;
                        case "AllDesktops": s.AllDesktops = val == "true"; break;
                        case "FullScreen": s.FullScreen = val == "true"; break;
                        case "FirstRun": s.FirstRun = val == "true"; break;
                    }
                }
            }
            catch (Exception) { /* broken file: use defaults */ }

            // Older versions had one "App to launch" that replaced the widget. It becomes the first pinned app.
            if (oldLaunchPath.Length > 0 && s.Pins.Count == 0)
                s.Pins.Add(new PinnedApp { Name = oldLaunchName.Length > 0 ? oldLaunchName : NameFor(oldLaunchPath), Command = oldLaunchPath });
            if (s.Action == WinTabAction.LaunchApp) s.Action = WinTabAction.Widget;
            return s;
        }

        // A short name for something typed or browsed for: "chrome" for a path, "Google" for google.com.
        public static string NameFor(string command)
        {
            string c = command.Trim().Trim('"');
            Uri uri;
            if (Uri.TryCreate(c, UriKind.Absolute, out uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
            {
                string host = uri.Host.StartsWith("www.") ? uri.Host.Substring(4) : uri.Host;
                string first = host.Split('.')[0];
                return first.Length > 0 ? char.ToUpper(first[0]) + first.Substring(1) : host;
            }
            try
            {
                string name = Path.GetFileNameWithoutExtension(c);
                if (!string.IsNullOrEmpty(name)) return name;
            }
            catch (ArgumentException) { }
            return c;
        }

        public void Save()
        {
            Directory.CreateDirectory(Folder);
            var lines = new List<string>
            {
                "Action=" + Action,
                "Accent=" + ColorTranslator.ToHtml(Accent),
                "Opacity=" + OpacityPercent,
                "ShowClock=" + (ShowClock ? "true" : "false"),
                "HoldToSwitch=" + (HoldToSwitch ? "true" : "false"),
                "AllDesktops=" + (AllDesktops ? "true" : "false"),
                "FullScreen=" + (FullScreen ? "true" : "false"),
                "FirstRun=" + (FirstRun ? "true" : "false"),
            };
            foreach (var p in Pins) lines.Add("Pin=" + p.Name.Replace("|", "/") + "|" + p.Command);
            File.WriteAllLines(FilePath, lines);
        }

        // "Start with Windows" lives in the registry, not the ini file.
        public static bool StartWithWindows
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && key.GetValue(AppName) != null;
            }
            set
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) key.SetValue(AppName, "\"" + System.Windows.Forms.Application.ExecutablePath + "\"");
                    else key.DeleteValue(AppName, false);
                }
            }
        }
    }
}
