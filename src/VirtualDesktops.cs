using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WinTabWidget
{
    // The public Windows API that says which virtual desktop a window is on.
    [ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr hWnd, out int onCurrent);
        [PreserveSig] int GetWindowDesktopId(IntPtr hWnd, out Guid desktopId);
        [PreserveSig] int MoveWindowToDesktop(IntPtr hWnd, ref Guid desktopId); // only works for our own windows
    }

    [ComImport, Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a")]
    internal class VirtualDesktopManagerClass { }

    // ---- Hidden Windows API (what Task View itself uses) ----
    // Needed to create desktops and move OTHER apps' windows. Microsoft doesn't document it and changes it
    // between Windows versions, so every call is checked and the app falls back to shortcuts if it fails.
    // These IDs are the Windows 11 24H2+ ones (tested on build 26300).

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid riid, out IntPtr obj);
    }

    [ComImport, Guid("53F5CA0B-158F-4124-900C-057158060B27"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IVirtualDesktopManagerInternal
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int MoveViewToDesktop(IntPtr view, IntPtr desktop);
        [PreserveSig] int CanViewMoveDesktops(IntPtr view, out int canMove);
        [PreserveSig] int GetCurrentDesktop(out IntPtr desktop);
        [PreserveSig] int GetDesktops(out IObjectArray desktops);
        [PreserveSig] int GetAdjacentDesktop(IntPtr from, int direction, out IntPtr desktop);
        [PreserveSig] int SwitchDesktop(IntPtr desktop);
        [PreserveSig] int SwitchDesktopAndMoveForegroundView(IntPtr desktop);
        [PreserveSig] int CreateDesktop(out IntPtr desktop);
        [PreserveSig] int MoveDesktop(IntPtr desktop, int index);
        [PreserveSig] int RemoveDesktop(IntPtr desktop, IntPtr fallback);
        [PreserveSig] int FindDesktop(ref Guid id, out IntPtr desktop);
        [PreserveSig] int GetDesktopSwitchIncludeExcludeViews(IntPtr desktop, out IntPtr include, out IntPtr exclude); // unused, keeps the order
        [PreserveSig] int SetDesktopName(IntPtr desktop, IntPtr name); // name is an HSTRING
    }

    [ComImport, Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IApplicationViewCollection
    {
        [PreserveSig] int GetViews(out IntPtr array);
        [PreserveSig] int GetViewsByZOrder(out IntPtr array);
        [PreserveSig] int GetViewsByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr array);
        [PreserveSig] int GetViewForHwnd(IntPtr hWnd, out IntPtr view);
    }

    [ComImport, Guid("3F07F4BE-B107-441A-AF0F-39D82529072C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IVirtualDesktop
    {
        [PreserveSig] int IsViewVisible(IntPtr view, out int visible);
        [PreserveSig] int GetId(out Guid id);
    }

    [ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IObjectArray
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, ref Guid riid, out IntPtr obj);
    }

    // A virtual desktop as the widget shows it.
    internal sealed class DesktopInfo
    {
        public Guid Id;
        public int Index;      // 0 = "Desktop 1"
        public string Name;    // your name for it, or "Desktop N"
        public bool IsCurrent;
    }

    internal static class VirtualDesktops
    {
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
        private static IVirtualDesktopManager publicManager;
        private static IVirtualDesktopManagerInternal manager;
        private static IApplicationViewCollection views;

        private static IVirtualDesktopManager Public
        {
            get
            {
                if (publicManager == null) publicManager = (IVirtualDesktopManager)new VirtualDesktopManagerClass();
                return publicManager;
            }
        }

        // Connects to the hidden API. Returns false if this Windows version doesn't have it.
        private static bool Connect()
        {
            if (manager != null && views != null) return true;
            try
            {
                var shell = (IShellServiceProvider)Activator.CreateInstance(
                    Type.GetTypeFromCLSID(new Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239"))); // ImmersiveShell
                var service = new Guid("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
                var iid = typeof(IVirtualDesktopManagerInternal).GUID;
                IntPtr p;
                if (shell.QueryService(ref service, ref iid, out p) != 0 || p == IntPtr.Zero) return false;
                manager = (IVirtualDesktopManagerInternal)Marshal.GetObjectForIUnknown(p);
                Marshal.Release(p);

                var viid = typeof(IApplicationViewCollection).GUID;
                if (shell.QueryService(ref viid, ref viid, out p) != 0 || p == IntPtr.Zero) { manager = null; return false; }
                views = (IApplicationViewCollection)Marshal.GetObjectForIUnknown(p);
                Marshal.Release(p);
                return true;
            }
            catch (Exception) { manager = null; views = null; return false; }
        }

        // If Explorer restarts, the old connection dies. Drop it so the next call reconnects.
        private static void Reset() { manager = null; views = null; }

        private static Guid IdOf(IntPtr desktop)
        {
            var d = (IVirtualDesktop)Marshal.GetObjectForIUnknown(desktop);
            Guid id;
            return d.GetId(out id) == 0 ? id : Guid.Empty;
        }

        // Runs a call against the hidden API, reconnecting once if Explorer was restarted.
        private static bool Try(Func<bool> call)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!Connect()) return false;
                try { return call(); }
                catch (Exception) { Reset(); }
            }
            return false;
        }

        // All desktops in Task View order, or null if Windows won't say.
        public static List<DesktopInfo> List()
        {
            var ids = new List<Guid>();
            Guid current = Guid.Empty;
            bool ok = Try(delegate
            {
                ids.Clear();
                IObjectArray array;
                if (manager.GetDesktops(out array) != 0) return false;
                int n;
                array.GetCount(out n);
                var iid = typeof(IVirtualDesktop).GUID;
                for (int i = 0; i < n; i++)
                {
                    IntPtr d;
                    if (array.GetAt(i, ref iid, out d) != 0) continue;
                    ids.Add(IdOf(d));
                    Marshal.Release(d);
                }
                IntPtr cur;
                if (manager.GetCurrentDesktop(out cur) == 0) { current = IdOf(cur); Marshal.Release(cur); }
                return ids.Count > 0;
            });
            if (!ok) ids = IdsFromRegistry(out current);
            if (ids == null) return null;

            var list = new List<DesktopInfo>();
            for (int i = 0; i < ids.Count; i++)
                list.Add(new DesktopInfo { Id = ids[i], Index = i, Name = NameOf(ids[i], i), IsCurrent = ids[i] == current });
            return list;
        }

        // Fallback when the hidden API isn't there: Explorer keeps the desktop list in the registry.
        private static List<Guid> IdsFromRegistry(out Guid current)
        {
            current = Guid.Empty;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Key))
                {
                    var bytes = key == null ? null : key.GetValue("VirtualDesktopIDs") as byte[];
                    if (bytes == null) return null;
                    var ids = new List<Guid>();
                    for (int i = 0; i + 16 <= bytes.Length; i += 16)
                    {
                        var part = new byte[16];
                        Array.Copy(bytes, i, part, 0, 16);
                        ids.Add(new Guid(part));
                    }
                    var cur = key.GetValue("CurrentVirtualDesktop") as byte[];
                    if (cur != null && cur.Length == 16) current = new Guid(cur);
                    return ids;
                }
            }
            catch (Exception) { return null; }
        }

        private static string NameOf(Guid id, int index)
        {
            string name = CustomName(id);
            return name.Length > 0 ? name : "Desktop " + (index + 1);
        }

        // The name you gave a desktop, or "" if it still has the default "Desktop N".
        public static string CustomName(Guid id)
        {
            try
            {
                using (var sub = Registry.CurrentUser.OpenSubKey(Key + @"\Desktops\" + id.ToString("B").ToUpperInvariant()))
                {
                    var name = sub == null ? null : sub.GetValue("Name") as string;
                    if (!string.IsNullOrEmpty(name)) return name;
                }
            }
            catch (Exception) { }
            return "";
        }

        // Which desktop a window is on (Guid.Empty if Windows won't say, e.g. pinned to all desktops).
        public static Guid DesktopOf(IntPtr hWnd)
        {
            try
            {
                Guid id;
                if (Public.GetWindowDesktopId(hWnd, out id) == 0) return id;
            }
            catch (Exception) { }
            return Guid.Empty;
        }

        // Makes a new desktop WITHOUT switching to it. Returns its id, or Guid.Empty if that didn't work.
        public static Guid Create()
        {
            Guid made = Guid.Empty;
            Try(delegate
            {
                IntPtr d;
                if (manager.CreateDesktop(out d) != 0 || d == IntPtr.Zero) return false;
                made = IdOf(d);
                Marshal.Release(d);
                return true;
            });
            return made;
        }

        [DllImport("combase.dll", CharSet = CharSet.Unicode)]
        private static extern int WindowsCreateString(string text, int length, out IntPtr hstring);
        [DllImport("combase.dll")]
        private static extern int WindowsDeleteString(IntPtr hstring);

        public const int MaxNameLength = 60;

        // Renames a desktop the same way Task View does, so the name shows there too.
        // An empty name goes back to the default "Desktop N". Returns false if Windows wouldn't do it.
        public static bool Rename(Guid desktopId, string name)
        {
            name = (name ?? "").Trim();
            if (name.Length > MaxNameLength) name = name.Substring(0, MaxNameLength);
            return Try(delegate
            {
                IntPtr desktop = IntPtr.Zero, text = IntPtr.Zero;
                try
                {
                    if (manager.FindDesktop(ref desktopId, out desktop) != 0 || desktop == IntPtr.Zero) return false;
                    if (name.Length > 0 && WindowsCreateString(name, name.Length, out text) != 0) return false;
                    return manager.SetDesktopName(desktop, text) == 0; // a null HSTRING is the empty string
                }
                finally
                {
                    if (text != IntPtr.Zero) WindowsDeleteString(text);
                    if (desktop != IntPtr.Zero) Marshal.Release(desktop);
                }
            });
        }

        // Moves any app's window to another desktop.
        public static bool Move(IntPtr hWnd, Guid desktopId)
        {
            return Try(delegate
            {
                IntPtr view = IntPtr.Zero, desktop = IntPtr.Zero;
                try
                {
                    if (views.GetViewForHwnd(hWnd, out view) != 0 || view == IntPtr.Zero) return false;
                    if (manager.FindDesktop(ref desktopId, out desktop) != 0 || desktop == IntPtr.Zero) return false;
                    if (manager.MoveViewToDesktop(view, desktop) != 0) return false;
                    return DesktopOf(hWnd) == desktopId;
                }
                finally
                {
                    if (view != IntPtr.Zero) Marshal.Release(view);
                    if (desktop != IntPtr.Zero) Marshal.Release(desktop);
                }
            });
        }
    }
}
