using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace OpenNest.IO
{
    /// <summary>
    /// Reads a drawing's texts as they look in CAD: the formatting codes stored with them are
    /// followed or left out, and lines are separated by '\n'. A code that is not known is kept,
    /// so nothing written on the drawing is lost.
    /// </summary>
    public static class DrawingText
    {
        private const char Diameter = '\u00D8';

        /// <summary>A single-line TEXT, which has few codes: a backslash is itself.</summary>
        public static string FromText(string raw)
        {
            var reader = new Reader(raw);
            while (!reader.AtEnd)
            {
                if (!reader.TakePercentCode() && !reader.TakeUnicodeCode())
                    reader.TakeCharacter();
            }

            return reader.Result;
        }

        /// <summary>An MTEXT, whose backslash codes and braces format parts of it.</summary>
        public static string FromMText(string raw)
        {
            var reader = new Reader(raw);
            while (!reader.AtEnd)
            {
                if (!reader.TakePercentCode()
                    && !reader.TakeUnicodeCode()
                    && !reader.TakeBrace()
                    && !reader.TakeBackslashCode())
                    reader.TakeCharacter();
            }

            return reader.Result;
        }

        private sealed class Reader(string raw)
        {
            private readonly string raw = raw ?? string.Empty;
            private readonly StringBuilder text = new();

            // A brace keeps a font change to itself.
            private readonly Stack<bool> outerFonts = new();
            private bool isSymbolFont;
            private int at;

            public bool AtEnd => at >= raw.Length;

            public string Result =>
                string.Join('\n', text.ToString().Split('\n').Select(line => line.TrimEnd()))
                    .Trim(' ');

            public void TakeCharacter()
            {
                var character = raw[at++];
                text.Append(isSymbolFont ? Symbol(character) : Usual(character));
            }

            // %%c, %%d and %%p are symbols, %%u, %%o and %%k switch lines on and off, and %% with
            // three digits is a character by its number.
            public bool TakePercentCode()
            {
                if (!Follows("%%") || at + 2 >= raw.Length)
                    return false;

                switch (char.ToLowerInvariant(raw[at + 2]))
                {
                    case 'c':
                        return Take(3, Diameter);
                    case 'd':
                        return Take(3, '\u00B0');
                    case 'p':
                        return Take(3, '\u00B1');
                    case '%':
                        return Take(3, '%');
                    case 'u' or 'o' or 'k':
                        return Take(3);
                    default:
                        return TakeNumberedCharacter();
                }
            }

            // CAD's own fonts have their symbols right after the ASCII characters.
            private bool TakeNumberedCharacter()
            {
                if (at + 5 > raw.Length || !raw.AsDigits(at + 2, 3, out var number))
                    return false;

                return number switch
                {
                    127 => Take(5, '\u00B0'),
                    128 => Take(5, '\u00B1'),
                    129 => Take(5, Diameter),
                    >= ' ' and < 127 => Take(5, (char)number),
                    _ => false,
                };
            }

            // \U+2205 is a character by its Unicode number.
            public bool TakeUnicodeCode()
            {
                if (!Follows(@"\U+")
                    || at + 7 > raw.Length
                    || !int.TryParse(
                        raw.AsSpan(at + 3, 4),
                        NumberStyles.AllowHexSpecifier,
                        CultureInfo.InvariantCulture,
                        out var number))
                    return false;

                return Take(7, Usual((char)number));
            }

            public bool TakeBrace()
            {
                if (raw[at] == '{')
                    outerFonts.Push(isSymbolFont);
                else if (raw[at] != '}')
                    return false;
                else if (outerFonts.TryPop(out var outer))
                    isSymbolFont = outer;
                return Take(1);
            }

            public bool TakeBackslashCode()
            {
                if (raw[at] != '\\' || at + 1 >= raw.Length)
                    return false;

                switch (raw[at + 1])
                {
                    case '\\' or '{' or '}':
                        return Take(2, raw[at + 1]);
                    case 'P' or 'N' or 'X':
                        return Take(2, '\n');
                    case '~':
                        return Take(2, ' ');
                    case 'L' or 'l' or 'O' or 'o' or 'K' or 'k':
                        return Take(2);
                    case 'S':
                        return TakeStack();
                    case 'f' or 'F':
                        return TakeFont();
                    case 'A' or 'C' or 'c' or 'H' or 'Q' or 'T' or 'W' or 'p':
                        return TakeSetting(out _);
                    default:
                        return false;
                }
            }

            private bool TakeFont()
            {
                if (!TakeSetting(out var font))
                    return false;

                isSymbolFont = font.Contains("gdt", StringComparison.OrdinalIgnoreCase);
                return true;
            }

            // A code with a value, up to its semicolon; without one it is not a code.
            private bool TakeSetting(out string value)
            {
                var end = raw.IndexOf(';', at);
                value = end < 0 ? null : raw[(at + 2)..end];
                if (value == null || value.IndexOfAny(['\\', '{', '}']) >= 0)
                    return false;

                at = end + 1;
                return true;
            }

            // Two numbers over each other: a fraction (5/8 or 5#8), or a tolerance (+.01^-.02).
            private bool TakeStack()
            {
                var content = new StringBuilder();
                var isTolerance = false;
                for (var i = at + 2; i < raw.Length; i++)
                {
                    switch (raw[i])
                    {
                        case ';':
                            at = i + 1;
                            AppendStack(content.ToString().Trim(), isTolerance);
                            return true;
                        case '\\' when i + 1 < raw.Length:
                            content.Append(raw[++i]);
                            break;
                        case '^':
                            isTolerance = true;
                            content.Append(' ');
                            break;
                        case '#':
                            content.Append('/');
                            break;
                        default:
                            content.Append(raw[i]);
                            break;
                    }
                }

                return false;
            }

            // 11 and 5/8 must not read as 115/8.
            private void AppendStack(string stack, bool isTolerance)
            {
                var last = text.Length > 0 ? text[^1] : ' ';
                if (char.IsDigit(last) || (isTolerance && !char.IsWhiteSpace(last)))
                    text.Append(' ');
                text.Append(stack);
            }

            private bool Follows(string code) =>
                string.CompareOrdinal(raw, at, code, 0, code.Length) == 0;

            private bool Take(int length, char? shown = null)
            {
                at += length;
                text.Append(shown);
                return true;
            }
        }

        // The fonts for geometric symbols draw these characters as something else.
        private static char Symbol(char character) =>
            character switch
            {
                'n' => Diameter,
                '~' => '\u00B0',
                _ => character,
            };

        // The empty set and the diameter sign stand for the same mark; few fonts have them.
        private static char Usual(char character) =>
            character is '\u2205' or '\u2300' ? Diameter : character;

        private static bool AsDigits(this string text, int start, int length, out int number) =>
            int.TryParse(
                text.AsSpan(start, length),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out number);
    }
}
