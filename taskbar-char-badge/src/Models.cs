namespace StreamDeckCurrentChar
{
    public enum CharSource
    {
        None = 0,
        UiaTextPattern = 1,
        UiaValuePattern = 2,
        HookFallback = 3
    }

    public enum CharKind
    {
        Empty = 0,
        Normal = 1,
        Special = 2,
        Password = 3
    }

    public sealed class CharDisplayState
    {
        public string Text { get; set; }
        public CharKind Kind { get; set; }
        public CharSource Source { get; set; }
        public bool IsComposing { get; set; }
        public bool IsHangulMode { get; set; }

        public CharDisplayState()
        {
            Text = string.Empty;
            Kind = CharKind.Empty;
            Source = CharSource.None;
        }

        public static CharDisplayState Empty(bool isHangulMode, CharSource source)
        {
            return new CharDisplayState
            {
                Text = string.Empty,
                Kind = CharKind.Empty,
                Source = source,
                IsComposing = false,
                IsHangulMode = isHangulMode
            };
        }

        public static CharDisplayState Password(bool isHangulMode)
        {
            return new CharDisplayState
            {
                Text = "\u25CF", // ●
                Kind = CharKind.Password,
                Source = CharSource.UiaTextPattern,
                IsComposing = false,
                IsHangulMode = isHangulMode
            };
        }

        public bool VisuallyEquals(CharDisplayState other)
        {
            if (other == null) return false;
            return string.Equals(Text, other.Text, System.StringComparison.Ordinal)
                && Kind == other.Kind
                && Source == other.Source
                && IsComposing == other.IsComposing
                && IsHangulMode == other.IsHangulMode;
        }

        public string Describe()
        {
            string src;
            switch (Source)
            {
                case CharSource.UiaTextPattern: src = "UIA-Text"; break;
                case CharSource.UiaValuePattern: src = "UIA-Val"; break;
                case CharSource.HookFallback: src = "Hook-2B"; break;
                default: src = "None"; break;
            }
            string mode = IsHangulMode ? "한" : "EN";
            string comp = IsComposing ? " [조합중]" : string.Empty;
            string disp;
            if (string.IsNullOrEmpty(Text)) disp = "(empty)";
            else if (Text == " ") disp = "␣";
            else if (Text == "\r" || Text == "\n") disp = "↵";
            else if (Text == "\t") disp = "⇥";
            else disp = Text;
            return "[" + src + " | " + mode + "] " + disp + comp;
        }
    }

    public sealed class PluginSettings
    {
        public bool ShowModeBadge { get; set; }
        public bool ShowSourceDot { get; set; }
        public int ClearAfterMs { get; set; }

        public PluginSettings()
        {
            ShowModeBadge = true;
            ShowSourceDot = true;
            ClearAfterMs = 0; // 0 = keep showing last character
        }
    }
}
