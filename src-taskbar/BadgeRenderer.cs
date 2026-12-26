using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using StreamDeckCurrentChar;

namespace TaskbarCharBadge
{
    /// <summary>
    /// Renders a crisp 32-bit premultiplied ARGB bitmap for UpdateLayeredWindow.
    /// Produces silky anti-aliased rounded corners and sharp Hangul/ASCII typography on Windows taskbars.
    /// </summary>
    internal static class BadgeRenderer
    {
        public static Bitmap RenderBadge(
            CharDisplayState state,
            BadgeConfig config,
            int pixelSize,
            bool isPaused,
            bool isMoveMode)
        {
            if (state == null) state = CharDisplayState.Empty(false, CharSource.None);
            if (config == null) config = new BadgeConfig();
            if (pixelSize < 20) pixelSize = 20;

            var bmp = new Bitmap(pixelSize, pixelSize, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                Color baseBg = ParseHexColor(config.BackgroundColorHex, Color.FromArgb(66, 66, 66));
                int bgAlpha = Math.Max(0, Math.Min(255, config.BackgroundOpacity));
                bool isTransparentBg = bgAlpha == 0;
                bool isLightBg = !isTransparentBg && bgAlpha >= 110 && GetLuminance(baseBg) > 0.58;
                int softBorderAlpha = Math.Max(0, Math.Min(65, (int)Math.Round(bgAlpha * 0.22)));

                Color bg;
                Color border;
                Color fg;
                Color accent = isLightBg ? Color.FromArgb(255, 31, 111, 235) : Color.FromArgb(255, 88, 166, 255);

                if (isPaused)
                {
                    bg = Color.FromArgb(Math.Min(170, bgAlpha == 0 ? 150 : bgAlpha), 66, 66, 66);
                    border = Color.FromArgb(60, 120, 120, 120);
                    fg = Color.FromArgb(220, 220, 220, 220);
                }
                else if (state.Kind == CharKind.Password)
                {
                    bg = Color.FromArgb(isTransparentBg ? 200 : Math.Max(180, bgAlpha), 45, 22, 27);
                    border = Color.FromArgb(220, 200, 72, 92);
                    fg = Color.FromArgb(255, 255, 107, 129);
                }
                else if (state.IsComposing && state.Kind == CharKind.Normal)
                {
                    if (isTransparentBg)
                    {
                        bg = Color.FromArgb(0, 0, 0, 0);
                        border = Color.FromArgb(0, 0, 0, 0);
                        fg = Color.White;
                    }
                    else
                    {
                        Color tinted = BlendColors(baseBg, accent, isLightBg ? 0.14 : 0.16);
                        bg = Color.FromArgb(bgAlpha, tinted.R, tinted.G, tinted.B);
                        border = Color.FromArgb(220, accent.R, accent.G, accent.B);
                        fg = isLightBg ? Color.FromArgb(255, 16, 24, 36) : Color.White;
                    }
                }
                else if (state.Kind == CharKind.Special)
                {
                    bg = Color.FromArgb(bgAlpha, baseBg.R, baseBg.G, baseBg.B);
                    border = isTransparentBg
                        ? Color.FromArgb(0, 0, 0, 0)
                        : (isLightBg ? Color.FromArgb(softBorderAlpha, 100, 110, 124) : ShiftBorder(baseBg, softBorderAlpha, true));
                    fg = isLightBg ? Color.FromArgb(255, 42, 50, 62) : Color.FromArgb(245, 235, 235, 235);
                }
                else if (state.Kind == CharKind.Empty)
                {
                    bg = Color.FromArgb(isTransparentBg ? 0 : Math.Max(0, bgAlpha - 20), baseBg.R, baseBg.G, baseBg.B);
                    border = isTransparentBg
                        ? Color.FromArgb(0, 0, 0, 0)
                        : (isLightBg ? Color.FromArgb(Math.Max(0, softBorderAlpha - 20), 110, 120, 134) : ShiftBorder(baseBg, Math.Max(0, softBorderAlpha - 20), true));
                    fg = isLightBg ? Color.FromArgb(215, 55, 65, 78) : Color.FromArgb(220, 220, 220, 220);
                }
                else
                {
                    bg = Color.FromArgb(bgAlpha, baseBg.R, baseBg.G, baseBg.B);
                    border = isTransparentBg
                        ? Color.FromArgb(0, 0, 0, 0)
                        : (isLightBg ? Color.FromArgb(softBorderAlpha, 98, 108, 122) : ShiftBorder(baseBg, softBorderAlpha, true));
                    fg = isLightBg ? Color.FromArgb(255, 18, 22, 29) : Color.White;
                }

                if (isMoveMode)
                {
                    border = Color.FromArgb(255, 240, 180, 41);
                }

                float pad = Math.Max(1.0f, pixelSize * 0.03f);
                float radius = Math.Max(3.0f, pixelSize * 0.12f);
                float penWidth = Math.Max(1.2f, pixelSize * (isMoveMode ? 0.055f : 0.030f));
                var fillRect = new RectangleF(pad, pad, pixelSize - pad * 2f, pixelSize - pad * 2f);
                var borderRect = new RectangleF(
                    pad + penWidth * 0.5f,
                    pad + penWidth * 0.5f,
                    pixelSize - (pad + penWidth * 0.5f) * 2f,
                    pixelSize - (pad + penWidth * 0.5f) * 2f);

                if (bg.A > 0)
                {
                    using (GraphicsPath fillPath = CreateRoundedRect(fillRect, radius))
                    using (var bgBrush = new SolidBrush(bg))
                    {
                        g.FillPath(bgBrush, fillPath);
                    }
                }
                if (border.A > 0)
                {
                    using (GraphicsPath borderPath = CreateRoundedRect(borderRect, Math.Max(2.0f, radius - penWidth * 0.5f)))
                    using (var borderPen = new Pen(border, penWidth))
                    {
                        if (isMoveMode)
                        {
                            borderPen.DashStyle = DashStyle.Dash;
                        }
                        g.DrawPath(borderPen, borderPath);
                    }
                }

                string glyph = FormatGlyph(state, isPaused);
                if (!string.IsNullOrEmpty(glyph))
                {
                    float fontRatio;
                    if (isPaused) fontRatio = 0.44f;
                    else if (state.Kind == CharKind.Password) fontRatio = 0.50f;
                    else if (state.Kind == CharKind.Special) fontRatio = 0.54f;
                    else if (state.Kind == CharKind.Empty) fontRatio = 0.44f;
                    else if (HangulComposer.IsWideChar(glyph)) fontRatio = 0.56f;
                    else fontRatio = 0.62f;

                    float fontSize = pixelSize * fontRatio;
                    float yOffset = state.IsComposing ? -pixelSize * 0.07f : -pixelSize * 0.02f;
                    var textRect = new RectangleF(0, yOffset, pixelSize, pixelSize);

                    using (var font = new Font("Malgun Gothic", fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        sf.FormatFlags = StringFormatFlags.NoWrap;

                        // Subtle shadow when background is fully transparent so text stays readable
                        if (isTransparentBg)
                        {
                            var shadowRect = new RectangleF(1.2f, yOffset + 1.2f, pixelSize, pixelSize);
                            using (var shadowBrush = new SolidBrush(Color.FromArgb(190, 0, 0, 0)))
                            {
                                g.DrawString(glyph, font, shadowBrush, shadowRect, sf);
                            }
                        }

                        using (var fgBrush = new SolidBrush(fg))
                        {
                            g.DrawString(glyph, font, fgBrush, textRect, sf);
                        }
                    }
                }

                // Composing underline bar (clearly signals active Hangul composition)
                if (!isPaused && state.IsComposing && state.Kind == CharKind.Normal)
                {
                    float barW = pixelSize * 0.54f;
                    float barH = Math.Max(2.0f, pixelSize * 0.075f);
                    float barX = (pixelSize - barW) / 2.0f;
                    float barY = pixelSize * 0.78f;
                    using (GraphicsPath barPath = CreateRoundedRect(new RectangleF(barX, barY, barW, barH), barH / 2f))
                    using (var accentBrush = new SolidBrush(accent))
                    {
                        g.FillPath(accentBrush, barPath);
                    }
                }

                // Compact top-right Hangul/English badge
                if (!isPaused && config.ShowModeBadge && state.Kind != CharKind.Empty)
                {
                    float tagSize = Math.Max(10f, pixelSize * 0.27f);
                    float tagX = pixelSize - tagSize - pad - 1f;
                    float tagY = pad + 1f;
                    var tagRect = new RectangleF(tagX, tagY, tagSize, tagSize * 0.85f);
                    Color tagBg = state.IsHangulMode
                        ? Color.FromArgb(235, 31, 90, 148)
                        : Color.FromArgb(220, 48, 56, 70);
                    Color tagFg = state.IsHangulMode
                        ? Color.FromArgb(255, 224, 240, 255)
                        : Color.FromArgb(255, 190, 200, 214);
                    string tagText = state.IsHangulMode ? "한" : "A";

                    using (GraphicsPath tagPath = CreateRoundedRect(tagRect, tagSize * 0.25f))
                    using (var tagBrush = new SolidBrush(tagBg))
                    using (var tagFont = new Font("Malgun Gothic", Math.Max(7f, tagSize * 0.56f), FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var tagTextBrush = new SolidBrush(tagFg))
                    using (var sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        g.FillPath(tagBrush, tagPath);
                        g.DrawString(tagText, tagFont, tagTextBrush, tagRect, sf);
                    }
                }

                // Tiny bottom-right source dot (green=UIA, amber=2-beolsik hook fallback)
                if (!isPaused && config.ShowSourceDot && state.Source != CharSource.None)
                {
                    Color dotColor;
                    switch (state.Source)
                    {
                        case CharSource.UiaTextPattern: dotColor = Color.FromArgb(255, 63, 185, 80); break;
                        case CharSource.UiaValuePattern: dotColor = Color.FromArgb(255, 86, 211, 100); break;
                        case CharSource.HookFallback: dotColor = Color.FromArgb(255, 210, 153, 34); break;
                        default: dotColor = Color.FromArgb(200, 100, 110, 125); break;
                    }
                    float dotD = Math.Max(4.0f, pixelSize * 0.13f);
                    float dotX = pixelSize - dotD - pad - 2f;
                    float dotY = pixelSize - dotD - pad - 2f;
                    using (var dotBrush = new SolidBrush(dotColor))
                    using (var dotRing = new Pen(Color.FromArgb(220, 12, 15, 20), 1f))
                    {
                        g.FillEllipse(dotBrush, dotX, dotY, dotD, dotD);
                        g.DrawEllipse(dotRing, dotX, dotY, dotD, dotD);
                    }
                }
            }

            return bmp;
        }

        private static string FormatGlyph(CharDisplayState state, bool isPaused)
        {
            if (isPaused) return "II";
            if (state.Kind == CharKind.Password) return "\u25CF"; // ●
            if (state.Kind == CharKind.Empty) return state.IsHangulMode ? "한" : "A";
            if (state.Text == " ") return "\u2423"; // ␣
            if (state.Text == "\r" || state.Text == "\n") return "\u21B5"; // ↵
            if (state.Text == "\t") return "\u21E5"; // ⇥
            return state.Text;
        }

        public static Bitmap RenderTrayIconBitmap(int size, bool isPaused)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                Color bg = isPaused ? Color.FromArgb(255, 65, 72, 84) : Color.FromArgb(255, 21, 42, 69);
                Color border = isPaused ? Color.FromArgb(255, 130, 138, 150) : Color.FromArgb(255, 88, 166, 255);
                var rect = new RectangleF(1, 1, size - 2, size - 2);

                using (GraphicsPath path = CreateRoundedRect(rect, Math.Max(3f, size * 0.2f)))
                using (var bgBrush = new SolidBrush(bg))
                using (var pen = new Pen(border, Math.Max(1f, size * 0.06f)))
                using (var font = new Font("Malgun Gothic", size * 0.56f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var fgBrush = new SolidBrush(Color.White))
                using (var sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.FillPath(bgBrush, path);
                    g.DrawPath(pen, path);
                    g.DrawString(isPaused ? "II" : "한", font, fgBrush, new RectangleF(0, -size * 0.04f, size, size), sf);
                }
            }
            return bmp;
        }

        public static Color ParseHexColor(string hex, Color fallback)
        {
            try
            {
                string normalized = BadgeConfig.NormalizeHex(hex);
                return ColorTranslator.FromHtml(normalized);
            }
            catch
            {
                return fallback;
            }
        }

        public static double GetLuminance(Color c)
        {
            return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
        }

        private static Color BlendColors(Color a, Color b, double t)
        {
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int g = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(
                255,
                Math.Max(0, Math.Min(255, r)),
                Math.Max(0, Math.Min(255, g)),
                Math.Max(0, Math.Min(255, bl)));
        }

        private static Color ShiftBorder(Color baseBg, int alpha, bool lighten)
        {
            Color target = lighten ? Color.White : Color.Black;
            Color mixed = BlendColors(baseBg, target, 0.22);
            return Color.FromArgb(alpha, mixed.R, mixed.G, mixed.B);
        }

        private static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
        {
            var path = new GraphicsPath();
            float d = radius * 2f;
            if (d > rect.Width) d = rect.Width;
            if (d > rect.Height) d = rect.Height;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
