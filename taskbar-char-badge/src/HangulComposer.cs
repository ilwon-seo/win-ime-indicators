using System;
using System.Globalization;

namespace StreamDeckCurrentChar
{
    /// <summary>
    /// Standard Korean 2-beolsik (두벌식) Hangul composition automata.
    /// Tracks only the active composing character (1 grapheme) for Stream Deck display.
    /// </summary>
    public sealed class HangulComposer
    {
        private static readonly char[] ChoCompat =
        {
            'ㄱ', 'ㄲ', 'ㄴ', 'ㄷ', 'ㄸ', 'ㄹ', 'ㅁ', 'ㅂ', 'ㅃ',
            'ㅅ', 'ㅆ', 'ㅇ', 'ㅈ', 'ㅉ', 'ㅊ', 'ㅋ', 'ㅌ', 'ㅍ', 'ㅎ'
        };

        private static readonly char[] JungCompat =
        {
            'ㅏ', 'ㅐ', 'ㅑ', 'ㅒ', 'ㅓ', 'ㅔ', 'ㅕ', 'ㅖ', 'ㅗ', 'ㅘ', 'ㅙ',
            'ㅚ', 'ㅛ', 'ㅜ', 'ㅝ', 'ㅞ', 'ㅟ', 'ㅠ', 'ㅡ', 'ㅢ', 'ㅣ'
        };

        // Maps jongseong index (0..27) to choseong index (-1 if cannot be a choseong).
        private static readonly int[] JongToCho =
        {
            -1,  0,  1, -1,  2, -1, -1,  3,  5, -1, -1, -1, -1, -1,
            -1, -1,  6,  7, -1,  9, 10, 11, 12, 14, 15, 16, 17, 18
        };

        // Maps choseong index (0..18) to jongseong index (-1 if cannot be a jongseong: ㄸ, ㅃ, ㅉ).
        private static readonly int[] ChoToJong =
        {
             1,  2,  4,  7, -1,  8, 16, 17, -1, 19, 20, 21, 22, -1,
            23, 24, 25, 26, 27
        };

        private int _cho = -1;
        private int _jung = -1;
        private int _jong = 0;

        public bool IsComposing
        {
            get { return _cho >= 0 || _jung >= 0; }
        }

        public string CurrentText
        {
            get
            {
                if (_cho >= 0 && _jung >= 0)
                {
                    int code = 0xAC00 + (_cho * 21 + _jung) * 28 + _jong;
                    return ((char)code).ToString();
                }
                if (_cho >= 0)
                {
                    return ChoCompat[_cho].ToString();
                }
                if (_jung >= 0)
                {
                    return JungCompat[_jung].ToString();
                }
                return string.Empty;
            }
        }

        public void Reset()
        {
            _cho = -1;
            _jung = -1;
            _jong = 0;
        }

        /// <summary>
        /// Processes a US-QWERTY letter ('a'-'z' or 'A'-'Z') according to standard 2-beolsik mapping.
        /// Returns true if the key was handled as a Hangul jamo; false otherwise.
        /// </summary>
        public bool ProcessAsciiKey(char key)
        {
            int choIdx;
            if (TryMapConsonant(key, out choIdx))
            {
                ProcessConsonant(choIdx);
                return true;
            }

            int jungIdx;
            if (TryMapVowel(key, out jungIdx))
            {
                ProcessVowel(jungIdx);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Steps back one jamo inside the currently composing syllable.
        /// Returns true if backspace was consumed by the composing buffer; false if buffer was empty.
        /// </summary>
        public bool Backspace()
        {
            if (!IsComposing)
            {
                return false;
            }

            if (_jong > 0)
            {
                int leftJong;
                int rightCho;
                if (TrySplitCompoundJong(_jong, out leftJong, out rightCho))
                {
                    _jong = leftJong;
                }
                else
                {
                    _jong = 0;
                }
                return true;
            }

            if (_jung >= 0)
            {
                int leftJung;
                int rightJung;
                if (TrySplitCompoundJung(_jung, out leftJung, out rightJung))
                {
                    _jung = leftJung;
                }
                else
                {
                    _jung = -1;
                }
                return true;
            }

            _cho = -1;
            return true;
        }

        private void ProcessConsonant(int choIdx)
        {
            if (_cho >= 0 && _jung >= 0)
            {
                int jongCandidate = ChoToJong[choIdx];
                if (_jong == 0)
                {
                    if (jongCandidate > 0)
                    {
                        _jong = jongCandidate;
                        return;
                    }
                }
                else
                {
                    int combinedJong;
                    if (jongCandidate > 0 && TryCombineJong(_jong, jongCandidate, out combinedJong))
                    {
                        _jong = combinedJong;
                        return;
                    }
                }
            }

            // Cannot combine with current buffer: commit previous and start new consonant.
            _cho = choIdx;
            _jung = -1;
            _jong = 0;
        }

        private void ProcessVowel(int jungIdx)
        {
            // Standalone consonant -> attach vowel
            if (_cho >= 0 && _jung < 0)
            {
                _jung = jungIdx;
                _jong = 0;
                return;
            }

            // Syllable without final consonant -> try compound vowel
            if (_cho >= 0 && _jung >= 0 && _jong == 0)
            {
                int combinedJung;
                if (TryCombineJung(_jung, jungIdx, out combinedJung))
                {
                    _jung = combinedJung;
                    return;
                }

                // Commit current syllable and start standalone vowel
                _cho = -1;
                _jung = jungIdx;
                _jong = 0;
                return;
            }

            // Syllable with final consonant -> split final consonant to become next syllable's choseong
            if (_cho >= 0 && _jung >= 0 && _jong > 0)
            {
                int leftJong;
                int rightCho;
                if (TrySplitCompoundJong(_jong, out leftJong, out rightCho))
                {
                    _cho = rightCho;
                    _jung = jungIdx;
                    _jong = 0;
                }
                else
                {
                    int movedCho = JongToCho[_jong];
                    if (movedCho >= 0)
                    {
                        _cho = movedCho;
                        _jung = jungIdx;
                        _jong = 0;
                    }
                    else
                    {
                        _cho = -1;
                        _jung = jungIdx;
                        _jong = 0;
                    }
                }
                return;
            }

            // Standalone vowel -> try compound vowel
            if (_cho < 0 && _jung >= 0)
            {
                int combinedStandalone;
                if (TryCombineJung(_jung, jungIdx, out combinedStandalone))
                {
                    _jung = combinedStandalone;
                    return;
                }
            }

            _cho = -1;
            _jung = jungIdx;
            _jong = 0;
        }

        private static bool TryMapConsonant(char key, out int choIdx)
        {
            switch (key)
            {
                case 'r': choIdx = 0; return true;  // ㄱ
                case 'R': choIdx = 1; return true;  // ㄲ
                case 's':
                case 'S': choIdx = 2; return true;  // ㄴ
                case 'e': choIdx = 3; return true;  // ㄷ
                case 'E': choIdx = 4; return true;  // ㄸ
                case 'f':
                case 'F': choIdx = 5; return true;  // ㄹ
                case 'a':
                case 'A': choIdx = 6; return true;  // ㅁ
                case 'q': choIdx = 7; return true;  // ㅂ
                case 'Q': choIdx = 8; return true;  // ㅃ
                case 't': choIdx = 9; return true;  // ㅅ
                case 'T': choIdx = 10; return true; // ㅆ
                case 'd':
                case 'D': choIdx = 11; return true; // ㅇ
                case 'w': choIdx = 12; return true; // ㅈ
                case 'W': choIdx = 13; return true; // ㅉ
                case 'c':
                case 'C': choIdx = 14; return true; // ㅊ
                case 'z':
                case 'Z': choIdx = 15; return true; // ㅋ
                case 'x':
                case 'X': choIdx = 16; return true; // ㅌ
                case 'v':
                case 'V': choIdx = 17; return true; // ㅍ
                case 'g':
                case 'G': choIdx = 18; return true; // ㅎ
                default:
                    choIdx = -1;
                    return false;
            }
        }

        private static bool TryMapVowel(char key, out int jungIdx)
        {
            switch (key)
            {
                case 'k':
                case 'K': jungIdx = 0; return true;  // ㅏ
                case 'o': jungIdx = 1; return true;  // ㅐ
                case 'i':
                case 'I': jungIdx = 2; return true;  // ㅑ
                case 'O': jungIdx = 3; return true;  // ㅒ
                case 'j':
                case 'J': jungIdx = 4; return true;  // ㅓ
                case 'p': jungIdx = 5; return true;  // ㅔ
                case 'u':
                case 'U': jungIdx = 6; return true;  // ㅕ
                case 'P': jungIdx = 7; return true;  // ㅖ
                case 'h':
                case 'H': jungIdx = 8; return true;  // ㅗ
                case 'y':
                case 'Y': jungIdx = 12; return true; // ㅛ
                case 'n':
                case 'N': jungIdx = 13; return true; // ㅜ
                case 'b':
                case 'B': jungIdx = 17; return true; // ㅠ
                case 'm':
                case 'M': jungIdx = 18; return true; // ㅡ
                case 'l':
                case 'L': jungIdx = 20; return true; // ㅣ
                default:
                    jungIdx = -1;
                    return false;
            }
        }

        private static bool TryCombineJung(int first, int second, out int combined)
        {
            if (first == 8 && second == 0) { combined = 9; return true; }   // ㅗ+ㅏ=ㅘ
            if (first == 8 && second == 1) { combined = 10; return true; }  // ㅗ+ㅐ=ㅙ
            if (first == 8 && second == 20) { combined = 11; return true; } // ㅗ+ㅣ=ㅚ
            if (first == 13 && second == 4) { combined = 14; return true; } // ㅜ+ㅓ=ㅝ
            if (first == 13 && second == 5) { combined = 15; return true; } // ㅜ+ㅔ=ㅞ
            if (first == 13 && second == 20) { combined = 16; return true; }// ㅜ+ㅣ=ㅟ
            if (first == 18 && second == 20) { combined = 19; return true; }// ㅡ+ㅣ=ㅢ
            combined = -1;
            return false;
        }

        private static bool TrySplitCompoundJung(int jung, out int left, out int right)
        {
            switch (jung)
            {
                case 9: left = 8; right = 0; return true;   // ㅘ
                case 10: left = 8; right = 1; return true;  // ㅙ
                case 11: left = 8; right = 20; return true; // ㅚ
                case 14: left = 13; right = 4; return true; // ㅝ
                case 15: left = 13; right = 5; return true; // ㅞ
                case 16: left = 13; right = 20; return true;// ㅟ
                case 19: left = 18; right = 20; return true;// ㅢ
                default: left = -1; right = -1; return false;
            }
        }

        private static bool TryCombineJong(int first, int second, out int combined)
        {
            if (first == 1 && second == 19) { combined = 3; return true; }  // ㄱ+ㅅ=ㄳ
            if (first == 4 && second == 22) { combined = 5; return true; }  // ㄴ+ㅈ=ㄵ
            if (first == 4 && second == 27) { combined = 6; return true; }  // ㄴ+ㅎ=ㄶ
            if (first == 8 && second == 1) { combined = 9; return true; }   // ㄹ+ㄱ=ㄺ
            if (first == 8 && second == 16) { combined = 10; return true; } // ㄹ+ㅁ=ㄻ
            if (first == 8 && second == 17) { combined = 11; return true; } // ㄹ+ㅂ=ㄼ
            if (first == 8 && second == 19) { combined = 12; return true; } // ㄹ+ㅅ=ㄽ
            if (first == 8 && second == 25) { combined = 13; return true; } // ㄹ+ㅌ=ㄾ
            if (first == 8 && second == 26) { combined = 14; return true; } // ㄹ+ㅍ=ㄿ
            if (first == 8 && second == 27) { combined = 15; return true; } // ㄹ+ㅎ=ㅀ
            if (first == 17 && second == 19) { combined = 18; return true; }// ㅂ+ㅅ=ㅄ
            combined = 0;
            return false;
        }

        private static bool TrySplitCompoundJong(int jong, out int leftJong, out int rightCho)
        {
            switch (jong)
            {
                case 3: leftJong = 1; rightCho = 9; return true;   // ㄳ -> ㄱ, ㅅ
                case 5: leftJong = 4; rightCho = 12; return true;  // ㄵ -> ㄴ, ㅈ
                case 6: leftJong = 4; rightCho = 18; return true;  // ㄶ -> ㄴ, ㅎ
                case 9: leftJong = 8; rightCho = 0; return true;   // ㄺ -> ㄹ, ㄱ
                case 10: leftJong = 8; rightCho = 6; return true;  // ㄻ -> ㄹ, ㅁ
                case 11: leftJong = 8; rightCho = 7; return true;  // ㄼ -> ㄹ, ㅂ
                case 12: leftJong = 8; rightCho = 9; return true;  // ㄽ -> ㄹ, ㅅ
                case 13: leftJong = 8; rightCho = 16; return true; // ㄾ -> ㄹ, ㅌ
                case 14: leftJong = 8; rightCho = 17; return true; // ㄿ -> ㄹ, ㅍ
                case 15: leftJong = 8; rightCho = 18; return true; // ㅀ -> ㄹ, ㅎ
                case 18: leftJong = 17; rightCho = 9; return true; // ㅄ -> ㅂ, ㅅ
                default: leftJong = 0; rightCho = -1; return false;
            }
        }

        /// <summary>
        /// Returns the last text element (grapheme cluster), safely handling Hangul and emoji surrogate pairs.
        /// </summary>
        public static string GetLastGrapheme(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            TextElementEnumerator enumerator = StringInfo.GetTextElementEnumerator(text);
            string last = string.Empty;
            while (enumerator.MoveNext())
            {
                last = enumerator.GetTextElement();
            }
            return last;
        }

        public static bool IsHangulChar(string grapheme)
        {
            if (string.IsNullOrEmpty(grapheme) || grapheme.Length != 1)
            {
                return false;
            }
            char c = grapheme[0];
            return (c >= '\uAC00' && c <= '\uD7A3') // Hangul Syllables
                || (c >= '\u3130' && c <= '\u318F') // Hangul Compatibility Jamo
                || (c >= '\u1100' && c <= '\u11FF'); // Hangul Jamo
        }

        public static bool IsWideChar(string grapheme)
        {
            if (string.IsNullOrEmpty(grapheme))
            {
                return false;
            }
            if (grapheme.Length > 1)
            {
                // Emoji / surrogate pair
                return true;
            }
            char c = grapheme[0];
            return IsHangulChar(grapheme)
                || (c >= '\u2E80' && c <= '\u9FFF') // CJK
                || (c >= '\uF900' && c <= '\uFAFF')
                || (c >= '\uFF00' && c <= '\uFFEF'); // Fullwidth forms
        }
    }
}
