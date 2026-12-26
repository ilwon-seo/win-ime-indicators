using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using StreamDeckCurrentChar;

namespace TaskbarCharBadge
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--smoke-test")
            {
                return RunSmokeTest();
            }

            SetProcessDPIAware();

            bool createdNew;
            using (var mutex = new Mutex(true, @"Local\TaskbarCharBadge_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new BadgeApplicationContext());
            }

            return 0;
        }

        private static int RunSmokeTest()
        {
            // Verify renderer across every visual state without opening a window.
            var cfg = new BadgeConfig();
            CharDisplayState[] states =
            {
                CharDisplayState.Empty(false, CharSource.None),
                CharDisplayState.Empty(true, CharSource.UiaTextPattern),
                new CharDisplayState { Text = "가", Kind = CharKind.Normal, Source = CharSource.HookFallback, IsComposing = true, IsHangulMode = true },
                new CharDisplayState { Text = "닭", Kind = CharKind.Normal, Source = CharSource.UiaTextPattern, IsComposing = false, IsHangulMode = true },
                new CharDisplayState { Text = "A", Kind = CharKind.Normal, Source = CharSource.UiaValuePattern, IsComposing = false, IsHangulMode = false },
                new CharDisplayState { Text = " ", Kind = CharKind.Special, Source = CharSource.HookFallback, IsComposing = false, IsHangulMode = false },
                CharDisplayState.Password(true)
            };

            int[] sizes = { 32, 38, 46, 64, 96, 128, 192, 256 };
            for (int s = 0; s < sizes.Length; s++)
            {
                for (int i = 0; i < states.Length; i++)
                {
                    using (Bitmap bmp = BadgeRenderer.RenderBadge(states[i], cfg, sizes[s], false, false))
                    {
                        if (bmp.Width != sizes[s] || bmp.Height != sizes[s]) return 2;
                    }
                }
                using (Bitmap moveBmp = BadgeRenderer.RenderBadge(states[2], cfg, sizes[s], false, true))
                {
                    if (moveBmp.Width != sizes[s]) return 3;
                }
                using (Bitmap pausedBmp = BadgeRenderer.RenderBadge(states[2], cfg, sizes[s], true, false))
                {
                    if (pausedBmp.Width != sizes[s]) return 4;
                }
            }

            using (Bitmap tray = BadgeRenderer.RenderTrayIconBitmap(32, false))
            {
                if (tray.Width != 32 || tray.Height != 32) return 5;
            }

            // Verify taskbar default placement calculation (bottom/top/left/right/auto-hide).
            Point bottom = TaskbarBadgeForm.CalculateDefaultPosition(new Rectangle(0, 0, 1920, 1080), new Rectangle(0, 0, 1920, 1032), 40);
            if (bottom.Y < 1032 || bottom.Y > 1040) return 6;
            Point top = TaskbarBadgeForm.CalculateDefaultPosition(new Rectangle(0, 0, 1920, 1080), new Rectangle(0, 48, 1920, 1032), 40);
            if (top.Y < 0 || top.Y > 10) return 7;
            Point left = TaskbarBadgeForm.CalculateDefaultPosition(new Rectangle(0, 0, 1920, 1080), new Rectangle(64, 0, 1856, 1080), 40);
            if (left.X < 0 || left.X > 24) return 8;
            Point right = TaskbarBadgeForm.CalculateDefaultPosition(new Rectangle(0, 0, 1920, 1080), new Rectangle(0, 0, 1856, 1080), 40);
            if (right.X < 1856 || right.X > 1880) return 9;

            // Verify background color parsing, luminance contrast, light/custom/transparent rendering.
            if (BadgeRenderer.GetLuminance(BadgeRenderer.ParseHexColor("#FFFFFF", Color.Black)) <= 0.58) return 11;
            if (BadgeRenderer.GetLuminance(BadgeRenderer.ParseHexColor("#000000", Color.White)) >= 0.58) return 12;
            if (BadgeConfig.NormalizeHex("invalid") != "#424242") return 13;

            string[] bgColors = { "#424242", "#1E8E4E", "#FFFFFF", "#FF8800" };
            int[] opacities = { 255, 170, 128, 0 };
            for (int c = 0; c < bgColors.Length; c++)
            {
                for (int o = 0; o < opacities.Length; o++)
                {
                    var colorCfg = new BadgeConfig
                    {
                        BackgroundColorHex = bgColors[c],
                        BackgroundOpacity = opacities[o]
                    };
                    using (Bitmap bmp = BadgeRenderer.RenderBadge(states[2], colorCfg, 64, false, false))
                    {
                        if (bmp.Width != 64 || bmp.Height != 64) return 14;
                    }
                }
            }

            // Verify config round-trip.
            string tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "TaskbarCharBadge_test.ini");
            try
            {
                var saveCfg = new BadgeConfig
                {
                    HasCustomPosition = true,
                    CustomX = 1234,
                    CustomY = 987,
                    BaseSize = 128,
                    AutoHideFullscreen = false,
                    ShowModeBadge = false,
                    ShowSourceDot = true,
                    BackgroundColorHex = "#3A1B24",
                    BackgroundOpacity = 191
                };
                saveCfg.SaveTo(tempPath);
                BadgeConfig loaded = BadgeConfig.LoadFrom(tempPath);
                if (!loaded.HasCustomPosition || loaded.CustomX != 1234 || loaded.CustomY != 987
                    || loaded.BaseSize != 128 || loaded.AutoHideFullscreen || loaded.ShowModeBadge || !loaded.ShowSourceDot
                    || loaded.BackgroundColorHex != "#3A1B24" || loaded.BackgroundOpacity != 191)
                {
                    return 10;
                }
            }
            finally
            {
                if (System.IO.File.Exists(tempPath)) System.IO.File.Delete(tempPath);
            }

            Console.WriteLine("TaskbarCharBadge smoke test passed.");
            return 0;
        }

        private sealed class BadgeApplicationContext : ApplicationContext
        {
            private readonly BadgeConfig _config;
            private readonly TaskbarBadgeForm _form;
            private readonly HybridCharTracker _tracker;
            private readonly NotifyIcon _trayIcon;
            private readonly ToolStripMenuItem _pauseItem;
            private readonly ToolStripMenuItem _moveItem;
            private readonly ToolStripMenuItem _autoHideItem;
            private readonly ToolStripMenuItem _modeBadgeItem;
            private readonly ToolStripMenuItem _sourceDotItem;
            private readonly ToolStripMenuItem _sizeMenu;
            private readonly ToolStripMenuItem[] _sizePresetItems;
            private readonly int[] _sizePresets = { 32, 38, 46, 64, 96, 128 };
            private readonly ToolStripMenuItem[] _colorPresetItems;
            private readonly string[] _colorPresetHexes =
            {
                "#424242",
                "#202020",
                "#000000",
                "#4A5568",
                "#1E8E4E",
                "#2563EB",
                "#1E3A8A",
                "#7C3AED",
                "#B91C1C",
                "#EA580C",
                "#F0F3F8",
                "#FFFFFF"
            };
            private readonly ToolStripMenuItem _customColorItem;
            private readonly ToolStripMenuItem[] _opacityPresetItems;
            private readonly int[] _opacityPresets = { 255, 236, 191, 170, 128, 64, 0 };

            private bool _isPaused;
            private bool _isMoveMode;
            private IntPtr _currentTrayHicon = IntPtr.Zero;

            public BadgeApplicationContext()
            {
                _config = BadgeConfig.Load();
                _form = new TaskbarBadgeForm(_config);
                _form.Show();

                var menu = new ContextMenuStrip();

                _pauseItem = new ToolStripMenuItem("일시정지");
                _pauseItem.Click += OnTogglePause;
                menu.Items.Add(_pauseItem);

                _moveItem = new ToolStripMenuItem("위치 이동 (드래그 허용)");
                _moveItem.Click += OnToggleMoveMode;
                menu.Items.Add(_moveItem);

                _sizeMenu = new ToolStripMenuItem("크기");
                string[] presetLabels =
                {
                    "작게 (32px)",
                    "보통 (38px)",
                    "크게 (46px)",
                    "매우 크게 (64px)",
                    "특대 (96px)",
                    "4K 초대형 (128px)"
                };
                _sizePresetItems = new ToolStripMenuItem[_sizePresets.Length];
                for (int i = 0; i < _sizePresets.Length; i++)
                {
                    int preset = _sizePresets[i];
                    var item = new ToolStripMenuItem(presetLabels[i]);
                    item.Click += delegate { SetSize(preset); };
                    _sizePresetItems[i] = item;
                    _sizeMenu.DropDownItems.Add(item);
                }
                _sizeMenu.DropDownItems.Add(new ToolStripSeparator());
                var incItem = new ToolStripMenuItem("조금 크게 (+8px)");
                incItem.Click += delegate { SetSize(_config.BaseSize + 8); };
                var decItem = new ToolStripMenuItem("조금 작게 (-8px)");
                decItem.Click += delegate { SetSize(_config.BaseSize - 8); };
                _sizeMenu.DropDownItems.Add(incItem);
                _sizeMenu.DropDownItems.Add(decItem);
                menu.Items.Add(_sizeMenu);

                var colorMenu = new ToolStripMenuItem("배경색");
                string[] colorLabels =
                {
                    "이클립스 팝업 (기본, #424242)",
                    "다크 차콜 (#202020)",
                    "블랙 (#000000)",
                    "슬레이트 그레이 (#4A5568)",
                    "그린 (#1E8E4E)",
                    "블루 (#2563EB)",
                    "네이비 (#1E3A8A)",
                    "퍼플 (#7C3AED)",
                    "레드 (#B91C1C)",
                    "오렌지 (#EA580C)",
                    "라이트 (#F0F3F8)",
                    "화이트 (#FFFFFF)"
                };
                _colorPresetItems = new ToolStripMenuItem[_colorPresetHexes.Length];
                for (int i = 0; i < _colorPresetHexes.Length; i++)
                {
                    string hex = _colorPresetHexes[i];
                    var item = new ToolStripMenuItem(colorLabels[i]);
                    item.Click += delegate { SetBackgroundColor(hex); };
                    _colorPresetItems[i] = item;
                    colorMenu.DropDownItems.Add(item);
                }
                colorMenu.DropDownItems.Add(new ToolStripSeparator());
                _customColorItem = new ToolStripMenuItem("직접 선택...");
                _customColorItem.Click += OnPickCustomBackgroundColor;
                colorMenu.DropDownItems.Add(_customColorItem);
                menu.Items.Add(colorMenu);

                var opacityMenu = new ToolStripMenuItem("배경 투명도");
                string[] opacityLabels =
                {
                    "불투명 (100%)",
                    "진하게 (92%)",
                    "약간 투명 (75%)",
                    "이클립스 팝업 (67%, 기본)",
                    "반투명 (50%)",
                    "연하게 (25%)",
                    "완전 투명 (0%)"
                };
                _opacityPresetItems = new ToolStripMenuItem[_opacityPresets.Length];
                for (int i = 0; i < _opacityPresets.Length; i++)
                {
                    int alpha = _opacityPresets[i];
                    var item = new ToolStripMenuItem(opacityLabels[i]);
                    item.Click += delegate { SetBackgroundOpacity(alpha); };
                    _opacityPresetItems[i] = item;
                    opacityMenu.DropDownItems.Add(item);
                }
                menu.Items.Add(opacityMenu);

                menu.Items.Add(new ToolStripSeparator());

                _autoHideItem = new ToolStripMenuItem("전체화면 자동 숨김") { Checked = _config.AutoHideFullscreen, CheckOnClick = true };
                _autoHideItem.Click += delegate
                {
                    _config.AutoHideFullscreen = _autoHideItem.Checked;
                    _config.Save();
                };
                menu.Items.Add(_autoHideItem);

                _modeBadgeItem = new ToolStripMenuItem("한/영 배지 표시") { Checked = _config.ShowModeBadge, CheckOnClick = true };
                _modeBadgeItem.Click += delegate
                {
                    _config.ShowModeBadge = _modeBadgeItem.Checked;
                    _config.Save();
                    _form.ApplyConfigAndReposition(false);
                };
                menu.Items.Add(_modeBadgeItem);

                _sourceDotItem = new ToolStripMenuItem("출처 점 표시 (초록=UIA / 노랑=훅)") { Checked = _config.ShowSourceDot, CheckOnClick = true };
                _sourceDotItem.Click += delegate
                {
                    _config.ShowSourceDot = _sourceDotItem.Checked;
                    _config.Save();
                    _form.ApplyConfigAndReposition(false);
                };
                menu.Items.Add(_sourceDotItem);

                var resetPosItem = new ToolStripMenuItem("기본 위치로 초기화");
                resetPosItem.Click += delegate { _form.ApplyConfigAndReposition(true); };
                menu.Items.Add(resetPosItem);

                menu.Items.Add(new ToolStripSeparator());

                var exitItem = new ToolStripMenuItem("종료");
                exitItem.Click += delegate { ExitThread(); };
                menu.Items.Add(exitItem);

                _trayIcon = new NotifyIcon
                {
                    ContextMenuStrip = menu,
                    Text = "현재 타이핑 문자 배지",
                    Visible = true
                };
                _trayIcon.DoubleClick += OnTogglePause;
                UpdateTrayIcon();
                UpdateSizeChecks();
                UpdateColorChecks();

                _tracker = new HybridCharTracker(delegate (CharDisplayState state)
                {
                    if (!_isPaused)
                    {
                        _form.UpdateState(state);
                    }
                });
                _tracker.Start();
            }

            protected override void ExitThreadCore()
            {
                _tracker.Dispose();
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                if (_currentTrayHicon != IntPtr.Zero)
                {
                    DestroyIcon(_currentTrayHicon);
                    _currentTrayHicon = IntPtr.Zero;
                }
                _form.Close();
                _form.Dispose();
                base.ExitThreadCore();
            }

            private void OnTogglePause(object sender, EventArgs e)
            {
                _isPaused = !_isPaused;
                _pauseItem.Text = _isPaused ? "다시 시작" : "일시정지";
                _form.SetPaused(_isPaused);
                UpdateTrayIcon();
            }

            private void OnToggleMoveMode(object sender, EventArgs e)
            {
                _isMoveMode = !_isMoveMode;
                _moveItem.Text = _isMoveMode ? "위치 고정 (클릭 통과)" : "위치 이동 (드래그 허용)";
                _moveItem.Checked = _isMoveMode;
                _form.SetMoveMode(_isMoveMode);
            }

            private void SetSize(int baseSize)
            {
                int clamped = Math.Max(24, Math.Min(256, baseSize));
                _config.BaseSize = clamped;
                _config.Save();
                UpdateSizeChecks();
                _form.ApplyConfigAndReposition(false);
            }

            private void UpdateSizeChecks()
            {
                _sizeMenu.Text = "크기 (" + _config.BaseSize + "px)";
                for (int i = 0; i < _sizePresets.Length; i++)
                {
                    _sizePresetItems[i].Checked = _config.BaseSize == _sizePresets[i];
                }
            }

            private void SetBackgroundColor(string hex)
            {
                _config.BackgroundColorHex = BadgeConfig.NormalizeHex(hex);
                _config.Save();
                UpdateColorChecks();
                _form.ApplyConfigAndReposition(false);
            }

            private void SetBackgroundOpacity(int alpha)
            {
                _config.BackgroundOpacity = Math.Max(0, Math.Min(255, alpha));
                _config.Save();
                UpdateColorChecks();
                _form.ApplyConfigAndReposition(false);
            }

            private void OnPickCustomBackgroundColor(object sender, EventArgs e)
            {
                using (var dlg = new ColorDialog())
                {
                    dlg.FullOpen = true;
                    dlg.Color = BadgeRenderer.ParseHexColor(_config.BackgroundColorHex, Color.FromArgb(66, 66, 66));
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        string hex = string.Format("#{0:X2}{1:X2}{2:X2}", dlg.Color.R, dlg.Color.G, dlg.Color.B);
                        SetBackgroundColor(hex);
                    }
                }
            }

            private void UpdateColorChecks()
            {
                string currentHex = BadgeConfig.NormalizeHex(_config.BackgroundColorHex);
                bool matchedPreset = false;
                for (int i = 0; i < _colorPresetHexes.Length; i++)
                {
                    bool match = string.Equals(currentHex, _colorPresetHexes[i], StringComparison.OrdinalIgnoreCase);
                    _colorPresetItems[i].Checked = match;
                    if (match) matchedPreset = true;
                }
                _customColorItem.Checked = !matchedPreset;
                _customColorItem.Text = matchedPreset ? "직접 선택..." : "직접 선택 (" + currentHex + ")";

                for (int i = 0; i < _opacityPresets.Length; i++)
                {
                    _opacityPresetItems[i].Checked = _config.BackgroundOpacity == _opacityPresets[i];
                }
            }

            private void UpdateTrayIcon()
            {
                IntPtr oldHicon = _currentTrayHicon;
                using (Bitmap bmp = BadgeRenderer.RenderTrayIconBitmap(32, _isPaused))
                {
                    IntPtr newHicon = bmp.GetHicon();
                    _trayIcon.Icon = Icon.FromHandle(newHicon);
                    _currentTrayHicon = newHicon;
                }
                if (oldHicon != IntPtr.Zero)
                {
                    DestroyIcon(oldHicon);
                }
            }
        }
    }
}
