using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using StreamDeckCurrentChar;

namespace TaskbarCharBadge
{
    /// <summary>
    /// Borderless, non-activating, click-through TopMost layered window pinned over the Windows taskbar.
    /// Uses UpdateLayeredWindow (32-bit premultiplied ARGB) for silky smooth rounded corners and text.
    /// </summary>
    internal sealed class TaskbarBadgeForm : Form
    {
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOPMOST = 0x00000008;

        private const int GWL_EXSTYLE = -20;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;
        private const uint ULW_ALPHA = 0x00000002;

        private readonly BadgeConfig _config;
        private readonly System.Windows.Forms.Timer _zOrderTimer;
        private readonly IntPtr _selfHandleCache;

        private CharDisplayState _state = CharDisplayState.Empty(false, CharSource.None);
        private bool _isPaused;
        private bool _isMoveMode;
        private bool _isDragging;
        private Point _dragStartScreen;
        private Point _dragStartForm;
        private int _currentPixelSize;

        public TaskbarBadgeForm(BadgeConfig config)
        {
            _config = config ?? new BadgeConfig();

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Text = "TaskbarCharBadge";

            _currentPixelSize = ComputeScaledSize(_config.BaseSize);
            Size = new Size(_currentPixelSize, _currentPixelSize);
            ApplyPosition();

            _selfHandleCache = Handle;
            ApplyLayeredBitmap();

            _zOrderTimer = new System.Windows.Forms.Timer();
            _zOrderTimer.Interval = 350;
            _zOrderTimer.Tick += OnZOrderTick;
            _zOrderTimer.Start();
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
                if (!_isMoveMode)
                {
                    cp.ExStyle |= WS_EX_TRANSPARENT;
                }
                return cp;
            }
        }

        public void UpdateState(CharDisplayState state)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<CharDisplayState>(UpdateState), state);
                }
                catch
                {
                    // Form may be closing.
                }
                return;
            }

            _state = state ?? CharDisplayState.Empty(false, CharSource.None);
            ApplyLayeredBitmap();
        }

        public void SetPaused(bool paused)
        {
            _isPaused = paused;
            ApplyLayeredBitmap();
        }

        public void SetMoveMode(bool moveMode)
        {
            _isMoveMode = moveMode;
            Cursor = moveMode ? Cursors.SizeAll : Cursors.Default;

            int exStyle = GetWindowLong(Handle, GWL_EXSTYLE);
            if (moveMode)
            {
                exStyle &= ~WS_EX_TRANSPARENT;
            }
            else
            {
                exStyle |= WS_EX_TRANSPARENT;
            }
            SetWindowLong(Handle, GWL_EXSTYLE, exStyle);
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);

            if (moveMode && !Visible)
            {
                Show();
            }
            ApplyLayeredBitmap();
        }

        public void ApplyConfigAndReposition(bool resetPosition)
        {
            if (resetPosition)
            {
                _config.HasCustomPosition = false;
                _config.Save();
            }

            _currentPixelSize = ComputeScaledSize(_config.BaseSize);
            Size = new Size(_currentPixelSize, _currentPixelSize);
            ApplyPosition();
            ApplyLayeredBitmap();
            EnsureTopMost();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (_isMoveMode && e.Button == MouseButtons.Left)
            {
                _isDragging = true;
                _dragStartScreen = Cursor.Position;
                _dragStartForm = Location;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_isDragging)
            {
                Point now = Cursor.Position;
                int newX = _dragStartForm.X + (now.X - _dragStartScreen.X);
                int newY = _dragStartForm.Y + (now.Y - _dragStartScreen.Y);
                Location = new Point(newX, newY);
                ApplyLayeredBitmap();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_isDragging && e.Button == MouseButtons.Left)
            {
                _isDragging = false;
                _config.HasCustomPosition = true;
                _config.CustomX = Left;
                _config.CustomY = Top;
                _config.Save();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _zOrderTimer != null)
            {
                _zOrderTimer.Stop();
                _zOrderTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        private void OnZOrderTick(object sender, EventArgs e)
        {
            if (IsDisposed) return;

            if (_config.AutoHideFullscreen && !_isMoveMode && IsForegroundFullscreen())
            {
                if (Visible)
                {
                    Hide();
                }
                return;
            }

            if (!Visible)
            {
                Show();
                ApplyLayeredBitmap();
            }
            EnsureTopMost();
        }

        private void EnsureTopMost()
        {
            SetWindowPos(
                Handle,
                HWND_TOPMOST,
                Left,
                Top,
                _currentPixelSize,
                _currentPixelSize,
                SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        private void ApplyPosition()
        {
            if (_config.HasCustomPosition)
            {
                Point clamped = ClampToVirtualScreen(new Point(_config.CustomX, _config.CustomY), _currentPixelSize);
                Location = clamped;
                return;
            }

            Rectangle bounds = Screen.PrimaryScreen.Bounds;
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            Location = CalculateDefaultPosition(bounds, work, _currentPixelSize);
        }

        public static Point CalculateDefaultPosition(Rectangle bounds, Rectangle work, int badgeSize)
        {
            // Bottom taskbar (standard)
            if (work.Bottom < bounds.Bottom)
            {
                int taskbarH = bounds.Bottom - work.Bottom;
                int x = bounds.Right - badgeSize - Math.Max(195, taskbarH * 4);
                int y = work.Bottom + (taskbarH - badgeSize) / 2;
                return ClampToRect(new Point(x, y), badgeSize, bounds);
            }
            // Top taskbar
            if (work.Top > bounds.Top)
            {
                int taskbarH = work.Top - bounds.Top;
                int x = bounds.Right - badgeSize - Math.Max(195, taskbarH * 4);
                int y = bounds.Top + (taskbarH - badgeSize) / 2;
                return ClampToRect(new Point(x, y), badgeSize, bounds);
            }
            // Left taskbar
            if (work.Left > bounds.Left)
            {
                int taskbarW = work.Left - bounds.Left;
                int x = bounds.Left + (taskbarW - badgeSize) / 2;
                int y = bounds.Bottom - badgeSize - Math.Max(140, taskbarW * 3);
                return ClampToRect(new Point(x, y), badgeSize, bounds);
            }
            // Right taskbar
            if (work.Right < bounds.Right)
            {
                int taskbarW = bounds.Right - work.Right;
                int x = work.Right + (taskbarW - badgeSize) / 2;
                int y = bounds.Bottom - badgeSize - Math.Max(140, taskbarW * 3);
                return ClampToRect(new Point(x, y), badgeSize, bounds);
            }

            // Auto-hidden taskbar fallback: hover near bottom-right above clock edge
            int fallbackX = bounds.Right - badgeSize - 195;
            int fallbackY = bounds.Bottom - badgeSize - 6;
            return ClampToRect(new Point(fallbackX, fallbackY), badgeSize, bounds);
        }

        private static Point ClampToRect(Point p, int size, Rectangle bounds)
        {
            int x = Math.Max(bounds.Left, Math.Min(p.X, bounds.Right - size));
            int y = Math.Max(bounds.Top, Math.Min(p.Y, bounds.Bottom - size));
            return new Point(x, y);
        }

        private static Point ClampToVirtualScreen(Point p, int size)
        {
            Rectangle v = SystemInformation.VirtualScreen;
            return ClampToRect(p, size, v);
        }

        private int ComputeScaledSize(int baseSize)
        {
            float dpiScale = 1.0f;
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    dpiScale = g.DpiX / 96.0f;
                }
            }
            catch
            {
                dpiScale = 1.0f;
            }
            return Math.Max(24, (int)Math.Round(baseSize * dpiScale));
        }

        private void ApplyLayeredBitmap()
        {
            if (IsDisposed || !IsHandleCreated) return;

            using (Bitmap bitmap = BadgeRenderer.RenderBadge(_state, _config, _currentPixelSize, _isPaused, _isMoveMode))
            {
                IntPtr screenDc = GetDC(IntPtr.Zero);
                IntPtr memDc = CreateCompatibleDC(screenDc);
                IntPtr hBitmap = IntPtr.Zero;
                IntPtr oldBitmap = IntPtr.Zero;

                try
                {
                    hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                    oldBitmap = SelectObject(memDc, hBitmap);

                    var size = new WinSize { cx = bitmap.Width, cy = bitmap.Height };
                    var pointSource = new WinPoint { x = 0, y = 0 };
                    var topPos = new WinPoint { x = Left, y = Top };
                    var blend = new BLENDFUNCTION
                    {
                        BlendOp = AC_SRC_OVER,
                        BlendFlags = 0,
                        SourceConstantAlpha = 255,
                        AlphaFormat = AC_SRC_ALPHA
                    };

                    UpdateLayeredWindow(
                        Handle,
                        screenDc,
                        ref topPos,
                        ref size,
                        memDc,
                        ref pointSource,
                        0,
                        ref blend,
                        ULW_ALPHA);
                }
                finally
                {
                    if (oldBitmap != IntPtr.Zero) SelectObject(memDc, oldBitmap);
                    if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                    DeleteDC(memDc);
                    ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
        }

        private bool IsForegroundFullscreen()
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero || fg == _selfHandleCache) return false;
                if (fg == GetDesktopWindow() || fg == GetShellWindow()) return false;

                // Ignore taskbar itself
                IntPtr tray = FindWindow("Shell_TrayWnd", null);
                if (fg == tray) return false;

                RECT appRect;
                if (!GetWindowRect(fg, out appRect)) return false;

                Screen screen = Screen.FromHandle(fg);
                Rectangle b = screen.Bounds;

                return appRect.Left <= b.Left && appRect.Top <= b.Top
                    && appRect.Right >= b.Right && appRect.Bottom >= b.Bottom;
            }
            catch
            {
                return false;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinPoint
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinSize
        {
            public int cx;
            public int cy;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool UpdateLayeredWindow(
            IntPtr hwnd, IntPtr hdcDst, ref WinPoint pptDst, ref WinSize psize,
            IntPtr hdcSrc, ref WinPoint pptSrc, uint crKey, ref BLENDFUNCTION pblend, uint dwFlags);

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetDesktopWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    }
}
