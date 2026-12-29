using System;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Text;

namespace DRIT.Drawing
{
    public partial class Graphics
    {
        /// <summary>
        /// Measures text the way WPF's <c>FormattedText</c> does: the width is the sum of the typographic advances of the glyphs, without the padding that
        /// <see cref="MeasureString(string, Text.Font)"/> adds on both sides, and the height is the number of lines times the font's line spacing.
        /// </summary>
        /// <param name="text">The text to measure. Line breaks start new lines.</param>
        /// <param name="font">The font to measure with.</param>
        /// <returns>The size of the text in pixels: the width of the widest line, without the spaces at the end of a line, and the height of all lines. An empty text has no size.</returns>
        /// <remarks>
        /// <see cref="MeasureString(string, Text.Font)"/> keeps the GDI+ result (a little wider, and the height of the cell without the line gap), because code written for
        /// System.Drawing is tuned to it. Layout code that was tuned to <c>FormattedText</c> overflows or wraps differently with it; use this method for that code.
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="font"/> is <see langword="null"/>.</exception>
        public SizeF MeasureText(string text, Text.Font font) => MeasureText(text, font, float.PositiveInfinity);

        /// <summary>
        /// Measures text that wraps at a width the way WPF's <c>FormattedText</c> with <c>MaxTextWidth</c> does (see <see cref="MeasureText(string, Text.Font)"/>).
        /// </summary>
        /// <param name="text">The text to measure. Line breaks start new lines.</param>
        /// <param name="font">The font to measure with.</param>
        /// <param name="maxWidth">The width, in pixels, at which lines wrap at a space; <see cref="float.PositiveInfinity"/> for no wrapping.</param>
        /// <returns>The size of the text in pixels: the width of the widest line and the height of all lines.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="font"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxWidth"/> is not greater than zero.</exception>
        public SizeF MeasureText(string text, Text.Font font, float maxWidth)
        {
            ThrowIfDisposed();
            if (text == null) throw new ArgumentNullException(nameof(text));
            if (font == null) throw new ArgumentNullException(nameof(font));
            if (!(maxWidth > 0f)) throw new ArgumentOutOfRangeException(nameof(maxWidth), "The width must be greater than zero.");

            if (text.Length == 0)
                return SizeF.Empty;

            float lineHeight = font.GetHeight(DpiY);

            float width = float.IsPositiveInfinity(maxWidth) ? float.MaxValue / 2f : maxWidth;
            var lines = TextLayoutEngine.Layout(text, font, new RectangleF(0f, 0f, width, float.MaxValue / 2f), StringFormat.GenericTypographic, DpiX, DpiY);
            if (lines.Count == 0)
                return SizeF.Empty;

            // WPF's Width leaves out the spaces at the end of a line
            float widest = 0f;
            foreach (var line in lines)
            {
                float lineWidth = line.Width;
                if (line.Runs.Count > 0)
                {
                    TextRun last = line.Runs[line.Runs.Count - 1];
                    string trimmed = last.Text.TrimEnd(' ', '\t', '\r', '\n');
                    if (trimmed.Length < last.Text.Length)
                    {
                        float keep = 0f;
                        if (trimmed.Length > 0)
                        {
                            var one = TextLayoutEngine.Layout(trimmed, last.Font, new RectangleF(0f, 0f, float.MaxValue / 2f, float.MaxValue / 2f),
                                new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormat.GenericTypographic.FormatFlags | StringFormatFlags.NoWrap }, DpiX, DpiY);
                            foreach (var l in one) keep = Math.Max(keep, l.Width);
                        }
                        lineWidth = Math.Max(0f, lineWidth - last.Width + keep);
                    }
                }
                if (lineWidth > widest) widest = lineWidth;
            }
            return new SizeF(widest, lines.Count * lineHeight);
        }
    }
}
