using System;
using System.Collections.Generic;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;
using DRIT.Drawing.Text;
using DRITFont = DRIT.Drawing.Text.Font;

namespace DRIT.Drawing.Rendering.Gdi
{
    /// <summary>
    /// Draws what a GDI device context says onto an <see cref="IDrawingContext"/> in output pixels: fills with the selected brush, strokes with the selected pen,
    /// text, bitmaps and clips. The metafile players decode records; this class is what they share.
    /// </summary>
    internal sealed class GdiPainter
    {
        private readonly IDrawingContext _ctx;
        private readonly PlaybackOptions _options;
        private readonly PlaybackLog _log;

        public GdiPainter(IDrawingContext ctx, PlaybackOptions options, PlaybackLog log)
        {
            _ctx = ctx;
            _options = options;
            _log = log;
        }

        public PlaybackLog Log => _log;

        // ── shapes ─────────────────────────────────────────────────────────

        /// <summary>Fills and strokes a path that is in logical units, as GDI does for a closed shape: the interior with the brush, then the outline with the pen.</summary>
        public void Paint(GdiDeviceContext dc, Affine logicalToOutput, GraphicsPath logicalPath, bool fill, bool stroke)
        {
            if (!logicalToOutput.IsInvertible || logicalPath.PointCount == 0) return;
            using var path = logicalPath.Clone();
            using var matrix = logicalToOutput.ToMatrix();
            path.Transform(matrix);
            PaintOutput(dc, logicalToOutput, path, fill, stroke);
        }

        /// <summary>The same for a path that is already in output pixels.</summary>
        public void PaintOutput(GdiDeviceContext dc, Affine logicalToOutput, GraphicsPath outputPath, bool fill, bool stroke)
        {
            if (fill)
            {
                using var brush = MakeBrush(dc);
                if (brush != null)
                {
                    outputPath.FillMode = dc.PolyFillMode == 2 ? FillMode.Winding : FillMode.Alternate;
                    _ctx.FillPath(brush, outputPath);
                }
            }

            if (stroke)
            {
                using var pen = MakePen(dc, logicalToOutput);
                if (pen != null) _ctx.DrawPath(pen, outputPath);
            }
        }

        public Brush? MakeBrush(GdiDeviceContext dc)
        {
            var b = dc.Brush;
            if (b.IsNull || dc.Rop2 == 11) return null;
            if (b.Pattern != null)
            {
                if (!b.Mono) return new TextureBrush(b.Pattern) { ExactTexels = true };
                return new TextureBrush(Recolor(b.Pattern, dc.TextColor, dc.BackgroundMode == 2 ? dc.BackgroundColor : Color.Transparent)) { ExactTexels = true };
            }
            if (b.Hatch >= 0)
            {
                var style = b.Hatch switch
                {
                    0 => HatchStyle.Horizontal,
                    1 => HatchStyle.Vertical,
                    2 => HatchStyle.ForwardDiagonal,
                    3 => HatchStyle.BackwardDiagonal,
                    4 => HatchStyle.Cross,
                    _ => HatchStyle.DiagonalCross,
                };
                return new HatchBrush(style, b.Color, dc.BackgroundMode == 2 ? dc.BackgroundColor : Color.Transparent);
            }

            return new SolidBrush(b.Color);
        }

        // a one-bit pattern in the colours of the moment: black pixels are drawn in the text colour, white ones in the background colour
        private static Bitmap Recolor(Bitmap pattern, Color foreground, Color background)
        {
            var copy = new Bitmap(pattern.Width, pattern.Height, PixelFormat.Format32bppArgb);
            for (int y = 0; y < pattern.Height; y++)
            {
                for (int x = 0; x < pattern.Width; x++)
                {
                    var c = pattern.GetPixel(x, y);
                    bool black = c.R < 128 && c.G < 128 && c.B < 128;
                    copy.SetPixel(x, y, black ? foreground : background);
                }
            }

            return copy;
        }

        public Pen? MakePen(GdiDeviceContext dc, Affine logicalToOutput)
        {
            var p = dc.Pen;
            if (p.IsNull || dc.Rop2 == 11) return null;
            double hairline = _options.HairlineOutputPixels;
            // a pen of one logical unit or less is a pixel wide whatever the transformation does (GDI draws it cosmetic, and it dashes)
            bool cosmetic = p.Cosmetic || p.Width <= 1.0 && !p.Geometric && _options.UnitPensAreCosmetic;
            double width = cosmetic ? hairline : Math.Max(p.Width * logicalToOutput.MeanScale, hairline);
            var color = dc.Rop2 == 1 ? Color.Black : dc.Rop2 == 16 ? Color.White : p.Color;
            if (dc.Rop2 != 13 && dc.Rop2 != 1 && dc.Rop2 != 16) _log.Note("RasterOperationApproximated");

            var pen = new Pen(color, (float)width);
            var cap = p.EndCap == 0x100 ? LineCap.Square : p.EndCap == 0x200 ? LineCap.Flat : LineCap.Round;
            if (cosmetic) cap = LineCap.Flat;
            pen.SetLineCap(cap, cap, DashCap.Flat);
            pen.LineJoin = p.Join == 0x2000 ? LineJoin.Miter : p.Join == 0x1000 ? LineJoin.Bevel : LineJoin.Round;

            // a geometric pen wider than one pixel draws solid whatever its style (as GDI does); a thin pen has the dashes of the style
            double[]? pattern = null;
            if (cosmetic || p.Width <= 1.0 && !p.Geometric || width <= 1.0001 * Math.Max(1.0, hairline))
            {
                pattern = p.Style switch
                {
                    1 => new[] { 18.0, 6.0 },
                    2 => new[] { 3.0, 3.0 },
                    3 => new[] { 9.0, 6.0, 3.0, 6.0 },
                    4 => new[] { 9.0, 3.0, 3.0, 3.0, 3.0, 3.0 },
                    7 => p.UserStyle,
                    _ => null,
                };
            }

            bool geometricDashes = false;
            if (p.Geometric && !cosmetic && (p.Style >= 1 && p.Style <= 4 || p.Style == 7))
            {
                // a geometric pen dashes at any width: the lengths of the named styles are in widths, those of a user style in logical units
                geometricDashes = true;
                pattern = p.Style switch
                {
                    1 => new[] { 3.0, 1.0 },
                    2 => new[] { 1.0, 1.0 },
                    3 => new[] { 3.0, 1.0, 1.0, 1.0 },
                    4 => new[] { 3.0, 1.0, 1.0, 1.0, 1.0, 1.0 },
                    _ => p.UserStyle == null ? null : Array.ConvertAll(p.UserStyle, v => v * logicalToOutput.MeanScale / width),
                };
            }

            if (geometricDashes && pattern != null && pattern.Length >= 2)
            {
                var units = new float[pattern.Length % 2 == 0 ? pattern.Length : pattern.Length * 2];
                for (int i = 0; i < units.Length; i++) units[i] = (float)Math.Max(0.01, pattern[i % pattern.Length]);
                pen.DashPattern = units;
            }
            else if (pattern != null && pattern.Length >= 2)
            {
                var units = new float[pattern.Length % 2 == 0 ? pattern.Length : pattern.Length * 2];
                for (int i = 0; i < units.Length; i++) units[i] = (float)Math.Max(0.01, pattern[i % pattern.Length] * hairline / width);
                pen.DashPattern = units;
            }

            return pen;
        }

        /// <summary>A pixel record: a square of the output (see <see cref="PlaybackOptions.SetPixelOutputPixels"/>) or of one logical unit.</summary>
        public void PaintPixel(Affine logicalToOutput, double x, double y, Color color)
        {
            if (!logicalToOutput.IsInvertible) return;
            using var path = new GraphicsPath();
            if (_options.SetPixelOutputPixels > 0)
            {
                var p = logicalToOutput.Apply(x, y);
                float s = (float)_options.SetPixelOutputPixels;
                path.AddRectangle(new RectangleF(p.X, p.Y, s, s));
            }
            else
            {
                path.AddPolygon(new[] { logicalToOutput.Apply(x, y), logicalToOutput.Apply(x + 1, y), logicalToOutput.Apply(x + 1, y + 1), logicalToOutput.Apply(x, y + 1) });
            }

            using var brush = new SolidBrush(color);
            _ctx.FillPath(brush, path);
        }

        // ── clip ───────────────────────────────────────────────────────────

        public Region RegionOf(Affine logicalToOutput, GdiRegion region)
        {
            var path = new GraphicsPath();
            foreach (var r in region.Rectangles)
            {
                path.StartFigure();
                path.AddPolygon(new[]
                {
                    logicalToOutput.Apply(r.Left, r.Top), logicalToOutput.Apply(r.Right, r.Top),
                    logicalToOutput.Apply(r.Right, r.Bottom), logicalToOutput.Apply(r.Left, r.Bottom),
                });
            }

            path.FillMode = FillMode.Winding;
            using (path) return new Region(path);
        }

        public Region RegionOfRect(Affine logicalToOutput, double left, double top, double right, double bottom)
        {
            using var path = new GraphicsPath();
            path.AddPolygon(new[]
            {
                logicalToOutput.Apply(left, top), logicalToOutput.Apply(right, top),
                logicalToOutput.Apply(right, bottom), logicalToOutput.Apply(left, bottom),
            });
            return new Region(path);
        }

        // ── text ───────────────────────────────────────────────────────────

        public const int TA_RIGHT = 2, TA_CENTER = 6, TA_BOTTOM = 8, TA_BASELINE = 24, TA_UPDATECP = 1;

        /// <summary>Draws a string with the selected font at a point in logical units, honouring the alignment, the escapement and the advances of the record.</summary>
        public void DrawText(GdiDeviceContext dc, Affine logicalToOutput, string text, double x, double y, IReadOnlyList<int>? advances)
        {
            if (string.IsNullOrEmpty(text) || !logicalToOutput.IsInvertible) return;
            if (dc.Rop2 == 11) return;
            var f = dc.Font;
            var style = FontStyle.Regular;
            if (f.Weight >= 600) style |= FontStyle.Bold;
            if (f.Italic) style |= FontStyle.Italic;
            if (f.Underline) style |= FontStyle.Underline;
            if (f.StrikeOut) style |= FontStyle.Strikeout;

            double scaleY = logicalToOutput.ScaleY;
            double heightPx = Math.Abs(f.Height) * scaleY;
            if (heightPx < 0.5) heightPx = 0.5;
            DRITFont? font = null;
            try
            {
                font = new DRITFont(string.IsNullOrWhiteSpace(f.Family) ? "Arial" : f.Family, (float)Math.Max(1.0, heightPx), style, GraphicsUnit.Pixel);
                double em = Math.Max(1, font.FontFamily.GetEmHeight(style));
                double ascent = font.FontFamily.GetCellAscent(style) * font.Size / em;
                double descent = font.FontFamily.GetCellDescent(style) * font.Size / em;
                if (f.Height > 0 && ascent + descent > 0)
                {
                    // the height of the cell was asked for: the em is smaller than it
                    float emPx = (float)Math.Max(1.0, heightPx * em / (font.FontFamily.GetCellAscent(style) + font.FontFamily.GetCellDescent(style)));
                    font.Dispose();
                    font = new DRITFont(string.IsNullOrWhiteSpace(f.Family) ? "Arial" : f.Family, emPx, style, GraphicsUnit.Pixel);
                    ascent = font.FontFamily.GetCellAscent(style) * font.Size / em;
                    descent = font.FontFamily.GetCellDescent(style) * font.Size / em;
                }

                bool updateCp = (dc.TextAlign & TA_UPDATECP) != 0;
                var origin = updateCp ? dc.CurrentPoint : new PointF((float)x, (float)y);
                var p = logicalToOutput.Apply(origin.X, origin.Y);

                double lineHeight = ascent + descent;
                int vertical = dc.TextAlign & TA_BASELINE;
                double top = vertical == TA_BASELINE ? -ascent : vertical == TA_BOTTOM ? -lineHeight : 0;
                int horizontal = dc.TextAlign & TA_CENTER;

                using var brush = new SolidBrush(dc.TextColor);
                var state = _ctx.Save();
                try
                {
                    _ctx.TranslateTransform(p.X, p.Y);
                    if (f.Escapement != 0) _ctx.RotateTransform((float)(-f.Escapement / 10.0));

                    double total = 0;
                    if (advances != null && advances.Count >= text.Length)
                    {
                        for (int i = 0; i < text.Length; i++) total += advances[i];
                        total *= logicalToOutput.ScaleX;
                    }

                    if (advances != null && advances.Count >= text.Length && text.Length > 1)
                    {
                        double start = horizontal == TA_RIGHT ? -total : horizontal == TA_CENTER ? -total / 2 : 0;
                        using var format = StringFormat.GenericTypographic;
                        format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
                        var spacing = new float[text.Length];
                        for (int i = 0; i < spacing.Length; i++) spacing[i] = (float)(advances[i] * logicalToOutput.ScaleX);
                        var line = new RectangleF((float)start, (float)top, (float)Math.Max(total, heightPx * 4), (float)lineHeight);
                        if (FollowsFont(text, font, spacing, logicalToOutput.ScaleX)) _ctx.DrawString(text, font, brush, line, format);
                        else _ctx.DrawString(text, font, brush, line, format, spacing);

                        if (updateCp) dc.CurrentPoint = new PointF((float)(origin.X + total / Math.Max(1e-9, logicalToOutput.ScaleX)), origin.Y);
                    }
                    else
                    {
                        using var format = StringFormat.GenericTypographic;
                        format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
                        format.Alignment = horizontal == TA_RIGHT ? StringAlignment.Far : horizontal == TA_CENTER ? StringAlignment.Center : StringAlignment.Near;
                        const float big = 100000f;
                        var layout = horizontal == TA_RIGHT ? new RectangleF(-big, (float)top, big, (float)lineHeight)
                            : horizontal == TA_CENTER ? new RectangleF(-big / 2, (float)top, big, (float)lineHeight)
                            : new RectangleF(0, (float)top, big, (float)lineHeight);
                        _ctx.DrawString(text, font, brush, layout, format);
                    }
                }
                finally
                {
                    _ctx.Restore(state);
                }
            }
            finally
            {
                font?.Dispose();
            }
        }

        // Whether the characters of the record are where the font itself would put them (to within 5 % of the em, but not less than 1.5 logical units, the unit that the advances are whole numbers of: a device rounds every advance to whole units, and the error adds up along a line;
        // counted in logical units the answer is the same at every scale of the output): then the text is one string with no advances, which
        // is what every writer does best; otherwise the advances are kept with it.
        private static bool FollowsFont(string text, DRITFont font, float[] spacing, double pixelsPerLogicalUnit)
        {
            if (text.Length < 2) return true;
            try
            {
                var natural = GlyphRun.FromText(text, font, font.Size, new PointF(0, 0)).AdvanceWidths;
                if (natural.Length != text.Length) return false;
                double tolerance = Math.Max(0.05 * font.Size, 1.5 * pixelsPerLogicalUnit);
                double actual = 0, own = 0;
                for (int i = 0; i < text.Length; i++)
                {
                    if (Math.Abs(actual - own) > tolerance) return false;
                    actual += spacing[i];
                    own += natural[i];
                }

                return true;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                return false;
            }
        }

        // ── bitmaps ────────────────────────────────────────────────────────

        public const uint SRCCOPY = 0x00CC0020, SRCPAINT = 0x00EE0086, SRCAND = 0x008800C6, SRCINVERT = 0x00660046, SRCERASE = 0x00440328,
            NOTSRCCOPY = 0x00330008, NOTSRCERASE = 0x001100A6, MERGECOPY = 0x00C000CA, MERGEPAINT = 0x00BB0226, PATCOPY = 0x00F00021,
            PATPAINT = 0x00FB0A09, PATINVERT = 0x005A0049, DSTINVERT = 0x00550009, BLACKNESS = 0x00000042, WHITENESS = 0x00FF0062;

        /// <summary>
        /// Draws a bitmap into a destination rectangle of logical units (negative sizes mirror it) from a source rectangle of bitmap pixels (top-left origin),
        /// by a raster operation. A raster operation that needs the destination (AND, OR, XOR with it) is approximated and noted.
        /// </summary>
        public void DrawBitmap(GdiDeviceContext dc, Affine logicalToOutput, Bitmap bitmap, double destX, double destY, double destW, double destH,
            RectangleF source, uint rop)
        {
            if (destW == 0 || destH == 0 || !logicalToOutput.IsInvertible) return;
            if (source.Width <= 0 || source.Height <= 0) return;

            switch (rop)
            {
                case BLACKNESS:
                case WHITENESS:
                {
                    using var path = new GraphicsPath();
                    path.AddRectangle(new RectangleF((float)Math.Min(destX, destX + destW), (float)Math.Min(destY, destY + destH), (float)Math.Abs(destW), (float)Math.Abs(destH)));
                    FillSolid(logicalToOutput, path, rop == BLACKNESS ? Color.Black : Color.White);
                    return;
                }
                case DSTINVERT:
                case PATINVERT:
                case PATPAINT:
                    _log.Note("RasterOperationApproximated");
                    return;
                case PATCOPY:
                    PatternFill(dc, logicalToOutput, destX, destY, destW, destH);
                    return;
            }

            Bitmap? derived = null;
            var image = bitmap;
            if (rop == NOTSRCCOPY || rop == SRCAND || rop == SRCPAINT || rop == SRCINVERT || rop == SRCERASE || rop == NOTSRCERASE)
            {
                derived = Adjust(bitmap, rop);
                if (derived != null) image = derived;
                _log.Note("RasterOperationApproximated");
            }
            else if (rop != SRCCOPY && rop != MERGECOPY && rop != MERGEPAINT)
            {
                _log.Note("RasterOperationApproximated");
            }

            try
            {
                var ul = logicalToOutput.Apply(destX, destY);
                var ur = logicalToOutput.Apply(destX + destW, destY);
                var ll = logicalToOutput.Apply(destX, destY + destH);
                _ctx.DrawImage(image, new[] { ul, ur, ll }, source, GraphicsUnit.Pixel, null);
            }
            finally
            {
                derived?.Dispose();
            }
        }

        // masks of the old kind: AND with a black-and-white mask keeps the black, OR and XOR with the image keep what is not black
        private static Bitmap? Adjust(Bitmap source, uint rop)
        {
            var copy = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            int stride = Bitmap.CalcStride(source.Width, PixelFormat.Format32bppArgb);
            if (source._pixels == null || source._pixels.Length < stride * source.Height || source.PixelFormat != PixelFormat.Format32bppArgb && source.PixelFormat != PixelFormat.Format32bppRgb)
            {
                for (int y = 0; y < source.Height; y++)
                {
                    for (int x = 0; x < source.Width; x++) copy.SetPixel(x, y, Transform(source.GetPixel(x, y), rop));
                }

                return copy;
            }

            int srcStride = Bitmap.CalcStride(source.Width, source.PixelFormat);
            for (int y = 0; y < source.Height; y++)
            {
                for (int x = 0; x < source.Width; x++)
                {
                    int o = y * srcStride + x * 4;
                    var c = Transform(Color.FromArgb(source._pixels[o + 3], source._pixels[o + 2], source._pixels[o + 1], source._pixels[o]), rop);
                    int d = y * stride + x * 4;
                    copy._pixels[d] = c.B; copy._pixels[d + 1] = c.G; copy._pixels[d + 2] = c.R; copy._pixels[d + 3] = c.A;
                }
            }

            return copy;
        }

        private static Color Transform(Color c, uint rop)
        {
            bool black = c.R < 128 && c.G < 128 && c.B < 128;
            bool white = c.R >= 128 && c.G >= 128 && c.B >= 128;
            switch (rop)
            {
                case NOTSRCCOPY: return Color.FromArgb(255, 255 - c.R, 255 - c.G, 255 - c.B);
                case SRCAND: return white ? Color.Transparent : c; // the white of a mask leaves the destination as it is
                case SRCPAINT:
                case SRCINVERT: return black ? Color.Transparent : c; // the black of an image leaves it
                default: return c;
            }
        }

        private void FillSolid(Affine logicalToOutput, GraphicsPath logicalPath, Color color)
        {
            using var path = logicalPath.Clone();
            using var matrix = logicalToOutput.ToMatrix();
            path.Transform(matrix);
            using var brush = new SolidBrush(color);
            _ctx.FillPath(brush, path);
        }

        private void PatternFill(GdiDeviceContext dc, Affine logicalToOutput, double x, double y, double w, double h)
        {
            using var path = new GraphicsPath();
            path.AddRectangle(new RectangleF((float)Math.Min(x, x + w), (float)Math.Min(y, y + h), (float)Math.Abs(w), (float)Math.Abs(h)));
            using var transformed = path.Clone();
            using var matrix = logicalToOutput.ToMatrix();
            transformed.Transform(matrix);
            using var brush = MakeBrush(dc);
            if (brush != null) _ctx.FillPath(brush, transformed);
        }
    }
}
