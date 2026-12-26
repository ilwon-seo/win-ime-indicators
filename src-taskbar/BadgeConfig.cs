using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TaskbarCharBadge
{
    internal sealed class BadgeConfig
    {
        public bool HasCustomPosition { get; set; }
        public int CustomX { get; set; }
        public int CustomY { get; set; }
        public int BaseSize { get; set; } // Logical px before DPI scaling: 32, 38, 46
        public bool AutoHideFullscreen { get; set; }
        public bool ShowModeBadge { get; set; }
        public bool ShowSourceDot { get; set; }
        public string BackgroundColorHex { get; set; }
        public int BackgroundOpacity { get; set; } // 0 (transparent) .. 255 (opaque)

        public BadgeConfig()
        {
            HasCustomPosition = false;
            BaseSize = 38;
            AutoHideFullscreen = true;
            ShowModeBadge = true;
            ShowSourceDot = true;
            BackgroundColorHex = "#424242";
            BackgroundOpacity = 170;
        }

        public static string ConfigPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TaskbarCharBadge");
                return Path.Combine(dir, "settings.ini");
            }
        }

        public static BadgeConfig Load()
        {
            return LoadFrom(ConfigPath);
        }

        public static BadgeConfig LoadFrom(string path)
        {
            var cfg = new BadgeConfig();
            try
            {
                if (!File.Exists(path)) return cfg;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    int num;
                    bool b;
                    switch (key)
                    {
                        case "HasCustomPosition":
                            if (bool.TryParse(val, out b)) cfg.HasCustomPosition = b;
                            break;
                        case "CustomX":
                            if (int.TryParse(val, out num)) cfg.CustomX = num;
                            break;
                        case "CustomY":
                            if (int.TryParse(val, out num)) cfg.CustomY = num;
                            break;
                        case "BaseSize":
                            if (int.TryParse(val, out num) && num >= 24 && num <= 256) cfg.BaseSize = num;
                            break;
                        case "AutoHideFullscreen":
                            if (bool.TryParse(val, out b)) cfg.AutoHideFullscreen = b;
                            break;
                        case "ShowModeBadge":
                            if (bool.TryParse(val, out b)) cfg.ShowModeBadge = b;
                            break;
                        case "ShowSourceDot":
                            if (bool.TryParse(val, out b)) cfg.ShowSourceDot = b;
                            break;
                        case "BackgroundColorHex":
                            if (!string.IsNullOrEmpty(val)) cfg.BackgroundColorHex = NormalizeHex(val);
                            break;
                        case "BackgroundOpacity":
                            if (int.TryParse(val, out num) && num >= 0 && num <= 255) cfg.BackgroundOpacity = num;
                            break;
                    }
                }
            }
            catch
            {
                // Keep defaults on read errors.
            }
            return cfg;
        }

        public void Save()
        {
            SaveTo(ConfigPath);
        }

        public void SaveTo(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                var lines = new List<string>
                {
                    "HasCustomPosition=" + HasCustomPosition,
                    "CustomX=" + CustomX,
                    "CustomY=" + CustomY,
                    "BaseSize=" + BaseSize,
                    "AutoHideFullscreen=" + AutoHideFullscreen,
                    "ShowModeBadge=" + ShowModeBadge,
                    "ShowSourceDot=" + ShowSourceDot,
                    "BackgroundColorHex=" + NormalizeHex(BackgroundColorHex),
                    "BackgroundOpacity=" + Math.Max(0, Math.Min(255, BackgroundOpacity))
                };
                File.WriteAllLines(path, lines.ToArray(), Encoding.UTF8);
            }
            catch
            {
                // Ignore persistence failures.
            }
        }
        public static string NormalizeHex(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return "#424242";
            string s = hex.Trim();
            if (!s.StartsWith("#")) s = "#" + s;
            if (s.Length == 7)
            {
                bool ok = true;
                for (int i = 1; i < 7; i++)
                {
                    char c = s[i];
                    bool isHex = (c >= '0' && c <= '9')
                        || (c >= 'a' && c <= 'f')
                        || (c >= 'A' && c <= 'F');
                    if (!isHex) { ok = false; break; }
                }
                if (ok) return s.ToUpperInvariant();
            }
            return "#424242";
        }
    }
}
