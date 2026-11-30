using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace WinTabWidget
{
    // Watches every key press and catches Win+Tab before Windows sees it.
    //
    // The hook runs on its own thread. Windows calls it for EVERY key press on the PC, and if it ever
    // takes too long (about a second) Windows quietly removes it and Win+Tab stops working. On the main
    // thread that could happen whenever the widget is busy (e.g. Explorer is slow to answer), so the
    // hook gets a thread that does nothing else.
    internal sealed class KeyboardHook : IDisposable
    {
        private readonly NativeMethods.LowLevelKeyboardProc proc; // kept in a field so it isn't garbage collected
        private IntPtr hookId;
        private bool swallowTabUp;
        private readonly Thread thread;
        private uint threadId;
        private Exception startError;

        // Return true to take over Win+Tab, false to let Windows show Task View.
        // Called on the hook thread, so it must be quick and only read simple values.
        public Func<bool> ShouldIntercept = delegate { return true; };

        // These are raised on the hook thread: handlers should hand the real work to the UI thread.
        public event Action WinTabPressed;       // Win+Tab
        public event Action WinShiftTabPressed;  // Win+Shift+Tab (opens Windows Task View straight away)
        public event Action WinReleased;         // the Win key was let go

        public KeyboardHook()
        {
            proc = HookCallback;
            var ready = new ManualResetEvent(false);
            thread = new Thread(delegate ()
            {
                threadId = NativeMethods.GetCurrentThreadId();
                hookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, proc, NativeMethods.GetModuleHandle(null), 0);
                if (hookId == IntPtr.Zero)
                    startError = new InvalidOperationException("Could not install keyboard hook (error " + Marshal.GetLastWin32Error() + ")");
                ready.Set();
                if (hookId == IntPtr.Zero) return;

                // A message loop: Windows delivers the hook calls through it.
                NativeMethods.MSG msg;
                while (NativeMethods.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
                NativeMethods.UnhookWindowsHookEx(hookId);
                hookId = IntPtr.Zero;
            });
            thread.IsBackground = true;
            thread.Name = "Keyboard hook";
            thread.Priority = ThreadPriority.AboveNormal;
            thread.Start();
            ready.WaitOne();
            if (startError != null) throw startError;
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var key = (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.KBDLLHOOKSTRUCT));
                int msg = wParam.ToInt32();
                bool down = msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN;
                bool up = msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP;
                bool injected = (key.flags & NativeMethods.LLKHF_INJECTED) != 0;

                if (!injected && key.vkCode == NativeMethods.VK_TAB)
                {
                    if (down && NativeMethods.IsWinDown() && ShouldIntercept())
                    {
                        swallowTabUp = true;
                        NativeMethods.MaskWinKey();
                        Action handler = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT) ? WinShiftTabPressed : WinTabPressed;
                        if (handler != null) handler();
                        return new IntPtr(1); // Windows never sees this Tab
                    }
                    if (up && swallowTabUp)
                    {
                        swallowTabUp = false;
                        return new IntPtr(1);
                    }
                }

                if (!injected && up && (key.vkCode == NativeMethods.VK_LWIN || key.vkCode == NativeMethods.VK_RWIN))
                {
                    var handler = WinReleased;
                    if (handler != null) handler();
                }
            }
            return NativeMethods.CallNextHookEx(hookId, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            if (threadId != 0)
            {
                NativeMethods.PostThreadMessage(threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero); // ends the loop, which unhooks
                thread.Join(1000);
                threadId = 0;
            }
        }
    }
}
