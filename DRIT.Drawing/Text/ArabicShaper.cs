using System.Collections.Generic;
using System.Text;

namespace DRIT.Drawing.Text
{
    /// <summary>
    /// Joins Arabic letters into their initial, medial and final forms by substituting the characters of the Arabic Presentation Forms blocks, and ligates lam with alef.
    /// It is the part of shaping that matters for reading Arabic and Persian; marks are not positioned and other scripts are not shaped.
    /// </summary>
    internal static class ArabicShaper
    {
        private const char ZeroWidthSpace = '\u200B';
        private const char ZeroWidthNonJoiner = '\u200C';
        private const char ZeroWidthJoiner = '\u200D';

        // isolated, final, initial, medial; 0 for forms a letter does not have (right-joining letters have no initial and medial form)
        private static readonly Dictionary<char, char[]> Forms = Build();

        private static Dictionary<char, char[]> Build()
        {
            var d = new Dictionary<char, char[]>();
            void Dual(char c, int isolated) => d[c] = new[] { (char)isolated, (char)(isolated + 1), (char)(isolated + 2), (char)(isolated + 3) };
            void Right(char c, int isolated) => d[c] = new[] { (char)isolated, (char)(isolated + 1), '\0', '\0' };

            d['\u0621'] = new[] { '\uFE80', '\0', '\0', '\0' };
            Right('\u0622', 0xFE81); Right('\u0623', 0xFE83); Right('\u0624', 0xFE85); Right('\u0625', 0xFE87);
            Dual('\u0626', 0xFE89); Right('\u0627', 0xFE8D); Dual('\u0628', 0xFE8F); Right('\u0629', 0xFE93);
            Dual('\u062A', 0xFE95); Dual('\u062B', 0xFE99); Dual('\u062C', 0xFE9D); Dual('\u062D', 0xFEA1); Dual('\u062E', 0xFEA5);
            Right('\u062F', 0xFEA9); Right('\u0630', 0xFEAB); Right('\u0631', 0xFEAD); Right('\u0632', 0xFEAF);
            Dual('\u0633', 0xFEB1); Dual('\u0634', 0xFEB5); Dual('\u0635', 0xFEB9); Dual('\u0636', 0xFEBD);
            Dual('\u0637', 0xFEC1); Dual('\u0638', 0xFEC5); Dual('\u0639', 0xFEC9); Dual('\u063A', 0xFECD);
            Dual('\u0641', 0xFED1); Dual('\u0642', 0xFED5); Dual('\u0643', 0xFED9); Dual('\u0644', 0xFEDD);
            Dual('\u0645', 0xFEE1); Dual('\u0646', 0xFEE5); Dual('\u0647', 0xFEE9); Right('\u0648', 0xFEED);
            Right('\u0649', 0xFEEF); Dual('\u064A', 0xFEF1);

            // Persian and Urdu letters from Presentation Forms-A
            Dual('\u067E', 0xFB56); Dual('\u0686', 0xFB7A); Right('\u0698', 0xFB8A);
            Dual('\u06A9', 0xFB8E); Dual('\u06AF', 0xFB92); Dual('\u06CC', 0xFBFC);
            return d;
        }

        /// <summary>True when the text has a letter this shaper joins.</summary>
        internal static bool NeedsShaping(string text, int start, int length)
        {
            for (int i = start; i < start + length; i++)
                if (text[i] >= '\u0621' && text[i] <= '\u06D3')
                    return true;
            return false;
        }

        /// <summary>The characters of the run, with joined forms substituted. The result is as long as the run: the alef of a lam-alef ligature becomes a zero-width space.</summary>
        /// <param name="text">The whole string, for the letters either side of the run.</param>
        /// <param name="start">Start of the run in the string.</param>
        /// <param name="length">Length of the run.</param>
        /// <param name="hasGlyph">Whether the run's font has a glyph for a character.</param>
        internal static string Shape(string text, int start, int length, System.Func<char, bool> hasGlyph)
        {
            if (!NeedsShaping(text, start, length))
                return text.Substring(start, length);

            var sb = new StringBuilder(length);
            for (int i = start; i < start + length; i++)
            {
                char c = text[i];
                if (!Forms.TryGetValue(c, out char[]? forms))
                {
                    sb.Append(c);
                    continue;
                }

                bool joinsPrevious = JoinsToNext(text, PreviousBase(text, i));
                bool joinsNext = i + 1 < text.Length && CanJoinFromPrevious(text, NextBase(text, i));
                bool dual = forms[2] != '\0';

                // lam followed directly by an alef is one ligature
                if (c == '\u0644' && i + 1 < start + length)
                {
                    char alef = text[i + 1];
                    int ligature = alef switch { '\u0622' => 0xFEF5, '\u0623' => 0xFEF7, '\u0625' => 0xFEF9, '\u0627' => 0xFEFB, _ => 0 };
                    if (ligature != 0)
                    {
                        char form = (char)(joinsPrevious ? ligature + 1 : ligature);
                        if (hasGlyph(form))
                        {
                            sb.Append(form);
                            sb.Append(ZeroWidthSpace);
                            i++;
                            continue;
                        }
                    }
                }

                char chosen;
                if (dual)
                    chosen = joinsPrevious && joinsNext ? forms[3] : joinsPrevious ? forms[1] : joinsNext ? forms[2] : forms[0];
                else
                    chosen = joinsPrevious ? forms[1] : forms[0];

                sb.Append(chosen != '\0' && hasGlyph(chosen) ? chosen : c);
            }

            return sb.ToString();
        }

        private static bool IsTransparent(char c)
            => (c >= '\u064B' && c <= '\u065F') || c == '\u0670' || (c >= '\u06D6' && c <= '\u06DC') || (c >= '\u06DF' && c <= '\u06E4') || c == '\u06E7' || c == '\u06E8' || (c >= '\u06EA' && c <= '\u06ED');

        private static int PreviousBase(string text, int index)
        {
            int j = index - 1;
            while (j >= 0 && IsTransparent(text[j])) j--;
            return j;
        }

        private static int NextBase(string text, int index)
        {
            int j = index + 1;
            while (j < text.Length && IsTransparent(text[j])) j++;
            return j;
        }

        /// <summary>The character at the index can join the letter that follows it.</summary>
        private static bool JoinsToNext(string text, int index)
        {
            if (index < 0 || index >= text.Length) return false;
            char c = text[index];
            if (c == '\u0640' || c == ZeroWidthJoiner) return true;
            return Forms.TryGetValue(c, out char[]? forms) && forms[2] != '\0';
        }

        /// <summary>The character at the index can join the letter that precedes it.</summary>
        private static bool CanJoinFromPrevious(string text, int index)
        {
            if (index < 0 || index >= text.Length) return false;
            char c = text[index];
            if (c == '\u0640' || c == ZeroWidthJoiner) return true;
            return Forms.TryGetValue(c, out char[]? forms) && forms[1] != '\0';
        }
    }
}
