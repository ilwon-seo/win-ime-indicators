using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace StreamDeckCurrentChar
{
    public sealed class UiaSnapshot
    {
        public bool Supported { get; set; }
        public bool IsPassword { get; set; }
        public bool IsComposingHint { get; set; }
        public string Text { get; set; }
        public CharSource Source { get; set; }
        public int FocusProcessId { get; set; }
        public string FocusProcessName { get; set; }
        public string FocusRuntimeId { get; set; }
        public bool? TaskbarHangulMode { get; set; }

        public UiaSnapshot()
        {
            Text = string.Empty;
            FocusProcessName = string.Empty;
            FocusRuntimeId = string.Empty;
            Source = CharSource.None;
        }

        public static UiaSnapshot Unsupported(int pid, string runtimeId)
        {
            return new UiaSnapshot
            {
                Supported = false,
                FocusProcessId = pid,
                FocusRuntimeId = runtimeId ?? string.Empty
            };
        }

        public static UiaSnapshot Unsupported(int pid, string processName, string runtimeId)
        {
            return new UiaSnapshot
            {
                Supported = false,
                FocusProcessId = pid,
                FocusProcessName = processName ?? string.Empty,
                FocusRuntimeId = runtimeId ?? string.Empty
            };
        }

        public static UiaSnapshot Password(int pid, string runtimeId)
        {
            return new UiaSnapshot
            {
                Supported = true,
                IsPassword = true,
                Text = "\u25CF",
                Source = CharSource.UiaTextPattern,
                FocusProcessId = pid,
                FocusRuntimeId = runtimeId ?? string.Empty
            };
        }
    }

    /// <summary>
    /// Reads the character immediately before the caret from the focused Windows UI element
    /// using UI Automation on a dedicated STA thread.
    /// </summary>
    public sealed class UiaCharMonitor : IDisposable
    {
        private readonly Action<UiaSnapshot> _onSnapshot;
        private readonly AutoResetEvent _wakeSignal = new AutoResetEvent(false);
        private readonly TaskbarImeReader _taskbarIme = new TaskbarImeReader();
        private volatile bool _running;
        private Thread _thread;
        private long _lastActivityTicks;

        public UiaCharMonitor(Action<UiaSnapshot> onSnapshot)
        {
            _onSnapshot = onSnapshot;
            _lastActivityTicks = DateTime.UtcNow.Ticks;
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _thread = new Thread(RunLoop);
            _thread.IsBackground = true;
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Name = "UiaCharMonitor-STA";
            _thread.Start();
        }

        public void NotifyActivity()
        {
            Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);
            _wakeSignal.Set();
        }

        public void Dispose()
        {
            _running = false;
            _wakeSignal.Set();
            if (_thread != null && _thread.IsAlive)
            {
                _thread.Join(500);
            }
            _wakeSignal.Close();
        }

        private void RunLoop()
        {
            while (_running)
            {
                try
                {
                    UiaSnapshot snapshot = ReadFocusedElement();
                    if (snapshot != null)
                    {
                        snapshot.TaskbarHangulMode = _taskbarIme.TryReadHangulMode();
                    }
                    if (_onSnapshot != null)
                    {
                        _onSnapshot(snapshot);
                    }
                }
                catch
                {
                    // Focus switches frequently throw transient COM/UIA exceptions.
                }

                long elapsedMs = (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastActivityTicks)) / TimeSpan.TicksPerMillisecond;
                int sleepMs = elapsedMs < 800 ? 30 : 120;
                _wakeSignal.WaitOne(sleepMs);
            }
        }

        private static int _cachedPid;
        private static string _cachedProcessName = string.Empty;

        private static string GetProcessNameCached(int pid)
        {
            if (pid <= 0) return string.Empty;
            if (pid == _cachedPid) return _cachedProcessName;
            try
            {
                using (System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById(pid))
                {
                    _cachedPid = pid;
                    _cachedProcessName = (p.ProcessName ?? string.Empty).ToLowerInvariant();
                    return _cachedProcessName;
                }
            }
            catch
            {
                _cachedPid = pid;
                _cachedProcessName = string.Empty;
                return string.Empty;
            }
        }

        public static bool IsHookPreferredProcess(string processName)
        {
            if (string.IsNullOrEmpty(processName)) return false;
            string n = processName.ToLowerInvariant();
            // Eclipse SWT StyledText exposes incomplete/stale UIA TextPattern & ValuePattern.
            return n == "eclipse" || n == "eclipsec" || n == "springtoolsuite4" || n == "sts";
        }

        private static UiaSnapshot ReadFocusedElement()
        {
            AutomationElement focused;
            try
            {
                focused = AutomationElement.FocusedElement;
            }
            catch (ElementNotAvailableException)
            {
                return UiaSnapshot.Unsupported(0, string.Empty);
            }
            catch (COMException)
            {
                return UiaSnapshot.Unsupported(0, string.Empty);
            }

            if (focused == null)
            {
                return UiaSnapshot.Unsupported(0, string.Empty);
            }

            int pid = 0;
            string processName = string.Empty;
            string runtimeId = string.Empty;
            try
            {
                object pidObj = focused.GetCurrentPropertyValue(AutomationElement.ProcessIdProperty, true);
                if (pidObj is int)
                {
                    pid = (int)pidObj;
                    processName = GetProcessNameCached(pid);
                }

                int[] rid = focused.GetRuntimeId();
                if (rid != null && rid.Length > 0)
                {
                    runtimeId = string.Join(".", rid);
                }
            }
            catch
            {
                return UiaSnapshot.Unsupported(pid, processName, runtimeId);
            }

            try
            {
                object isPwdObj = focused.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty, true);
                if (isPwdObj is bool && (bool)isPwdObj)
                {
                    UiaSnapshot pwdSnap = UiaSnapshot.Password(pid, runtimeId);
                    pwdSnap.FocusProcessName = processName;
                    return pwdSnap;
                }
            }
            catch
            {
                // Ignore if property is unavailable.
            }

            // Force 2-beolsik hook fallback for known apps with broken UIA text patterns (e.g., Eclipse SWT).
            if (IsHookPreferredProcess(processName))
            {
                return UiaSnapshot.Unsupported(pid, processName, runtimeId);
            }

            // Priority 1: TextPattern (accurate caret position + Hangul IME updates in modern apps)
            object textPatternObj;
            if (focused.TryGetCurrentPattern(TextPattern.Pattern, out textPatternObj))
            {
                UiaSnapshot tpSnap = TryReadTextPattern((TextPattern)textPatternObj, pid, runtimeId);
                if (tpSnap != null)
                {
                    tpSnap.FocusProcessName = processName;
                    return tpSnap;
                }
            }

            // Priority 2: Writable ValuePattern ONLY on true text-input controls.
            // Prevents File Explorer ListItem clicks (which expose writable ValuePattern for rename)
            // from displaying the last character of the selected filename.
            ControlType controlType = null;
            try
            {
                controlType = focused.GetCurrentPropertyValue(AutomationElement.ControlTypeProperty, true) as ControlType;
            }
            catch
            {
                controlType = null;
            }

            if (IsAllowedValuePatternControlType(controlType))
            {
                object valuePatternObj;
                if (focused.TryGetCurrentPattern(ValuePattern.Pattern, out valuePatternObj))
                {
                    UiaSnapshot vpSnap = TryReadValuePattern((ValuePattern)valuePatternObj, pid, runtimeId);
                    if (vpSnap != null)
                    {
                        vpSnap.FocusProcessName = processName;
                        return vpSnap;
                    }
                }
            }

            return UiaSnapshot.Unsupported(pid, processName, runtimeId);
        }

        public static bool IsAllowedValuePatternControlType(ControlType controlType)
        {
            if (controlType == null)
            {
                return false;
            }
            return controlType == ControlType.Edit
                || controlType == ControlType.Document
                || controlType == ControlType.ComboBox;
        }

        /// <summary>
        /// Parses the Windows taskbar IME indicator Name/HelpText into Hangul (true), English (false), or unknown (null).
        /// </summary>
        public static bool? TryParseImeIndicatorText(string name, string helpText)
        {
            bool? parsedName = ParseSingleImeLabel(name);
            if (parsedName.HasValue)
            {
                return parsedName;
            }
            return ParseSingleImeLabel(helpText);
        }

        private static bool? ParseSingleImeLabel(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return null;
            }

            string s = raw.Trim();
            if (s.Length == 0)
            {
                return null;
            }

            string lower = s.ToLowerInvariant();

            // Exact short labels used by Windows 10/11 taskbar IME indicator buttons.
            if (s == "가" || s == "한" || s == "한글" || lower == "ko" || lower == "kor")
            {
                return true;
            }
            if (s == "A" || s == "a" || s == "영" || s == "영자" || s == "영문" || s == "영어"
                || lower == "en" || lower == "eng")
            {
                return false;
            }

            // Explicit English/Alphanumeric mode check FIRST because Korean IME descriptions often contain
            // "한국어" even while in English mode (e.g., "한국어(대한민국) - Microsoft 입력기 - 영어").
            if (lower.Contains("영어") || lower.Contains("영문") || lower.Contains("영자")
                || lower.Contains("english") || lower.Contains("alphanumeric")
                || lower.Contains("half-width") || lower.Contains("halfwidth")
                || lower.Contains("latin"))
            {
                return false;
            }

            if (lower.Contains("한글") || lower.Contains("hangul") || lower.Contains("korean"))
            {
                return true;
            }

            // Standalone Hangul syllable "가" or "한" token (e.g. "트레이 입력 표시기 - 가")
            string[] tokens = s.Split(new[] { ' ', '-', '/', '(', ')', ',', '[', ']', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = tokens.Length - 1; i >= 0; i--)
            {
                string t = tokens[i];
                if (t == "A" || t == "영") return false;
                if (t == "가" || t == "한") return true;
            }

            return null;
        }

        private sealed class TaskbarImeReader
        {
            private AutomationElement _cachedButton;
            private long _lastSearchTicks;
            private const long SearchIntervalTicks = 5 * TimeSpan.TicksPerSecond;

            [DllImport("user32.dll", CharSet = CharSet.Auto)]
            private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

            public bool? TryReadHangulMode()
            {
                try
                {
                    if (_cachedButton == null)
                    {
                        long now = DateTime.UtcNow.Ticks;
                        if (now - _lastSearchTicks < SearchIntervalTicks)
                        {
                            return null;
                        }
                        _lastSearchTicks = now;
                        _cachedButton = FindImeIndicatorElement();
                        if (_cachedButton == null)
                        {
                            return null;
                        }
                    }

                    string name = _cachedButton.GetCurrentPropertyValue(AutomationElement.NameProperty, true) as string;
                    string help = _cachedButton.GetCurrentPropertyValue(AutomationElement.HelpTextProperty, true) as string;
                    return TryParseImeIndicatorText(name, help);
                }
                catch (ElementNotAvailableException)
                {
                    _cachedButton = null;
                    return null;
                }
                catch (COMException)
                {
                    _cachedButton = null;
                    return null;
                }
                catch
                {
                    return null;
                }
            }

            private static AutomationElement FindImeIndicatorElement()
            {
                IntPtr trayHwnd = FindWindow("Shell_TrayWnd", null);
                if (trayHwnd == IntPtr.Zero)
                {
                    return null;
                }

                AutomationElement root = AutomationElement.FromHandle(trayHwnd);
                if (root == null)
                {
                    return null;
                }

                // First try fast class-name matches (classic Win10/Win11 taskbar).
                Condition clsCondition = new OrCondition(
                    new PropertyCondition(AutomationElement.ClassNameProperty, "InputIndicatorButton"),
                    new PropertyCondition(AutomationElement.ClassNameProperty, "TrayInputIndicatorWClass"));

                AutomationElement direct = root.FindFirst(TreeScope.Descendants, clsCondition);
                if (direct != null)
                {
                    return direct;
                }

                // Fallback scan for Windows 11 XAML taskbar input indicator buttons.
                AutomationElementCollection all = root.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));

                if (all == null)
                {
                    return null;
                }

                for (int i = 0; i < all.Count; i++)
                {
                    try
                    {
                        AutomationElement el = all[i];
                        string aid = el.GetCurrentPropertyValue(AutomationElement.AutomationIdProperty, true) as string ?? string.Empty;
                        string name = el.GetCurrentPropertyValue(AutomationElement.NameProperty, true) as string ?? string.Empty;
                        string help = el.GetCurrentPropertyValue(AutomationElement.HelpTextProperty, true) as string ?? string.Empty;

                        if (aid.IndexOf("InputIndicator", StringComparison.OrdinalIgnoreCase) >= 0
                            || aid.IndexOf("IME", StringComparison.OrdinalIgnoreCase) >= 0
                            || name.IndexOf("입력 표시기", StringComparison.OrdinalIgnoreCase) >= 0
                            || name.IndexOf("Input Indicator", StringComparison.OrdinalIgnoreCase) >= 0
                            || help.IndexOf("입력기", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (TryParseImeIndicatorText(name, help).HasValue)
                            {
                                return el;
                            }
                        }
                    }
                    catch
                    {
                        // Ignore transient elements during taskbar updates.
                    }
                }

                return null;
            }
        }

        private static UiaSnapshot TryReadTextPattern(TextPattern pattern, int pid, string runtimeId)
        {
            try
            {
                TextPatternRange[] selection = pattern.GetSelection();
                if (selection == null || selection.Length == 0)
                {
                    return null;
                }

                TextPatternRange active = selection[0].Clone();

                // Some TSF apps highlight the currently composing Hangul syllable as a 1-char selection.
                string selectedText = active.GetText(2);
                if (!string.IsNullOrEmpty(selectedText))
                {
                    if (selectedText.Length == 1 && HangulComposer.IsHangulChar(selectedText))
                    {
                        return new UiaSnapshot
                        {
                            Supported = true,
                            IsComposingHint = true,
                            Text = selectedText,
                            Source = CharSource.UiaTextPattern,
                            FocusProcessId = pid,
                            FocusRuntimeId = runtimeId
                        };
                    }
                }

                // Move start endpoint to end endpoint (caret), then step back 1 character.
                active.MoveEndpointByRange(
                    TextPatternRangeEndpoint.Start,
                    active,
                    TextPatternRangeEndpoint.End);

                int moved = active.MoveEndpointByUnit(
                    TextPatternRangeEndpoint.Start,
                    TextUnit.Character,
                    -1);

                if (moved == 0)
                {
                    return new UiaSnapshot
                    {
                        Supported = true,
                        Text = string.Empty,
                        Source = CharSource.UiaTextPattern,
                        FocusProcessId = pid,
                        FocusRuntimeId = runtimeId
                    };
                }

                string charText = active.GetText(2);
                return new UiaSnapshot
                {
                    Supported = true,
                    Text = HangulComposer.GetLastGrapheme(charText),
                    Source = CharSource.UiaTextPattern,
                    FocusProcessId = pid,
                    FocusRuntimeId = runtimeId
                };
            }
            catch
            {
                return null;
            }
        }

        private static UiaSnapshot TryReadValuePattern(ValuePattern pattern, int pid, string runtimeId)
        {
            try
            {
                if (pattern.Current.IsReadOnly)
                {
                    return null;
                }

                string value = pattern.Current.Value;
                return new UiaSnapshot
                {
                    Supported = true,
                    Text = HangulComposer.GetLastGrapheme(value),
                    Source = CharSource.UiaValuePattern,
                    FocusProcessId = pid,
                    FocusRuntimeId = runtimeId
                };
            }
            catch
            {
                return null;
            }
        }
    }
}
