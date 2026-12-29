using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;
using DRIT.Drawing.Rendering;
using DRIT.Drawing.Text;
using DRIT.Drawing.Vector.Commands;
using DRIT.Drawing.Vector.Svg;
using DRITFont = DRIT.Drawing.Text.Font;

namespace DRIT.Drawing.Vector.Wmf
{
    /// <summary>
    /// An <see cref="IDrawingContext"/> that writes what it is told to draw as a placeable WMF (see <see cref="WmfBuilder"/>). A WMF has no world transform, no curves, no alpha
    /// and no gradients, so everything is brought to what it has:
    /// <list type="bullet">
    /// <item>a fill or a stroke with an opaque colour is polygons in device coordinates (curves flattened, a stroke as the outline of the stroke, filled with the winding rule);</item>
    /// <item>a clip that is a rectangle is <c>META_INTERSECTCLIPRECT</c>. Any other clip is not written: a region object of a WMF is taken by GDI and GDI+ in device pixels, whatever the
    /// scale of the metafile, so it would clip at the wrong place whenever the file is not played at its own size. The shapes under such a clip are intersected with it (as exact spans
    /// of rows) and written as the polygons of the result, and a bitmap is drawn with the clip applied;</item>
    /// <item>an opaque image that is only scaled and mirrored is one <c>META_STRETCHDIB</c> of 24 bit pixels;</item>
    /// <item>anything else (a translucent colour, a gradient or pattern brush, an image with alpha or under a rotation, text) is drawn into a bitmap of its own bounds <b>over what is
    /// already on the page</b> (<see cref="BackdropScene"/>) and written as an opaque image, so the blend is right, at <see cref="RasterScale"/> bitmap pixels per unit.</item>
    /// </list>
    /// A layer (group opacity, mask) is the business of a <see cref="Emf.LayerRasterizer"/> in front of this context, which uses the same backdrop.
    /// </summary>
    internal sealed class WmfDrawingContext : IDrawingContext, IBackdropSource
    {
        private const long MaxRasterPixels = 32_000_000;
        /// <summary>How many commands may be replayed to paint backdrops before the context keeps one running replay of the page instead (tests make it small).</summary>
        internal static long BackdropReplayLimit = 4_000_000;
        private const long MaxImagePixels = 16_000_000;
        private const int MaxPolygonPoints = 32000;

        private readonly int _width;
        private readonly int _height;
        private readonly float _dpiX;
        private readonly float _dpiY;
        private readonly WmfBuilder _b = new WmfBuilder();

        private Matrix _transform = new Matrix();
        private Region _clip = new Region();
        private long _clipId;
        private long _nextClipId = 1;
        private long _emittedClipId;
        private readonly Dictionary<long, ClipPlan> _plans = new Dictionary<long, ClipPlan>();

        private SmoothingMode _smoothingMode = SmoothingMode.None;
        private InterpolationMode _interpolationMode = InterpolationMode.Bilinear;
        private CompositingMode _compositingMode = CompositingMode.SourceOver;
        private CompositingQuality _compositingQuality = CompositingQuality.Default;
        private PixelOffsetMode _pixelOffsetMode = PixelOffsetMode.Default;
        private TextRenderingHint _textRenderingHint = TextRenderingHint.SystemDefault;
        private GraphicsUnit _pageUnit = GraphicsUnit.Pixel;
        private float _pageScale = 1f;
        private Point _renderingOrigin = new Point(0, 0);

        // what the device context of the file holds right now (a RestoreDC that drops the clip also drops the selected objects and the fill mode)
        private bool _clipActive;
        private int _nullPen = -1;
        private bool _penSelected;
        private int _brushSlot = -1;
        private uint _brushColor;
        private bool _brushSelected;
        private ushort _polyFill = 1;
        private int _fontSlot = -1;
        private (string Name, int Height, bool Bold, bool Italic, bool Underline, bool Strikeout) _fontKey;
        private bool _fontSelected;
        private uint _textColor;

        private sealed class Frame
        {
            internal Matrix Transform = null!;
            internal Region Clip = null!;
            internal long ClipId;
            internal SmoothingMode SmoothingMode;
            internal InterpolationMode InterpolationMode;
            internal CompositingMode CompositingMode;
            internal CompositingQuality CompositingQuality;
            internal PixelOffsetMode PixelOffsetMode;
            internal TextRenderingHint TextRenderingHint;
            internal GraphicsUnit PageUnit;
            internal float PageScale;
            internal Point RenderingOrigin;
        }

        private readonly Stack<Frame> _frames = new Stack<Frame>();
        private readonly Dictionary<object, int> _depths = new Dictionary<object, int>();
        private long _backdropReplays;

        // the page replayed once and advanced from one translucent part to the next: used when replaying it for every part would take too long
        private Bitmap? _backdropCache;
        private Graphics? _backdropCacheGraphics;
        private ReplayState? _backdropCacheState;
        private int _backdropCachePosition;
        private int _backdropScanPosition;
        private int _backdropCacheLayers;
        private int _backdropScanOpen;
        private readonly Stack<bool> _backdropScanLayers = new Stack<bool>();
        private float _backdropCacheScale;
        private bool _disposed;

        internal WmfDrawingContext(int width, int height, float dpiX = 96f, float dpiY = 96f)
        {
            _width = Math.Max(1, width);
            _height = Math.Max(1, height);
            _dpiX = dpiX > 0 ? dpiX : 96f;
            _dpiY = dpiY > 0 ? dpiY : 96f;
            _clip.MakeInfinite();

            _b.SetMapMode(8); // MM_ANISOTROPIC: the window below is the page
            _b.SetWindowOrg(0, 0);
            _b.SetWindowExt(_width, _height);
            _b.SetPolyFillMode(_polyFill);
            _b.SetStretchBltMode(4); // HALFTONE: a shrunk image is averaged, not sampled
            _b.SetBkMode(1);
            _b.SetTextAlign(24); // TA_BASELINE | TA_LEFT: the point of a text record is where the baseline starts
            _nullPen = _b.CreatePen(5, 0, 0);
            _b.SaveDc(); // the state that a clip change returns to: no clip, the stock objects
        }

        // ── What the owner sets ──────────────────────────────────────────────────────────────────────────────────

        /// <summary>The scene that is being replayed on this context: what the page looks like at a translucent shape is the commands before it.</summary>
        internal VectorScene? BackdropScene { get; set; }

        /// <inheritdoc/>
        public int Position { get; internal set; }

        /// <summary>How many parts of the page were written as bitmaps because a WMF cannot hold them (translucency, a brush that is not a colour, an image with alpha or under a rotation, text, a layer).</summary>
        internal int RasterizedParts { get; private set; }

        /// <inheritdoc/>
        public void NoteLayerImage() => RasterizedParts++;

        /// <summary>Bitmap pixels per unit of the page for what is drawn as a bitmap (1 is as fine as the page).</summary>
        internal float RasterScale { get; set; } = 1f;

        public int Width => _width;

        public int Height => _height;

        public float DpiX => _dpiX;

        public float DpiY => _dpiY;

        /// <summary>The file.</summary>
        internal byte[] ToArray() => _b.ToArray(_width, _height, (int)Math.Round(_dpiX));

        // ── State ────────────────────────────────────────────────────────────────────────────────────────────────

        public Matrix Transform
        {
            get => _transform;
            set => _transform = value?.Clone() ?? new Matrix(); // a copy: the matrix of a recorded command must not change under later transform calls (the scene is replayed again for the backdrop)
        }

        public Region Clip
        {
            get => _clip;
            set
            {
                _clip = value?.Clone() ?? new Region();
                _clipId = _clip.IsInfinite() ? 0 : _nextClipId++;
            }
        }

        public SmoothingMode SmoothingMode { get => _smoothingMode; set => _smoothingMode = value; }

        public InterpolationMode InterpolationMode { get => _interpolationMode; set => _interpolationMode = value; }

        public CompositingMode CompositingMode { get => _compositingMode; set => _compositingMode = value; }

        public CompositingQuality CompositingQuality { get => _compositingQuality; set => _compositingQuality = value; }

        public PixelOffsetMode PixelOffsetMode { get => _pixelOffsetMode; set => _pixelOffsetMode = value; }

        public TextRenderingHint TextRenderingHint { get => _textRenderingHint; set => _textRenderingHint = value; }

        public GraphicsUnit PageUnit { get => _pageUnit; set => _pageUnit = value; }

        public float PageScale { get => _pageScale; set => _pageScale = value; }

        public Point RenderingOrigin { get => _renderingOrigin; set => _renderingOrigin = value; }

        public void ResetTransform() => _transform.Reset();

        public void MultiplyTransform(Matrix m, MatrixOrder order = MatrixOrder.Prepend) => _transform.Multiply(m, order);

        public void RotateTransform(float angle, MatrixOrder order = MatrixOrder.Prepend) => _transform.Rotate(angle, order);

        public void ScaleTransform(float sx, float sy, MatrixOrder order = MatrixOrder.Prepend) => _transform.Scale(sx, sy, order);

        public void TranslateTransform(float dx, float dy, MatrixOrder order = MatrixOrder.Prepend) => _transform.Translate(dx, dy, order);

        // ── Clip (device space; the geometry overloads are in world space and go through the transform) ─────────

        private void ClipChanged() => _clipId = _clip.IsInfinite() ? 0 : _nextClipId++;

        private Region ToDevice(GraphicsPath path)
        {
            using (var copy = path.Clone())
            {
                copy.Transform(_transform);
                return new Region(copy);
            }
        }

        private Region ToDevice(RectangleF rect)
        {
            using (var path = new GraphicsPath())
            {
                path.AddRectangle(rect);
                return ToDevice(path);
            }
        }

        public void SetClip(RectangleF rect, CombineMode mode = CombineMode.Replace) => SetClip(ToDevice(rect), mode);

        public void SetClip(GraphicsPath path, CombineMode mode = CombineMode.Replace) => SetClip(ToDevice(path), mode);

        public void SetClip(Region region, CombineMode mode = CombineMode.Replace)
        {
            if (region == null) throw new ArgumentNullException(nameof(region));
            switch (mode)
            {
                case CombineMode.Replace: _clip = region.Clone(); break;
                case CombineMode.Intersect: _clip.Intersect(region); break;
                case CombineMode.Union: _clip.Union(region); break;
                case CombineMode.Xor: _clip.Xor(region); break;
                case CombineMode.Exclude: _clip.Exclude(region); break;
                default: _clip.Complement(region); break;
            }

            ClipChanged();
        }

        public void IntersectClip(RectangleF rect) => SetClip(ToDevice(rect), CombineMode.Intersect);

        public void IntersectClip(Region region) => SetClip(region, CombineMode.Intersect);

        public void ExcludeClip(Rectangle rect) => SetClip(ToDevice(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height)), CombineMode.Exclude);

        public void ExcludeClip(Region region) => SetClip(region, CombineMode.Exclude);

        public void ResetClip()
        {
            _clip = new Region();
            _clip.MakeInfinite();
            _clipId = 0;
        }

        public void TranslateClip(float dx, float dy)
        {
            _clip.Translate(dx, dy);
            ClipChanged();
        }

        private Frame Capture() => new Frame
        {
            Transform = _transform.Clone(),
            Clip = _clip.Clone(),
            ClipId = _clipId,
            SmoothingMode = _smoothingMode,
            InterpolationMode = _interpolationMode,
            CompositingMode = _compositingMode,
            CompositingQuality = _compositingQuality,
            PixelOffsetMode = _pixelOffsetMode,
            TextRenderingHint = _textRenderingHint,
            PageUnit = _pageUnit,
            PageScale = _pageScale,
            RenderingOrigin = _renderingOrigin,
        };

        private void Apply(Frame f)
        {
            _transform = f.Transform;
            _clip = f.Clip;
            _clipId = f.ClipId;
            _smoothingMode = f.SmoothingMode;
            _interpolationMode = f.InterpolationMode;
            _compositingMode = f.CompositingMode;
            _compositingQuality = f.CompositingQuality;
            _pixelOffsetMode = f.PixelOffsetMode;
            _textRenderingHint = f.TextRenderingHint;
            _pageUnit = f.PageUnit;
            _pageScale = f.PageScale;
            _renderingOrigin = f.RenderingOrigin;
        }

        private void Unwind(object token)
        {
            if (token == null || !_depths.TryGetValue(token, out int depth)) return;
            Frame? last = null;
            while (_frames.Count >= depth && _frames.Count > 0)
            {
                last = _frames.Pop();
            }

            if (last != null) Apply(last);
        }

        public GraphicsState Save()
        {
            var frame = Capture();
            _frames.Push(frame);
            var token = new GraphicsState(frame.Transform.Clone(), frame.Clip.Clone(), _pageUnit, _pageScale, _smoothingMode, _interpolationMode, _compositingMode,
                _compositingQuality, _pixelOffsetMode, _textRenderingHint, _renderingOrigin);
            _depths[token] = _frames.Count;
            return token;
        }

        public void Restore(GraphicsState state) => Unwind(state);

        public GraphicsContainer BeginContainer()
        {
            var frame = Capture();
            _frames.Push(frame);
            var token = new GraphicsContainer(new GraphicsState(frame.Transform.Clone(), frame.Clip.Clone(), _pageUnit, _pageScale, _smoothingMode, _interpolationMode,
                _compositingMode, _compositingQuality, _pixelOffsetMode, _textRenderingHint, _renderingOrigin));
            _depths[token] = _frames.Count;
            return token;
        }

        public GraphicsContainer BeginContainer(RectangleF dst, RectangleF src, GraphicsUnit unit)
        {
            var token = BeginContainer();
            if (src.Width != 0 && src.Height != 0)
            {
                _transform.Translate(dst.X, dst.Y);
                _transform.Scale(dst.Width / src.Width, dst.Height / src.Height);
                _transform.Translate(-src.X, -src.Y);
            }

            return token;
        }

        public void EndContainer(GraphicsContainer container) => Unwind(container);

        // ── The clip in the file ─────────────────────────────────────────────────────────────────────────────────

        private enum ClipKind
        {
            None,
            Empty,
            Rect,
            Shaped,
        }

        private sealed class ClipPlan
        {
            internal ClipKind Kind;
            internal RectangleF Bounds;
            internal int Left, Top, Right, Bottom;

            /// <summary>For a shaped clip: the clip, to intersect shapes with.</summary>
            internal RegionNode? Root;
        }

        private ClipPlan GetPlan()
        {
            if (_plans.TryGetValue(_clipId, out var cached)) return cached;
            if (_plans.Count > 64) _plans.Clear();
            var plan = BuildPlan();
            _plans[_clipId] = plan;
            return plan;
        }

        private ClipPlan BuildPlan()
        {
            var canvas = new RectangleF(0f, 0f, _width, _height);
            var plan = new ClipPlan { Kind = ClipKind.None, Bounds = canvas };
            var root = SvgClipTree.Simplify(_clip.Root);
            var operands = new List<RegionNode>();
            SvgClipTree.Flatten(root, operands);
            if (operands.Count == 0)
            {
                return plan;
            }

            var rect = canvas;
            bool allRects = true;
            foreach (var operand in operands)
            {
                if (operand is EmptyRegionNode)
                {
                    plan.Kind = ClipKind.Empty;
                    return plan;
                }

                if (operand is LeafRectNode leaf)
                {
                    rect = RectangleF.Intersect(rect, leaf.Rect);
                }
                else if (operand is LeafPathNode pathLeaf && TryRectangle(pathLeaf.Path, out var asRect))
                {
                    rect = RectangleF.Intersect(rect, asRect);
                }
                else
                {
                    allRects = false;
                }
            }

            if (allRects)
            {
                plan.Left = (int)Math.Round(rect.Left);
                plan.Top = (int)Math.Round(rect.Top);
                plan.Right = (int)Math.Round(rect.Right);
                plan.Bottom = (int)Math.Round(rect.Bottom);
                if (rect.IsEmpty || plan.Right <= plan.Left || plan.Bottom <= plan.Top)
                {
                    plan.Kind = ClipKind.Empty;
                    return plan;
                }

                plan.Kind = ClipKind.Rect;
                plan.Bounds = new RectangleF(plan.Left, plan.Top, plan.Right - plan.Left, plan.Bottom - plan.Top);
                return plan;
            }

            var bounds = RectangleF.Intersect(root.GetBounds(), canvas);
            if (bounds.IsEmpty)
            {
                plan.Kind = ClipKind.Empty;
                return plan;
            }

            // the file gets the bounding rectangle of the clip (a rectangle is understood everywhere); the shape of the clip is applied to what is drawn
            plan.Bounds = bounds;
            plan.Left = (int)Math.Floor(bounds.Left);
            plan.Top = (int)Math.Floor(bounds.Top);
            plan.Right = (int)Math.Ceiling(bounds.Right);
            plan.Bottom = (int)Math.Ceiling(bounds.Bottom);
            plan.Root = root;
            plan.Kind = ClipKind.Shaped;
            return plan;
        }

        private static bool TryRectangle(GraphicsPath path, out RectangleF rect)
        {
            rect = RectangleF.Empty;
            var p = path.PathPoints;
            var t = path.PathTypes;
            int n = p.Length;
            if (n == 5 && p[4].X == p[0].X && p[4].Y == p[0].Y) n = 4;
            if (n != 4) return false;
            for (int i = 0; i < t.Length; i++)
            {
                int type = t[i] & (byte)PathPointType.PathTypeMask;
                if (type != (byte)PathPointType.Start && type != (byte)PathPointType.Line) return false;
            }

            const float e = 0.001f;
            bool a = Math.Abs(p[0].X - p[1].X) < e && Math.Abs(p[1].Y - p[2].Y) < e && Math.Abs(p[2].X - p[3].X) < e && Math.Abs(p[3].Y - p[0].Y) < e;
            bool b = Math.Abs(p[0].Y - p[1].Y) < e && Math.Abs(p[1].X - p[2].X) < e && Math.Abs(p[2].Y - p[3].Y) < e && Math.Abs(p[3].X - p[0].X) < e;
            if (!a && !b) return false;
            float minX = Math.Min(Math.Min(p[0].X, p[1].X), Math.Min(p[2].X, p[3].X));
            float maxX = Math.Max(Math.Max(p[0].X, p[1].X), Math.Max(p[2].X, p[3].X));
            float minY = Math.Min(Math.Min(p[0].Y, p[1].Y), Math.Min(p[2].Y, p[3].Y));
            float maxY = Math.Max(Math.Max(p[0].Y, p[1].Y), Math.Max(p[2].Y, p[3].Y));
            rect = new RectangleF(minX, minY, maxX - minX, maxY - minY);
            return true;
        }

        // Puts the clip of the context into the file (once per change). The clip of a file is only ever narrowed, so a new clip first goes back to the saved state.
        private void EnsureClip(ClipPlan plan)
        {
            if (_clipId == _emittedClipId) return;
            ResetDeviceClip();
            if (plan.Kind == ClipKind.Rect || plan.Kind == ClipKind.Shaped)
            {
                _b.IntersectClipRect(plan.Left, plan.Top, plan.Right, plan.Bottom);
                _clipActive = true;
            }

            _emittedClipId = _clipId;
        }

        private void ResetDeviceClip()
        {
            if (!_clipActive) return;
            _b.RestoreDc(-1);
            _b.SaveDc();
            _clipActive = false;
            _penSelected = false;
            _brushSelected = false;
            _polyFill = 1;
            _fontSelected = false;
            _textColor = 0;
        }

        // Whether something with these device bounds is visible, and the file's clip is set for it.
        private bool Prepare(RectangleF device, out ClipPlan plan)
        {
            plan = GetPlan();
            if (plan.Kind == ClipKind.Empty) return false;
            var b = plan.Bounds;
            if (device.Right < b.Left || device.Left > b.Right || device.Bottom < b.Top || device.Top > b.Bottom) return false;
            EnsureClip(plan);
            return true;
        }

        // ── Objects ──────────────────────────────────────────────────────────────────────────────────────────────

        private void SelectNullPen()
        {
            if (_penSelected) return;
            _b.SelectObject(_nullPen);
            _penSelected = true;
        }

        private void SelectBrush(Color color)
        {
            uint colorRef = (uint)(color.R | (color.G << 8) | (color.B << 16));
            if (_brushSlot >= 0 && _brushColor == colorRef)
            {
                if (!_brushSelected)
                {
                    _b.SelectObject(_brushSlot);
                    _brushSelected = true;
                }

                return;
            }

            int slot = _b.CreateSolidBrush(colorRef);
            _b.SelectObject(slot);
            if (_brushSlot >= 0) _b.DeleteObject(_brushSlot);
            _brushSlot = slot;
            _brushColor = colorRef;
            _brushSelected = true;
        }

        private void SetPolyFill(FillMode mode)
        {
            ushort value = mode == FillMode.Winding ? (ushort)2 : (ushort)1;
            if (_polyFill == value) return;
            _b.SetPolyFillMode(value);
            _polyFill = value;
        }

        // ── Shapes ───────────────────────────────────────────────────────────────────────────────────────────────

        // The polygons of a path in device space (its figures closed, the points whole numbers), and the bounds of the points.
        private static List<List<int>> Polygons(GraphicsPath path, Matrix matrix, out RectangleF bounds)
        {
            var result = new List<List<int>>();
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            using (var copy = path.Clone())
            {
                copy.Transform(matrix);
                copy.FlattenExact(null, 0.2f);
                var points = copy.PathPoints;
                var types = copy.PathTypes;
                int start = 0;
                for (int i = 0; i <= points.Length; i++)
                {
                    bool boundary = i == points.Length || (types[i] & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Start;
                    if (boundary && i > start)
                    {
                        var polygon = Figure(points, start, i, ref minX, ref minY, ref maxX, ref maxY);
                        if (polygon != null) result.Add(polygon);
                    }

                    if (boundary) start = i;
                }
            }

            bounds = minX <= maxX ? new RectangleF(minX, minY, maxX - minX, maxY - minY) : RectangleF.Empty;
            return result;
        }

        private static List<int>? Figure(PointF[] points, int start, int end, ref float minX, ref float minY, ref float maxX, ref float maxY)
        {
            int stride = Math.Max(1, (end - start + MaxPolygonPoints - 1) / MaxPolygonPoints);
            var xy = new List<int>();
            int lastX = int.MinValue, lastY = int.MinValue;
            for (int i = start; i < end; i += stride)
            {
                var p = points[i];
                if (float.IsNaN(p.X) || float.IsNaN(p.Y) || float.IsInfinity(p.X) || float.IsInfinity(p.Y)) return null;
                minX = Math.Min(minX, p.X);
                minY = Math.Min(minY, p.Y);
                maxX = Math.Max(maxX, p.X);
                maxY = Math.Max(maxY, p.Y);
                int x = Round(p.X), y = Round(p.Y);
                if (x == lastX && y == lastY) continue;
                xy.Add(x);
                xy.Add(y);
                lastX = x;
                lastY = y;
            }

            if (xy.Count >= 4 && xy[0] == xy[xy.Count - 2] && xy[1] == xy[xy.Count - 1])
            {
                xy.RemoveRange(xy.Count - 2, 2);
            }

            return xy.Count >= 6 ? xy : null;
        }

        private static int Round(float v) => (int)Math.Max(-32768.0, Math.Min(32767.0, Math.Round(v)));

        private void FillPolygons(List<List<int>> polygons, Color color, FillMode mode)
        {
            if (polygons.Count == 0) return;
            SelectNullPen();
            SelectBrush(color);
            SetPolyFill(mode);
            if (polygons.Count == 1)
            {
                _b.Polygon(polygons[0]);
                return;
            }

            const int Chunk = 16000;
            for (int i = 0; i < polygons.Count; i += Chunk)
            {
                _b.PolyPolygon(polygons.GetRange(i, Math.Min(Chunk, polygons.Count - i)));
            }
        }

        public void Clear(Color color)
        {
            ResetDeviceClip();
            _emittedClipId = 0; // the file has no clip now; what follows sets its own
            if (color.A == 255)
            {
                FillPolygons(new List<List<int>> { new List<int> { 0, 0, _width, 0, _width, _height, 0, _height } }, color, FillMode.Alternate);
            }
            else if (color.A > 0)
            {
                // a translucent clear: the colour over what is there (the paper if nothing is)
                var plan = new ClipPlan { Kind = ClipKind.None, Bounds = new RectangleF(0f, 0f, _width, _height) };
                RasterOver(plan.Bounds, plan, g => g.Clear(color), ignoreClip: true);
            }
        }

        public void FillPath(Brush brush, GraphicsPath path) => FillPath(brush, path, path?.FillMode ?? FillMode.Alternate);

        public void FillPath(Brush brush, GraphicsPath path, FillMode fillMode)
        {
            if (brush == null || path == null || path.PointCount == 0) return;
            var solid = brush as SolidBrush;
            if (solid != null && solid.Color.A == 0) return;

            if (solid != null && solid.Color.A == 255)
            {
                FillSolid(path, solid.Color, fillMode);
                return;
            }

            using (var copy = path.Clone())
            {
                copy.Transform(_transform);
                var device = copy.GetBounds();
                if (!Prepare(device, out var plan)) return;
                RasterOver(device, plan, g => g.FillPath(brush, path, fillMode));
            }
        }

        // An opaque fill of a path in world space: polygons in device coordinates. Under a clip that is not a rectangle the shape is first intersected with the clip.
        private void FillSolid(GraphicsPath path, Color color, FillMode mode)
        {
            var polygons = Polygons(path, _transform, out var bounds);
            if (polygons.Count == 0 || !Prepare(bounds, out var plan)) return;
            if (plan.Kind != ClipKind.Shaped)
            {
                FillPolygons(polygons, color, mode);
                return;
            }

            GraphicsPath shape;
            using (var copy = path.Clone())
            {
                copy.Transform(_transform);
                shape = new GraphicsPath(copy.PathPoints, copy.PathTypes, mode);
            }

            using (shape)
            {
                var node = new OpRegionNode(new LeafPathNode(shape), plan.Root!, SetOp.Intersect);
                var bands = WmfRegionScanner.Scan(node, new RectangleF(0f, 0f, _width, _height));
                var rectangles = new List<List<int>>();
                foreach (var band in bands)
                {
                    for (int i = 0; i + 1 < band.Spans.Length; i += 2)
                    {
                        rectangles.Add(new List<int> { band.Spans[i], band.Top, band.Spans[i + 1], band.Top, band.Spans[i + 1], band.Bottom, band.Spans[i], band.Bottom });
                    }
                }

                FillPolygons(rectangles, color, FillMode.Alternate);
            }
        }

        public void DrawPath(Pen pen, GraphicsPath path)
        {
            if (pen == null || path == null || path.PointCount == 0) return;
            var solid = pen.Brush as SolidBrush;
            if (solid != null && solid.Color.A == 0) return;

            if (solid != null && solid.Color.A == 255)
            {
                // the outline of the stroke is made in the units of the path (where the pen width is) and then moved to the device
                var e = _transform.Elements;
                double det = Math.Abs((double)e[0] * e[3] - (double)e[1] * e[2]);
                float scale = det > 1e-12 ? (float)Math.Sqrt(det) : 1f;
                using (var outline = StrokeExpander.Expand(path, pen, null, 0.25f / scale, 0.5f / scale))
                {
                    FillSolid(outline, solid.Color, FillMode.Winding);
                }

                return;
            }

            using (var copy = path.Clone())
            {
                copy.Transform(_transform);
                float grow = Math.Max(1f, pen.Width * 2f);
                var device = copy.GetBounds();
                device.Inflate(grow, grow);
                if (!Prepare(device, out var plan)) return;
                RasterOver(device, plan, g => g.DrawPath(pen, path));
            }
        }

        // ── Images ───────────────────────────────────────────────────────────────────────────────────────────────

        public void DrawImage(Image image, RectangleF destRect, RectangleF srcRect, GraphicsUnit srcUnit, ImageAttributes? attr)
        {
            if (image == null) return;
            var e = _transform.Elements;
            var corners = new[]
            {
                new PointF(destRect.Left, destRect.Top), new PointF(destRect.Right, destRect.Top),
                new PointF(destRect.Right, destRect.Bottom), new PointF(destRect.Left, destRect.Bottom),
            };
            _transform.TransformPoints(corners);
            var device = Bounds(corners);
            if (!Prepare(device, out var plan)) return;

            bool axisAligned = Math.Abs(e[1]) < 1e-6f && Math.Abs(e[2]) < 1e-6f;
            if (axisAligned && plan.Kind != ClipKind.Shaped && attr == null && srcUnit == GraphicsUnit.Pixel && image is Bitmap bitmap
                && IsWholePixels(srcRect, bitmap) && (long)bitmap.Width * bitmap.Height <= MaxImagePixels && !HasAlpha(bitmap))
            {
                int left = Round(device.Left), top = Round(device.Top), right = Round(device.Right), bottom = Round(device.Bottom);
                if (right <= left || bottom <= top) return;
                var src = new Rectangle((int)srcRect.X, (int)srcRect.Y, (int)srcRect.Width, (int)srcRect.Height);
                var rows = BuildDib(bitmap, src, e[0] < 0f, e[3] < 0f);
                _b.StretchDib(left, top, right - left, bottom - top, src.Width, src.Height, rows);
                return;
            }

            // keep the pixels of the image: the bitmap is made as fine as the image is, not as fine as a fallback is
            var hint = Math.Max(srcRect.Width / Math.Max(1f, device.Width), srcRect.Height / Math.Max(1f, device.Height));
            RasterOver(device, plan, g => g.DrawImage(image, destRect, srcRect, srcUnit, attr), scaleHint: srcUnit == GraphicsUnit.Pixel ? hint : 0f);
        }

        public void DrawImage(Image image, PointF[] destPoints, RectangleF srcRect, GraphicsUnit srcUnit, ImageAttributes? attr)
        {
            if (image == null || destPoints == null || destPoints.Length < 3) return;
            var corners = new[] { destPoints[0], destPoints[1], destPoints[2], new PointF(destPoints[1].X + destPoints[2].X - destPoints[0].X, destPoints[1].Y + destPoints[2].Y - destPoints[0].Y) };
            _transform.TransformPoints(corners);
            var device = Bounds(corners);
            if (!Prepare(device, out var plan)) return;
            RasterOver(device, plan, g => g.DrawImage(image, destPoints, srcRect, srcUnit, attr));
        }

        public void DrawString(string s, DRITFont font, Brush brush, RectangleF layoutRect, StringFormat? format, IReadOnlyList<float> advances)
        {
            if (string.IsNullOrEmpty(s) || font == null || brush == null || advances == null || advances.Count != s.Length) return;
            if (TryWriteText(s, font, brush, layoutRect, format, advances)) return;
            var corners = new[]
            {
                new PointF(layoutRect.Left, layoutRect.Top), new PointF(layoutRect.Right, layoutRect.Top),
                new PointF(layoutRect.Right, layoutRect.Bottom), new PointF(layoutRect.Left, layoutRect.Bottom),
            };
            _transform.TransformPoints(corners);
            var device = Bounds(corners);
            if (!Prepare(device, out var plan)) return;
            RasterOver(device, plan, g => g.DrawString(s, font, brush, layoutRect, format, advances));
        }

        public void DrawString(string s, DRITFont font, Brush brush, RectangleF layoutRect, StringFormat? format)
        {
            if (string.IsNullOrEmpty(s) || font == null || brush == null) return;
            if (TryWriteText(s, font, brush, layoutRect, format, null)) return;
            var corners = new[]
            {
                new PointF(layoutRect.Left, layoutRect.Top), new PointF(layoutRect.Right, layoutRect.Top),
                new PointF(layoutRect.Right, layoutRect.Bottom), new PointF(layoutRect.Left, layoutRect.Bottom),
            };
            _transform.TransformPoints(corners);
            var device = Bounds(corners);
            if (!Prepare(device, out var plan)) return;
            RasterOver(device, plan, g => g.DrawString(s, font, brush, layoutRect, format));
        }

        // ── Text ─────────────────────────────────────────────────────────────────────────────────────────────────

        // Text as text records, when a WMF can say it as it is: an opaque colour, a font name and characters of one byte each (a record has no Unicode), a transform that only scales (the same in both
        // directions) and moves, and a clip that is no clip or a rectangle. The characters are placed by the advances of the font (or the ones that were given), so the line is where the layout of the library puts
        // it even where a program that opens the file has another font. Everything else is a bitmap, as it was.
        private bool TryWriteText(string s, DRITFont font, Brush brush, RectangleF layoutRect, StringFormat? format, IReadOnlyList<float>? advances)
        {
            if (!(brush is SolidBrush solid) || solid.Color.A != 255) return false;
            var e = _transform.Elements;
            double scale = e[0];
            if (!(scale > 0) || !(e[3] > 0) || Math.Abs(e[1]) > 1e-6 || Math.Abs(e[2]) > 1e-6 || Math.Abs(e[0] - e[3]) > 1e-4 * scale) return false;
            if (!IsFontNameWritable(font.Name) || !AreCharactersWritable(s)) return false;

            var runs = new List<(string Text, DRITFont Font, float X, float Baseline, float[] Advances)>();
            if (advances != null)
            {
                float emPixels = TextLayoutEngine.FontSizeToPixels(font.Size, font.Unit, _dpiY);
                var family = font.FontFamily;
                var style = font.Style;
                float ascent = family.GetCellAscent(style) * emPixels / Math.Max(1, family.GetEmHeight(style));
                var own = new float[advances.Count];
                for (int i = 0; i < own.Length; i++) own[i] = advances[i];
                runs.Add((s, font, layoutRect.X, layoutRect.Y + ascent, own));
            }
            else
            {
                var options = new RichTextOptions(font.FontFamily, font.Size, font.Style) { Unit = font.Unit, Fallback = FontFallbackChain.CreateDefault() };
                var stringFormat = format ?? StringFormat.GenericDefault;
                var segmented = RunSegmenter.Segment(s, font, options, stringFormat, options.Fallback);
                var lines = TextLayoutEngine.Layout(segmented, layoutRect, stringFormat, _dpiX, _dpiY);

                // DrawString cuts the text off at the layout rectangle unless NoClip is set. A text record has no such clip, so text that
                // could reach beyond the rectangle is drawn as a picture, which gets the clip.
                bool hasWidth = layoutRect.Width > 0f && layoutRect.Width < 1e6f;
                bool hasHeight = layoutRect.Height > 0f && layoutRect.Height < 1e6f;
                bool clipped = (stringFormat.FormatFlags & StringFormatFlags.NoClip) == 0 && (hasWidth || hasHeight);
                const float slack = 0.5f;
                foreach (var line in lines)
                {
                    foreach (var run in line.Runs)
                    {
                        if (run.IsRTL || run.BidiLevel != 0 || line.TokenizeNativeText || run.Brush != null) return false;
                        if (!IsFontNameWritable(run.Font.Name) || !AreCharactersWritable(run.Text)) return false;
                        var advancesOfRun = RunAdvances(line, run, _dpiY);
                        if (clipped)
                        {
                            float right = run.X;
                            foreach (float advance in advancesOfRun) right += advance;
                            if (hasWidth && (run.X < layoutRect.Left - slack || right > layoutRect.Right + slack)) return false;
                            if (hasHeight && (run.Baseline - line.Ascent < layoutRect.Top - slack || run.Baseline + line.Descent > layoutRect.Bottom + slack)) return false;
                        }

                        runs.Add((run.Text, run.Font, run.X, run.Baseline, advancesOfRun));
                    }
                }
            }

            if (runs.Count == 0) return true;

            // the whole text must be inside what the file can clip: no clip or a rectangle
            var corners = new[]
            {
                new PointF(layoutRect.Left, layoutRect.Top), new PointF(layoutRect.Right, layoutRect.Top),
                new PointF(layoutRect.Right, layoutRect.Bottom), new PointF(layoutRect.Left, layoutRect.Bottom),
            };
            _transform.TransformPoints(corners);
            var plan = GetPlan();
            if (plan.Kind == ClipKind.Shaped) return false;
            if (!Prepare(Bounds(corners), out plan)) return true;

            uint colorRef = (uint)(solid.Color.R | (solid.Color.G << 8) | (solid.Color.B << 16));
            foreach (var run in runs)
            {
                if (run.Text.Length == 0) continue;
                SelectTextFont(run.Font, scale);
                if (_textColor != colorRef)
                {
                    _b.SetTextColor(colorRef);
                    _textColor = colorRef;
                }

                var text = new byte[run.Text.Length];
                for (int i = 0; i < text.Length; i++) text[i] = (byte)run.Text[i];

                // the advances are summed before they are rounded, so that the whole numbers of the record do not drift from the positions asked for
                var dx = new int[text.Length];
                double position = 0, rounded = 0;
                for (int i = 0; i < dx.Length; i++)
                {
                    position += run.Advances[i] * scale;
                    double next = Math.Round(position);
                    // the delta is signed, as the dx of a text record is: an advance of less than zero moves the next character back
                    dx[i] = (int)(next - rounded);
                    rounded += dx[i];
                }

                var origin = new[] { new PointF(run.X, run.Baseline) };
                _transform.TransformPoints(origin);
                _b.ExtTextOut((int)Math.Round(origin[0].X), (int)Math.Round(origin[0].Y), text, dx);
            }

            return true;
        }

        private static bool IsFontNameWritable(string? name)
        {
            if (string.IsNullOrEmpty(name) || name!.Length > 31) return false;
            foreach (char c in name)
            {
                if (c < 0x20 || c > 0x7E) return false;
            }

            return true;
        }

        // one byte per character: ASCII and the Latin-1 letters (the same in every Western code page)
        private static bool AreCharactersWritable(string text)
        {
            foreach (char c in text)
            {
                if (c < 0x20 || (c > 0x7E && c < 0xA0) || c > 0xFF) return false;
            }

            return true;
        }

        private static float[] RunAdvances(TextLine line, TextRun run, float dpi)
        {
            float emPixels = TextLayoutEngine.FontSizeToPixels(run.Font.Size, run.Font.Unit, dpi);
            var metrics = run.Font.FontFamily.GetMetricsData(run.Font.Style);
            float emScale = metrics.UnitsPerEm > 0 ? (float)(emPixels / metrics.UnitsPerEm) : 1f;
            var face = run.Font.FontFamily.GetFontFace(run.Font.Style);
            float fallback = emPixels * TextLayoutEngine.DefaultCharWidthFactor;
            var advances = new float[run.Text.Length];
            float position = 0f;
            for (int i = 0; i < advances.Length; i++)
            {
                float advance = TextLayoutEngine.GetCharAdvance(run.Text[i], position, face, emScale, fallback, 0f, Array.Empty<float>(), emPixels);
                position += advance;
                if (run.Text[i] == ' ') advance += line.ExtraSpaceSpacing;
                if (i < advances.Length - 1) advance += line.ExtraCharacterSpacing;
                advances[i] = advance;
            }

            return advances;
        }

        private void SelectTextFont(DRITFont font, double scale)
        {
            float emPixels = TextLayoutEngine.FontSizeToPixels(font.Size, font.Unit, _dpiY);
            int height = (int)Math.Max(1, Math.Round(emPixels * scale));
            var key = (font.Name, height, font.Bold, font.Italic, font.Underline, font.Strikeout);
            if (_fontSlot >= 0 && _fontKey.Equals(key))
            {
                if (!_fontSelected)
                {
                    _b.SelectObject(_fontSlot);
                    _fontSelected = true;
                }

                return;
            }

            int slot = _b.CreateFont(-height, font.Bold ? 700 : 400, font.Italic, font.Underline, font.Strikeout, font.Name);
            _b.SelectObject(slot);
            if (_fontSlot >= 0) _b.DeleteObject(_fontSlot);
            _fontSlot = slot;
            _fontKey = key;
            _fontSelected = true;
        }

        // A metafile has no layers: use the context through a LayerRasterizer.
        public void BeginLayer(LayerOptions options)
            => throw new NotSupportedException("WmfDrawingContext cannot write layers by itself: use it through a LayerRasterizer.");

        public void EndLayer()
            => throw new NotSupportedException("WmfDrawingContext cannot write layers by itself: use it through a LayerRasterizer.");

        private static RectangleF Bounds(PointF[] points)
        {
            float minX = points[0].X, maxX = minX, minY = points[0].Y, maxY = minY;
            foreach (var p in points)
            {
                minX = Math.Min(minX, p.X);
                maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y);
                maxY = Math.Max(maxY, p.Y);
            }

            return new RectangleF(minX, minY, maxX - minX, maxY - minY);
        }

        private static bool IsWholePixels(RectangleF r, Bitmap bitmap)
            => r.X == Math.Floor(r.X) && r.Y == Math.Floor(r.Y) && r.Width == Math.Floor(r.Width) && r.Height == Math.Floor(r.Height)
               && r.Width >= 1 && r.Height >= 1 && r.X >= 0 && r.Y >= 0 && r.Right <= bitmap.Width && r.Bottom <= bitmap.Height;

        private static bool HasAlpha(Bitmap bitmap)
        {
            // an indexed picture has alpha where its palette has an entry that is not opaque; the other formats where a pixel is
            if ((bitmap.PixelFormat & PixelFormat.Indexed) != 0)
            {
                foreach (var entry in bitmap.Palette.Entries)
                    if (entry.A != 255) return true;
                return false;
            }

            if (!Image.IsAlphaPixelFormat(bitmap.PixelFormat)) return false;
            var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[bitmap.Width * 4];
                for (int y = 0; y < bitmap.Height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                    for (int x = 3; x < row.Length; x += 4)
                    {
                        if (row[x] != 255) return true;
                    }
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            return false;
        }

        // 24 bit rows of a rectangle of the bitmap, bottom-up and padded to four bytes, optionally mirrored
        private static byte[] BuildDib(Bitmap bitmap, Rectangle src, bool flipX, bool flipY)
        {
            int w = src.Width, h = src.Height;
            int stride = (w * 3 + 3) & ~3;
            var rows = new byte[stride * h];
            var data = bitmap.LockBits(src, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var line = new byte[w * 4];
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), line, 0, line.Length);
                    int target = (flipY ? y : h - 1 - y) * stride;
                    for (int x = 0; x < w; x++)
                    {
                        int s = (flipX ? w - 1 - x : x) * 4;
                        rows[target + x * 3] = line[s];
                        rows[target + x * 3 + 1] = line[s + 1];
                        rows[target + x * 3 + 2] = line[s + 2];
                    }
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            return rows;
        }

        // ── Drawing into a bitmap over the page ──────────────────────────────────────────────────────────────────

        /// <summary>
        /// Draws with <paramref name="paint"/> (given a surface that has the transform and clip of this context) into a bitmap that covers <paramref name="device"/> over what is on the
        /// page, and writes it as an opaque image: the way to put translucency, a gradient or text into a file that has none of them.
        /// </summary>
        private void RasterOver(RectangleF device, ClipPlan plan, Action<IDrawingContext> paint, bool ignoreClip = false, float scaleHint = 0f)
        {
            var b = plan.Bounds;
            float fl = Math.Max(device.Left - 1f, b.Left), ft = Math.Max(device.Top - 1f, b.Top);
            float fr = Math.Min(device.Right + 1f, b.Right), fb = Math.Min(device.Bottom + 1f, b.Bottom);
            int x0 = (int)Math.Floor(fl), y0 = (int)Math.Floor(ft), x1 = (int)Math.Ceiling(fr), y1 = (int)Math.Ceiling(fb);
            int w = x1 - x0, h = y1 - y0;
            if (w <= 0 || h <= 0) return;

            double scale = Math.Max(Math.Max(RasterScale, scaleHint), 1e-3f);
            if ((double)w * scale * h * scale > MaxRasterPixels)
            {
                scale = Math.Sqrt(MaxRasterPixels / ((double)w * h));
            }

            int bw = Math.Max(1, (int)Math.Ceiling(w * scale)), bh = Math.Max(1, (int)Math.Ceiling(h * scale));
            RasterizedParts++;
            using (var bitmap = new Bitmap(bw, bh))
            {
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.AntiAliasAtCorners = true;
                    using (var toBitmap = new Matrix())
                    {
                        toBitmap.Translate(-x0, -y0);
                        toBitmap.Scale(bw / (float)w, bh / (float)h, MatrixOrder.Append);
                        g.SetDeviceMatrix(toBitmap);
                    }

                    // a new surface has the clip of its own rectangle, in the coordinates of the page: the backdrop is drawn without a clip, then the shape with the clip of this context
                    g.Clip = new Region();
                    PaintBackdrop(g, Position);
                    g.ResetTransform();
                    g.DeviceClip = ignoreClip ? new Region() : _clip.Clone();
                    g.Transform = _transform.Clone();
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = _interpolationMode;
                    paint(g);
                }

                var rows = BuildDib(bitmap, new Rectangle(0, 0, bw, bh), false, false);
                _b.StretchDib(x0, y0, w, h, bw, bh, rows);
            }
        }

        // ── The backdrop ─────────────────────────────────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public void PaintBackdrop(Graphics target, int position)
        {
            target.Clear(Color.White);
            var scene = BackdropScene;
            if (scene == null) return;
            int count = Math.Min(position, scene.Commands.Count);
            if (_backdropReplays + count > BackdropReplayLimit)
            {
                PaintBackdropFromCache(target, scene, count);
                return;
            }

            _backdropReplays += count;
            int layers = 0;
            // a replay of its own, inside the replay that is writing the file: the tokens of its saves are its own
            var state = new ReplayState();
            for (int i = 0; i < count; i++)
            {
                var command = scene.Commands[i];
                command.Replay(target, state);

                if (command is BeginLayerCommand) layers++;
                else if (command is EndLayerCommand && layers > 0) layers--;
            }

            while (layers-- > 0) target.EndLayer();
        }

        /// <summary>
        /// A page with very many translucent parts: instead of replaying all the commands before each part, one replay of the page is kept and advanced, and the part
        /// takes its backdrop from it (at the resolution of <see cref="RasterScale"/>). Inside a layer the page cannot be shown as it is, so the paper is the backdrop there.
        /// </summary>
        private void PaintBackdropFromCache(Graphics target, VectorScene scene, int count)
        {
            if (_backdropCache == null)
            {
                float scale = Math.Max(RasterScale, 1e-3f);
                if ((double)_width * scale * _height * scale > MaxRasterPixels)
                    scale = (float)Math.Sqrt(MaxRasterPixels / ((double)_width * _height));
                _backdropCacheScale = scale;
                _backdropCache = new Bitmap(Math.Max(1, (int)Math.Ceiling(_width * scale)), Math.Max(1, (int)Math.Ceiling(_height * scale)));
                _backdropCacheGraphics = Graphics.FromImage(_backdropCache);
                _backdropCacheGraphics.AntiAliasAtCorners = true;
                using (var toBitmap = new Matrix())
                {
                    toBitmap.Scale(_backdropCache.Width / (float)_width, _backdropCache.Height / (float)_height);
                    _backdropCacheGraphics.SetDeviceMatrix(toBitmap);
                }

                _backdropCacheGraphics.Clip = new Region();
                _backdropCacheGraphics.Clear(Color.White);
                _backdropCacheState = new ReplayState();
            }

            if (count < _backdropCachePosition) return;

            // the page at a command can be shown only where no layer that composites is open (a layer with opacity 1 and no mask draws straight to the page);
            // the scan moves on from where it was, so that every command is looked at once, and is kept apart from the replay, which stands still while a layer is open
            if (count < _backdropScanPosition)
            {
                _backdropScanPosition = 0;
                _backdropScanLayers.Clear();
                _backdropScanOpen = 0;
            }

            for (; _backdropScanPosition < count; _backdropScanPosition++)
            {
                var command = scene.Commands[_backdropScanPosition];
                if (command is BeginLayerCommand begin)
                {
                    bool composites = !begin.Options.IsTransparent;
                    _backdropScanLayers.Push(composites);
                    if (composites) _backdropScanOpen++;
                }
                else if (command is EndLayerCommand && _backdropScanLayers.Count > 0)
                {
                    if (_backdropScanLayers.Pop()) _backdropScanOpen--;
                }
            }

            if (_backdropScanOpen != 0) return;
            for (int i = _backdropCachePosition; i < count; i++)
            {
                var command = scene.Commands[i];
                command.Replay(_backdropCacheGraphics!, _backdropCacheState!);
                if (command is BeginLayerCommand) _backdropCacheLayers++;
                else if (command is EndLayerCommand && _backdropCacheLayers > 0) _backdropCacheLayers--;
            }

            _backdropCachePosition = count;

            target.DrawImage(_backdropCache, new RectangleF(0, 0, _width, _height), new RectangleF(0, 0, _backdropCache.Width, _backdropCache.Height), GraphicsUnit.Pixel, null);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            // the replay stops where the last part is, which can be inside a layer that draws straight to the page
            while (_backdropCacheLayers-- > 0) _backdropCacheGraphics?.EndLayer();
            _backdropCacheGraphics?.Dispose();
            _backdropCache?.Dispose();
        }
    }
}
