using System;
using System.Collections.Generic;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Metafile.Wmf.Records;
using DRIT.Drawing.Metafile.Wmf.Records.ObjectRecordTypes;
using DRIT.Drawing.Metafile.Wmf.Records.StateRecordTypes;
using DRIT.Drawing.Metafile.Wmf.Records.EscapeRecordTypes;
using DRIT.Drawing.Rendering.Gdi;
using static DRIT.Drawing.Rendering.Gdi.GdiShapes;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// Replays WMF records onto any <see cref="IDrawingContext"/> (raster <see cref="Graphics"/>, <see cref="RecordingGraphics"/>, or any other context)
    /// with the state of a GDI device context: map mode, window and viewport, the object table, pens, brushes, fonts, text, regions and clips, bitmaps,
    /// and the DC stack. What is approximated is noted in the <see cref="PlaybackLog"/>.
    /// </summary>
    internal static class WmfPlayer
    {
        public static void Play(Metafile.MetafileDocument document, IDrawingContext ctx, Rectangle logicalBounds)
            => Play(document, ctx, logicalBounds, new PlaybackOptions(), new PlaybackLog());

        /// <summary>
        /// Plays the records. The picture (the logical bounds of the metafile) is shown over <paramref name="output"/> in the coordinates of the context, the
        /// whole surface when it is null; <paramref name="clear"/> says whether the surface is cleared first (not when drawing into a picture that is already there).
        /// </summary>
        public static void Play(Metafile.MetafileDocument document, IDrawingContext ctx, Rectangle logicalBounds, PlaybackOptions options, PlaybackLog log,
            RectangleF? output = null, bool clear = true)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));

            var painter = new GdiPainter(ctx, options, log);
            var dc = new GdiDeviceContext { MapMode = GdiDeviceContext.MM_ANISOTROPIC };

            // the frame of the picture: the placeable bounding box, shown over the whole output; the records may state another window
            double bx = logicalBounds.X, by = logicalBounds.Y;
            double bw = Math.Max(1, logicalBounds.Width), bh = Math.Max(1, logicalBounds.Height);
            dc.WindowOrgX = bx; dc.WindowExtX = bw;
            if (document.InvertWmfYAxis)
            {
                dc.WindowOrgY = by + bh; dc.WindowExtY = -bh;
            }
            else
            {
                dc.WindowOrgY = by; dc.WindowExtY = bh;
            }

            var outRect = output ?? new RectangleF(0, 0, ctx.Width, ctx.Height);
            dc.ViewportOrgX = outRect.X; dc.ViewportOrgY = outRect.Y;
            dc.ViewportExtX = outRect.Width; dc.ViewportExtY = outRect.Height;
            Affine deviceToOutput = Affine.Identity;
            bool viewportStated = false;

            using var entryClip = ctx.Clip;
            var objects = new List<object?>();
            var saved = new List<(GdiDeviceContext Dc, GraphicsState State)>();
            if (clear) ctx.Clear(Color.Transparent);
            int played = 0;

            Affine L2O() => dc.LogicalToOutput(deviceToOutput, 1, 1, true);

            foreach (var record in document.WmfRecords)
            {
                if (++played > options.MaxRecords) { log.Note("RecordLimitReached"); break; }
                switch (record)
                {
                    // ── mapping ──
                    case META_SETMAPMODE r:
                        dc.MapMode = Convert.ToInt32(r.MapMode);
                        break;
                    case META_SETWINDOWORG r:
                        dc.WindowOrgX = r.X; dc.WindowOrgY = r.Y;
                        break;
                    case META_SETWINDOWEXT r:
                        if (r.X != 0 && r.Y != 0) { dc.WindowExtX = r.X; dc.WindowExtY = r.Y; dc.ExtentSet = true; }
                        break;
                    case META_OFFSETWINDOWORG r:
                        dc.WindowOrgX += r.XOffset; dc.WindowOrgY += r.YOffset;
                        break;
                    case META_SCALEWINDOWEXT r:
                        if (r.XDenominator != 0 && r.YDenominator != 0 && r.XNumerator != 0 && r.YNumerator != 0)
                        {
                            dc.WindowExtX = dc.WindowExtX * r.XNumerator / r.XDenominator;
                            dc.WindowExtY = dc.WindowExtY * r.YNumerator / r.YDenominator;
                        }
                        break;
                    case META_SETVIEWPORTEXT r:
                        if (r.X != 0 && r.Y != 0)
                        {
                            // a viewport in the units of the device that made the metafile: the output shows that whole device
                            dc.ViewportExtX = r.X; dc.ViewportExtY = r.Y;
                            if (!viewportStated)
                            {
                                viewportStated = true;
                                deviceToOutput = Affine.Then(Affine.Scaling(outRect.Width / Math.Max(1.0, Math.Abs((double)r.X)), outRect.Height / Math.Max(1.0, Math.Abs((double)r.Y))),
                                    Affine.Translation(outRect.X, outRect.Y));
                                dc.ViewportOrgX = 0; dc.ViewportOrgY = 0;
                            }
                        }
                        break;
                    case META_SETVIEWPORTORG r:
                        dc.ViewportOrgX = r.X; dc.ViewportOrgY = r.Y;
                        break;
                    case META_OFFSETVIEWPORTORG r:
                        dc.ViewportOrgX += r.XOffset; dc.ViewportOrgY += r.YOffset;
                        break;
                    case META_SCALEVIEWPORTEXT r:
                        if (r.XDenominator != 0 && r.YDenominator != 0 && r.XNumerator != 0 && r.YNumerator != 0)
                        {
                            dc.ViewportExtX = dc.ViewportExtX * r.XNumerator / r.XDenominator;
                            dc.ViewportExtY = dc.ViewportExtY * r.YNumerator / r.YDenominator;
                        }
                        break;

                    // ── attributes ──
                    case META_SETBKMODE r: dc.BackgroundMode = Convert.ToInt32(r.BackgroundMode); break;
                    case META_SETBKCOLOR r: dc.BackgroundColor = ToColor(r.Color); break;
                    case META_SETTEXTCOLOR r: dc.TextColor = ToColor(r.Color); break;
                    case META_SETTEXTALIGN r: dc.TextAlign = Convert.ToInt32(r.TextAlignmentMode); break;
                    case META_SETTEXTCHAREXTRA r: dc.TextCharExtra = r.CharacterExtra; break;
                    case META_SETPOLYFILLMODE r: dc.PolyFillMode = Convert.ToInt32(r.PolyFillMode); break;
                    case META_SETROP2 r: dc.Rop2 = Convert.ToInt32(r.DrawMode); break;
                    case META_SETSTRETCHBLTMODE r: dc.StretchMode = Convert.ToInt32(r.StretchMode); break;
                    case META_SETTEXTJUSTIFICATION _:
                    case META_SETMAPPERFLAGS _:
                    case META_SETRELABS _:
                    case META_SETLAYOUT _:
                    case META_SELECTPALETTE _:
                    case META_REALIZEPALETTE _:
                    case META_ANIMATEPALETTE _:
                    case META_SETPALENTRIES _:
                    case META_RESIZEPALETTE _:
                    case MetaEscape _:
                    case META_EOF _:
                        break;

                    // ── DC stack ──
                    case META_SAVEDC _:
                        if (saved.Count < options.MaxSavedLevels) saved.Add((dc.Clone(), ctx.Save()));
                        else log.Note("SaveDepthLimitReached");
                        break;
                    case META_RESTOREDC r:
                    {
                        int index = r.SavedDC < 0 ? saved.Count + r.SavedDC : r.SavedDC - 1;
                        if (index >= 0 && index < saved.Count)
                        {
                            var entry = saved[index];
                            dc = entry.Dc;
                            ctx.Restore(entry.State);
                            saved.RemoveRange(index, saved.Count - index);
                        }
                        break;
                    }

                    // ── objects ──
                    case META_CREATEPENINDIRECT r: Allocate(objects, MakePen(r)); break;
                    case MetaCreatebrushindirect r: Allocate(objects, MakeBrush(r.LogBrush)); break;
                    case META_CREATEPATTERNBRUSH r: Allocate(objects, MakePatternBrush(r, log)); break;
                    case META_DIBCREATEPATTERNBRUSH r: Allocate(objects, MakeDibBrush(r)); break;
                    case META_CREATEFONTINDIRECT r: Allocate(objects, MakeFont(r.Font)); break;
                    case META_CREATEREGION r: Allocate(objects, MakeRegion(r.Region)); break;
                    case META_CREATEPALETTE _: Allocate(objects, new object()); break; // a palette is not used, but it takes a slot of the object table
                    case META_SELECTOBJECT r:
                    {
                        object? o = r.ObjectIndex < objects.Count ? objects[r.ObjectIndex] : null;
                        if (o is GdiPen pen) dc.Pen = pen;
                        else if (o is GdiBrush brush) dc.Brush = brush;
                        else if (o is GdiFont font) dc.Font = font;
                        break;
                    }
                    case META_DELETEOBJECT r:
                        if (r.ObjectIndex < objects.Count) objects[r.ObjectIndex] = null;
                        break;

                    // ── lines and shapes ──
                    case META_MOVETO r:
                        dc.CurrentPoint = new PointF(r.X, r.Y);
                        break;
                    case META_LINETO r:
                    {
                        using var path = new GraphicsPath();
                        path.AddLine(dc.CurrentPoint, new PointF(r.X, r.Y));
                        painter.Paint(dc, L2O(), path, false, true);
                        dc.CurrentPoint = new PointF(r.X, r.Y);
                        break;
                    }
                    case META_POLYLINE r when r.aPoints != null && r.aPoints.Length >= 2:
                    {
                        using var path = new GraphicsPath();
                        var pts = new PointF[r.aPoints.Length];
                        for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(r.aPoints[i].x, r.aPoints[i].y);
                        path.AddLines(pts);
                        painter.Paint(dc, L2O(), path, false, true);
                        dc.CurrentPoint = pts[pts.Length - 1];
                        break;
                    }
                    case META_POLYGON r when r.Points != null && r.Points.Count >= 2:
                    {
                        using var path = new GraphicsPath();
                        var pts = new PointF[r.Points.Count];
                        for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(r.Points[i].X, r.Points[i].Y);
                        path.AddPolygon(pts);
                        painter.Paint(dc, L2O(), path, true, true);
                        break;
                    }
                    case META_POLYPOLYGON r when r.Polygons != null:
                    {
                        using var path = new GraphicsPath();
                        foreach (var polygon in r.Polygons)
                        {
                            if (polygon.Count < 2) continue;
                            var pts = new PointF[polygon.Count];
                            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(polygon[i].X, polygon[i].Y);
                            path.StartFigure();
                            path.AddPolygon(pts);
                        }
                        painter.Paint(dc, L2O(), path, true, true);
                        break;
                    }
                    case META_RECTANGLE r:
                    {
                        using var path = new GraphicsPath();
                        path.AddPolygon(RectPoints(r.LeftRect, r.TopRect, r.RightRect, r.BottomRect));
                        painter.Paint(dc, L2O(), path, true, true);
                        break;
                    }
                    case META_ROUNDRECT r:
                    {
                        using var path = RoundRectangle(r.LeftRect, r.TopRect, r.RightRect, r.BottomRect, Math.Abs((double)r.Width), Math.Abs((double)r.Height));
                        painter.Paint(dc, L2O(), path, true, true);
                        break;
                    }
                    case META_ELLIPSE r:
                    {
                        using var path = new GraphicsPath();
                        path.AddEllipse(Normalized(r.LeftRect, r.TopRect, r.RightRect, r.BottomRect));
                        painter.Paint(dc, L2O(), path, true, true);
                        break;
                    }
                    case META_ARC r:
                        PaintArc(painter, dc, L2O(), r.LeftRect, r.TopRect, r.RightRect, r.BottomRect, r.XStart, r.YStart, r.XEnd, r.YEnd, ArcKind.Arc);
                        break;
                    case META_PIE r:
                        PaintArc(painter, dc, L2O(), r.LeftRect, r.TopRect, r.RightRect, r.BottomRect, r.XRadial1, r.YRadial1, r.XRadial2, r.YRadial2, ArcKind.Pie);
                        break;
                    case META_CHORD r:
                        PaintArc(painter, dc, L2O(), r.LeftRect, r.TopRect, r.RightRect, r.BottomRect, r.XStartRadial, r.YStartRadial, r.XEndRadial, r.YEndRadial, ArcKind.Chord);
                        break;
                    case META_SETPIXEL r:
                        painter.PaintPixel(L2O(), r.X, r.Y, ToColor(r.ColorRef));
                        break;
                    case META_FLOODFILL _:
                    case META_EXTFLOODFILL _:
                        log.Note("FloodFillNotPlayed");
                        break;

                    // ── regions and clip ──
                    case META_SELECTCLIPREGION r:
                    {
                        object? o = r.Region < objects.Count ? objects[r.Region] : null;
                        if (o is GdiRegion region)
                        {
                            using var area = painter.RegionOf(L2O(), region);
                            ctx.SetClip(area, CombineMode.Replace);
                        }
                        else
                        {
                            ctx.SetClip(entryClip, CombineMode.Replace);
                        }
                        break;
                    }
                    case META_INTERSECTCLIPRECT r:
                    {
                        using var area = painter.RegionOfRect(L2O(), (short)r.Left, (short)r.Top, (short)r.Right, (short)r.Bottom);
                        ctx.IntersectClip(area);
                        break;
                    }
                    case META_EXCLUDECLIPRECT r:
                    {
                        using var area = painter.RegionOfRect(L2O(), (short)r.Left, (short)r.Top, (short)r.Right, (short)r.Bottom);
                        ctx.ExcludeClip(area);
                        break;
                    }
                    case META_OFFSETCLIPRGN r:
                    {
                        var a = L2O();
                        var o0 = a.Apply(0, 0);
                        var o1 = a.Apply(r.XOffset, r.YOffset);
                        ctx.TranslateClip(o1.X - o0.X, o1.Y - o0.Y);
                        break;
                    }
                    case META_FILLREGION r:
                    {
                        object? region = r.Region < objects.Count ? objects[r.Region] : null;
                        object? brush = r.Brush < objects.Count ? objects[r.Brush] : null;
                        if (region is GdiRegion gr && brush is GdiBrush gb)
                        {
                            var keep = dc.Brush; dc.Brush = gb;
                            PaintRegion(painter, dc, L2O(), gr, true, false);
                            dc.Brush = keep;
                        }
                        break;
                    }
                    case META_PAINTREGION r:
                        if (r.Region < objects.Count && objects[r.Region] is GdiRegion pr) PaintRegion(painter, dc, L2O(), pr, true, false);
                        break;
                    case META_FRAMEREGION r:
                        if (r.Region < objects.Count && objects[r.Region] is GdiRegion fr && r.Brush < objects.Count && objects[r.Brush] is GdiBrush fb)
                        {
                            var keepPen = dc.Pen;
                            dc.Pen = new GdiPen { Color = fb.Color, Width = Math.Max(1.0, (double)r.Width) };
                            PaintRegion(painter, dc, L2O(), fr, false, true);
                            dc.Pen = keepPen;
                        }
                        break;
                    case META_INVERTREGION _:
                        log.Note("RasterOperationApproximated");
                        break;

                    // ── text ──
                    case META_TEXTOUT r:
                        painter.DrawText(dc, L2O(), r.String, r.XStart, r.YStart, null);
                        break;
                    case META_EXTTEXTOUT r:
                    {
                        var a = L2O();
                        int textOptions = Convert.ToInt32(r.fwOpts);
                        bool hasRect = (textOptions & 6) != 0;
                        if ((textOptions & 2) != 0 && hasRect)
                        {
                            using var path = new GraphicsPath();
                            path.AddPolygon(RectPoints(r.Rectangle.Left, r.Rectangle.Top, r.Rectangle.Right, r.Rectangle.Bottom));
                            var keep = dc.Brush; dc.Brush = new GdiBrush { Color = dc.BackgroundColor };
                            painter.Paint(dc, a, path, true, false);
                            dc.Brush = keep;
                        }

                        int[]? advances = null;
                        if (r.Dx != null && r.Dx.Length > 0)
                        {
                            advances = new int[r.Dx.Length];
                            for (int i = 0; i < advances.Length; i++) advances[i] = r.Dx[i];
                        }

                        if ((textOptions & 4) != 0 && hasRect)
                        {
                            var state = ctx.Save();
                            using var area = painter.RegionOfRect(a, r.Rectangle.Left, r.Rectangle.Top, r.Rectangle.Right, r.Rectangle.Bottom);
                            ctx.IntersectClip(area);
                            painter.DrawText(dc, a, r.String, r.X, r.Y, advances);
                            ctx.Restore(state);
                        }
                        else
                        {
                            painter.DrawText(dc, a, r.String, r.X, r.Y, advances);
                        }
                        break;
                    }

                    // ── bitmaps ──
                    case META_STRETCHDIB r:
                        DrawDib(painter, dc, L2O(), DibDecoder.Decode(r.Target), r.XDest, r.YDest, r.DestWidth, r.DestHeight, r.XSrc, r.YSrc, r.SrcWidth, r.SrcHeight, (uint)r.RasterOperation, log);
                        break;
                    case META_DIBSTRETCHBLT r:
                        if (r.Target != null)
                            DrawDib(painter, dc, L2O(), DibDecoder.Decode(r.Target), r.XDest, r.YDest, r.DestWidth, r.DestHeight, r.XSrc, r.YSrc, r.SrcWidth, r.SrcHeight, (uint)r.RasterOperation, log);
                        else
                            RopFill(painter, dc, L2O(), r.XDest, r.YDest, r.DestWidth, r.DestHeight, (uint)r.RasterOperation);
                        break;
                    case META_DIBBITBLT r:
                        if (r.Target != null)
                            DrawDib(painter, dc, L2O(), DibDecoder.Decode(r.Target), r.XDest, r.YDest, r.Width, r.Height, r.XSrc, r.YSrc, r.Width, r.Height, (uint)r.RasterOperation, log);
                        else
                            RopFill(painter, dc, L2O(), r.XDest, r.YDest, r.Width, r.Height, (uint)r.RasterOperation);
                        break;
                    case META_SETDIBTODEV r:
                        DrawDib(painter, dc, L2O(), DibDecoder.Decode(r.DIB), r.xDest, r.yDest, r.Width, r.Height, r.xDib, r.yDib, r.Width, r.Height, GdiPainter.SRCCOPY, log);
                        break;
                    case META_BITBLT _:
                    case META_STRETCHBLT _:
                        log.Note("DeviceBitmapNotPlayed");
                        break;
                    case META_PATBLT r:
                        RopFill(painter, dc, L2O(), r.XLeft, r.YLeft, r.Width, r.Height, (uint)r.RasterOperation);
                        break;
                }
            }
        }

        /// <summary>Renders a WMF document to a raster bitmap (the compatibility entry).</summary>
        public static void Render(Metafile.MetafileDocument document, Bitmap target, Rectangle logicalBounds)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (target == null) throw new ArgumentNullException(nameof(target));
            using var graphics = Graphics.FromImage(target);
            graphics.AntiAliasAtCorners = true;
            Play(document, graphics, logicalBounds);
        }

        // ── helpers ─────────────────────────────────────────────────────────

        private static void Allocate(List<object?> objects, object? value)
        {
            for (int i = 0; i < objects.Count; i++)
            {
                if (objects[i] == null) { objects[i] = value ?? new object(); return; }
            }

            objects.Add(value ?? new object());
        }

        private static Color ToColor(Metafile.Wmf.Objects.ColorRef c) => Color.FromArgb(255, c.Red, c.Green, c.Blue);

        private static GdiPen MakePen(META_CREATEPENINDIRECT r)
        {
            int style = Convert.ToInt32(r.Pen.PenStyle);
            int baseStyle = style & 0xF;
            double width = Math.Abs((double)r.Pen.Width.x);
            return new GdiPen
            {
                Color = ToColor(r.Pen.ColorRef),
                Width = width,
                IsNull = baseStyle == 5,
                Style = baseStyle <= 4 ? baseStyle : 0,
                InsideFrame = baseStyle == 6,
                EndCap = style & 0xF00,
                Join = style & 0xF000,
            };
        }

        private static GdiBrush MakeBrush(Metafile.Wmf.Objects.LogBrush b)
        {
            int style = Convert.ToInt32(b.BrushStyle);
            var brush = new GdiBrush { Color = ToColor(b.ColorRef) };
            if (style == 1) brush.IsNull = true;
            else if (style == 2) brush.Hatch = b.BrushHatch.HasValue ? Convert.ToInt32(b.BrushHatch.Value) : 0;
            return brush;
        }

        private static GdiBrush MakePatternBrush(META_CREATEPATTERNBRUSH r, PlaybackLog log)
        {
            var brush = new GdiBrush { Color = Color.Gray, Mono = true };
            var bmp = r.Bitmap16;
            if (bmp.Width > 0 && bmp.Height > 0 && r.Pattern != null && bmp.BitsPixel == 1 && bmp.Width <= 4096 && bmp.Height <= 4096)
            {
                int rowBytes = ((bmp.Width + 15) / 16) * 2;
                var image = new Bitmap(bmp.Width, bmp.Height, Enums.PixelFormat.Format32bppArgb);
                for (int y = 0; y < bmp.Height; y++)
                {
                    for (int x = 0; x < bmp.Width; x++)
                    {
                        int o = y * rowBytes + (x >> 3);
                        bool on = o < r.Pattern.Length && ((r.Pattern[o] >> (7 - (x & 7))) & 1) != 0;
                        image.SetPixel(x, y, on ? Color.White : Color.Black);
                    }
                }

                brush.Pattern = image;
            }
            else
            {
                log.Note("PatternBrushApproximated");
            }

            return brush;
        }

        private static GdiBrush MakeDibBrush(META_DIBCREATEPATTERNBRUSH r)
        {
            // a pattern of the style BS_PATTERN with one bit per pixel is a monochrome bitmap: it takes the text and background colours of the context when it is painted
            // (a DIB pattern of the other style has its own colour table)
            bool mono = (int)r.Style == 3 && r.Target.Length >= 16 && BitConverter.ToUInt32(r.Target, 0) >= 40 && BitConverter.ToUInt16(r.Target, 14) == 1;
            var brush = new GdiBrush { Color = Color.Gray, Mono = mono };
            var image = DibDecoder.DecodePacked(r.Target);
            if (image != null) brush.Pattern = image;
            return brush;
        }

        private static GdiFont MakeFont(Metafile.Wmf.Objects.Font f) => new GdiFont
        {
            Family = string.IsNullOrWhiteSpace(f.Facename) ? "Arial" : f.Facename.TrimEnd('\0'),
            Height = f.Height == 0 ? -12 : f.Height,
            Width = f.Width,
            Escapement = f.Escapement,
            Orientation = f.Orientation,
            Weight = f.Weight == 0 ? 400 : f.Weight,
            Italic = f.Italic != 0,
            Underline = f.Underline != 0,
            StrikeOut = f.StrikeOut != 0,
            CharSet = Convert.ToInt32(f.CharSet),
            PitchAndFamily = f.PitchAndFamily,
        };

        private static GdiRegion MakeRegion(Metafile.Wmf.Objects.Region r)
        {
            var region = new GdiRegion();
            if (r.aScans != null)
            {
                foreach (var scan in r.aScans)
                {
                    if (scan.ScanLines == null) continue;
                    foreach (var line in scan.ScanLines) region.Rectangles.Add((line.Left, scan.Top, line.Right, scan.Bottom));
                }
            }

            return region;
        }

    }
}
