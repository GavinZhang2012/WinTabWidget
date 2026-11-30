using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace WinTabWidget
{
    internal sealed class WindowInfo
    {
        public IntPtr Handle;
        public string Title;
        public string ProcessName;
        public Icon Icon;
        public Guid DesktopId;       // which virtual desktop it's on (Guid.Empty if Windows won't say)
    }

    // Finds the windows Alt+Tab shows, plus (if allDesktops) the ones on your other virtual desktops.
    internal static class WindowList
    {
        // desktops: every virtual desktop (even empty ones) so the widget can group by them; null if Windows won't say.
        public static List<WindowInfo> Get(IntPtr exclude, bool allDesktops, out List<DesktopInfo> desktops)
        {
            var here = new List<WindowInfo>();
            var away = new SortedDictionary<int, List<WindowInfo>>(); // by desktop number
            desktops = VirtualDesktops.List();
            Guid current = Guid.Empty;
            if (desktops != null)
                foreach (var d in desktops) if (d.IsCurrent) current = d.Id;
            // Hidden windows are only worth looking up when there's more than one desktop.
            var lookup = allDesktops && desktops != null && desktops.Count >= 2 ? desktops : null;

            NativeMethods.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (h == exclude || !IsAppWindow(h)) return true;

                // "Cloaked" windows are hidden by Windows: other virtual desktops, suspended Store apps.
                int cloaked;
                if (NativeMethods.DwmGetWindowAttribute(h, NativeMethods.DWMWA_CLOAKED, out cloaked, 4) != 0) cloaked = 0;

                if (cloaked == 0)
                {
                    var w = Describe(h);
                    w.DesktopId = current; // visible = on this desktop (or pinned to all of them)
                    here.Add(w);
                }
                else if (lookup != null && (cloaked & NativeMethods.DWM_CLOAKED_SHELL) != 0)
                {
                    // Leftover hidden windows aren't on a real desktop, so they're skipped.
                    var d = FindDesktop(lookup, VirtualDesktops.DesktopOf(h));
                    if (d != null && !d.IsCurrent)
                    {
                        var w = Describe(h);
                        w.DesktopId = d.Id;
                        if (!away.ContainsKey(d.Index)) away[d.Index] = new List<WindowInfo>();
                        away[d.Index].Add(w);
                    }
                }
                return true;
            }, IntPtr.Zero);

            // This desktop first (top-most window first, like Alt+Tab), then Desktop 1, 2, 3...
            foreach (var group in away.Values) here.AddRange(group);
            return here;
        }

        // Every window Alt+Tab would show on this desktop (just the handles, quick).
        public static List<IntPtr> AppWindowHandles()
        {
            var found = new List<IntPtr>();
            NativeMethods.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                int cloaked;
                if (NativeMethods.DwmGetWindowAttribute(h, NativeMethods.DWMWA_CLOAKED, out cloaked, 4) != 0) cloaked = 0;
                if (cloaked == 0 && IsAppWindow(h)) found.Add(h);
                return true;
            }, IntPtr.Zero);
            return found;
        }

        private static DesktopInfo FindDesktop(List<DesktopInfo> desktops, Guid id)
        {
            if (id == Guid.Empty) return null;
            foreach (var d in desktops) if (d.Id == id) return d;
            return null;
        }

        private static bool IsAppWindow(IntPtr h)
        {
            if (!NativeMethods.IsWindowVisible(h)) return false;
            if (NativeMethods.GetWindowTextLength(h) == 0) return false;

            int ex = NativeMethods.GetWindowLong(h, NativeMethods.GWL_EXSTYLE);
            bool appWindow = (ex & NativeMethods.WS_EX_APPWINDOW) != 0;
            if (!appWindow)
            {
                if ((ex & NativeMethods.WS_EX_TOOLWINDOW) != 0) return false;
                if ((ex & NativeMethods.WS_EX_NOACTIVATE) != 0) return false;
                if (NativeMethods.GetWindow(h, NativeMethods.GW_OWNER) != IntPtr.Zero) return false;
            }

            var cls = new StringBuilder(256);
            NativeMethods.GetClassName(h, cls, cls.Capacity);
            string c = cls.ToString();
            return c != "Progman" && c != "WorkerW" && c != "Shell_TrayWnd";
        }

        private static WindowInfo Describe(IntPtr h)
        {
            var title = new StringBuilder(NativeMethods.GetWindowTextLength(h) + 1);
            NativeMethods.GetWindowText(h, title, title.Capacity);

            uint pid;
            NativeMethods.GetWindowThreadProcessId(h, out pid);
            string exe = ExePath(pid);
            string process = exe != null ? Path.GetFileNameWithoutExtension(exe) : ProcessNameFallback(pid);

            // Modern Windows apps (Settings, Calculator, Photos…) all run inside "ApplicationFrameHost",
            // which would give every one of them the same name and a blank icon. Use the app's own instead.
            if (string.Equals(process, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
            {
                string appId = AppIdOf(h);
                if (appId != null)
                    return new WindowInfo
                    {
                        Handle = h,
                        Title = title.ToString(),
                        ProcessName = AppName(appId) ?? title.ToString(),
                        Icon = AppIcon(appId) ?? GetIcon(h, exe),
                    };
            }

            return new WindowInfo
            {
                Handle = h,
                Title = title.ToString(),
                ProcessName = process,
                Icon = GetIcon(h, exe),
            };
        }

        // ---- Modern (Store) app names and icons ----

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey { public Guid fmtid; public uint pid; }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropVariant { public ushort vt, r1, r2, r3; public IntPtr p; public IntPtr p2; }

        [DllImport("shell32.dll")]
        private static extern int SHGetPropertyStoreForWindow(IntPtr hWnd, ref Guid riid, out IPropertyStore store);
        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant v);

        // The window's app id (what the taskbar uses to group it), e.g. "windows.immersivecontrolpanel_…!microsoft.windows.immersivecontrolpanel".
        private static string AppIdOf(IntPtr h)
        {
            IPropertyStore store = null;
            try
            {
                var iid = typeof(IPropertyStore).GUID;
                if (SHGetPropertyStoreForWindow(h, ref iid, out store) != 0 || store == null) return null;
                var key = new PropertyKey { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 }; // PKEY_AppUserModel_ID
                PropVariant v;
                if (store.GetValue(ref key, out v) != 0) return null;
                string id = v.vt == 31 /* VT_LPWSTR */ ? Marshal.PtrToStringUni(v.p) : null;
                PropVariantClear(ref v);
                return string.IsNullOrEmpty(id) ? null : id;
            }
            catch (Exception) { return null; }
            finally { if (store != null) Marshal.ReleaseComObject(store); }
        }

        private static Dictionary<string, string> appNames;               // app id → name, from the Start menu's list
        private static readonly Dictionary<string, Icon> appIcons = new Dictionary<string, Icon>(StringComparer.OrdinalIgnoreCase);

        private static string AppName(string appId)
        {
            if (appNames == null || !appNames.ContainsKey(appId))
            {
                // Loaded the first time it's needed, and again if an app was installed since.
                appNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var a in InstalledApps.Load()) appNames[a.Id] = a.Name;
                if (!appNames.ContainsKey(appId)) appNames[appId] = null; // don't reload for this one every time
            }
            return appNames[appId];
        }

        private static Icon AppIcon(string appId)
        {
            Icon icon;
            if (appIcons.TryGetValue(appId, out icon)) return icon;
            using (var bmp = InstalledApps.Icon(new InstalledApp { Id = appId }, 48))
                icon = bmp != null ? System.Drawing.Icon.FromHandle(bmp.GetHicon()) : null;
            if (icon != null) appIcons[appId] = icon; // only kept once it worked, so a not-ready icon is tried again
            return icon;
        }

        private static string ExePath(uint pid)
        {
            IntPtr p = NativeMethods.OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
            if (p == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return NativeMethods.QueryFullProcessImageName(p, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { NativeMethods.CloseHandle(p); }
        }

        private static string ProcessNameFallback(uint pid)
        {
            try { return Process.GetProcessById((int)pid).ProcessName; }
            catch (Exception) { return "?"; }
        }

        private static Icon GetIcon(IntPtr h, string exe)
        {
            IntPtr icon = AskWindowForIcon(h, 1 /* ICON_BIG */);
            if (icon == IntPtr.Zero) icon = AskWindowForIcon(h, 2 /* ICON_SMALL2 */);
            if (icon == IntPtr.Zero) icon = NativeMethods.GetClassLongPtr(h, NativeMethods.GCLP_HICON);
            if (icon == IntPtr.Zero) icon = NativeMethods.GetClassLongPtr(h, NativeMethods.GCLP_HICONSM);
            if (icon != IntPtr.Zero)
            {
                try { return Icon.FromHandle(icon); } catch (Exception) { }
            }
            if (exe != null)
            {
                // Reading an icon out of an .exe is slow, so remember each one.
                Icon cached;
                if (exeIcons.TryGetValue(exe, out cached)) return cached;
                try
                {
                    var found = Icon.ExtractAssociatedIcon(exe);
                    exeIcons[exe] = found;
                    return found;
                }
                catch (Exception) { }
            }
            return SystemIcons.Application;
        }

        private static readonly Dictionary<string, Icon> exeIcons = new Dictionary<string, Icon>(StringComparer.OrdinalIgnoreCase);

        private static IntPtr AskWindowForIcon(IntPtr h, int which)
        {
            UIntPtr result;
            // Timeout so a frozen app can't freeze the widget.
            if (NativeMethods.SendMessageTimeout(h, NativeMethods.WM_GETICON, new IntPtr(which), IntPtr.Zero,
                    NativeMethods.SMTO_ABORTIFHUNG, 50, out result) == IntPtr.Zero)
                return IntPtr.Zero;
            return new IntPtr((long)result.ToUInt64());
        }
    }
}
