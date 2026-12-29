using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;
using DRIT.Drawing.Rendering.Gdi;
using DRIT.Drawing.Text;
using DRITFont = DRIT.Drawing.Text.Font;

namespace DRIT.Drawing.Rendering.EmfPlus
{
    /// <summary>
    /// Plays EMF+ records (GDI+ calls: brushes, pens, paths, regions, images, fonts, transformations, clips, containers) onto an <see cref="IDrawingContext"/>.
    /// The state is what GDI+ keeps: the world transformation, the page transformation (unit and scale), the clip, and the stack of saved states and containers.
    /// Everything is drawn with the transformation of the context set to the total of these, so a pen is as wide in the world as the file says.
    /// </summary>
    internal sealed class EmfPlusPlayer
    {
        private const int MaxNesting = 4;

        [ThreadStatic] private static int s_nesting;

        private sealed class State
        {
            public Affine World = Affine.Identity;
            public int PageUnit = 2;
            public double PageScale = 1;

            /// <summary>The map from the device space of the current container to the output: the base of the file, or what a container sets up.</summary>
            public Affine Container;

            public State Clone() => (State)MemberwiseClone();
        }

        private readonly IDrawingContext _ctx;
        private readonly PlaybackOptions _options;
        private readonly PlaybackLog _log;
        private readonly EmfPlusScript _script;
        private readonly Region _entryClip;
        private readonly RectangleF _area;
        private readonly Affine _baseMap;
        private readonly double _baseScale;
        private readonly object?[] _objects = new object?[256];
        private readonly Dictionary<uint, (State State, GraphicsState Graphics)> _saved = new();
        private State _state;
        private readonly Affine _outer; // the transformation the context has when the playback starts (a nested picture is played inside one)
        private bool _identity = true;

        /// <summary>The EMF+ player: <paramref name="deviceToOutput"/> maps the device units of the EMF header to the output pixels; <paramref name="perMmX"/> and <paramref name="perMmY"/> are the device units per millimetre.</summary>
        public EmfPlusPlayer(IDrawingContext ctx, EmfPlusScript script, PlaybackOptions options, PlaybackLog log, Region entryClip, RectangleF area,
            Affine deviceToOutput, double perMmX, double perMmY)
        {
            _ctx = ctx;
            _script = script;
            _options = options;
            _log = log;
            _entryClip = entryClip;
            _area = area;

            // GDI+ takes the coordinates of EMF+ records for device units of the reference device of the EMF header (measured by GDI+ on files whose header dpi
            // and device resolution differ: the dpi of the EMF+ header only converts the page units inch, point, millimetre and document to device units)
            _baseMap = deviceToOutput;
            _baseScale = Math.Max(0.01, _baseMap.MeanScale);
            var e = ctx.Transform.Elements;
            _outer = new Affine(e[0], e[1], e[2], e[3], e[4], e[5]);
            _state = new State { Container = _baseMap };
        }

        /// <summary>After a GetDC record the EMF records that follow are drawn by the caller, up to the next EMF+ record.</summary>
        public bool GetDcRequested { get; private set; }

        /// <summary>Plays the records of one EMF comment.</summary>
        public void Play(List<PlusOp> ops, ref int budget)
        {
            if (s_nesting >= MaxNesting) { _log.Note("EmfPlusNestingLimitReached"); return; }
            s_nesting++;
            GetDcRequested = false;
            try
            {
                foreach (var op in ops)
                {
                    if (--budget < 0) { _log.Note("RecordLimitReached"); break; }
                    try
                    {
                        Execute(op);
                    }
                    catch (Exception e) when (e is InvalidDataException or EndOfStreamException or ArgumentException or InvalidOperationException or OverflowException
                        or NotSupportedException or IndexOutOfRangeException or NullReferenceException)
                    {
                        _log.Note("EmfPlusRecordInvalid");
                    }
                }
            }
            finally
            {
                s_nesting--;
                UseIdentity();
            }
        }

        // ── state ────────────────────────────────────────────────────────────

        private double UnitPixels(int unit, double dpi) => unit switch
        {
            3 => dpi / 72,
            4 => dpi,
            5 => dpi / 300,
            6 => dpi / 25.4,
            _ => 1,
        };

        private Affine PageToDevice()
        {
            int unit = _state.PageUnit;
            return Affine.Scaling(UnitPixels(unit, _script.DpiX) * _state.PageScale, UnitPixels(unit, _script.DpiY) * _state.PageScale);
        }

        /// <summary>World units to output pixels.</summary>
        private Affine Total() => Affine.Then(_state.World, Affine.Then(PageToDevice(), _state.Container));

        private void UseTotal()
        {
            _ctx.Transform = Affine.Then(Total(), _outer).ToMatrix();
            _identity = false;
        }

        private void UseIdentity()
        {
            if (_identity) return;
            _ctx.Transform = _outer.ToMatrix();
            _identity = true;
        }

        private object? Object(uint id) => id < _objects.Length ? _objects[id] : null;

        // ── the records ──────────────────────────────────────────────────────

        private void Execute(PlusOp op)
        {
            var r = new PlusBytes(op.Data);
            ushort flags = op.Flags;
            switch (op.Type)
            {
                case EmfPlusScript.Header:
                case EmfPlusScript.EndOfFile:
                case EmfPlusScript.Comment:
                case EmfPlusScript.SetTextContrast:
                    break;

                case EmfPlusScript.SetRenderingOrigin:
                    _ctx.RenderingOrigin = new Point(r.I32(), r.I32());
                    break;

                case EmfPlusScript.GetDC:
                    // the GDI records that follow bring their own mapping to the context
                    GetDcRequested = true;
                    UseIdentity();
                    break;

                case EmfPlusScript.Object:
                {
                    int id = flags & 0xFF;
                    _objects[id] = op.Damaged ? null : op.Object;
                    if (op.Object is PlusUnsupportedObject unsupported) _log.Note(unsupported.Code);
                    if (op.Object is PlusPen { HasCustomCap: true }) _log.Note("CustomLineCapNotPlayed");
                    break;
                }

                // ── state ──
                case EmfPlusScript.SetAntiAliasMode:
                    _ctx.SmoothingMode = (flags & 1) != 0 ? SmoothingMode.AntiAlias : ((flags >> 1) & 0x7F) switch
                    {
                        1 => SmoothingMode.HighSpeed,
                        2 => SmoothingMode.HighQuality,
                        3 => SmoothingMode.None,
                        4 or 5 => SmoothingMode.AntiAlias,
                        _ => SmoothingMode.Default,
                    };
                    break;
                case EmfPlusScript.SetTextRenderingHint: _ctx.TextRenderingHint = (TextRenderingHint)(flags & 0xFF); break;
                case EmfPlusScript.SetInterpolationMode: _ctx.InterpolationMode = (InterpolationMode)(flags & 0xFF); break;
                case EmfPlusScript.SetPixelOffsetMode: _ctx.PixelOffsetMode = (PixelOffsetMode)(flags & 0xFF); break;
                case EmfPlusScript.SetCompositingMode:
                    // a source-copy fill replaces the pixels, and with a scene of vector commands it is a blend that the writers cannot express: the picture is blended
                    if ((flags & 0xFF) == 1) _log.Note("CompositingModeApproximated");
                    break;
                case EmfPlusScript.SetCompositingQuality: _ctx.CompositingQuality = (CompositingQuality)(flags & 0xFF); break;

                case EmfPlusScript.Save:
                    _saved[r.U32()] = (_state.Clone(), _ctx.Save());
                    break;
                case EmfPlusScript.Restore:
                    RestoreState(r.U32());
                    break;
                case EmfPlusScript.BeginContainer:
                {
                    var dest = r.ReadRectF();
                    var src = r.ReadRectF();
                    uint index = r.U32();
                    BeginContainer(index, dest, src);
                    break;
                }
                case EmfPlusScript.BeginContainerNoParams:
                    BeginContainer(r.U32(), null, null);
                    break;
                case EmfPlusScript.EndContainer:
                    RestoreState(r.U32());
                    break;

                // ── transformations ──
                case EmfPlusScript.SetWorldTransform: _state.World = r.ReadAffine(); break;
                case EmfPlusScript.ResetWorldTransform: _state.World = Affine.Identity; break;
                case EmfPlusScript.MultiplyWorldTransform: ApplyToWorld(r.ReadAffine(), (flags & 0x2000) != 0); break;
                case EmfPlusScript.TranslateWorldTransform:
                {
                    float dx = r.F32(), dy = r.F32();
                    ApplyToWorld(Affine.Translation(dx, dy), (flags & 0x2000) != 0);
                    break;
                }
                case EmfPlusScript.ScaleWorldTransform:
                {
                    float sx = r.F32(), sy = r.F32();
                    ApplyToWorld(Affine.Scaling(sx, sy), (flags & 0x2000) != 0);
                    break;
                }
                case EmfPlusScript.RotateWorldTransform:
                {
                    double angle = r.F32() * Math.PI / 180;
                    double cos = Math.Cos(angle), sin = Math.Sin(angle);
                    ApplyToWorld(new Affine(cos, sin, -sin, cos, 0, 0), (flags & 0x2000) != 0);
                    break;
                }
                case EmfPlusScript.SetPageTransform:
                {
                    float scale = r.F32();
                    int unit = flags & 0xFF;
                    if (unit is >= 1 and <= 6 && scale > 0)
                    {
                        _state.PageUnit = unit == 1 && !_script.VideoDisplay ? 2 : unit;
                        _state.PageScale = scale;
                    }
                    break;
                }

                // ── clip ──
                case EmfPlusScript.ResetClip:
                    UseIdentity();
                    _ctx.SetClip(_entryClip, CombineMode.Replace);
                    break;
                case EmfPlusScript.SetClipRect:
                {
                    var rect = r.ReadRectF();
                    using var path = new GraphicsPath();
                    path.AddRectangle(NormalRect(rect));
                    ClipWith(path, (CombineMode)((flags >> 8) & 0xF));
                    break;
                }
                case EmfPlusScript.SetClipPath:
                    if (Object((uint)(flags & 0xFF)) is GraphicsPath clipPath) ClipWith(clipPath, (CombineMode)((flags >> 8) & 0xF));
                    break;
                case EmfPlusScript.SetClipRegion:
                    if (Object((uint)(flags & 0xFF)) is Region clipRegion) ClipWith(clipRegion, (CombineMode)((flags >> 8) & 0xF));
                    break;
                case EmfPlusScript.OffsetClip:
                {
                    float dx = r.F32(), dy = r.F32();
                    var t = Total();
                    UseIdentity();
                    _ctx.TranslateClip((float)(t.A * dx + t.C * dy), (float)(t.B * dx + t.D * dy));
                    break;
                }

                // ── drawing ──
                case EmfPlusScript.Clear: Clear(r.Argb()); break;
                case EmfPlusScript.FillRects: FillRects(flags, r); break;
                case EmfPlusScript.DrawRects: DrawRects(flags, r); break;
                case EmfPlusScript.FillPolygon:
                {
                    using var brush = BrushOf(flags, r.U32());
                    int count = r.Count(r.U32(), (flags & 0x4000) != 0 ? 4 : 8);
                    var points = r.Points(count, (flags & 0x4000) != 0, (flags & 0x0800) != 0);
                    using var path = new GraphicsPath();
                    if (count >= 3) path.AddPolygon(points);
                    Fill(brush, path);
                    break;
                }
                case EmfPlusScript.DrawLines:
                {
                    int count = r.Count(r.U32(), (flags & 0x4000) != 0 ? 4 : 8);
                    var points = r.Points(count, (flags & 0x4000) != 0, (flags & 0x0800) != 0);
                    using var path = new GraphicsPath();
                    if (count >= 2) path.AddLines(points);
                    if ((flags & 0x2000) != 0) path.CloseFigure();
                    Stroke((uint)(flags & 0xFF), path);
                    break;
                }
                case EmfPlusScript.FillEllipse:
                {
                    using var brush = BrushOf(flags, r.U32());
                    using var path = new GraphicsPath();
                    path.AddEllipse(NormalRect(Rect(r, flags)));
                    Fill(brush, path);
                    break;
                }
                case EmfPlusScript.DrawEllipse:
                {
                    using var path = new GraphicsPath();
                    path.AddEllipse(NormalRect(Rect(r, flags)));
                    Stroke((uint)(flags & 0xFF), path);
                    break;
                }
                case EmfPlusScript.FillPie:
                {
                    using var brush = BrushOf(flags, r.U32());
                    float start = r.F32(), sweep = r.F32();
                    using var path = new GraphicsPath();
                    { var pie = NormalRect(Rect(r, flags)); path.AddPie(pie.X, pie.Y, pie.Width, pie.Height, start, sweep); }
                    Fill(brush, path);
                    break;
                }
                case EmfPlusScript.DrawPie:
                {
                    float start = r.F32(), sweep = r.F32();
                    using var path = new GraphicsPath();
                    { var pie = NormalRect(Rect(r, flags)); path.AddPie(pie.X, pie.Y, pie.Width, pie.Height, start, sweep); }
                    Stroke((uint)(flags & 0xFF), path);
                    break;
                }
                case EmfPlusScript.DrawArc:
                {
                    float start = r.F32(), sweep = r.F32();
                    using var path = new GraphicsPath();
                    path.AddArc(NormalRect(Rect(r, flags)), start, sweep);
                    Stroke((uint)(flags & 0xFF), path);
                    break;
                }
                case EmfPlusScript.FillRegion:
                    if (Object((uint)(flags & 0xFF)) is Region region)
                    {
                        using var brush = BrushOf(flags, r.U32());
                        FillRegion(brush, region);
                    }
                    break;
                case EmfPlusScript.FillPath:
                    if (Object((uint)(flags & 0xFF)) is GraphicsPath fillPath)
                    {
                        using var brush = BrushOf(flags, r.U32());
                        Fill(brush, fillPath);
                    }
                    break;
                case EmfPlusScript.DrawPath:
                    if (Object((uint)(flags & 0xFF)) is GraphicsPath drawPath) Stroke(r.U32(), drawPath);
                    break;
                case EmfPlusScript.FillClosedCurve:
                {
                    using var brush = BrushOf(flags, r.U32());
                    float tension = r.F32();
                    int count = r.Count(r.U32(), (flags & 0x4000) != 0 ? 4 : 8);
                    var points = r.Points(count, (flags & 0x4000) != 0, (flags & 0x0800) != 0);
                    using var path = new GraphicsPath((flags & 0x2000) != 0 ? FillMode.Winding : FillMode.Alternate);
                    if (count >= 3) path.AddClosedCurve(points, tension);
                    Fill(brush, path);
                    break;
                }
                case EmfPlusScript.DrawClosedCurve:
                {
                    float tension = r.F32();
                    int count = r.Count(r.U32(), (flags & 0x4000) != 0 ? 4 : 8);
                    var points = r.Points(count, (flags & 0x4000) != 0, (flags & 0x0800) != 0);
                    using var path = new GraphicsPath();
                    if (count >= 3) path.AddClosedCurve(points, tension);
                    Stroke((uint)(flags & 0xFF), path);
                    break;
                }
                case EmfPlusScript.DrawCurve:
                {
                    float tension = r.F32();
                    uint offset = r.U32(), segments = r.U32();
                    int count = r.Count(r.U32(), (flags & 0x4000) != 0 ? 4 : 8);
                    var points = r.Points(count, (flags & 0x4000) != 0, false);
                    using var path = new GraphicsPath();
                    if (count >= 2 && offset < count && segments >= 1 && offset + segments < count + 0u) path.AddCurve(points, (int)offset, (int)segments, tension);
                    else if (count >= 2) path.AddCurve(points, tension);
                    Stroke((uint)(flags & 0xFF), path);
                    break;
                }
                case EmfPlusScript.DrawBeziers:
                {
                    int count = r.Count(r.U32(), (flags & 0x4000) != 0 ? 4 : 8);
                    var points = r.Points(count, (flags & 0x4000) != 0, (flags & 0x0800) != 0);
                    using var path = new GraphicsPath();
                    if (count >= 4) path.AddBeziers(points);
                    Stroke((uint)(flags & 0xFF), path);
                    break;
                }
                case EmfPlusScript.DrawImage: DrawImage(flags, r, false); break;
                case EmfPlusScript.DrawImagePoints: DrawImage(flags, r, true); break;
                case EmfPlusScript.DrawString: DrawString(flags, r); break;
                case EmfPlusScript.DrawDriverString: DrawDriverString(flags, r); break;

                default:
                    _log.Note("EmfPlusRecordNotPlayed");
                    break;
            }
        }

        private void ApplyToWorld(Affine m, bool append)
        {
            _state.World = append ? Affine.Then(_state.World, m) : Affine.Then(m, _state.World);
        }

        private void RestoreState(uint index)
        {
            if (!_saved.TryGetValue(index, out var entry)) return;
            UseIdentity();
            _state = entry.State;
            _ctx.Restore(entry.Graphics);
            var gone = new List<uint>();
            foreach (var key in _saved.Keys) if (key >= index) gone.Add(key);
            foreach (var key in gone) _saved.Remove(key);
        }

        // a container: the state is saved as for Save, the world transformation starts again, and the rectangle `src` of the new space is shown in `dest` of the old
        private void BeginContainer(uint index, RectangleF? dest, RectangleF? src)
        {
            _saved[index] = (_state.Clone(), _ctx.Save());
            var parent = Total();
            var map = parent;
            if (dest.HasValue && src.HasValue && src.Value.Width != 0 && src.Value.Height != 0)
            {
                var s = src.Value;
                var d = dest.Value;
                var fit = Affine.Then(Affine.Translation(-s.X, -s.Y), Affine.Then(Affine.Scaling(d.Width / s.Width, d.Height / s.Height), Affine.Translation(d.X, d.Y)));
                map = Affine.Then(fit, parent);
            }

            _state = new State { Container = map };
        }

        // ── clip ─────────────────────────────────────────────────────────────

        private void ClipWith(GraphicsPath worldPath, CombineMode mode)
        {
            using var device = worldPath.Clone();
            using var matrix = Total().ToMatrix();
            device.Transform(matrix);
            using var region = new Region(device);
            ApplyClip(region, mode);
        }

        private void ClipWith(Region worldRegion, CombineMode mode)
        {
            using var region = worldRegion.Clone();
            using var matrix = Total().ToMatrix();
            region.Transform(matrix);
            ApplyClip(region, mode);
        }

        private void ApplyClip(Region region, CombineMode mode)
        {
            UseIdentity();
            if (mode == CombineMode.Replace)
            {
                // within the picture that the caller allows
                _ctx.SetClip(_entryClip, CombineMode.Replace);
                _ctx.SetClip(region, CombineMode.Intersect);
            }
            else
            {
                _ctx.SetClip(region, mode);
            }
        }

        // ── brushes, pens ────────────────────────────────────────────────────

        // the brush of a record: an ARGB colour when the flag says so, else the object with that number (null when it is not a brush)
        private Brush? BrushOf(ushort flags, uint value)
        {
            if ((flags & 0x8000) != 0)
            {
                return new SolidBrush(Color.FromArgb((int)(value >> 24), (int)((value >> 16) & 0xFF), (int)((value >> 8) & 0xFF), (int)(value & 0xFF)));
            }

            return Object(value) is Brush brush ? (Brush)brush.Clone() : null;
        }

        private Pen? PenOf(uint id)
        {
            if (Object(id) is not PlusPen plus) return null;
            double total = Total().MeanScale;
            if (total <= 1e-9) return null;
            double output;
            if (plus.Width <= 0) output = _baseScale;
            else if (plus.Unit == 0) output = plus.Width * total;
            else output = plus.Width * UnitPixels(plus.Unit, _script.DpiX) * _baseScale;
            if (plus.Width > 0 && output < _options.EmfPlusMinPenOutputPixels) output = _options.EmfPlusMinPenOutputPixels;
            var pen = plus.Pen.Clone();
            pen.Width = (float)(output / total);
            return pen;
        }

        private void Fill(Brush? brush, GraphicsPath path)
        {
            if (brush == null || path.PointCount == 0) return;
            UseTotal();
            _ctx.FillPath(brush, path);
        }

        private void Stroke(uint penId, GraphicsPath path)
        {
            if (path.PointCount == 0) return;
            using var pen = PenOf(penId);
            if (pen == null) return;
            UseTotal();
            _ctx.DrawPath(pen, path);
        }

        private void FillRegion(Brush? brush, Region region)
        {
            if (brush == null) return;
            // a region is a clip of its own: fill what covers the picture, inside it
            var state = _ctx.Save();
            try
            {
                using var device = region.Clone();
                using var matrix = Total().ToMatrix();
                device.Transform(matrix);
                UseIdentity();
                _ctx.SetClip(device, CombineMode.Intersect);
                using var cover = new GraphicsPath();
                cover.AddRectangle(_area);
                _ctx.FillPath(brush, cover);
            }
            finally
            {
                _ctx.Restore(state);
            }
        }

        private void Clear(Color color)
        {
            if (color.A == 0) return;
            UseIdentity();
            using var brush = new SolidBrush(color);
            using var cover = new GraphicsPath();
            cover.AddRectangle(_area);
            _ctx.FillPath(brush, cover);
        }

        // a rectangle of a record: 16-bit integers when compressed, else single-precision numbers
        private static RectangleF Rect(PlusBytes r, ushort flags) => (flags & 0x4000) != 0 ? r.ReadRectCompressed() : r.ReadRectF();

        private static RectangleF NormalRect(RectangleF rect)
        {
            float x = rect.Width < 0 ? rect.X + rect.Width : rect.X;
            float y = rect.Height < 0 ? rect.Y + rect.Height : rect.Y;
            return new RectangleF(x, y, Math.Abs(rect.Width), Math.Abs(rect.Height));
        }

        private void FillRects(ushort flags, PlusBytes r)
        {
            using var brush = BrushOf(flags, r.U32());
            int count = r.Count(r.U32(), (flags & 0x4000) != 0 ? 8 : 16);
            for (int i = 0; i < count; i++)
            {
                var rect = Rect(r, flags);
                using var path = new GraphicsPath();
                path.AddRectangle(NormalRect(rect));
                Fill(brush, path);
            }
        }

        private void DrawRects(ushort flags, PlusBytes r)
        {
            int count = r.Count(r.U32(), (flags & 0x4000) != 0 ? 8 : 16);
            for (int i = 0; i < count; i++)
            {
                var rect = Rect(r, flags);
                using var path = new GraphicsPath();
                path.AddRectangle(NormalRect(rect));
                Stroke((uint)(flags & 0xFF), path);
            }
        }

        // ── images ───────────────────────────────────────────────────────────

        private void DrawImage(ushort flags, PlusBytes r, bool points)
        {
            if (Object((uint)(flags & 0xFF)) is not Image image) return;
            uint attributesId = r.U32();
            var unit = (GraphicsUnit)r.U32();
            var source = r.ReadRectF();
            PointF[] destination;
            RectangleF destRect = default;
            if (points)
            {
                int count = r.Count(r.U32(), (flags & 0x4000) != 0 ? 4 : 8);
                var all = r.Points(count, (flags & 0x4000) != 0, (flags & 0x0800) != 0);
                if (all.Length < 3) return;
                destination = new[] { all[0], all[1], all[2] };
            }
            else
            {
                destRect = Rect(r, flags);
                destination = Array.Empty<PointF>();
            }

            ImageAttributes? attributes = null;
            if (Object(attributesId) is PlusImageAttributes plus && plus.WrapMode != WrapMode.Tile)
            {
                attributes = new ImageAttributes();
                attributes.SetWrapMode(plus.WrapMode, plus.ClampColor);
            }
            if (image is Imaging.Metafile picture)
            {
                // a nested metafile is played into the rectangle (or the parallelogram of the three points, approximated by its box); the rectangle is mapped to the
                // output here, so that the nested picture is played with the transformation of the context as it was handed to this player
                var box = points ? Bounds(destination) : destRect;
                if (points) _log.Note("NestedMetafileApproximated");
                if (box.Width > 0 && box.Height > 0)
                {
                    var total = Total();
                    if (total.IsAxisAligned)
                    {
                        UseIdentity();
                        picture.PlayInto(_ctx, total.MapRect(box.X, box.Y, box.X + box.Width, box.Y + box.Height), _options, _log);
                    }
                    else
                    {
                        UseTotal();
                        picture.PlayInto(_ctx, box, _options, _log);
                    }
                }

                return;
            }

            UseTotal();

            if (points) _ctx.DrawImage(image, destination, source, unit, attributes);
            else _ctx.DrawImage(image, destRect, source, unit, attributes);
        }

        private static RectangleF Bounds(PointF[] three)
        {
            float x = three[0].X, y = three[0].Y;
            float w = (float)Math.Sqrt(Math.Pow(three[1].X - x, 2) + Math.Pow(three[1].Y - y, 2));
            float h = (float)Math.Sqrt(Math.Pow(three[2].X - x, 2) + Math.Pow(three[2].Y - y, 2));
            return new RectangleF(x, y, w, h);
        }

        // ── text ─────────────────────────────────────────────────────────────

        // the size of a font in world units
        private double WorldSize(PlusFont font)
        {
            if (font.Unit == 0) return font.Size;
            double perPage = Math.Max(1e-9, UnitPixels(_state.PageUnit, _script.DpiY) * _state.PageScale);
            return font.Size * UnitPixels(font.Unit, _script.DpiY) / perPage;
        }

        private DRITFont? FontOf(uint id)
        {
            if (Object(id) is not PlusFont font) return null;
            double size = WorldSize(font);
            if (size <= 0 || double.IsNaN(size)) return null;
            return new DRITFont(string.IsNullOrEmpty(font.Family) ? "Arial" : font.Family, (float)size, font.Style, GraphicsUnit.Pixel);
        }

        private void DrawString(ushort flags, PlusBytes r)
        {
            using var font = FontOf((uint)(flags & 0xFF));
            using var brush = BrushOf(flags, r.U32());
            uint formatId = r.U32();
            int length = r.Count(r.U32(), 2);
            var layout = r.ReadRectF();
            var chars = new char[length];
            for (int i = 0; i < length; i++) chars[i] = (char)r.U16();
            if (font == null || brush == null || length == 0) return;
            var format = Object(formatId) as StringFormat;
            UseTotal();
            _ctx.DrawString(new string(chars), font, brush, layout, format);
        }

        private void DrawDriverString(ushort flags, PlusBytes r)
        {
            using var font = FontOf((uint)(flags & 0xFF));
            using var brush = BrushOf(flags, r.U32());
            uint options = r.U32();
            uint hasMatrix = r.U32();
            int count = r.Count(r.U32(), 2);
            var glyphs = new ushort[count];
            for (int i = 0; i < count; i++) glyphs[i] = r.U16();
            r.AlignTo4(r.Position - count * 2);
            var positions = new PointF[count];
            for (int i = 0; i < count; i++) positions[i] = r.ReadPointF();
            Affine? matrix = hasMatrix != 0 ? r.ReadAffine() : null;
            if (font == null || brush == null || count == 0) return;

            if ((options & 1) == 0) { _log.Note("GlyphIndexTextNotPlayed"); return; }
            if ((options & 2) != 0) _log.Note("VerticalTextApproximated");

            // the positions are the origins of the glyphs on the baseline; the layout rectangle of a string starts at the top of the line
            double ascent = font.FontFamily.GetCellAscent(font.Style) / (double)Math.Max(1, font.FontFamily.GetEmHeight(font.Style)) * font.Size;
            var saved = _state.World;
            try
            {
                if (matrix.HasValue) _state.World = Affine.Then(matrix.Value, _state.World);
                UseTotal();
                var format = new StringFormat(StringFormatFlags.NoWrap | StringFormatFlags.NoClip) { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near };
                for (int i = 0; i < count; i++)
                {
                    var box = new RectangleF(positions[i].X, positions[i].Y - (float)ascent, 0, 0);
                    _ctx.DrawString(((char)glyphs[i]).ToString(), font, brush, box, format);
                }
            }
            finally
            {
                _state.World = saved;
            }
        }
    }
}
