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
        public string FocusRuntimeId { get; set; }

        public UiaSnapshot()
        {
            Text = string.Empty;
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
            string runtimeId = string.Empty;
            try
            {
                object pidObj = focused.GetCurrentPropertyValue(AutomationElement.ProcessIdProperty, true);
                if (pidObj is int) pid = (int)pidObj;

                int[] rid = focused.GetRuntimeId();
                if (rid != null && rid.Length > 0)
                {
                    runtimeId = string.Join(".", rid);
                }
            }
            catch
            {
                return UiaSnapshot.Unsupported(pid, runtimeId);
            }

            try
            {
                object isPwdObj = focused.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty, true);
                if (isPwdObj is bool && (bool)isPwdObj)
                {
                    return UiaSnapshot.Password(pid, runtimeId);
                }
            }
            catch
            {
                // Ignore if property is unavailable.
            }

            // Priority 1: TextPattern (accurate caret position + Hangul IME updates in modern apps)
            object textPatternObj;
            if (focused.TryGetCurrentPattern(TextPattern.Pattern, out textPatternObj))
            {
                UiaSnapshot tpSnap = TryReadTextPattern((TextPattern)textPatternObj, pid, runtimeId);
                if (tpSnap != null)
                {
                    return tpSnap;
                }
            }

            // Priority 2: Writable ValuePattern (classic Win32 Edit/ComboBox controls)
            object valuePatternObj;
            if (focused.TryGetCurrentPattern(ValuePattern.Pattern, out valuePatternObj))
            {
                UiaSnapshot vpSnap = TryReadValuePattern((ValuePattern)valuePatternObj, pid, runtimeId);
                if (vpSnap != null)
                {
                    return vpSnap;
                }
            }

            return UiaSnapshot.Unsupported(pid, runtimeId);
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
