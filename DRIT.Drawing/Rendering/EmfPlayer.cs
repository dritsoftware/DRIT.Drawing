using System;
using System.Collections.Generic;
using System.Text;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Metafile.Emf.Enumerations;
using DRIT.Drawing.Metafile.Emf.Records.DrawingRecordTypes;
using DRIT.Drawing.Metafile.Emf.Records.ObjectRecordTypes;
using DRIT.Drawing.Metafile.Emf.Records.StateRecordTypes;
using DRIT.Drawing.Rendering.EmfPlus;
using DRIT.Drawing.Rendering.Gdi;
using static DRIT.Drawing.Rendering.Gdi.GdiShapes;
using RectL = DRIT.Drawing.Metafile.Wmf.Objects.RectL;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// Replays EMF records onto any <see cref="IDrawingContext"/> (the raster <see cref="Graphics"/>, a <see cref="RecordingGraphics"/>, ...). The records change a
    /// GDI device context (<see cref="GdiDeviceContext"/>: map mode, window, viewport, world transform, objects, attributes); <see cref="GdiPainter"/> draws.
    /// The EMF+ records are played by <c>EmfPlusPlayer</c>; this player draws the EMF records (of a dual file whose EMF+ records are not all understood, and the blocks after a GetDC record).
    /// </summary>
    internal static class EmfPlayer
    {
        private const uint StockBit = 0x80000000;

        public static void Play(Metafile.MetafileDocument document, IDrawingContext ctx, Rectangle logicalBounds)
            => Play(document, ctx, logicalBounds, new PlaybackOptions(), new PlaybackLog());

        /// <summary>
        /// Plays the records. The picture (the device bounds of the metafile) is shown over <paramref name="output"/> in the coordinates of the context, the whole
        /// surface when it is null; <paramref name="clear"/> says whether the surface is cleared first (not when drawing into a picture that is already there).
        /// </summary>
        public static void Play(Metafile.MetafileDocument document, IDrawingContext ctx, Rectangle logicalBounds, PlaybackOptions options, PlaybackLog log,
            RectangleF? output = null, bool clear = true)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));

            var dc = new GdiDeviceContext { MapMode = GdiDeviceContext.MM_TEXT };

            // the reference device: device units per millimetre, for the fixed map modes
            double perMmX = 96 / 25.4, perMmY = 96 / 25.4;
            foreach (var record in document.EmfRecords)
            {
                if (record is EMR_HEADER header)
                {
                    var h = header.HeaderObject;
                    if (h.Millimeters.cx > 0 && h.Millimeters.cy > 0 && h.Device.cx > 0 && h.Device.cy > 0)
                    {
                        perMmX = (double)h.Device.cx / h.Millimeters.cx;
                        perMmY = (double)h.Device.cy / h.Millimeters.cy;
                    }

                    break;
                }
            }

            // device units of the picture to output pixels
            double bw = Math.Max(1, logicalBounds.Width), bh = Math.Max(1, logicalBounds.Height);
            var area = output ?? new RectangleF(0, 0, ctx.Width, ctx.Height);
            Affine deviceToOutput = Affine.Then(Affine.Translation(-logicalBounds.X, -logicalBounds.Y),
                Affine.Then(Affine.Scaling(area.Width / bw, area.Height / bh), Affine.Translation(area.X, area.Y)));

            // an EMF with EMF+ records is played by GDI+, which draws a pen of no width one device pixel wide
            if (options.EmfPlusHairlineIsDevicePixel && (document.Format == Metafile.MetafileFormat.EmfPlus || document.EmbeddedEmfPlusRecords.Count > 0))
            {
                options = options.Clone();
                options.HairlineOutputPixels = Math.Max(0.01, deviceToOutput.MeanScale);
            }

            var painter = new GdiPainter(ctx, options, log);

            Affine L2O() => dc.LogicalToOutput(deviceToOutput, perMmX, perMmY, false);

            using var entryClip = ctx.Clip;

            // EMF+ records: GDI+ draws a picture from them and plays the EMF records only after a GetDC record. A dual file whose EMF+ records cannot all be played is drawn from
            // its EMF records instead, which hold the same picture
            var script = EmfPlusScript.Build(document, log);
            EmfPlusPlayer? plus = null;
            bool emfRecordsDrawn = false; // after a GetDC record, until the next EMF+ record
            if (script != null && (!script.Dual || script.Usable))
            {
                plus = new EmfPlusPlayer(ctx, script, options, log, entryClip, area, deviceToOutput, perMmX, perMmY);
            }
            else if (script != null)
            {
                log.Note(script.Reason ?? "EmfPlusNotPlayed");
                log.Note("EmfPlusFallbackToEmf");
            }

            int plusComment = 0;
            int plusBudget = options.MaxRecords;
            var objects = new Dictionary<uint, object>();
            var saved = new List<(GdiDeviceContext Dc, GraphicsState State)>();
            GraphicsPath? bracket = null; // the path bracket, in output pixels
            bool figureOpen = false;
            if (clear) ctx.Clear(Color.Transparent);
            int arcDirection = 1; // AD_COUNTERCLOCKWISE
            int played = 0;

            // draws a closed or open shape given in logical units, or adds it to the path bracket
            void Emit(GraphicsPath shape, bool fill, bool stroke)
            {
                if (bracket != null)
                {
                    using var matrix = L2O().ToMatrix();
                    using var moved = shape.Clone();
                    moved.Transform(matrix);
                    bracket.StartFigure();
                    bracket.AddPath(moved, false);
                    figureOpen = false;
                }
                else
                {
                    painter.Paint(dc, L2O(), shape, fill, stroke);
                }
            }

            if (plus != null && document.EmfRecords.Count == 0)
            {
                // a file of EMF+ records only, without an EMF around them
                foreach (var comment in script!.Comments) plus.Play(comment, ref plusBudget);
            }

            foreach (var record in document.EmfRecords)
            {
                if (++played > options.MaxRecords) { log.Note("RecordLimitReached"); break; }
                if (plus != null)
                {
                    if (record is EMR_COMMENT plusRecord && IsEmfPlusComment(plusRecord) && plusComment < script!.Comments.Count)
                    {
                        plus.Play(script.Comments[plusComment++], ref plusBudget);
                        emfRecordsDrawn = plus.GetDcRequested;
                        continue;
                    }

                    if (!emfRecordsDrawn) continue;
                }

                switch (record)
                {
                    // ── mapping ──
                    case EMR_SETMAPMODE r:
                        dc.MapMode = Convert.ToInt32(r.MapMode);
                        break;
                    case EMR_SETWINDOWORGEX r:
                        dc.WindowOrgX = r.X; dc.WindowOrgY = r.Y;
                        break;
                    case EMR_SETWINDOWEXTEX r:
                        if (r.XExtent != 0 && r.YExtent != 0) { dc.WindowExtX = r.XExtent; dc.WindowExtY = r.YExtent; dc.ExtentSet = true; }
                        break;
                    case EMR_SETVIEWPORTORGEX r:
                        dc.ViewportOrgX = r.X; dc.ViewportOrgY = r.Y;
                        break;
                    case EMR_SETVIEWPORTEXTEX r:
                        if (r.XExtent != 0 && r.YExtent != 0) { dc.ViewportExtX = r.XExtent; dc.ViewportExtY = r.YExtent; }
                        break;
                    case EMR_SCALEWINDOWEXTEX r:
                        if (r.XDenom != 0 && r.YDenom != 0 && r.XNum != 0 && r.YNum != 0)
                        {
                            dc.WindowExtX = dc.WindowExtX * r.XNum / r.XDenom;
                            dc.WindowExtY = dc.WindowExtY * r.YNum / r.YDenom;
                        }
                        break;
                    case EMR_SCALEVIEWPORTEXTEX r:
                        if (r.XDenom != 0 && r.YDenom != 0 && r.XNum != 0 && r.YNum != 0)
                        {
                            dc.ViewportExtX = dc.ViewportExtX * r.XNum / r.XDenom;
                            dc.ViewportExtY = dc.ViewportExtY * r.YNum / r.YDenom;
                        }
                        break;
                    case EMR_SETWORLDTRANSFORM r:
                        dc.World = new Affine(r.M11, r.M12, r.M21, r.M22, r.Dx, r.Dy);
                        break;
                    case EMR_MODIFYWORLDTRANSFORM r:
                    {
                        var m = new Affine(r.M11, r.M12, r.M21, r.M22, r.Dx, r.Dy);
                        switch (r.ModifyWorldTransformMode)
                        {
                            case ModifyWorldTransformMode.MWT_IDENTITY: dc.World = Affine.Identity; break;
                            case ModifyWorldTransformMode.MWT_LEFTMULTIPLY: dc.World = Affine.Then(m, dc.World); break;
                            case ModifyWorldTransformMode.MWT_RIGHTMULTIPLY: dc.World = Affine.Then(dc.World, m); break;
                            case ModifyWorldTransformMode.MWT_SET: dc.World = m; break;
                        }
                        break;
                    }

                    // ── attributes ──
                    case EMR_SETBKMODE r: dc.BackgroundMode = Convert.ToInt32(r.BackgroundMode); break;
                    case EMR_SETBKCOLOR r: dc.BackgroundColor = ToColor(r.Color); break;
                    case EMR_SETTEXTCOLOR r: dc.TextColor = ToColor(r.Color); break;
                    case EMR_SETTEXTALIGN r: dc.TextAlign = Convert.ToInt32(r.TextAlignmentMode); break;
                    case EMR_SETPOLYFILLMODE r: dc.PolyFillMode = Convert.ToInt32(r.PolyFillMode); break;
                    case EMR_SETROP2 r: dc.Rop2 = Convert.ToInt32(r.DrawMode); break;
                    case EMR_SETSTRETCHBLTMODE r: dc.StretchMode = Convert.ToInt32(r.StretchMode); break;
                    case EMR_SETBRUSHORGEX r: dc.BrushOrigin = new PointF(r.X, r.Y); break;
                    case EMR_SETARCDIRECTION r: arcDirection = Convert.ToInt32(r.Direction); break;
                    case EMR_SETLAYOUT r:
                        if (Convert.ToInt32(r.LayoutMode) != 0) log.Note("RightToLeftLayoutIgnored");
                        break;
                    case EMR_SETMITERLIMIT _:
                    case EMR_SETTEXTJUSTIFICATION _:
                    case EMR_SETMAPPERFLAGS _:
                    case EMR_SETICMMODE _:
                    case EMR_SELECTPALETTE _:
                    case EMR_REALIZEPALETTE _:
                    case EMR_CREATEPALETTE _:
                    case EMR_SETPALETTEENTRIES _:
                    case EMR_RESIZEPALETTE _:
                    case EMR_SETCOLORSPACE _:
                    case EMR_DELETECOLORSPACE _:
                    case EMR_COMMENT _:
                    case EMR_HEADER _:
                    case EMR_EOF _:
                    case EMR_SETMETARGN _:
                    case EMR_FLATTENPATH _:
                        break;

                    // ── DC stack ──
                    case EMR_SAVEDC _:
                        if (saved.Count < options.MaxSavedLevels) saved.Add((dc.Clone(), ctx.Save()));
                        else log.Note("SaveDepthLimitReached");
                        break;
                    case EMR_RESTOREDC r:
                    {
                        // SavedDC is negative in a well-formed file: relative to the top of the stack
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
                    case EMR_CREATEPEN r: objects[r.IhPen] = MakePen(r); break;
                    case EMR_EXTCREATEPEN r: objects[r.IhPen] = MakePen(r); break;
                    case EMR_CREATEBRUSHINDIRECT r: objects[r.IhBrush] = MakeBrush(r.LogBrush); break;
                    case EMR_CREATEDIBPATTERNBRUSHPT r: objects[r.IhBrush] = MakePatternBrush(r.Bmi, r.Bits); break;
                    case EMR_CREATEMONOBRUSH r: objects[r.IhBrush] = MakePatternBrush(r.Bmi, r.Bits, true); break;
                    case EMR_EXTCREATEFONTINDIRECTW r: objects[r.IhFont] = MakeFont(r.Font); break;
                    case EMR_SELECTOBJECT r:
                    {
                        object? o = null;
                        if ((r.ObjectIndex & StockBit) != 0) o = Stock(r.ObjectIndex & ~StockBit);
                        else objects.TryGetValue(r.ObjectIndex, out o);
                        if (o is GdiPen pen) dc.Pen = pen;
                        else if (o is GdiBrush brush) dc.Brush = brush;
                        else if (o is GdiFont font) dc.Font = font;
                        break;
                    }
                    case EMR_DELETEOBJECT r:
                        objects.Remove(r.ObjectIndex);
                        break;

                    // ── lines, curves, shapes ──
                    case EMR_MOVETOEX r:
                    {
                        dc.CurrentPoint = new PointF(r.Offset.x, r.Offset.y);
                        if (bracket != null)
                        {
                            bracket.StartFigure();
                            figureOpen = false;
                        }
                        break;
                    }
                    case EMR_LINETO r:
                    {
                        var to = new PointF(r.Point.x, r.Point.y);
                        LineThrough(new[] { dc.CurrentPoint, to });
                        dc.CurrentPoint = to;
                        break;
                    }
                    case EMR_POLYLINE r when r.Points.Length >= 2:
                    {
                        var pts = Points(r.Points);
                        using (var path = OpenPolyline(pts)) Emit(path, false, true);
                        dc.CurrentPoint = pts[pts.Length - 1];
                        break;
                    }
                    case EMR_POLYLINE16 r when r.Points.Length >= 2:
                    {
                        var pts = Points(r.Points);
                        using (var path = OpenPolyline(pts)) Emit(path, false, true);
                        dc.CurrentPoint = pts[pts.Length - 1];
                        break;
                    }
                    case EMR_POLYLINETO r when r.Points.Length >= 1:
                        ContinueLine(Points(r.Points));
                        break;
                    case EMR_POLYLINETO16 r when r.Points.Length >= 1:
                        ContinueLine(Points(r.Points));
                        break;
                    case EMR_POLYBEZIER r when r.Points.Length >= 4:
                    {
                        var pts = Points(r.Points);
                        using (var path = Bezier(pts)) Emit(path, false, true);
                        dc.CurrentPoint = pts[pts.Length - 1];
                        break;
                    }
                    case EMR_POLYBEZIER16 r when r.Points.Length >= 4:
                    {
                        var pts = Points(r.Points);
                        using (var path = Bezier(pts)) Emit(path, false, true);
                        dc.CurrentPoint = pts[pts.Length - 1];
                        break;
                    }
                    case EMR_POLYBEZIERTO r when r.Points.Length >= 3:
                        ContinueBezier(Points(r.Points));
                        break;
                    case EMR_POLYBEZIERTO16 r when r.Points.Length >= 3:
                        ContinueBezier(Points(r.Points));
                        break;
                    case EMR_POLYGON r when r.Points.Length >= 2:
                        using (var path = ClosedPolygon(Points(r.Points))) Emit(path, true, true);
                        break;
                    case EMR_POLYGON16 r when r.Points.Length >= 2:
                        using (var path = ClosedPolygon(Points(r.Points))) Emit(path, true, true);
                        break;
                    case EMR_POLYPOLYGON r:
                        using (var path = Many(Points(r.Points), r.PolyCounts, true)) Emit(path, true, true);
                        break;
                    case EMR_POLYPOLYGON16 r:
                        using (var path = Many(Points(r.Points), r.PolyCounts, true)) Emit(path, true, true);
                        break;
                    case EMR_POLYPOLYLINE r:
                        using (var path = Many(Points(r.Points), r.PolyCounts, false)) Emit(path, false, true);
                        break;
                    case EMR_POLYPOLYLINE16 r:
                        using (var path = Many(Points(r.Points), r.PolyCounts, false)) Emit(path, false, true);
                        break;
                    case EMR_POLYDRAW r:
                        PolyDraw(Points(r.Points), r.AbTypes);
                        break;
                    case EMR_POLYDRAW16 r:
                        PolyDraw(Points(r.Points), r.AbTypes);
                        break;
                    case EMR_RECTANGLE r:
                        using (var path = new GraphicsPath())
                        {
                            path.AddPolygon(RectPoints(r.Box.Left, r.Box.Top, r.Box.Right, r.Box.Bottom));
                            Emit(path, true, true);
                        }
                        break;
                    case EMR_ROUNDRECT r:
                        using (var path = RoundRectangle(r.Box.Left, r.Box.Top, r.Box.Right, r.Box.Bottom, Math.Abs((double)r.Corner.cx), Math.Abs((double)r.Corner.cy)))
                            Emit(path, true, true);
                        break;
                    case EMR_ELLIPSE r:
                        using (var path = new GraphicsPath())
                        {
                            path.AddEllipse(Normalized(r.Box.Left, r.Box.Top, r.Box.Right, r.Box.Bottom));
                            Emit(path, true, true);
                        }
                        break;
                    case EMR_ARC r:
                        Arc(r.Box, r.Start, r.End, ArcKind.Arc, false);
                        break;
                    case EMR_ARCTO r:
                        Arc(r.Box, r.Start, r.End, ArcKind.Arc, true);
                        break;
                    case EMR_PIE r:
                        Arc(r.Box, r.Start, r.End, ArcKind.Pie, false);
                        break;
                    case EMR_CHORD r:
                        Arc(r.Box, r.Start, r.End, ArcKind.Chord, false);
                        break;
                    case EMR_ANGLEARC r:
                        AngleArc(r);
                        break;
                    case EMR_SETPIXELV r:
                        painter.PaintPixel(L2O(), r.Position.x, r.Position.y, ToColor(r.Color));
                        break;
                    case EMR_EXTFLOODFILL _:
                        log.Note("FloodFillNotPlayed");
                        break;

                    // ── path bracket ──
                    case EMR_BEGINPATH _:
                        bracket?.Dispose();
                        bracket = new GraphicsPath();
                        figureOpen = false;
                        break;
                    case EMR_ENDPATH _:
                        // the path stays for the record that uses it
                        break;
                    case EMR_ABORTPATH _:
                        bracket?.Dispose();
                        bracket = null;
                        break;
                    case EMR_CLOSEFIGURE _:
                        bracket?.CloseFigure();
                        figureOpen = false;
                        break;
                    case EMR_WIDENPATH _:
                        log.Note("WidenPathNotPlayed");
                        break;
                    case EMR_STROKEPATH _:
                        UsePath(false, true);
                        break;
                    case EMR_FILLPATH _:
                        UsePath(true, false);
                        break;
                    case EMR_STROKEANDFILLPATH _:
                        UsePath(true, true);
                        break;
                    case EMR_SELECTCLIPPATH r:
                        if (bracket != null && bracket.PointCount > 0)
                        {
                            using var region = new Region(bracket);
                            ApplyClip(ctx, entryClip, r.RegionMode, region);
                        }
                        bracket?.Dispose();
                        bracket = null; // the bracket is used up
                        break;

                    // ── clip ──
                    case EMR_INTERSECTCLIPRECT r:
                    {
                        using var area2 = painter.RegionOfRect(L2O(), r.Clip.Left, r.Clip.Top, r.Clip.Right, r.Clip.Bottom);
                        ctx.IntersectClip(area2);
                        break;
                    }
                    case EMR_EXCLUDECLIPRECT r:
                    {
                        using var area2 = painter.RegionOfRect(L2O(), r.Clip.Left, r.Clip.Top, r.Clip.Right, r.Clip.Bottom);
                        ctx.ExcludeClip(area2);
                        break;
                    }
                    case EMR_OFFSETCLIPRGN r:
                    {
                        var a = L2O();
                        var o0 = a.Apply(0, 0);
                        var o1 = a.Apply(r.XOffset, r.YOffset);
                        ctx.TranslateClip(o1.X - o0.X, o1.Y - o0.Y);
                        break;
                    }
                    case EMR_EXTSELECTCLIPRGN r:
                        SelectClipRegion((RegionMode)r.RegionMode, r.RegionData);
                        break;

                    // ── regions ──
                    case EMR_FILLRGN r:
                        if (objects.TryGetValue(r.IhBrush, out object? fillBrush) && fillBrush is GdiBrush fb)
                        {
                            var keep = dc.Brush; dc.Brush = fb;
                            PaintRegion(painter, dc, L2O(), RegionFromData(r.RegionData), true, false);
                            dc.Brush = keep;
                        }
                        break;
                    case EMR_PAINTRGN r:
                        PaintRegion(painter, dc, L2O(), RegionFromData(r.RegionData), true, false);
                        break;
                    case EMR_FRAMERGN r:
                        if (objects.TryGetValue(r.IhBrush, out object? frameBrush) && frameBrush is GdiBrush frb)
                        {
                            var keepPen = dc.Pen;
                            dc.Pen = new GdiPen { Color = frb.Color, Width = Math.Max(1.0, Math.Abs((double)r.Width)) };
                            PaintRegion(painter, dc, L2O(), RegionFromData(r.RegionData), false, true);
                            dc.Pen = keepPen;
                        }
                        break;
                    case EMR_INVERTRGN _:
                        log.Note("RasterOperationApproximated");
                        break;

                    // ── text ──
                    case EMR_EXTTEXTOUTW r:
                        Text(r.EmrText, true);
                        break;
                    case EMR_EXTTEXTOUTA r:
                        Text(r.EmrText, false);
                        break;
                    case EMR_POLYTEXTOUTW r:
                        if (r.EmrTexts != null) foreach (var t in r.EmrTexts) Text(t, true);
                        break;
                    case EMR_POLYTEXTOUTA r:
                        if (r.EmrTexts != null) foreach (var t in r.EmrTexts) Text(t, false);
                        break;
                    case EMR_SMALLTEXTOUT r:
                        SmallText(r);
                        break;

                    // ── bitmaps ──
                    case EMR_STRETCHDIBITS r:
                    {
                        bool bottomUp = IsBottomUp(r.BmiSrc);
                        var bitmap = DibDecoder.Decode(r.BmiSrc, r.BitsSrc);
                        DrawDib(painter, dc, L2O(), bitmap, r.XDest, r.YDest, r.CxDest, r.CyDest, r.XSrc, r.YSrc, r.CxSrc, r.CySrc, (uint)r.BitBltRasterOperation, log, bottomUp);
                        break;
                    }
                    case EMR_SETDIBITSTODEVICE r:
                    {
                        bool bottomUp = IsBottomUp(r.BmiSrc);
                        var bitmap = DibDecoder.Decode(r.BmiSrc, r.BitsSrc);
                        DrawDib(painter, dc, L2O(), bitmap, r.XDest, r.YDest, r.CxSrc, r.CySrc, r.XSrc, r.YSrc, r.CxSrc, r.CySrc, GdiPainter.SRCCOPY, log, bottomUp);
                        break;
                    }
                    case EMR_BITBLT r:
                        if (r.BmiSrc != null && r.BmiSrc.Length > 0 && r.BitsSrc != null && r.BitsSrc.Length > 0)
                            DrawDib(painter, dc, L2O(), DibDecoder.Decode(r.BmiSrc, r.BitsSrc), r.XDest, r.YDest, r.CxDest, r.CyDest, r.XSrc, r.YSrc, r.CxDest, r.CyDest,
                                (uint)r.BitBltRasterOperation, log, IsBottomUp(r.BmiSrc));
                        else
                            RopFill(painter, dc, L2O(), r.XDest, r.YDest, r.CxDest, r.CyDest, (uint)r.BitBltRasterOperation);
                        break;
                    case EMR_STRETCHBLT r:
                        if (r.BmiSrc != null && r.BmiSrc.Length > 0 && r.BitsSrc != null && r.BitsSrc.Length > 0)
                            DrawDib(painter, dc, L2O(), DibDecoder.Decode(r.BmiSrc, r.BitsSrc), r.XDest, r.YDest, r.CxDest, r.CyDest, r.XSrc, r.YSrc, r.CxSrc, r.CySrc,
                                (uint)r.BitBltRasterOperation, log, IsBottomUp(r.BmiSrc));
                        else
                            RopFill(painter, dc, L2O(), r.XDest, r.YDest, r.CxDest, r.CyDest, (uint)r.BitBltRasterOperation);
                        break;
                    case EMR_ALPHABLEND r:
                    {
                        // the alpha is in the bitmap when the blend function says AC_SRC_ALPHA (bit 24); a constant alpha below 255 is not applied
                        bool perPixel = (r.BlendOperation & 0x01000000u) != 0;
                        if (((r.BlendOperation >> 16) & 0xFF) != 255) log.Note("ConstantAlphaIgnored");
                        DrawDib(painter, dc, L2O(), DibDecoder.Decode(r.BmiSrc, r.BitsSrc, perPixel), r.XDest, r.YDest, r.CxDest, r.CyDest, r.XSrc, r.YSrc, r.CxSrc, r.CySrc,
                            GdiPainter.SRCCOPY, log, IsBottomUp(r.BmiSrc));
                        break;
                    }
                    case EMR_TRANSPARENTBLT r:
                    {
                        var bitmap = DibDecoder.Decode(r.BmiSrc, r.BitsSrc);
                        if (bitmap != null)
                        {
                            var keyed = ColorKey(bitmap, Color.FromArgb(255, (int)(r.ColorTransparent & 0xFF), (int)((r.ColorTransparent >> 8) & 0xFF), (int)((r.ColorTransparent >> 16) & 0xFF)));
                            bitmap.Dispose();
                            bitmap = keyed;
                        }
                        DrawDib(painter, dc, L2O(), bitmap, r.XDest, r.YDest, r.CxDest, r.CyDest, r.XSrc, r.YSrc, r.CxSrc, r.CySrc, GdiPainter.SRCCOPY, log, IsBottomUp(r.BmiSrc));
                        break;
                    }
                    case EMR_MASKBLT _:
                    case EMR_PLGBLT _:
                        log.Note("MaskedBitmapNotPlayed");
                        break;
                    case EMR_GRADIENTFILL r:
                        GradientFill(r);
                        break;
                }
            }

            bracket?.Dispose();

            // ── local helpers (they use the state above) ──

            GraphicsPath OpenPolyline(PointF[] pts)
            {
                var path = new GraphicsPath();
                path.AddLines(pts);
                return path;
            }

            GraphicsPath ClosedPolygon(PointF[] pts)
            {
                var path = new GraphicsPath();
                path.AddPolygon(pts);
                return path;
            }

            GraphicsPath Many(PointF[] pts, uint[] counts, bool closed)
            {
                var path = new GraphicsPath();
                int at = 0;
                foreach (uint c in counts)
                {
                    if (c > int.MaxValue || at + (int)c > pts.Length) break;
                    if (c >= 2)
                    {
                        var part = new PointF[c];
                        Array.Copy(pts, at, part, 0, (int)c);
                        path.StartFigure();
                        if (closed) path.AddPolygon(part); else path.AddLines(part);
                    }

                    at += (int)c;
                }

                return path;
            }

            // segments from the current point on: in a bracket they extend the figure that is open, otherwise they are drawn
            void LineThrough(PointF[] pts)
            {
                if (bracket != null)
                {
                    using var matrix = L2O().ToMatrix();
                    var mapped = (PointF[])pts.Clone();
                    matrix.TransformPoints(mapped);
                    if (!figureOpen) bracket.StartFigure();
                    bracket.AddLines(mapped);
                    figureOpen = true;
                }
                else
                {
                    using var path = OpenPolyline(pts);
                    painter.Paint(dc, L2O(), path, false, true);
                }
            }

            void ContinueLine(PointF[] pts)
            {
                var all = new PointF[pts.Length + 1];
                all[0] = dc.CurrentPoint;
                Array.Copy(pts, 0, all, 1, pts.Length);
                LineThrough(all);
                dc.CurrentPoint = pts[pts.Length - 1];
            }

            void ContinueBezier(PointF[] pts)
            {
                var all = new PointF[pts.Length + 1];
                all[0] = dc.CurrentPoint;
                Array.Copy(pts, 0, all, 1, pts.Length);
                if (bracket != null)
                {
                    using var matrix = L2O().ToMatrix();
                    var mapped = (PointF[])all.Clone();
                    matrix.TransformPoints(mapped);
                    if (!figureOpen) bracket.StartFigure();
                    for (int i = 0; i + 3 < mapped.Length; i += 3) bracket.AddBezier(mapped[i], mapped[i + 1], mapped[i + 2], mapped[i + 3]);
                    figureOpen = true;
                }
                else
                {
                    using var path = Bezier(all);
                    painter.Paint(dc, L2O(), path, false, true);
                }

                dc.CurrentPoint = pts[pts.Length - 1];
            }

            void PolyDraw(PointF[] pts, byte[] types)
            {
                if (types == null || types.Length < pts.Length) return;
                var path = new GraphicsPath();
                PointF cp = dc.CurrentPoint;
                bool open = false;
                for (int i = 0; i < pts.Length; i++)
                {
                    int t = types[i] & 0x06;
                    if (t == 0x06) { path.StartFigure(); cp = pts[i]; open = false; }
                    else if (t == 0x02) { path.AddLine(cp, pts[i]); cp = pts[i]; open = true; }
                    else if (t == 0x04 && i + 2 < pts.Length)
                    {
                        path.AddBezier(cp, pts[i], pts[i + 1], pts[i + 2]);
                        cp = pts[i + 2]; i += 2; open = true;
                    }

                    if ((types[i] & 0x01) != 0 && open) { path.CloseFigure(); open = false; }
                }

                dc.CurrentPoint = cp;
                using (path) Emit(path, false, true);
            }

            void Arc(RectL box, Metafile.Wmf.Objects.PointL start, Metafile.Wmf.Objects.PointL end, ArcKind kind, bool lineTo)
            {
                // the arc runs counter-clockwise unless the direction was set clockwise: the other way is the same arc with start and end exchanged
                var s = arcDirection == 2 ? end : start;
                var e = arcDirection == 2 ? start : end;
                if (bracket != null || lineTo)
                {
                    // drawn into a bracket (or joined to the current point): build it in output pixels
                    var a = L2O();
                    var path = ArcPath(a, box.Left, box.Top, box.Right, box.Bottom, s.x, s.y, e.x, e.y, kind);
                    if (path == null) return;
                    using (path)
                    {
                        if (lineTo)
                        {
                            var first = path.PathPoints.Length > 0 ? path.PathPoints[0] : a.Apply(dc.CurrentPoint);
                            using var join = new GraphicsPath();
                            join.AddLine(a.Apply(dc.CurrentPoint), first);
                            join.AddPath(path, true);
                            if (bracket != null) { if (!figureOpen) bracket.StartFigure(); bracket.AddPath(join, true); figureOpen = true; }
                            else painter.PaintOutput(dc, a, join, false, true);
                            var last = path.PathPoints.Length > 0 ? path.PathPoints[path.PathPoints.Length - 1] : first;
                            var back = a.Inverse().Apply(last);
                            dc.CurrentPoint = back;
                        }
                        else
                        {
                            bracket!.StartFigure();
                            bracket.AddPath(path, false);
                            figureOpen = false;
                        }
                    }
                }
                else
                {
                    PaintArc(painter, dc, L2O(), box.Left, box.Top, box.Right, box.Bottom, s.x, s.y, e.x, e.y, kind);
                }
            }

            void AngleArc(EMR_ANGLEARC r)
            {
                // a line from the current point to the start of the arc, then the arc (angles counter-clockwise, in degrees)
                double cx = r.Center.x, cy = r.Center.y, rad = r.Radius;
                double a0 = r.StartAngle * Math.PI / 180;
                var startPoint = new PointF((float)(cx + rad * Math.Cos(a0)), (float)(cy - rad * Math.Sin(a0)));
                using var path = new GraphicsPath();
                path.AddLine(dc.CurrentPoint, startPoint);
                path.AddArc((float)(cx - rad), (float)(cy - rad), (float)(2 * rad), (float)(2 * rad), -r.StartAngle, -r.SweepAngle);
                Emit(path, false, true);
                double a1 = (r.StartAngle + r.SweepAngle) * Math.PI / 180;
                dc.CurrentPoint = new PointF((float)(cx + rad * Math.Cos(a1)), (float)(cy - rad * Math.Sin(a1)));
            }

            void UsePath(bool fill, bool stroke)
            {
                if (bracket != null && bracket.PointCount > 0) painter.PaintOutput(dc, L2O(), bracket, fill, stroke);
                bracket?.Dispose();
                bracket = null;
            }

            void SelectClipRegion(RegionMode mode, byte[] data)
            {
                if (data == null || data.Length < 32)
                {
                    if (mode == RegionMode.RGN_COPY) ctx.SetClip(entryClip, CombineMode.Replace);
                    return;
                }

                using var region = painter.RegionOf(L2O(), RegionFromData(data));
                ApplyClip(ctx, entryClip, mode, region);
            }

            void Text(Metafile.Emf.Objects.EmrText? t, bool unicode)
            {
                if (t == null || t.Chars == 0 || t.OutputString == null) return;
                int options2 = (int)t.Options;
                if ((options2 & 0x10) != 0) { log.Note("GlyphIndexTextNotPlayed"); return; }
                int count = (int)Math.Min(t.Chars, (uint)(unicode ? t.OutputString.Length / 2 : t.OutputString.Length));
                string text = unicode ? Encoding.Unicode.GetString(t.OutputString, 0, count * 2) : Encoding.GetEncoding("iso-8859-1").GetString(t.OutputString, 0, count);
                int[]? advances = null;
                if (t.OutputDx != null && t.OutputDx.Length >= 4)
                {
                    bool pdy = (options2 & 0x2000) != 0;
                    int available = t.OutputDx.Length / 4;
                    int step = pdy ? 2 : 1;
                    var list = new List<int>();
                    for (int i = 0; i < count && i * step < available; i++) list.Add(BitConverter.ToInt32(t.OutputDx, i * step * 4));
                    if (list.Count == count) advances = list.ToArray();
                }

                var a = L2O();
                bool hasRect = (options2 & 6) != 0;
                if ((options2 & 2) != 0 && hasRect)
                {
                    using var path = new GraphicsPath();
                    path.AddPolygon(RectPoints(t.Rectangle.Left, t.Rectangle.Top, t.Rectangle.Right, t.Rectangle.Bottom));
                    var keep = dc.Brush; dc.Brush = new GdiBrush { Color = dc.BackgroundColor };
                    painter.Paint(dc, a, path, true, false);
                    dc.Brush = keep;
                }

                if ((options2 & 4) != 0 && hasRect)
                {
                    var state = ctx.Save();
                    using var clipArea = painter.RegionOfRect(a, t.Rectangle.Left, t.Rectangle.Top, t.Rectangle.Right, t.Rectangle.Bottom);
                    ctx.IntersectClip(clipArea);
                    painter.DrawText(dc, a, text, t.Reference.x, t.Reference.y, advances);
                    ctx.Restore(state);
                }
                else
                {
                    painter.DrawText(dc, a, text, t.Reference.x, t.Reference.y, advances);
                }
            }

            void SmallText(EMR_SMALLTEXTOUT r)
            {
                if (r.Chars == 0 || r.TextBytes == null) return;
                bool small = ((uint)r.FuOptions & 0x200) != 0; // ETO_SMALL_CHARS: one byte per character
                int count = (int)Math.Min(r.Chars, (uint)(small ? r.TextBytes.Length : r.TextBytes.Length / 2));
                string text = small ? Encoding.GetEncoding("iso-8859-1").GetString(r.TextBytes, 0, count) : Encoding.Unicode.GetString(r.TextBytes, 0, count * 2);
                painter.DrawText(dc, L2O(), text, r.Reference.x, r.Reference.y, null);
            }

            void GradientFill(EMR_GRADIENTFILL r)
            {
                if (r.Vertices == null) return;
                if (r.GradientRectangles != null && r.GradientRectangles.Length > 0)
                {
                    foreach (var g in r.GradientRectangles)
                    {
                        if (g.UpperLeft >= r.Vertices.Length || g.LowerRight >= r.Vertices.Length) continue;
                        var v1 = r.Vertices[g.UpperLeft];
                        var v2 = r.Vertices[g.LowerRight];
                        using var path = new GraphicsPath();
                        path.AddPolygon(RectPoints(v1.X, v1.Y, v2.X, v2.Y));
                        var keep = dc.Brush;
                        dc.Brush = new GdiBrush { Color = AverageColor(v1, v2) };
                        painter.Paint(dc, L2O(), path, true, false);
                        dc.Brush = keep;
                    }

                    log.Note("GradientApproximatedByAverageColor");
                }
                else if (r.GradientTriangles != null)
                {
                    foreach (var g in r.GradientTriangles)
                    {
                        if (g.Vertex1 >= r.Vertices.Length || g.Vertex2 >= r.Vertices.Length || g.Vertex3 >= r.Vertices.Length) continue;
                        var v1 = r.Vertices[g.Vertex1]; var v2 = r.Vertices[g.Vertex2]; var v3 = r.Vertices[g.Vertex3];
                        using var path = new GraphicsPath();
                        path.AddPolygon(new[] { new PointF(v1.X, v1.Y), new PointF(v2.X, v2.Y), new PointF(v3.X, v3.Y) });
                        var keep = dc.Brush;
                        dc.Brush = new GdiBrush { Color = AverageColor(v1, v2, v3) };
                        painter.Paint(dc, L2O(), path, true, false);
                        dc.Brush = keep;
                    }

                    log.Note("GradientApproximatedByAverageColor");
                }
            }
        }

        /// <summary>Renders an EMF document to a raster bitmap (the compatibility entry).</summary>
        public static void Render(Metafile.MetafileDocument document, Bitmap target, Rectangle logicalBounds)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (target == null) throw new ArgumentNullException(nameof(target));
            using var graphics = Graphics.FromImage(target);
            graphics.AntiAliasAtCorners = true;
            Play(document, graphics, logicalBounds);
        }

        // ── helpers ─────────────────────────────────────────────────────────

        private static bool IsEmfPlusComment(EMR_COMMENT record)
        {
            var data = record.CommentData;
            return data != null && data.Length >= 4 && BitConverter.ToUInt32(data, 0) == 0x2B464D45;
        }

        private static GraphicsPath Bezier(PointF[] pts)
        {
            var path = new GraphicsPath();
            for (int i = 0; i + 3 < pts.Length; i += 3) path.AddBezier(pts[i], pts[i + 1], pts[i + 2], pts[i + 3]);
            return path;
        }

        // a clip region by its mode: RGN_COPY replaces the clip, RGN_AND intersects, RGN_OR adds, RGN_DIFF removes, RGN_XOR is the exclusive or
        private static void ApplyClip(IDrawingContext ctx, Region entryClip, RegionMode mode, Region region)
        {
            switch (mode)
            {
                case RegionMode.RGN_COPY:
                    // a copy replaces the clip by the region, within the picture that the caller allows
                    ctx.SetClip(entryClip, CombineMode.Replace);
                    ctx.SetClip(region, CombineMode.Intersect);
                    break;
                case RegionMode.RGN_AND: ctx.SetClip(region, CombineMode.Intersect); break;
                case RegionMode.RGN_OR: ctx.SetClip(region, CombineMode.Union); break;
                case RegionMode.RGN_XOR: ctx.SetClip(region, CombineMode.Xor); break;
                case RegionMode.RGN_DIFF: ctx.SetClip(region, CombineMode.Exclude); break;
            }
        }

        // the rectangles of region data (a RGNDATAHEADER of 32 bytes, then RECTL after RECTL), in logical units
        private static GdiRegion RegionFromData(byte[]? data)
        {
            var region = new GdiRegion();
            if (data == null || data.Length < 32) return region;
            uint count = BitConverter.ToUInt32(data, 8);
            for (int i = 0; i < count && 32 + (i + 1) * 16 <= data.Length; i++)
            {
                int o = 32 + i * 16;
                region.Rectangles.Add((BitConverter.ToInt32(data, o), BitConverter.ToInt32(data, o + 4), BitConverter.ToInt32(data, o + 8), BitConverter.ToInt32(data, o + 12)));
            }

            return region;
        }

        private static GraphicsPath? ArcPath(Affine l2o, double l, double t, double r, double b, double xs, double ys, double xe, double ye, ArcKind kind)
        {
            if (!l2o.IsInvertible) return null;
            var box = l2o.MapRect(l, t, r, b);
            if (box.Width <= 0 || box.Height <= 0) return null;
            var c = new PointF(box.X + box.Width / 2, box.Y + box.Height / 2);
            var s = l2o.Apply(xs, ys);
            var e = l2o.Apply(xe, ye);
            double a1 = Math.Atan2((s.Y - c.Y) / (box.Height / 2), (s.X - c.X) / (box.Width / 2)) * 180 / Math.PI;
            double a2 = Math.Atan2((e.Y - c.Y) / (box.Height / 2), (e.X - c.X) / (box.Width / 2)) * 180 / Math.PI;
            double sweep = a2 - a1;
            if (sweep > 0) sweep -= 360;
            if (Math.Abs(sweep) < 1e-6) sweep = -360;
            var path = new GraphicsPath();
            if (kind == ArcKind.Pie) path.AddPie(box.X, box.Y, box.Width, box.Height, (float)a1, (float)sweep);
            else
            {
                path.AddArc(box.X, box.Y, box.Width, box.Height, (float)a1, (float)sweep);
                if (kind == ArcKind.Chord) path.CloseFigure();
            }

            return path;
        }

        private static PointF[] Points(Metafile.Wmf.Objects.PointL[] pts)
        {
            var result = new PointF[pts.Length];
            for (int i = 0; i < pts.Length; i++) result[i] = new PointF(pts[i].x, pts[i].y);
            return result;
        }

        private static PointF[] Points(Metafile.Wmf.Objects.PointS[] pts)
        {
            var result = new PointF[pts.Length];
            for (int i = 0; i < pts.Length; i++) result[i] = new PointF(pts[i].x, pts[i].y);
            return result;
        }

        private static Color ToColor(Metafile.Wmf.Objects.ColorRef c) => Color.FromArgb(255, c.Red, c.Green, c.Blue);

        private static Color FromColorRef(uint c) => Color.FromArgb(255, (int)(c & 0xFF), (int)((c >> 8) & 0xFF), (int)((c >> 16) & 0xFF));

        private static Color AverageColor(params Metafile.Emf.Objects.TriVertex[] v)
        {
            int r = 0, g = 0, b = 0;
            foreach (var x in v) { r += x.Red >> 8; g += x.Green >> 8; b += x.Blue >> 8; }
            return Color.FromArgb(255, r / v.Length, g / v.Length, b / v.Length);
        }

        // BITMAPINFOHEADER.biHeight positive: the rows are stored bottom-up
        private static bool IsBottomUp(byte[]? bmi)
            => bmi == null || bmi.Length < 12 || BitConverter.ToUInt32(bmi, 0) == 12 || bmi.Length < 12 || BitConverter.ToInt32(bmi, 8) > 0;

        private static Bitmap ColorKey(Bitmap source, Color key)
        {
            var copy = new Bitmap(source.Width, source.Height, DRIT.Drawing.Enums.PixelFormat.Format32bppArgb);
            if ((long)source.Width * source.Height > 4_000_000) return copy;
            for (int y = 0; y < source.Height; y++)
            {
                for (int x = 0; x < source.Width; x++)
                {
                    var c = source.GetPixel(x, y);
                    copy.SetPixel(x, y, c.R == key.R && c.G == key.G && c.B == key.B ? Color.Transparent : c);
                }
            }

            return copy;
        }

        private static GdiPen MakePen(EMR_CREATEPEN r)
        {
            int style = Convert.ToInt32(r.PenStyle) & 0xF;
            return new GdiPen
            {
                Color = ToColor(r.ColorRef),
                Width = Math.Abs((double)r.WidthX),
                IsNull = style == 5,
                Style = style <= 4 ? style : 0,
                InsideFrame = style == 6,
            };
        }

        // an extended pen: the style word holds the kind (user style dashes, null), the type (cosmetic or geometric), the end cap and the join
        private static GdiPen MakePen(EMR_EXTCREATEPEN r)
        {
            uint style = r.PenStyle;
            int kind = (int)(style & 0xF);
            bool geometric = (style & 0xF0000) == 0x10000;
            double[]? user = null;
            if (kind == 7 && r.StyleEntries != null && r.StyleEntries.Length > 0)
            {
                user = new double[r.StyleEntries.Length];
                for (int i = 0; i < user.Length; i++) user[i] = r.StyleEntries[i];
            }

            return new GdiPen
            {
                Color = FromColorRef(r.ColorRef),
                Width = geometric ? r.Width : 0,
                Cosmetic = !geometric,
                Geometric = geometric,
                IsNull = kind == 5 || r.BrushStyle == 1,
                Style = kind <= 4 || kind == 7 ? kind : 0,
                InsideFrame = kind == 6,
                EndCap = (int)(style & 0xF00),
                Join = (int)(style & 0xF000),
                UserStyle = user,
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

        private static GdiBrush MakePatternBrush(byte[]? bmi, byte[]? bits, bool mono = false)
        {
            var brush = new GdiBrush { Color = Color.Gray, Mono = mono };
            var image = DibDecoder.Decode(bmi, bits);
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

        // the stock objects: brushes 0-5, pens 6-8, fonts 10-14, 16, 17; the device colour brush and pen (18, 19) are white and black as the records that set them are not read
        private static object? Stock(uint index)
        {
            switch (index)
            {
                case 0: return new GdiBrush { Color = Color.White };
                case 1: return new GdiBrush { Color = Color.FromArgb(255, 192, 192, 192) };
                case 2: return new GdiBrush { Color = Color.FromArgb(255, 128, 128, 128) };
                case 3: return new GdiBrush { Color = Color.FromArgb(255, 64, 64, 64) };
                case 4: return new GdiBrush { Color = Color.Black };
                case 5: return new GdiBrush { IsNull = true };
                case 18: return new GdiBrush { Color = Color.White };
                case 6: return new GdiPen { Color = Color.White, Width = 0 };
                case 7: return new GdiPen { Color = Color.Black, Width = 0 };
                case 8: return new GdiPen { IsNull = true };
                case 19: return new GdiPen { Color = Color.Black, Width = 0 };
                case 10: case 11: case 12: case 13: case 14: case 16: case 17: return new GdiFont();
                default: return null;
            }
        }
    }
}
