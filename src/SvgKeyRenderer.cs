using System;
using System.Text;

namespace StreamDeckCurrentChar
{
    /// <summary>
    /// Generates a crisp 144x144 SVG image (UTF-8 Base64 data URI) for a single Stream Deck key.
    /// Automatically adjusts font size for wide (2-byte/fullwidth Hangul) vs narrow characters.
    /// </summary>
    public static class SvgKeyRenderer
    {
        public static string RenderDataUri(CharDisplayState state, PluginSettings settings)
        {
            string svg = RenderSvg(state, settings);
            byte[] bytes = Encoding.UTF8.GetBytes(svg);
            return "data:image/svg+xml;base64," + Convert.ToBase64String(bytes);
        }

        public static string RenderSvg(CharDisplayState state, PluginSettings settings)
        {
            if (state == null) state = CharDisplayState.Empty(false, CharSource.None);
            if (settings == null) settings = new PluginSettings();

            string bg = "#12161C";
            string border = "#262D38";
            string fg = "#F5F7FA";
            string accent = "#58A6FF";

            if (state.Kind == CharKind.Password)
            {
                bg = "#2B181B";
                border = "#6E303B";
                fg = "#FF6B81";
            }
            else if (state.IsComposing && state.Kind == CharKind.Normal)
            {
                bg = "#15263D";
                border = "#2E62A1";
                fg = "#FFFFFF";
            }
            else if (state.Kind == CharKind.Special)
            {
                bg = "#1B1E26";
                border = "#384152";
                fg = "#C9D1D9";
            }

            string displayText = FormatVisibleGlyph(state.Text, state.Kind);
            int fontSize = ChooseFontSize(displayText, state.Kind);
            int textY = state.IsComposing ? 92 : 96;
            if (state.Kind == CharKind.Password)
            {
                textY = 90;
            }
            else if (HangulComposer.IsWideChar(displayText))
            {
                textY = state.IsComposing ? 94 : 98;
            }

            var sb = new StringBuilder(512);
            sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"144\" height=\"144\" viewBox=\"0 0 144 144\">");
            sb.Append("<rect x=\"2\" y=\"2\" width=\"140\" height=\"140\" rx=\"20\" fill=\"").Append(bg)
              .Append("\" stroke=\"").Append(border).Append("\" stroke-width=\"3\"/>");

            if (state.Kind == CharKind.Empty)
            {
                sb.Append("<circle cx=\"72\" cy=\"72\" r=\"6\" fill=\"#3A4250\"/>");
            }
            else
            {
                sb.Append("<text x=\"72\" y=\"").Append(textY)
                  .Append("\" text-anchor=\"middle\" font-family=\"'Malgun Gothic','Segoe UI',sans-serif\" ")
                  .Append("font-size=\"").Append(fontSize)
                  .Append("\" font-weight=\"700\" fill=\"").Append(fg).Append("\">")
                  .Append(EscapeXml(displayText))
                  .Append("</text>");
            }

            // Composing underline bar (clearly marks uncommitted Hangul syllable)
            if (state.IsComposing && state.Kind == CharKind.Normal)
            {
                sb.Append("<rect x=\"34\" y=\"114\" width=\"76\" height=\"6\" rx=\"3\" fill=\"")
                  .Append(accent).Append("\"/>");
            }

            // Optional Hangul/English input mode badge (top-right)
            if (settings.ShowModeBadge)
            {
                string badgeBg = state.IsHangulMode ? "#1F4D7A" : "#28303D";
                string badgeFg = state.IsHangulMode ? "#D6ECFF" : "#9AA5B4";
                string badgeText = state.IsHangulMode ? "한" : "A";
                sb.Append("<rect x=\"102\" y=\"10\" width=\"30\" height=\"24\" rx=\"7\" fill=\"")
                  .Append(badgeBg).Append("\"/>");
                sb.Append("<text x=\"117\" y=\"27\" text-anchor=\"middle\" font-family=\"'Malgun Gothic','Segoe UI',sans-serif\" ")
                  .Append("font-size=\"14\" font-weight=\"700\" fill=\"").Append(badgeFg).Append("\">")
                  .Append(badgeText).Append("</text>");
            }

            // Optional tiny source indicator dot (bottom-right): green=UIA, amber=2-beolsik hook
            if (settings.ShowSourceDot && state.Source != CharSource.None)
            {
                string dotColor;
                switch (state.Source)
                {
                    case CharSource.UiaTextPattern: dotColor = "#3FB950"; break;
                    case CharSource.UiaValuePattern: dotColor = "#56D364"; break;
                    case CharSource.HookFallback: dotColor = "#D29922"; break;
                    default: dotColor = "#484F58"; break;
                }
                sb.Append("<circle cx=\"124\" cy=\"124\" r=\"5\" fill=\"").Append(dotColor).Append("\"/>");
            }

            sb.Append("</svg>");
            return sb.ToString();
        }

        private static string FormatVisibleGlyph(string text, CharKind kind)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }
            if (kind == CharKind.Password)
            {
                return "\u25CF"; // ●
            }
            if (text == " ") return "\u2423";   // ␣
            if (text == "\r" || text == "\n") return "\u21B5"; // ↵
            if (text == "\t") return "\u21E5";  // ⇥
            return text;
        }

        private static int ChooseFontSize(string glyph, CharKind kind)
        {
            if (kind == CharKind.Password)
            {
                return 72;
            }
            if (kind == CharKind.Special)
            {
                return 74;
            }
            if (HangulComposer.IsWideChar(glyph))
            {
                return 80;
            }
            return 90;
        }

        public static string EscapeXml(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    case '\'': sb.Append("&apos;"); break;
                    default:
                        if (c < 0x20 && c != '\t' && c != '\r' && c != '\n')
                        {
                            // Skip illegal XML 1.0 control characters.
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
