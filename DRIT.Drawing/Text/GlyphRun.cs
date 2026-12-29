using System;
using System.Collections.Generic;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Font.Core;
using DRIT.Drawing.Font.Glyphs;
using DRIT.Drawing.Font.Rendering;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Text
{
    /// <summary>
    /// Glyphs of one font, picked by glyph index and each placed by an advance and an offset, for code that does its own text layout (a document or
    /// PDF-like renderer, a shaping engine): <c>Graphics.DrawGlyphs</c> draws them without any layout of its own. The model is that of WPF's
    /// <c>GlyphRun</c>: the glyph indices are those of the font file, the advances are the distance from one glyph origin to the next, in the same units as
    /// the em size, and a positive vertical offset moves a glyph <b>up</b>.
    /// </summary>
    public sealed class GlyphRun
    {
        private readonly ushort[] _glyphs;
        private readonly float[] _advances;
        private readonly PointF[] _offsets;

        /// <summary>Creates a glyph run.</summary>
        /// <param name="font">The font whose face supplies the outlines (its family and style; its size is not used).</param>
        /// <param name="emSize">The size of the em square in the units of the drawing surface: a glyph is scaled so that the em square has this size.</param>
        /// <param name="glyphIndices">The glyph indices in the font file; at least one.</param>
        /// <param name="baselineOrigin">Where the origin of the first glyph is, on the baseline.</param>
        /// <param name="advanceWidths">The advance after each glyph, in the units of <paramref name="emSize"/>, or <c>null</c> for the advances the font gives (no kerning).</param>
        /// <param name="glyphOffsets">Offsets of each glyph from its place, (right, up), or <c>null</c> for none.</param>
        public GlyphRun(Font font, float emSize, IReadOnlyList<ushort> glyphIndices, PointF baselineOrigin,
            IReadOnlyList<float>? advanceWidths = null, IReadOnlyList<PointF>? glyphOffsets = null)
        {
            Font = font ?? throw new ArgumentNullException(nameof(font));
            if (!(emSize > 0f) || float.IsInfinity(emSize)) throw new ArgumentOutOfRangeException(nameof(emSize));
            if (glyphIndices == null) throw new ArgumentNullException(nameof(glyphIndices));
            if (glyphIndices.Count == 0) throw new ArgumentException("A glyph run needs at least one glyph.", nameof(glyphIndices));
            if (advanceWidths != null && advanceWidths.Count != glyphIndices.Count)
                throw new ArgumentException("There must be one advance width per glyph.", nameof(advanceWidths));
            if (glyphOffsets != null && glyphOffsets.Count != glyphIndices.Count)
                throw new ArgumentException("There must be one offset per glyph.", nameof(glyphOffsets));

            EmSize = emSize;
            BaselineOrigin = baselineOrigin;
            _glyphs = new ushort[glyphIndices.Count];
            for (int i = 0; i < _glyphs.Length; i++) _glyphs[i] = glyphIndices[i];

            _advances = new float[_glyphs.Length];
            if (advanceWidths != null)
            {
                for (int i = 0; i < _advances.Length; i++) _advances[i] = advanceWidths[i];
            }
            else
            {
                float scale = EmScale(font, emSize, out IFont? face);
                for (int i = 0; i < _advances.Length; i++)
                    _advances[i] = face == null ? emSize * 0.5f : (float)(face.Metrics.GetGlyphWidth(new GlyphUInt32Id(_glyphs[i])) * scale);
            }

            _offsets = new PointF[_glyphs.Length];
            if (glyphOffsets != null)
                for (int i = 0; i < _offsets.Length; i++) _offsets[i] = glyphOffsets[i];
        }

        /// <summary>
        /// The glyphs of a string, one per character (one per code point for a surrogate pair; a character the font does not have gets glyph 0), with the
        /// advances of the font and no kerning, ligatures or reordering: this is a character map, not text layout.
        /// </summary>
        /// <param name="text">The text; not empty.</param>
        /// <param name="font">The font face to use.</param>
        /// <param name="emSize">The em size in drawing units.</param>
        /// <param name="baselineOrigin">Where the first glyph starts, on the baseline.</param>
        /// <returns>The glyph run.</returns>
        public static GlyphRun FromText(string text, Font font, float emSize, PointF baselineOrigin)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            if (font == null) throw new ArgumentNullException(nameof(font));
            if (text.Length == 0) throw new ArgumentException("The text is empty.", nameof(text));

            IFont? face = font.FontFamily.GetFontFace(font.Style);
            var glyphs = new List<ushort>(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                uint codePoint = text[i];
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    codePoint = (uint)char.ConvertToUtf32(text[i], text[i + 1]);
                    i++;
                }
                GlyphId? id = face?.Encoding.DecodeToGid(codePoint);
                glyphs.Add(id is GlyphUInt32Id g && g.Value <= ushort.MaxValue ? (ushort)g.Value : (ushort)0);
            }
            return new GlyphRun(font, emSize, glyphs, baselineOrigin);
        }

        /// <summary>The font whose face supplies the outlines.</summary>
        public Font Font { get; }

        /// <summary>The size of the em square in drawing units.</summary>
        public float EmSize { get; }

        /// <summary>Where the origin of the first glyph is, on the baseline.</summary>
        public PointF BaselineOrigin { get; }

        /// <summary>A copy of the glyph indices.</summary>
        public ushort[] GlyphIndices => (ushort[])_glyphs.Clone();

        /// <summary>A copy of the advance widths, in the units of <see cref="EmSize"/>.</summary>
        public float[] AdvanceWidths => (float[])_advances.Clone();

        /// <summary>A copy of the glyph offsets: x to the right, y <b>up</b>.</summary>
        public PointF[] GlyphOffsets => (PointF[])_offsets.Clone();

        /// <summary>The sum of the advances: how far the baseline origin moves.</summary>
        public float Width
        {
            get
            {
                float sum = 0;
                foreach (float a in _advances) sum += a;
                return sum;
            }
        }

        /// <summary>The outlines of all glyphs as one path, at <see cref="BaselineOrigin"/>.</summary>
        /// <returns>A new path that the caller disposes.</returns>
        public GraphicsPath BuildPath()
        {
            var result = new GraphicsPath(FillMode.Winding);
            float scale = EmScale(Font, EmSize, out IFont? face);
            if (face == null)
                throw new NotSupportedException("The font has no outlines to draw.");

            var renderer = new GlyphOutlineRenderer(face);
            var rasterizer = new GlyphRasterizer();
            float x = BaselineOrigin.X;
            for (int i = 0; i < _glyphs.Length; i++)
            {
                using (GraphicsPath glyph = rasterizer.RenderGlyph(renderer, new GlyphUInt32Id(_glyphs[i]), scale, x + _offsets[i].X, BaselineOrigin.Y - _offsets[i].Y))
                {
                    if (glyph.PointCount > 0)
                        result.AppendPath(glyph, false);
                }
                x += _advances[i];
            }
            return result;
        }

        /// <summary>
        /// The box around the ink of all glyphs, <b>relative to <see cref="BaselineOrigin"/></b> (as in WPF, so the y of the top is negative).
        /// <see cref="RectangleF.Empty"/> when no glyph has an outline.
        /// </summary>
        /// <returns>The tight bounds.</returns>
        public RectangleF ComputeInkBounds()
        {
            using (GraphicsPath path = BuildPath())
            {
                if (path.PointCount == 0) return RectangleF.Empty;
                RectangleF box = path.GetTightBounds();
                return new RectangleF(box.X - BaselineOrigin.X, box.Y - BaselineOrigin.Y, box.Width, box.Height);
            }
        }

        private static float EmScale(Font font, float emSize, out IFont? face)
        {
            face = font.FontFamily.GetFontFace(font.Style);
            var metrics = font.FontFamily.GetMetricsData(font.Style);
            return metrics.UnitsPerEm > 0 ? (float)(emSize / metrics.UnitsPerEm) : 1f;
        }
    }
}
