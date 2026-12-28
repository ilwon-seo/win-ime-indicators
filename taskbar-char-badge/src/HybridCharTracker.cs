using System;

namespace StreamDeckCurrentChar
{
    /// <summary>
    /// Combines UI Automation snapshots (primary) with the 2-beolsik keyboard hook composer (fallback).
    /// Resets the fallback buffer immediately on focus changes, password fields, shortcuts, or when UIA takes over.
    /// </summary>
    public sealed class HybridCharTracker : IDisposable
    {
        private readonly object _lock = new object();
        private readonly HangulComposer _composer = new HangulComposer();
        private readonly Action<CharDisplayState> _onStateChanged;

        private UiaCharMonitor _uiaMonitor;
        private KeyboardHookFallback _hook;

        private bool _uiaSupported;
        private bool _uiaIsPassword;
        private bool _uiaForcedFallbackForFocus;
        private string _lastFocusKey = string.Empty;
        private string _lastRawUiaText = string.Empty;
        private string _uiaTextAtLastKey = string.Empty;
        private int _staleKeystrokeCount;
        private bool _hangulModeHint;
        private bool? _lastTaskbarHangulMode;
        private bool _suppressInitialFocusText;
        private string _initialFocusText = string.Empty;
        private CharDisplayState _lastEmitted;

        public HybridCharTracker(Action<CharDisplayState> onStateChanged)
        {
            _onStateChanged = onStateChanged;
        }

        public void Start()
        {
            bool? mode = KeyboardHookFallback.QueryForegroundHangulMode();
            if (mode.HasValue)
            {
                _hangulModeHint = mode.Value;
            }

            _uiaMonitor = new UiaCharMonitor(HandleUiaSnapshot);
            _uiaMonitor.Start();

            _hook = new KeyboardHookFallback(HandleKeyEvent);
            _hook.Start();
        }

        public void Dispose()
        {
            if (_hook != null)
            {
                _hook.Dispose();
                _hook = null;
            }
            if (_uiaMonitor != null)
            {
                _uiaMonitor.Dispose();
                _uiaMonitor = null;
            }
        }

        public CharDisplayState ProcessUiaSnapshotForTest(UiaSnapshot snapshot, bool? imeHangulOverride)
        {
            if (imeHangulOverride.HasValue)
            {
                _hangulModeHint = imeHangulOverride.Value;
            }
            return ApplyUiaSnapshot(snapshot);
        }

        public CharDisplayState ProcessKeyEventForTest(RawKeyEvent ev, bool? imeHangulOverride)
        {
            if (imeHangulOverride.HasValue)
            {
                _hangulModeHint = imeHangulOverride.Value;
            }
            return ApplyKeyEvent(ev);
        }

        private void HandleUiaSnapshot(UiaSnapshot snapshot)
        {
            bool? liveMode = (snapshot != null && snapshot.TaskbarHangulMode.HasValue)
                ? snapshot.TaskbarHangulMode
                : KeyboardHookFallback.QueryForegroundHangulMode();

            CharDisplayState next;
            lock (_lock)
            {
                if (snapshot != null)
                {
                    _lastTaskbarHangulMode = snapshot.TaskbarHangulMode;
                }
                if (liveMode.HasValue)
                {
                    _hangulModeHint = liveMode.Value;
                }
                next = ApplyUiaSnapshot(snapshot);
            }
            EmitIfChanged(next);
        }

        private void HandleKeyEvent(RawKeyEvent ev)
        {
            // Wake UIA immediately on every keystroke so supported apps refresh with low latency.
            if (_uiaMonitor != null)
            {
                _uiaMonitor.NotifyActivity();
            }

            bool? fallbackMode = KeyboardHookFallback.QueryForegroundHangulMode();
            CharDisplayState next;
            lock (_lock)
            {
                if (ev.IsToggleHangul)
                {
                    bool? liveMode = fallbackMode.HasValue ? fallbackMode : _lastTaskbarHangulMode;
                    _hangulModeHint = liveMode.HasValue ? liveMode.Value : !_hangulModeHint;
                    // Invalidate cached taskbar reading so the next UIA poll refreshes from source.
                    _lastTaskbarHangulMode = null;
                    _composer.Reset();
                    next = BuildCurrentModeOnlyUpdate();
                }
                else
                {
                    // Any non-modifier typing key lifts initial-focus text suppression immediately.
                    if (!ev.CtrlDown && !ev.AltDown && !ev.WinDown && !ev.IsNavigationReset)
                    {
                        _suppressInitialFocusText = false;
                    }

                    bool? liveMode = _lastTaskbarHangulMode.HasValue ? _lastTaskbarHangulMode : fallbackMode;
                    if (liveMode.HasValue)
                    {
                        _hangulModeHint = liveMode.Value;
                    }
                    next = ApplyKeyEvent(ev);
                }
            }
            EmitIfChanged(next);
        }

        private CharDisplayState ApplyUiaSnapshot(UiaSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return _lastEmitted;
            }

            string focusKey = snapshot.FocusProcessId + "|" + (snapshot.FocusRuntimeId ?? string.Empty);
            bool focusChanged = !string.Equals(focusKey, _lastFocusKey, StringComparison.Ordinal);
            if (focusChanged)
            {
                _lastFocusKey = focusKey;
                _composer.Reset();
                _uiaForcedFallbackForFocus = false;
                _staleKeystrokeCount = 0;
                _lastRawUiaText = snapshot.Text ?? string.Empty;
                _uiaTextAtLastKey = _lastRawUiaText;
            }

            _uiaSupported = snapshot.Supported;
            _uiaIsPassword = snapshot.IsPassword;

            if (snapshot.IsPassword)
            {
                _composer.Reset();
                _uiaForcedFallbackForFocus = false;
                _staleKeystrokeCount = 0;
                _suppressInitialFocusText = false;
                _initialFocusText = string.Empty;
                return CharDisplayState.Password(_hangulModeHint);
            }

            if (snapshot.Supported)
            {
                string currentRaw = snapshot.Text ?? string.Empty;
                bool uiaChanged = !string.Equals(currentRaw, _lastRawUiaText, StringComparison.Ordinal);
                _lastRawUiaText = currentRaw;

                if (uiaChanged)
                {
                    // UIA actually responded to typing; resume using UIA ground truth.
                    _staleKeystrokeCount = 0;
                    _uiaForcedFallbackForFocus = false;
                    _uiaTextAtLastKey = currentRaw;
                }

                // If this focus already proved UIA is stale despite typing, keep driving via hook fallback.
                if (_uiaForcedFallbackForFocus)
                {
                    return BuildHookStateWithCurrentMode();
                }

                // UIA owns the displayed character for this control.
                _composer.Reset();

                if (focusChanged)
                {
                    // Suppress existing trailing text when focus simply lands on a control
                    // (e.g., clicking into an existing edit box or Explorer rename box).
                    _suppressInitialFocusText = !string.IsNullOrEmpty(snapshot.Text);
                    _initialFocusText = snapshot.Text ?? string.Empty;
                    return CharDisplayState.Empty(_hangulModeHint, snapshot.Source);
                }

                if (_suppressInitialFocusText)
                {
                    if (string.Equals(snapshot.Text ?? string.Empty, _initialFocusText, StringComparison.Ordinal))
                    {
                        return CharDisplayState.Empty(_hangulModeHint, snapshot.Source);
                    }
                    _suppressInitialFocusText = false;
                }

                if (string.IsNullOrEmpty(snapshot.Text))
                {
                    return CharDisplayState.Empty(_hangulModeHint, snapshot.Source);
                }

                CharKind kind = IsSpecialWhitespace(snapshot.Text) ? CharKind.Special : CharKind.Normal;
                return new CharDisplayState
                {
                    Text = snapshot.Text,
                    Kind = kind,
                    Source = snapshot.Source,
                    IsComposing = snapshot.IsComposingHint,
                    IsHangulMode = _hangulModeHint
                };
            }

            // UIA does not support this control; let hook fallback drive display.
            _suppressInitialFocusText = false;
            _initialFocusText = string.Empty;
            _uiaForcedFallbackForFocus = false;
            _staleKeystrokeCount = 0;
            if (focusChanged)
            {
                return CharDisplayState.Empty(_hangulModeHint, CharSource.HookFallback);
            }

            return BuildHookStateWithCurrentMode();
        }

        private CharDisplayState ApplyKeyEvent(RawKeyEvent ev)
        {
            if (ev == null)
            {
                return _lastEmitted;
            }

            // Never record keys when UIA marks the control as a password field.
            if (_uiaIsPassword)
            {
                _composer.Reset();
                return CharDisplayState.Password(_hangulModeHint);
            }

            // Ignore keyboard shortcuts (Ctrl+C, Alt+Tab, Win+R, etc.)
            if (ev.CtrlDown || ev.AltDown || ev.WinDown)
            {
                _composer.Reset();
                return _uiaSupported ? _lastEmitted : null;
            }

            // While UIA actively supports this control, UIA provides ground truth — unless
            // consecutive typing keys fail to change UIA output (e.g., editors exposing stale UIA).
            if (_uiaSupported && !_uiaForcedFallbackForFocus)
            {
                if (!ev.IsNavigationReset && !KeyboardHookFallback.IsBackspace(ev.VirtualKey))
                {
                    if (string.Equals(_lastRawUiaText, _uiaTextAtLastKey, StringComparison.Ordinal))
                    {
                        _staleKeystrokeCount++;
                        if (_staleKeystrokeCount >= 2)
                        {
                            _uiaForcedFallbackForFocus = true;
                        }
                    }
                    else
                    {
                        _staleKeystrokeCount = 0;
                        _uiaTextAtLastKey = _lastRawUiaText;
                    }
                }

                if (!_uiaForcedFallbackForFocus)
                {
                    _composer.Reset();
                    return _lastEmitted;
                }
            }

            if (ev.IsNavigationReset)
            {
                _composer.Reset();
                return CharDisplayState.Empty(_hangulModeHint, CharSource.HookFallback);
            }

            if (KeyboardHookFallback.IsBackspace(ev.VirtualKey))
            {
                if (_hangulModeHint && _composer.Backspace())
                {
                    string remaining = _composer.CurrentText;
                    if (string.IsNullOrEmpty(remaining))
                    {
                        return new CharDisplayState
                        {
                            Text = "\u232B", // ⌫
                            Kind = CharKind.Special,
                            Source = CharSource.HookFallback,
                            IsComposing = false,
                            IsHangulMode = _hangulModeHint
                        };
                    }
                    return new CharDisplayState
                    {
                        Text = remaining,
                        Kind = CharKind.Normal,
                        Source = CharSource.HookFallback,
                        IsComposing = true,
                        IsHangulMode = _hangulModeHint
                    };
                }

                _composer.Reset();
                return new CharDisplayState
                {
                    Text = "\u232B", // ⌫
                    Kind = CharKind.Special,
                    Source = CharSource.HookFallback,
                    IsComposing = false,
                    IsHangulMode = _hangulModeHint
                };
            }

            if (KeyboardHookFallback.IsSpace(ev.VirtualKey))
            {
                _composer.Reset();
                return MakeSpecial(" ", CharSource.HookFallback);
            }
            if (KeyboardHookFallback.IsEnter(ev.VirtualKey))
            {
                _composer.Reset();
                return MakeSpecial("\n", CharSource.HookFallback);
            }
            if (KeyboardHookFallback.IsTab(ev.VirtualKey))
            {
                _composer.Reset();
                return MakeSpecial("\t", CharSource.HookFallback);
            }

            if (_hangulModeHint)
            {
                char hangulLetter;
                if (KeyboardHookFallback.TryGetHangulKeyLetter(ev, out hangulLetter))
                {
                    if (_composer.ProcessAsciiKey(hangulLetter))
                    {
                        return new CharDisplayState
                        {
                            Text = _composer.CurrentText,
                            Kind = CharKind.Normal,
                            Source = CharSource.HookFallback,
                            IsComposing = true,
                            IsHangulMode = true
                        };
                    }
                }
            }

            // Non-Hangul printable character (digits, punctuation, or English mode letters)
            _composer.Reset();
            char ch;
            if (KeyboardHookFallback.TryTranslateToChar(ev, out ch) && !char.IsControl(ch))
            {
                return new CharDisplayState
                {
                    Text = ch.ToString(),
                    Kind = CharKind.Normal,
                    Source = CharSource.HookFallback,
                    IsComposing = false,
                    IsHangulMode = _hangulModeHint
                };
            }

            return _lastEmitted;
        }

        private CharDisplayState BuildHookStateWithCurrentMode()
        {
            if (_lastEmitted != null && _lastEmitted.Source == CharSource.HookFallback)
            {
                return new CharDisplayState
                {
                    Text = _lastEmitted.Text,
                    Kind = _lastEmitted.Kind,
                    Source = CharSource.HookFallback,
                    IsComposing = _lastEmitted.IsComposing,
                    IsHangulMode = _hangulModeHint
                };
            }
            return CharDisplayState.Empty(_hangulModeHint, CharSource.HookFallback);
        }

        private CharDisplayState BuildCurrentModeOnlyUpdate()
        {
            if (_lastEmitted == null)
            {
                return CharDisplayState.Empty(_hangulModeHint, CharSource.None);
            }
            return new CharDisplayState
            {
                Text = _lastEmitted.Text,
                Kind = _lastEmitted.Kind,
                Source = _lastEmitted.Source,
                IsComposing = _lastEmitted.IsComposing && !_uiaSupported,
                IsHangulMode = _hangulModeHint
            };
        }

        private CharDisplayState MakeSpecial(string text, CharSource source)
        {
            return new CharDisplayState
            {
                Text = text,
                Kind = CharKind.Special,
                Source = source,
                IsComposing = false,
                IsHangulMode = _hangulModeHint
            };
        }

        private void EmitIfChanged(CharDisplayState next)
        {
            if (next == null) return;
            lock (_lock)
            {
                if (_lastEmitted != null && _lastEmitted.VisuallyEquals(next))
                {
                    return;
                }
                _lastEmitted = next;
            }
            if (_onStateChanged != null)
            {
                _onStateChanged(next);
            }
        }

        private static bool IsSpecialWhitespace(string text)
        {
            return text == " " || text == "\r" || text == "\n" || text == "\t";
        }
    }
}
