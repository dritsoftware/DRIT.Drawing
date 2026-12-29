using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Text;

namespace DRIT.Drawing
{
    public partial class Graphics
    {
        /// <summary>
        /// Fills the outlines of a <see cref="GlyphRun"/> with a brush: the glyphs where the run puts them, with no layout of the graphics' own (WPF:
        /// <c>DrawingContext.DrawGlyphRun</c>). The run is in the current world coordinates; the smoothing mode of the graphics applies, and nothing else of
        /// the string format (no hinting, no alignment).
        /// </summary>
        /// <param name="brush">The brush that fills the glyphs.</param>
        /// <param name="glyphRun">The glyphs to draw.</param>
        public void DrawGlyphs(Brush brush, GlyphRun glyphRun)
        {
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            if (glyphRun == null) throw new ArgumentNullException(nameof(glyphRun));
            using (var path = glyphRun.BuildPath())
            {
                _glyphFill = true;
                try { FillPath(brush, path); }
                finally { _glyphFill = false; }
            }
        }
    }
}
