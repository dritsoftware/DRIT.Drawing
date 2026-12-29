using System;
using System.Collections.Generic;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Vector.Commands
{
    /// <summary>
    /// Draws a string with the specified font, brush, layout rectangle, and format.
    /// </summary>
    public sealed class DrawStringCommand : DrawingCommand
    {
        /// <summary>
        /// Gets the text to draw.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Gets the font.
        /// </summary>
        public Text.Font Font { get; }

        /// <summary>
        /// Gets the brush.
        /// </summary>
        public Brush Brush { get; }

        /// <summary>
        /// Gets the layout rectangle.
        /// </summary>
        public RectangleF LayoutRect { get; }

        /// <summary>
        /// Gets the string format, or null.
        /// </summary>
        public StringFormat? Format { get; }

        /// <summary>
        /// Gets the advance of every character, or null when the string is laid out by the font: the distance, in the units of the layout rectangle, from the origin of the character to the origin of the next
        /// (the <c>dx</c> array of a text record). The first character starts at the left of <see cref="LayoutRect"/> and the line at its top, without wrapping or alignment.
        /// </summary>
        /// <remarks>Experimental: the surface may change before it is declared stable.</remarks>
        public IReadOnlyList<float>? Advances { get; }

        /// <summary>
        /// Initializes a new <see cref="DrawStringCommand"/>, cloning the font, brush, and format.
        /// </summary>
        public DrawStringCommand(string text, Text.Font font, Brush brush,
                                 RectangleF layoutRect, StringFormat? format)
            : this(text, font, brush, layoutRect, format, null)
        {
        }

        /// <summary>
        /// Initializes a new <see cref="DrawStringCommand"/> whose characters advance by the given distances, cloning the font, brush, and format.
        /// </summary>
        /// <remarks>Experimental: the surface may change before it is declared stable.</remarks>
        /// <exception cref="ArgumentException"><paramref name="advances"/> is not null and has not one entry for every character of <paramref name="text"/>.</exception>
        public DrawStringCommand(string text, Text.Font font, Brush brush,
                                 RectangleF layoutRect, StringFormat? format, IReadOnlyList<float>? advances)
        {
            if (advances != null && advances.Count != text.Length)
                throw new ArgumentException("The advances need one entry for every character of the text.", nameof(advances));
            Text      = text;
            Font      = font.Clone();
            Brush     = brush.Clone();
            LayoutRect = layoutRect;
            Format    = format?.Clone();
            Advances  = advances == null ? null : Array.AsReadOnly(CopyOf(advances));
        }

        private static float[] CopyOf(IReadOnlyList<float> advances)
        {
            var copy = new float[advances.Count];
            for (int i = 0; i < copy.Length; i++) copy[i] = advances[i];
            return copy;
        }

        /// <inheritdoc/>
        internal override void Replay(IDrawingContext ctx)
        {
            if (Advances == null) ctx.DrawString(Text, Font, Brush, LayoutRect, Format);
            else ctx.DrawString(Text, Font, Brush, LayoutRect, Format, Advances);
        }

        /// <inheritdoc/>
        public override DrawingCommand Clone()
            => new DrawStringCommand(Text, Font, Brush, LayoutRect, Format, Advances);
    }
}