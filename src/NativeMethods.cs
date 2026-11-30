using System;
using System.Runtime.InteropServices;
using System.Text;

namespace WinTabWidget
{
    // All the Windows API calls the app needs, in one place.
    internal static class NativeMethods
    {
        public const int WH_KEYBOARD_LL = 13;
        public const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
        public const int WM_GETICON = 0x007F, WM_CLOSE = 0x0010;
        public const uint LLKHF_INJECTED = 0x10;
        public const uint KEYEVENTF_KEYUP = 0x0002;

        public const byte VK_TAB = 0x09, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;
        public const byte VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_D = 0x44;
        public const byte VK_MASK = 0xE8; // unassigned key, stops the Start menu opening

        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000;
        public const uint GW_OWNER = 4;
        public const int DWMWA_CLOAKED = 14, DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWM_CLOAKED_SHELL = 0x2; // hidden by the shell, e.g. on another virtual desktop
        public const int SW_RESTORE = 9;
        public const int GCLP_HICON = -14, GCLP_HICONSM = -34;
        public const uint SMTO_ABORTIFHUNG = 0x2;

        // Marks keys we inject ourselves so the hook can ignore them.
        public static readonly UIntPtr OurMarker = new UIntPtr(0xC00C1E);

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode, scanCode, flags, time;
            public IntPtr dwExtraInfo;
        }

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        public const uint WM_QUIT = 0x0012;
        [StructLayout(LayoutKind.Sequential)]
        public struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam, lParam;
            public uint time;
            public int x, y;
        }
        [DllImport("user32.dll")] public static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
        [DllImport("user32.dll")] public static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr w, IntPtr l);
        public const uint WM_APP = 0x8000;

        // Windows 11 "efficiency mode" (EcoQoS) slows down background apps with no visible window.
        // A slowed-down keyboard hook can miss Windows' time limit and get removed, so opt out.
        [StructLayout(LayoutKind.Sequential)]
        private struct POWER_THROTTLING_STATE { public uint Version, ControlMask, StateMask; }
        [DllImport("kernel32.dll")] private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref POWER_THROTTLING_STATE info, int size);
        [DllImport("kernel32.dll")] private static extern bool SetThreadInformation(IntPtr thread, int infoClass, ref POWER_THROTTLING_STATE info, int size);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();

        public static void DisableProcessThrottling()
        {
            // ProcessPowerThrottling = 4; ControlMask EXECUTION_SPEED with StateMask 0 = never throttle
            var s = new POWER_THROTTLING_STATE { Version = 1, ControlMask = 1, StateMask = 0 };
            try { SetProcessInformation(GetCurrentProcess(), 4, ref s, Marshal.SizeOf(s)); } catch (Exception) { } // Windows 10 before 1709: not there
        }

        public static void DisableThreadThrottling()
        {
            // ThreadPowerThrottling = 3
            var s = new POWER_THROTTLING_STATE { Version = 1, ControlMask = 1, StateMask = 0 };
            try { SetThreadInformation(GetCurrentThread(), 3, ref s, Marshal.SizeOf(s)); } catch (Exception) { }
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder s, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder s, int max);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int index);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr w, string l);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr w, IntPtr l, uint flags, uint timeout, out UIntPtr result);
        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] static extern IntPtr GetClassLongPtr64(IntPtr hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "GetClassLongW")] static extern uint GetClassLong32(IntPtr hWnd, int index);

        public const uint LWA_ALPHA = 0x2;
        [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint key, byte alpha, uint flags);

        // "DarkMode_Explorer" gives a control dark scrollbars (Windows 10 1809+ / 11).
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr hWnd, string app, string idList);

        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hWnd, int attr, out int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hWnd, int attr, ref int value, int size);

        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder name, ref int size);

        public static IntPtr GetClassLongPtr(IntPtr hWnd, int index)
        {
            if (IntPtr.Size == 8) return GetClassLongPtr64(hWnd, index);
            return new IntPtr(GetClassLong32(hWnd, index));
        }

        public static bool IsKeyDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
        public static bool IsWinDown() { return IsKeyDown(VK_LWIN) || IsKeyDown(VK_RWIN); }

        public static void KeyDown(byte vk) { keybd_event(vk, 0, 0, OurMarker); }
        public static void KeyUp(byte vk) { keybd_event(vk, 0, KEYEVENTF_KEYUP, OurMarker); }
        public static void Tap(byte vk) { KeyDown(vk); KeyUp(vk); }

        // Tapping an unused key while Win is held stops Windows opening Start when Win is released.
        public static void MaskWinKey() { Tap(VK_MASK); }

        // Lets go of Win (for actions that send other shortcuts).
        public static void ReleaseWin()
        {
            if (IsKeyDown(VK_LWIN)) KeyUp(VK_LWIN);
            if (IsKeyDown(VK_RWIN)) KeyUp(VK_RWIN);
        }

        // Presses Win + key, e.g. Win+D, Win+Tab.
        public static void SendWinCombo(byte vk)
        {
            ReleaseWin();
            KeyDown(VK_LWIN); Tap(vk); KeyUp(VK_LWIN);
        }

        // Presses Win + Ctrl + key, e.g. Win+Ctrl+D (new desktop).
        public static void SendWinCtrlCombo(byte vk)
        {
            ReleaseWin();
            KeyDown(VK_LWIN); KeyDown(VK_CONTROL); Tap(vk); KeyUp(VK_CONTROL); KeyUp(VK_LWIN);
        }

        // Opens Windows Task View. Lets go of Shift first, so Windows sees a plain Win+Tab.
        public static void OpenTaskView()
        {
            if (IsKeyDown(VK_SHIFT)) KeyUp(VK_SHIFT);
            SendWinCombo(VK_TAB);
        }

        // Windows only lets the active app change focus, so borrow the active app's input for a moment.
        public static void ForceForeground(IntPtr hWnd)
        {
            if (IsIconic(hWnd)) ShowWindow(hWnd, SW_RESTORE);
            uint pid;
            uint fgThread = GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            uint me = GetCurrentThreadId();
            bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
            BringWindowToTop(hWnd);
            SetForegroundWindow(hWnd);
            if (attached) AttachThreadInput(me, fgThread, false);

            // Still not in front? Windows lets an app take focus right after it sends a key,
            // so tap Alt and try once more.
            if (GetForegroundWindow() != hWnd)
            {
                Tap(VK_MENU);
                SetForegroundWindow(hWnd);
            }
        }
    }
}
