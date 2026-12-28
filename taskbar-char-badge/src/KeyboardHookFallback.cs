using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace StreamDeckCurrentChar
{
    public sealed class RawKeyEvent
    {
        public int VirtualKey { get; set; }
        public int ScanCode { get; set; }
        public bool ShiftDown { get; set; }
        public bool CapsLock { get; set; }
        public bool CtrlDown { get; set; }
        public bool AltDown { get; set; }
        public bool WinDown { get; set; }
        public bool IsToggleHangul { get; set; }
        public bool IsNavigationReset { get; set; }
    }

    /// <summary>
    /// Low-level keyboard hook (WH_KEYBOARD_LL) with a fast non-blocking queue.
    /// Runs the hook message pump on a dedicated thread and never performs slow calls inside the hook proc.
    /// </summary>
    public sealed class KeyboardHookFallback : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_QUIT = 0x0012;

        private const int VK_BACK = 0x08;
        private const int VK_TAB = 0x09;
        private const int VK_RETURN = 0x0D;
        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;
        private const int VK_CAPITAL = 0x14;
        private const int VK_HANGUL = 0x15;
        private const int VK_ESCAPE = 0x1B;
        private const int VK_SPACE = 0x20;
        private const int VK_PRIOR = 0x21;
        private const int VK_NEXT = 0x22;
        private const int VK_END = 0x23;
        private const int VK_HOME = 0x24;
        private const int VK_LEFT = 0x25;
        private const int VK_UP = 0x26;
        private const int VK_RIGHT = 0x27;
        private const int VK_DOWN = 0x28;
        private const int VK_DELETE = 0x2E;
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;

        private const uint WM_IME_CONTROL = 0x0283;
        private static readonly IntPtr IMC_GETCONVERSIONMODE = new IntPtr(0x0001);
        private static readonly IntPtr IMC_GETOPENSTATUS = new IntPtr(0x0005);
        private const int IME_CMODE_NATIVE = 0x0001;
        private const uint SMTO_ABORTIFHUNG = 0x0002;

        private readonly Action<RawKeyEvent> _onKeyEvent;
        private readonly ConcurrentQueue<RawKeyEvent> _queue = new ConcurrentQueue<RawKeyEvent>();
        private readonly AutoResetEvent _queueSignal = new AutoResetEvent(false);

        private LowLevelKeyboardProc _hookProc;
        private IntPtr _hookHandle = IntPtr.Zero;
        private Thread _hookThread;
        private Thread _workerThread;
        private uint _hookThreadId;
        private volatile bool _running;

        public KeyboardHookFallback(Action<RawKeyEvent> onKeyEvent)
        {
            _onKeyEvent = onKeyEvent;
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _hookProc = HookCallback;

            _workerThread = new Thread(WorkerLoop);
            _workerThread.IsBackground = true;
            _workerThread.Name = "HookEventWorker";
            _workerThread.Start();

            _hookThread = new Thread(HookThreadLoop);
            _hookThread.IsBackground = true;
            _hookThread.Name = "KeyboardHookPump";
            _hookThread.Start();
        }

        public void Dispose()
        {
            _running = false;
            _queueSignal.Set();

            if (_hookThreadId != 0)
            {
                PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            }
            if (_hookThread != null && _hookThread.IsAlive)
            {
                _hookThread.Join(500);
            }
            if (_workerThread != null && _workerThread.IsAlive)
            {
                _workerThread.Join(500);
            }
            _queueSignal.Close();
        }

        /// <summary>
        /// Queries the actually focused child window's IME mode via GetGUIThreadInfo -> hwndFocus
        /// (falling back to GetForegroundWindow) using SendMessageTimeout.
        /// Works much better than top-level-only queries in multi-child apps such as Eclipse (SWT).
        /// </summary>
        public static bool? QueryForegroundHangulMode()
        {
            try
            {
                IntPtr fgWnd = GetForegroundWindow();
                if (fgWnd == IntPtr.Zero) return null;

                IntPtr targetWnd = GetFocusedChildWindow(fgWnd);
                if (targetWnd == IntPtr.Zero)
                {
                    targetWnd = fgWnd;
                }

                bool? mode = QueryHangulModeForHwnd(targetWnd);
                if (mode.HasValue || targetWnd == fgWnd)
                {
                    return mode;
                }

                return QueryHangulModeForHwnd(fgWnd);
            }
            catch
            {
                return null;
            }
        }

        private static IntPtr GetFocusedChildWindow(IntPtr fgWnd)
        {
            try
            {
                uint pid;
                uint threadId = GetWindowThreadProcessId(fgWnd, out pid);
                if (threadId == 0) return IntPtr.Zero;

                var info = new GUITHREADINFO();
                info.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                if (!GetGUIThreadInfo(threadId, ref info))
                {
                    return IntPtr.Zero;
                }

                if (info.hwndFocus != IntPtr.Zero) return info.hwndFocus;
                if (info.hwndActive != IntPtr.Zero) return info.hwndActive;
                return IntPtr.Zero;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        private static bool? QueryHangulModeForHwnd(IntPtr hwnd)
        {
            IntPtr imeWnd = ImmGetDefaultIMEWnd(hwnd);
            if (imeWnd == IntPtr.Zero) return null;

            // Check open status first (explicitly 0 means alphanumeric/English mode).
            IntPtr openResult;
            IntPtr openOk = SendMessageTimeout(
                imeWnd,
                WM_IME_CONTROL,
                IMC_GETOPENSTATUS,
                IntPtr.Zero,
                SMTO_ABORTIFHUNG,
                25,
                out openResult);

            if (openOk != IntPtr.Zero && openResult == IntPtr.Zero)
            {
                return false;
            }

            IntPtr result;
            IntPtr ok = SendMessageTimeout(
                imeWnd,
                WM_IME_CONTROL,
                IMC_GETCONVERSIONMODE,
                IntPtr.Zero,
                SMTO_ABORTIFHUNG,
                25,
                out result);

            if (ok == IntPtr.Zero)
            {
                return null;
            }

            return (result.ToInt32() & IME_CMODE_NATIVE) != 0;
        }

        /// <summary>
        /// Translates a virtual key event into a US-QWERTY character (or ASCII letter when Shift/CapsLock apply).
        /// Does not alter keyboard dead-key state.
        /// </summary>
        public static bool TryTranslateToChar(RawKeyEvent ev, out char ch)
        {
            ch = '\0';
            if (ev == null) return false;

            int vk = ev.VirtualKey;
            if (vk >= 'A' && vk <= 'Z')
            {
                bool upper = ev.ShiftDown ^ ev.CapsLock;
                ch = upper ? (char)vk : (char)(vk + 32);
                return true;
            }

            if (vk == VK_SPACE) { ch = ' '; return true; }
            if (vk == VK_RETURN) { ch = '\n'; return true; }
            if (vk == VK_TAB) { ch = '\t'; return true; }

            // Use ToUnicode with explicit modifier array for digits & punctuation.
            byte[] keyState = new byte[256];
            if (ev.ShiftDown) keyState[VK_SHIFT] = 0x80;
            if (ev.CapsLock) keyState[VK_CAPITAL] = 0x01;

            var sb = new StringBuilder(4);
            int rc = ToUnicode((uint)vk, (uint)ev.ScanCode, keyState, sb, sb.Capacity, 0x04);
            if (rc >= 1)
            {
                ch = sb[0];
                return true;
            }

            return false;
        }

        /// <summary>
        /// Returns the physical US-QWERTY letter ('a'-'z' or 'A'-'Z' using Shift only, ignoring CapsLock)
        /// for 2-beolsik Hangul mapping.
        /// </summary>
        public static bool TryGetHangulKeyLetter(RawKeyEvent ev, out char letter)
        {
            letter = '\0';
            if (ev == null || ev.VirtualKey < 'A' || ev.VirtualKey > 'Z')
            {
                return false;
            }
            letter = ev.ShiftDown ? (char)ev.VirtualKey : (char)(ev.VirtualKey + 32);
            return true;
        }

        public static bool IsBackspace(int vk) { return vk == VK_BACK; }
        public static bool IsSpace(int vk) { return vk == VK_SPACE; }
        public static bool IsEnter(int vk) { return vk == VK_RETURN; }
        public static bool IsTab(int vk) { return vk == VK_TAB; }

        private void HookThreadLoop()
        {
            _hookThreadId = GetCurrentThreadId();
            try
            {
                using (Process curProcess = Process.GetCurrentProcess())
                using (ProcessModule curModule = curProcess.MainModule)
                {
                    IntPtr hMod = GetModuleHandle(curModule.ModuleName);
                    _hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, hMod, 0);
                }

                if (_hookHandle == IntPtr.Zero)
                {
                    return;
                }

                MSG msg;
                while (_running && GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
            }
            finally
            {
                if (_hookHandle != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hookHandle);
                    _hookHandle = IntPtr.Zero;
                }
            }
        }

        private void WorkerLoop()
        {
            while (_running)
            {
                RawKeyEvent ev;
                bool processedAny = false;
                while (_queue.TryDequeue(out ev))
                {
                    processedAny = true;
                    try
                    {
                        if (_onKeyEvent != null)
                        {
                            _onKeyEvent(ev);
                        }
                    }
                    catch
                    {
                        // Never crash worker loop on transient errors.
                    }
                }

                if (!processedAny)
                {
                    _queueSignal.WaitOne(100);
                }
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                {
                    int vk = Marshal.ReadInt32(lParam);
                    int scan = Marshal.ReadInt32(lParam, 4);

                    if (vk != VK_SHIFT && vk != VK_CONTROL && vk != VK_MENU
                        && vk != VK_LWIN && vk != VK_RWIN && vk != VK_CAPITAL)
                    {
                        var ev = new RawKeyEvent
                        {
                            VirtualKey = vk,
                            ScanCode = scan,
                            ShiftDown = IsKeyDown(VK_SHIFT),
                            CapsLock = (GetKeyState(VK_CAPITAL) & 0x0001) != 0,
                            CtrlDown = IsKeyDown(VK_CONTROL),
                            AltDown = IsKeyDown(VK_MENU),
                            WinDown = IsKeyDown(VK_LWIN) || IsKeyDown(VK_RWIN),
                            IsToggleHangul = (vk == VK_HANGUL),
                            IsNavigationReset = IsNavigationKey(vk)
                        };
                        _queue.Enqueue(ev);
                        _queueSignal.Set();
                    }
                }
            }

            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        private static bool IsKeyDown(int vk)
        {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        private static bool IsNavigationKey(int vk)
        {
            return vk == VK_ESCAPE
                || vk == VK_LEFT || vk == VK_RIGHT || vk == VK_UP || vk == VK_DOWN
                || vk == VK_HOME || vk == VK_END || vk == VK_PRIOR || vk == VK_NEXT
                || vk == VK_DELETE;
        }

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int ptX;
            public int ptY;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        [DllImport("user32.dll")]
        private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GUITHREADINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public RECT rcCaret;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

        [DllImport("imm32.dll")]
        private static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            uint msg,
            IntPtr wParam,
            IntPtr lParam,
            uint fuFlags,
            uint uTimeout,
            out IntPtr lpdwResult);

        [DllImport("user32.dll")]
        private static extern int ToUnicode(
            uint wVirtKey,
            uint wScanCode,
            byte[] lpKeyState,
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff,
            int cchBuff,
            uint wFlags);
    }
}
