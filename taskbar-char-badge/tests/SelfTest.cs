using System;
using System.Text;
using System.Windows.Automation;
using System.Xml;
using StreamDeckCurrentChar;

internal static class SelfTest
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        TestBasicHangulComposition();
        TestShiftedDoubleConsonantsAndVowels();
        TestCompoundVowels();
        TestCompoundFinalsAndSplitting();
        TestBackspaceDecomposition();
        TestStandaloneVowelComposition();
        TestGraphemeAndWideDetection();
        TestSvgRenderingAndEscaping();
        TestHybridTrackerTransitions();
        TestImeIndicatorParsing();
        TestValuePatternControlTypeFilter();
        TestEclipseHookFallbackAndStaleUia();

        Console.WriteLine();
        Console.WriteLine("Result: " + _passed + " passed, " + _failed + " failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void TestBasicHangulComposition()
    {
        var c = new HangulComposer();
        AssertSeq(c, "r", "ㄱ", "r -> ㄱ");
        AssertSeq(c, "k", "가", "rk -> 가");
        AssertSeq(c, "r", "각", "rkr -> 각");
        AssertSeq(c, "k", "가", "rkrk -> 가 (final ㄱ moves to next cho)");

        c.Reset();
        AssertSeq(c, "dkssud", "녕", "dkssud ends on 녕");
        AssertSeq(c, "gktpdy", "요", "gktpdy ends on 요");
    }

    private static void TestShiftedDoubleConsonantsAndVowels()
    {
        var c = new HangulComposer();
        AssertSeq(c, "Rk", "까", "Rk -> 까");
        c.Reset();
        AssertSeq(c, "Qk", "빠", "Qk -> 빠");
        c.Reset();
        AssertSeq(c, "Wk", "짜", "Wk -> 짜");
        c.Reset();
        AssertSeq(c, "Ek", "따", "Ek -> 따");
        c.Reset();
        AssertSeq(c, "Tk", "싸", "Tk -> 싸");
        c.Reset();
        AssertSeq(c, "dO", "얘", "dO -> 얘");
        c.Reset();
        AssertSeq(c, "dP", "예", "dP -> 예");
        c.Reset();
        // ㅆ can be a final consonant
        AssertSeq(c, "dlT", "있", "dlT -> 있");
        // ㅃ cannot be a final consonant -> starts new syllable
        c.Reset();
        AssertSeq(c, "rkQ", "ㅃ", "rkQ -> ㅃ");
    }

    private static void TestCompoundVowels()
    {
        var c = new HangulComposer();
        AssertSeq(c, "rhk", "과", "rhk -> 과");
        c.Reset();
        AssertSeq(c, "dhl", "외", "dhl -> 외");
        c.Reset();
        AssertSeq(c, "dnj", "워", "dnj -> 워");
        c.Reset();
        AssertSeq(c, "dnl", "위", "dnl -> 위");
        c.Reset();
        AssertSeq(c, "dml", "의", "dml -> 의");
        c.Reset();
        AssertSeq(c, "rhkl", "ㅣ", "rhkl splits after 과 -> ㅣ");
    }

    private static void TestCompoundFinalsAndSplitting()
    {
        var c = new HangulComposer();
        AssertSeq(c, "rkqt", "값", "rkqt -> 값");
        AssertSeq(c, "k", "사", "값 + ㅏ -> 사 (ㅄ splits to ㅂ + ㅅ)");

        c.Reset();
        AssertSeq(c, "ekfr", "닭", "ekfr -> 닭");
        AssertSeq(c, "k", "가", "닭 + ㅏ -> 가 (ㄺ splits to ㄹ + ㄱ)");

        c.Reset();
        AssertSeq(c, "dksw", "앉", "dksw -> 앉");
        AssertSeq(c, "k", "자", "앉 + ㅏ -> 자");
    }

    private static void TestBackspaceDecomposition()
    {
        var c = new HangulComposer();
        TypeAll(c, "ekfr"); // 닭
        AssertEq("닭", c.CurrentText, "before bs: 닭");
        AssertTrue(c.Backspace(), "bs 1 consumed");
        AssertEq("달", c.CurrentText, "닭 -> 달");
        AssertTrue(c.Backspace(), "bs 2 consumed");
        AssertEq("다", c.CurrentText, "달 -> 다");
        AssertTrue(c.Backspace(), "bs 3 consumed");
        AssertEq("ㄷ", c.CurrentText, "다 -> ㄷ");
        AssertTrue(c.Backspace(), "bs 4 consumed");
        AssertEq("", c.CurrentText, "ㄷ -> empty");
        AssertTrue(!c.Backspace(), "bs 5 not consumed");

        // Compound vowel backspace
        TypeAll(c, "rhk"); // 과
        AssertTrue(c.Backspace(), "과 bs 1");
        AssertEq("고", c.CurrentText, "과 -> 고");
        AssertTrue(c.Backspace(), "고 bs 2");
        AssertEq("ㄱ", c.CurrentText, "고 -> ㄱ");
    }

    private static void TestStandaloneVowelComposition()
    {
        var c = new HangulComposer();
        AssertSeq(c, "hk", "ㅘ", "hk -> ㅘ");
        AssertTrue(c.Backspace(), "ㅘ bs");
        AssertEq("ㅗ", c.CurrentText, "ㅘ -> ㅗ");
    }

    private static void TestGraphemeAndWideDetection()
    {
        AssertEq("가", HangulComposer.GetLastGrapheme("abc가"), "last grapheme Hangul");
        AssertEq("😀", HangulComposer.GetLastGrapheme("hi😀"), "last grapheme emoji surrogate pair");
        AssertTrue(HangulComposer.IsHangulChar("가"), "가 is Hangul");
        AssertTrue(HangulComposer.IsHangulChar("ㄱ"), "ㄱ is Hangul");
        AssertTrue(!HangulComposer.IsHangulChar("A"), "A is not Hangul");
        AssertTrue(HangulComposer.IsWideChar("한"), "한 is wide");
        AssertTrue(HangulComposer.IsWideChar("😀"), "emoji is wide");
        AssertTrue(!HangulComposer.IsWideChar("A"), "A is narrow");
    }

    private static void TestSvgRenderingAndEscaping()
    {
        var settings = new PluginSettings { ShowModeBadge = true, ShowSourceDot = true };

        string svgSpecialXml = SvgKeyRenderer.RenderSvg(
            new CharDisplayState
            {
                Text = "<",
                Kind = CharKind.Normal,
                Source = CharSource.HookFallback,
                IsComposing = false,
                IsHangulMode = false
            },
            settings);
        AssertValidXml(svgSpecialXml, "SVG with '<' escapes cleanly");
        AssertTrue(svgSpecialXml.Contains("&lt;"), "SVG contains &lt;");

        string svgHangul = SvgKeyRenderer.RenderSvg(
            new CharDisplayState
            {
                Text = "각",
                Kind = CharKind.Normal,
                Source = CharSource.HookFallback,
                IsComposing = true,
                IsHangulMode = true
            },
            settings);
        AssertValidXml(svgHangul, "SVG Hangul composing is valid XML");
        AssertTrue(svgHangul.Contains("font-size=\"80\""), "Hangul uses wide font size 80");
        AssertTrue(svgHangul.Contains("#58A6FF"), "Composing SVG includes underline accent");

        string dataUri = SvgKeyRenderer.RenderDataUri(
            CharDisplayState.Password(true),
            settings);
        AssertTrue(dataUri.StartsWith("data:image/svg+xml;base64,"), "Data URI uses Base64 SVG prefix");
    }

    private static void TestHybridTrackerTransitions()
    {
        var tracker = new HybridCharTracker(null);

        // 1. UIA unsupported (e.g., terminal) -> 2-beolsik hook fallback drives display
        tracker.ProcessUiaSnapshotForTest(UiaSnapshot.Unsupported(100, "term"), true);
        CharDisplayState k1 = tracker.ProcessKeyEventForTest(MakeKey('R', false), true);
        AssertEq("ㄱ", k1.Text, "Hook fallback r -> ㄱ");
        AssertTrue(k1.IsComposing, "Hook fallback marks composing");
        AssertEq(CharSource.HookFallback, k1.Source, "Source is HookFallback");

        CharDisplayState k2 = tracker.ProcessKeyEventForTest(MakeKey('K', false), true);
        AssertEq("가", k2.Text, "Hook fallback rk -> 가");

        // Shifted key attaches valid double final consonant (가 + ㄲ -> 갂)
        CharDisplayState kShift = tracker.ProcessKeyEventForTest(MakeKey('R', true), true);
        AssertEq("갂", kShift.Text, "Hook fallback 가 + Shift+R -> 갂");

        // Shortcut (Ctrl+C) resets composing buffer instead of typing ㅊ
        RawKeyEvent ctrlC = MakeKey('C', false);
        ctrlC.CtrlDown = true;
        tracker.ProcessKeyEventForTest(ctrlC, true);
        CharDisplayState afterShortcut = tracker.ProcessKeyEventForTest(MakeKey('K', false), true);
        AssertEq("ㅏ", afterShortcut.Text, "Shortcut resets composer before next key");

        // 2. Focus switches to password field -> masked immediately, composer reset
        CharDisplayState pwd = tracker.ProcessUiaSnapshotForTest(UiaSnapshot.Password(200, "pwd"), true);
        AssertEq(CharKind.Password, pwd.Kind, "Password masked");
        AssertEq("\u25CF", pwd.Text, "Password shows ●");

        CharDisplayState pwdKey = tracker.ProcessKeyEventForTest(MakeKey('A', false), true);
        AssertEq(CharKind.Password, pwdKey.Kind, "Keys ignored/masked in password field");

        // 3. Focus switches back to UIA TextPattern app -> initial trailing char is suppressed until text changes
        CharDisplayState uiaInitial = tracker.ProcessUiaSnapshotForTest(new UiaSnapshot
        {
            Supported = true,
            Text = "Z",
            Source = CharSource.UiaTextPattern,
            FocusProcessId = 300,
            FocusRuntimeId = "editor"
        }, false);
        AssertEq(CharKind.Empty, uiaInitial.Kind, "Initial focus text suppressed on focus change");

        CharDisplayState uiaUnchanged = tracker.ProcessUiaSnapshotForTest(new UiaSnapshot
        {
            Supported = true,
            Text = "Z",
            Source = CharSource.UiaTextPattern,
            FocusProcessId = 300,
            FocusRuntimeId = "editor"
        }, false);
        AssertEq(CharKind.Empty, uiaUnchanged.Kind, "Unchanged initial focus text remains suppressed");

        CharDisplayState uiaTyped = tracker.ProcessUiaSnapshotForTest(new UiaSnapshot
        {
            Supported = true,
            Text = "W",
            Source = CharSource.UiaTextPattern,
            FocusProcessId = 300,
            FocusRuntimeId = "editor"
        }, false);
        AssertEq("W", uiaTyped.Text, "UIA owns display after text changes");
        AssertEq(CharSource.UiaTextPattern, uiaTyped.Source, "Source is UiaTextPattern");

        // 4. Switch to unsupported app again -> composer was reset (starts fresh)
        tracker.ProcessUiaSnapshotForTest(UiaSnapshot.Unsupported(400, "cmd"), true);
        CharDisplayState fresh = tracker.ProcessKeyEventForTest(MakeKey('S', false), true);
        AssertEq("ㄴ", fresh.Text, "Fresh composer after focus change");
    }

    private static void TestImeIndicatorParsing()
    {
        AssertEq((bool?)true, UiaCharMonitor.TryParseImeIndicatorText("가", null), "IME '가' -> Hangul");
        AssertEq((bool?)true, UiaCharMonitor.TryParseImeIndicatorText("한", null), "IME '한' -> Hangul");
        AssertEq((bool?)true, UiaCharMonitor.TryParseImeIndicatorText("한글", null), "IME '한글' -> Hangul");
        AssertEq((bool?)true, UiaCharMonitor.TryParseImeIndicatorText("한국어(대한민국) - Microsoft 입력기 - 한글", null), "IME full Korean Hangul -> true");
        AssertEq((bool?)true, UiaCharMonitor.TryParseImeIndicatorText("트레이 입력 표시기 - 가", null), "IME tray indicator 가 -> true");
        AssertEq((bool?)false, UiaCharMonitor.TryParseImeIndicatorText("A", null), "IME 'A' -> English");
        AssertEq((bool?)false, UiaCharMonitor.TryParseImeIndicatorText("ENG", null), "IME 'ENG' -> English");
        AssertEq((bool?)false, UiaCharMonitor.TryParseImeIndicatorText("영문", null), "IME '영문' -> English");
        AssertEq((bool?)false, UiaCharMonitor.TryParseImeIndicatorText("한국어(대한민국) - Microsoft 입력기 - 영어", null), "IME Korean+English -> false");
        AssertEq((bool?)false, UiaCharMonitor.TryParseImeIndicatorText("Korean - Microsoft IME - Alphanumeric", null), "IME Alphanumeric -> false");
        AssertEq((bool?)null, UiaCharMonitor.TryParseImeIndicatorText("", null), "IME empty -> null");
        AssertEq((bool?)null, UiaCharMonitor.TryParseImeIndicatorText("   ", null), "IME whitespace -> null");
        AssertEq((bool?)null, UiaCharMonitor.TryParseImeIndicatorText("12:30 PM", null), "IME unrelated text -> null");
        AssertEq((bool?)true, UiaCharMonitor.TryParseImeIndicatorText("Microsoft 입력기", "한글 입력 모드"), "IME HelpText fallback -> true");
    }

    private static void TestValuePatternControlTypeFilter()
    {
        AssertTrue(UiaCharMonitor.IsAllowedValuePatternControlType(ControlType.Edit), "Edit allowed for ValuePattern");
        AssertTrue(UiaCharMonitor.IsAllowedValuePatternControlType(ControlType.Document), "Document allowed for ValuePattern");
        AssertTrue(UiaCharMonitor.IsAllowedValuePatternControlType(ControlType.ComboBox), "ComboBox allowed for ValuePattern");
        AssertTrue(!UiaCharMonitor.IsAllowedValuePatternControlType(ControlType.ListItem), "ListItem rejected (Explorer click)");
        AssertTrue(!UiaCharMonitor.IsAllowedValuePatternControlType(ControlType.TreeItem), "TreeItem rejected");
        AssertTrue(!UiaCharMonitor.IsAllowedValuePatternControlType(ControlType.DataItem), "DataItem rejected");
        AssertTrue(!UiaCharMonitor.IsAllowedValuePatternControlType(ControlType.Button), "Button rejected");
        AssertTrue(!UiaCharMonitor.IsAllowedValuePatternControlType(null), "Null ControlType rejected");
    }

    private static void TestEclipseHookFallbackAndStaleUia()
    {
        AssertTrue(UiaCharMonitor.IsHookPreferredProcess("eclipse"), "eclipse prefers hook fallback");
        AssertTrue(UiaCharMonitor.IsHookPreferredProcess("Eclipse"), "Eclipse case-insensitive");
        AssertTrue(UiaCharMonitor.IsHookPreferredProcess("springtoolsuite4"), "STS4 prefers hook fallback");
        AssertTrue(!UiaCharMonitor.IsHookPreferredProcess("notepad"), "notepad uses UIA");
        AssertTrue(!UiaCharMonitor.IsHookPreferredProcess("explorer"), "explorer uses UIA");

        var newlineState = new CharDisplayState { Text = "\n", Kind = CharKind.Special, Source = CharSource.UiaValuePattern, IsHangulMode = true };
        AssertTrue(newlineState.Describe().Contains("↵"), "Describe renders newline as ↵");

        // Stale UIA (stuck on trailing newline while typing) automatically falls back to HookFallback.
        var tracker = new HybridCharTracker(null);
        tracker.ProcessUiaSnapshotForTest(new UiaSnapshot
        {
            Supported = true,
            Text = "\n",
            Source = CharSource.UiaValuePattern,
            FocusProcessId = 500,
            FocusRuntimeId = "stale-editor"
        }, true);

        tracker.ProcessKeyEventForTest(MakeKey('R', false), true); // 1st stale keystroke
        CharDisplayState fallback = tracker.ProcessKeyEventForTest(MakeKey('K', false), true); // 2nd stale keystroke -> switches to HookFallback
        AssertEq(CharSource.HookFallback, fallback.Source, "Stale UIA auto-switches to HookFallback");
        AssertEq("ㅏ", fallback.Text, "2nd key renders in HookFallback after takeover");

        // Subsequent stale UIA poll does not hijack HookFallback back.
        CharDisplayState stillHook = tracker.ProcessUiaSnapshotForTest(new UiaSnapshot
        {
            Supported = true,
            Text = "\n",
            Source = CharSource.UiaValuePattern,
            FocusProcessId = 500,
            FocusRuntimeId = "stale-editor"
        }, true);
        AssertEq(CharSource.HookFallback, stillHook.Source, "Stale UIA stays on HookFallback while unchanged");

        // Once UIA actually changes, UIA resumes ownership cleanly.
        CharDisplayState uiaResumed = tracker.ProcessUiaSnapshotForTest(new UiaSnapshot
        {
            Supported = true,
            Text = "X",
            Source = CharSource.UiaTextPattern,
            FocusProcessId = 500,
            FocusRuntimeId = "stale-editor"
        }, false);
        AssertEq(CharSource.UiaTextPattern, uiaResumed.Source, "UIA resumes when it updates");
        AssertEq("X", uiaResumed.Text, "UIA shows updated char");
    }

    private static RawKeyEvent MakeKey(char vkUpper, bool shift)
    {
        return new RawKeyEvent
        {
            VirtualKey = vkUpper,
            ShiftDown = shift
        };
    }

    private static void TypeAll(HangulComposer c, string keys)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            c.ProcessAsciiKey(keys[i]);
        }
    }

    private static void AssertSeq(HangulComposer c, string keys, string expected, string label)
    {
        TypeAll(c, keys);
        AssertEq(expected, c.CurrentText, label);
    }

    private static void AssertEq<T>(T expected, T actual, string label)
    {
        bool ok = object.Equals(expected, actual);
        if (ok)
        {
            _passed++;
        }
        else
        {
            _failed++;
            Console.WriteLine("[FAIL] " + label + " | expected=" + expected + ", actual=" + actual);
        }
    }

    private static void AssertTrue(bool condition, string label)
    {
        if (condition)
        {
            _passed++;
        }
        else
        {
            _failed++;
            Console.WriteLine("[FAIL] " + label);
        }
    }

    private static void AssertValidXml(string xml, string label)
    {
        try
        {
            var doc = new XmlDocument();
            doc.LoadXml(xml);
            _passed++;
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("[FAIL] " + label + " | " + ex.Message);
        }
    }
}
