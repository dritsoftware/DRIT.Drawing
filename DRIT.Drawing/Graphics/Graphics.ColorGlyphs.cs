using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Font.Ttf;
using DRIT.Drawing.Font.Ttf.Tables;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Rendering;

namespace DRIT.Drawing
{
    public partial class Graphics
    {
        // ── Glyph coverage masks ─────────────────────────────────────────────

        // The pixels each glyph of a font covers at a size, made once: text on whole pixels (every hint but plain AntiAlias) then costs a blend per covered
        // pixel instead of a rasterization per glyph.
        private sealed class GlyphMaskCache
        {
            private const int Capacity = 16384;
            private readonly Dictionary<(uint Glyph, int Scale, int Offset), GlyphCoverage?> _masks
                = new Dictionary<(uint, int, int), GlyphCoverage?>();

            internal bool TryGet((uint Glyph, int Scale, int Offset) key, out GlyphCoverage? mask)
            {
                lock (_masks)
                    return _masks.TryGetValue(key, out mask);
            }

            internal void Add((uint Glyph, int Scale, int Offset) key, GlyphCoverage? mask)
            {
                lock (_masks)
                {
                    if (_masks.Count >= Capacity)
                        _masks.Clear();
                    _masks[key] = mask;
                }
            }
        }

        private static readonly ConditionalWeakTable<Font.Core.IFont, GlyphMaskCache> GlyphMasks = new ConditionalWeakTable<Font.Core.IFont, GlyphMaskCache>();

        /// <summary>False for the surfaces that record or capture shapes instead of painting pixels: they need the outline of every glyph.</summary>
        internal virtual bool PaintsPixels => true;

        /// <summary>Turns the cached glyph coverage off, so that every glyph is filled as a path (the tests compare the two).</summary>
        internal bool GlyphMasksDisabled { get; set; }

        // Blends the glyph from its cached coverage with the origin on the whole pixel of (x + shiftX, y + shiftY); false when the glyph has to be filled as a path.
        private bool TryBlitGlyph(Font.Core.IFont face, Font.Rendering.GlyphOutlineRenderer renderer, Text.GlyphRasterizer rasterizer, Font.Glyphs.GlyphId glyph, float emScale,
                                  float x, float y, float shiftX, float shiftY, Color color, bool antiAlias, bool subPixel = false)
        {
            if (!(glyph is Font.Glyphs.GlyphUInt32Id id) || _target == null)
                return false;

            GlyphMaskCache cache = GlyphMasks.GetValue(face, _ => new GlyphMaskCache());

            // the origin on the pixel, or on the sample of the pixel that is nearest to it (the offset in eighths across and quarters down)
            int originX, originY, offsetX = 0, offsetY = 0;
            if (subPixel)
            {
                long sampleX = (long)Math.Floor((x + shiftX) * Rasterizer.SamplesAcross), sampleY = (long)Math.Floor((y + shiftY) * Rasterizer.SamplesDown);
                originX = (int)Math.Floor(sampleX / (double)Rasterizer.SamplesAcross);
                originY = (int)Math.Floor(sampleY / (double)Rasterizer.SamplesDown);
                offsetX = (int)(sampleX - (long)originX * Rasterizer.SamplesAcross);
                offsetY = (int)(sampleY - (long)originY * Rasterizer.SamplesDown);
            }
            else
            {
                originX = (int)Math.Round(x + shiftX);
                originY = (int)Math.Round(y + shiftY);
            }

            var key = (id.Value, BitConverter.ToInt32(BitConverter.GetBytes(emScale), 0), (antiAlias ? 1 : 0) | (offsetX << 1) | (offsetY << 5));
            if (!cache.TryGet(key, out GlyphCoverage? mask))
            {
                using (GraphicsPath outline = rasterizer.RenderGlyph(renderer, glyph, emScale, offsetX / (float)Rasterizer.SamplesAcross, offsetY / (float)Rasterizer.SamplesDown))
                    mask = Rasterizer.BuildGlyphCoverage(outline, antiAlias);
                cache.Add(key, mask);
            }
            if (mask == null)
                return false;

            Rasterizer.BlendGlyphCoverage(_target, mask, originX, originY, color, antiAlias, GetClipRect());
            return true;
        }

        // The pictures of colour glyphs, made once per font and size: a glyph of a bitmap font scaled to the size of the text.
        private sealed class ColorGlyphPicture
        {
            internal Bitmap Image = null!;
            internal float Left;
            internal float Top;
        }

        private sealed class ColorGlyphCache
        {
            private const int Capacity = 512;
            private readonly Dictionary<(uint Glyph, int Ppem, int Size, int Alpha), ColorGlyphPicture?> _pictures
                = new Dictionary<(uint, int, int, int), ColorGlyphPicture?>();

            internal ColorGlyphPicture? GetOrAdd((uint Glyph, int Ppem, int Size, int Alpha) key, Func<ColorGlyphPicture?> make)
            {
                lock (_pictures)
                {
                    if (_pictures.TryGetValue(key, out var found))
                        return found;
                }
                ColorGlyphPicture? made = make();
                lock (_pictures)
                {
                    if (_pictures.Count >= Capacity)
                        _pictures.Clear();
                    _pictures[key] = made;
                }
                return made;
            }
        }

        // The painter of a font with paint graphs (COLR version 1) with the pictures it has made. The painter keeps state, so one picture is made at a time.
        private sealed class PaintGraphFont
        {
            internal ColrPainter Painter = null!;
            internal readonly Dictionary<(uint Glyph, int Size, int FractionX, int FractionY, uint Color), ColorGlyphPicture?> Pictures
                = new Dictionary<(uint, int, int, int, uint), ColorGlyphPicture?>();
            internal int[] Box = null!;
        }

        private static readonly ConditionalWeakTable<TtfFont, PaintGraphFont> PaintGraphFonts = new ConditionalWeakTable<TtfFont, PaintGraphFont>();

        private static readonly ConditionalWeakTable<TtfFont, ColorGlyphCache> ColorGlyphCaches = new ConditionalWeakTable<TtfFont, ColorGlyphCache>();

        private static bool HasColorGlyphs(TtfFont font)
            => font.TtfTables.ColorTable != null || font.TtfTables.CbdtTable != null || font.TtfTables.SbixTable != null;

        /// <summary>Draws a glyph from its paint graph (COLR version 1), the layers with their gradients; false when the font has no graph for the glyph.</summary>
        private bool DrawPaintGraphGlyph(TtfFont font, SolidBrush brush, uint glyph, float emPixels, float x, float y, bool snap)
        {
            TtfColorTable? table = font.TtfTables.ColorTable;
            if (table == null || !table.HasPaintGraphs || !table.TryGetPaint((int)glyph, out _))
                return false;

            PaintGraphFont entry = PaintGraphFonts.GetValue(font, f =>
            {
                var renderer = new Font.Rendering.GlyphOutlineRenderer(f);
                var rasterizer = new Text.GlyphRasterizer();
                var bounds = f.TtfTables.Head.Bounds;
                return new PaintGraphFont
                {
                    Painter = new ColrPainter(table, g => rasterizer.RenderGlyph(renderer, new Font.Glyphs.GlyphUInt32Id((uint)g), 1f, 0f, 0f)),
                    Box = new[] { (int)bounds.XMin, (int)bounds.YMin, (int)bounds.XMax, (int)bounds.YMax }
                };
            });

            double unitsPerEm = font.TtfTables.Head.UnitsPerEm;
            if (unitsPerEm <= 0 || emPixels <= 0f)
                return false;
            double scale = emPixels / unitsPerEm;

            float originX = snap ? (float)Math.Round(x) : x;
            float originY = snap ? (float)Math.Round(y) : y;
            int wholeX = (int)Math.Floor(originX), wholeY = (int)Math.Floor(originY);
            int fractionX = (int)Math.Round((originX - wholeX) * 4f), fractionY = (int)Math.Round((originY - wholeY) * 4f);
            uint color = (uint)brush.Color.ToArgb();
            var key = (glyph, (int)Math.Round(emPixels * 16f), fractionX, fractionY, color);

            ColorGlyphPicture? picture;
            lock (entry)
            {
                if (!entry.Pictures.TryGetValue(key, out picture))
                {
                    if (entry.Pictures.Count >= 512)
                        entry.Pictures.Clear();
                    Bitmap? image = entry.Painter.Paint((int)glyph, scale, fractionX / 4.0, fractionY / 4.0, color | 0xFF000000u, brush.Color.A / 255f,
                                                        entry.Box, out int left, out int top);
                    picture = image == null ? null : new ColorGlyphPicture { Image = image, Left = left, Top = top };
                    entry.Pictures[key] = picture;
                }
            }
            if (picture == null)
                return false;

            float pictureLeft = wholeX + picture.Left;
            float pictureTop = wholeY + picture.Top;
            using var texture = new TextureBrush(picture.Image, WrapMode.Clamp);
            texture.TranslateTransform(pictureLeft, pictureTop);
            using var area = new GraphicsPath();
            area.AddRectangle(new RectangleF(pictureLeft, pictureTop, picture.Image.Width, picture.Image.Height));
            FillTextPath(texture, area);
            return true;
        }

        /// <summary>Draws a glyph in its own colours when the font has them for it (layers, or a bitmap); false when the caller draws the outline.</summary>
        private bool TryDrawColorGlyph(TtfFont font, SolidBrush brush, Font.Rendering.GlyphOutlineRenderer renderer, Text.GlyphRasterizer rasterizer,
                                       Font.Glyphs.GlyphId gid, float emScale, float emPixels, float x, float y, bool snap)
        {
            if (!(gid is Font.Glyphs.GlyphUInt32Id id))
                return false;
            if (DrawPaintGraphGlyph(font, brush, id.Value, emPixels, x, y, snap))
                return true;
            if (font.TtfTables.ColorTable != null && FillColorGlyph(font.TtfTables.ColorTable, brush, renderer, rasterizer, gid, emScale, x, y))
                return true;
            return DrawBitmapGlyph(font, brush, id.Value, emPixels, x, y, snap);
        }

        /// <summary>
        /// Draws a glyph of a colour bitmap font (the "CBDT" fonts such as Noto Color Emoji, the "sbix" fonts such as Apple Color Emoji): the image of
        /// the strike that is nearest to the size of the text, scaled to it. False when the font has no image of the glyph.
        /// </summary>
        private bool DrawBitmapGlyph(TtfFont font, SolidBrush brush, uint glyph, float emPixels, float x, float y, bool snap)
        {
            TtfTables tables = font.TtfTables;
            if (tables.CbdtTable == null && tables.SbixTable == null)
                return false;

            ColorBitmapImage? image = null;
            if (tables.CbdtTable != null)
            {
                int strike = tables.CbdtTable.ChooseStrike(emPixels);
                if (strike >= 0)
                    image = tables.CbdtTable.GetImage((int)glyph, strike);
            }
            if (image == null && tables.SbixTable != null)
            {
                int strike = tables.SbixTable.ChooseStrike(emPixels);
                if (strike >= 0)
                    image = tables.SbixTable.GetImage((int)glyph, strike);
            }
            if (image == null || image.Ppem <= 0 || emPixels <= 0f)
                return false;

            var cache = ColorGlyphCaches.GetOrCreateValue(font);
            var key = (glyph, image.Ppem, (int)Math.Round(emPixels * 16f), brush.Color.A);
            ColorBitmapImage chosen = image;
            ColorGlyphPicture? picture = cache.GetOrAdd(key, () => MakeBitmapGlyphPicture(chosen, emPixels, brush.Color.A));
            if (picture == null)
                return false;

            float left = x + picture.Left;
            float top = y + picture.Top;
            if (snap)
            {
                left = (float)Math.Round(left);
                top = (float)Math.Round(top);
            }

            using var texture = new TextureBrush(picture.Image, WrapMode.Clamp);
            texture.TranslateTransform(left, top);
            using var area = new GraphicsPath();
            area.AddRectangle(new RectangleF(left, top, picture.Image.Width, picture.Image.Height));
            FillTextPath(texture, area);
            return true;
        }

        private static ColorGlyphPicture? MakeBitmapGlyphPicture(ColorBitmapImage image, float emPixels, int alpha)
        {
            try
            {
                using var source = new Bitmap(new MemoryStream(image.Data));
                float scale = emPixels / image.Ppem;
                int width = Math.Max(1, (int)Math.Round(source.Width * scale));
                int height = Math.Max(1, (int)Math.Round(source.Height * scale));

                var scaled = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                using (var g = FromImage(scaled))
                using (var attributes = new ImageAttributes())
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    if (alpha < 255)
                    {
                        var matrix = new ColorMatrix { Matrix33 = alpha / 255f };
                        attributes.SetColorMatrix(matrix);
                    }
                    g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
                }

                return new ColorGlyphPicture
                {
                    Image = scaled,
                    Left = image.Left * scale,
                    Top = -(image.Bottom + source.Height) * scale
                };
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is NotSupportedException || ex is IOException)
            {
                return null;
            }
        }
    }
}
