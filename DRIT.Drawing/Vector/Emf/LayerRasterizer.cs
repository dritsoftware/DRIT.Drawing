using System;
using System.Collections.Generic;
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

namespace DRIT.Drawing.Vector.Emf
{
    /// <summary>
    /// Gives a drawing context that cannot keep a layer (a classic or EMF+ metafile has no group opacity and no mask) the ability to draw one: everything drawn
    /// inside a layer that changes anything is recorded instead of being forwarded, and when the layer ends it is rasterized (with a bitmap
    /// <see cref="Graphics"/>, which composites layers) at <see cref="RasterizeDpi"/> and drawn into the inner context as one image, with the clip that was current
    /// at <see cref="BeginLayer"/>. A layer that changes nothing (opacity 1, no mask) stays vector: its content is forwarded as if there were no layer. Everything
    /// else is forwarded to the inner context unchanged.
    /// </summary>
    internal sealed class LayerRasterizer : IDrawingContext
    {
        /// <summary>The default resolution of a rasterized layer, in pixels per inch (the inner context's device is taken to be 96 dpi).</summary>
        internal const float DefaultRasterizeDpi = 150f;

        /// <summary>The most pixels a rasterized layer has; a layer that would be larger is rasterized at a lower resolution.</summary>
        internal const long MaxLayerPixels = 64_000_000;

        private readonly IDrawingContext _inner;
        private readonly Stack<LayerKind> _kinds = new Stack<LayerKind>();
        private VectorScene? _scene;
        private RecordingGraphics? _recorder;
        private int _nesting;
        private LayerOptions? _options;
        private Matrix? _beginTransform;
        private Region? _beginClip;
        private int _backdropPosition;

        private enum LayerKind
        {
            Transparent,
            Capturing,
            Nested,
        }

        internal LayerRasterizer(IDrawingContext inner, float rasterizeDpi = DefaultRasterizeDpi)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            RasterizeDpi = rasterizeDpi > 0f ? rasterizeDpi : DefaultRasterizeDpi;
        }

        internal float RasterizeDpi { get; }

        private IDrawingContext Current => (IDrawingContext?)_recorder ?? _inner;

        // ── Layers ─────────────────────────────────────────────────────────────────────────────────────────────────────

        public void BeginLayer(LayerOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (_recorder != null)
            {
                _recorder.BeginLayer(options); // a layer inside a captured layer is recorded with it
                _kinds.Push(LayerKind.Nested);
                _nesting++;
                return;
            }

            if (options.IsTransparent)
            {
                _kinds.Push(LayerKind.Transparent);
                return;
            }

            _options = options;
            _backdropPosition = (_inner as IBackdropSource)?.Position ?? 0;
            _beginTransform = _inner.Transform.Clone();
            _beginClip = _inner.Clip.Clone();
            _scene = new VectorScene { Width = _inner.Width, Height = _inner.Height, DpiX = _inner.DpiX, DpiY = _inner.DpiY };
            _recorder = new RecordingGraphics(_scene, _inner.Width, _inner.Height);
            _recorder.Transform = _beginTransform.Clone();
            _recorder.DeviceClip = _beginClip.Clone();
            _recorder.SmoothingMode = _inner.SmoothingMode;
            _recorder.InterpolationMode = _inner.InterpolationMode;
            _recorder.CompositingMode = _inner.CompositingMode;
            _recorder.CompositingQuality = _inner.CompositingQuality;
            _recorder.PixelOffsetMode = _inner.PixelOffsetMode;
            _recorder.TextRenderingHint = _inner.TextRenderingHint;
            _recorder.PageUnit = _inner.PageUnit;
            _recorder.PageScale = _inner.PageScale;
            _recorder.RenderingOrigin = _inner.RenderingOrigin;
            _scene.Commands.Clear(); // the state above is the starting state of the replay, not content
            _kinds.Push(LayerKind.Capturing);
        }

        public void EndLayer()
        {
            if (_kinds.Count == 0)
            {
                throw new InvalidOperationException("EndLayer was called without a BeginLayer.");
            }

            var kind = _kinds.Pop();
            switch (kind)
            {
                case LayerKind.Transparent:
                    return;
                case LayerKind.Nested:
                    _nesting--;
                    _recorder!.EndLayer();
                    return;
            }

            var recorder = _recorder!;
            var scene = _scene!;
            var options = _options!;
            var transform = _beginTransform!;
            var clip = _beginClip!;
            _recorder = null;
            _scene = null;
            try
            {
                recorder.Dispose();
                Rasterize(scene, options, transform, clip);
            }
            finally
            {
                transform.Dispose();
                clip.Dispose();
            }
        }

        private void Rasterize(VectorScene scene, LayerOptions options, Matrix transform, Region clip)
        {
            var device = new RectangleF(0f, 0f, _inner.Width, _inner.Height);
            var area = RectangleF.Intersect(clip.GetBounds(), device);
            if (options.Bounds is RectangleF hint)
            {
                var corners = new[] { new PointF(hint.Left, hint.Top), new PointF(hint.Right, hint.Top), new PointF(hint.Right, hint.Bottom), new PointF(hint.Left, hint.Bottom) };
                transform.TransformPoints(corners);
                float left = corners[0].X, right = corners[0].X, top = corners[0].Y, bottom = corners[0].Y;
                foreach (var c in corners)
                {
                    left = Math.Min(left, c.X);
                    right = Math.Max(right, c.X);
                    top = Math.Min(top, c.Y);
                    bottom = Math.Max(bottom, c.Y);
                }

                area = RectangleF.Intersect(area, new RectangleF(left - 1f, top - 1f, right - left + 2f, bottom - top + 2f));
            }

            if (area.IsEmpty || float.IsNaN(area.Left) || float.IsNaN(area.Top) || float.IsNaN(area.Width) || float.IsNaN(area.Height))
            {
                return;
            }

            int x0 = (int)Math.Floor(area.Left), y0 = (int)Math.Floor(area.Top);
            int x1 = (int)Math.Ceiling(area.Right), y1 = (int)Math.Ceiling(area.Bottom);
            int w = x1 - x0, h = y1 - y0;
            if (w <= 0 || h <= 0)
            {
                return;
            }

            // resolution: RasterizeDpi against the 96 dpi of the device, and no more pixels than the limit
            double scale = RasterizeDpi / 96.0;
            if ((double)w * scale * h * scale > MaxLayerPixels)
            {
                scale = Math.Sqrt(MaxLayerPixels / ((double)w * h));
            }

            int bw = Math.Max(1, (int)Math.Ceiling(w * scale)), bh = Math.Max(1, (int)Math.Ceiling(h * scale));
            using var bitmap = new Bitmap(bw, bh);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.AntiAliasAtCorners = true;
                using var toBitmap = new Matrix();
                toBitmap.Translate(-x0, -y0);
                toBitmap.Scale((float)(bw / (double)w), (float)(bh / (double)h), MatrixOrder.Append);
                g.SetDeviceMatrix(toBitmap);
                if (_inner is IBackdropSource backdrop)
                {
                    // a context that cannot blend (a WMF) gets an opaque image: the layer is drawn over the page as it is
                    g.Clip = new Region(); // a new surface is clipped to its own rectangle, in the coordinates of the page
                    backdrop.PaintBackdrop(g, _backdropPosition);
                    g.ResetTransform();
                }

                g.Transform = transform;
                g.DeviceClip = clip;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = _inner.InterpolationMode;
                g.BeginLayer(options);
                VectorScenePlayer.Play(scene, g);
                g.EndLayer();
            }

            // into the metafile as one image at the device rectangle of the layer, with the clip that was current when the layer began
            (_inner as IBackdropSource)?.NoteLayerImage();
            var state = _inner.Save();
            try
            {
                _inner.ResetTransform();
                if (_inner is EmfDrawingContext emf)
                {
                    emf.DrawImageWithAlpha(bitmap, new RectangleF(x0, y0, w, h)); // the alpha survives in GDI consumers too
                }
                else
                {
                    _inner.DrawImage(bitmap, new RectangleF(x0, y0, w, h), new RectangleF(0f, 0f, bw, bh), GraphicsUnit.Pixel, null);
                }
            }
            finally
            {
                _inner.Restore(state);
            }
        }

        // ── Everything else is the inner context's (or, while a layer is captured, the recorder's) ───────────────────

        public int Width => _inner.Width;
        public int Height => _inner.Height;
        public float DpiX => _inner.DpiX;
        public float DpiY => _inner.DpiY;

        public Matrix Transform { get => Current.Transform; set => Current.Transform = value; }
        public Region Clip { get => Current.Clip; set => Current.Clip = value; }
        public SmoothingMode SmoothingMode { get => Current.SmoothingMode; set => Current.SmoothingMode = value; }
        public InterpolationMode InterpolationMode { get => Current.InterpolationMode; set => Current.InterpolationMode = value; }
        public CompositingMode CompositingMode { get => Current.CompositingMode; set => Current.CompositingMode = value; }
        public CompositingQuality CompositingQuality { get => Current.CompositingQuality; set => Current.CompositingQuality = value; }
        public PixelOffsetMode PixelOffsetMode { get => Current.PixelOffsetMode; set => Current.PixelOffsetMode = value; }
        public TextRenderingHint TextRenderingHint { get => Current.TextRenderingHint; set => Current.TextRenderingHint = value; }
        public GraphicsUnit PageUnit { get => Current.PageUnit; set => Current.PageUnit = value; }
        public float PageScale { get => Current.PageScale; set => Current.PageScale = value; }
        public Point RenderingOrigin { get => Current.RenderingOrigin; set => Current.RenderingOrigin = value; }

        public void ResetTransform() => Current.ResetTransform();
        public void MultiplyTransform(Matrix m, MatrixOrder order = MatrixOrder.Prepend) => Current.MultiplyTransform(m, order);
        public void RotateTransform(float angle, MatrixOrder order = MatrixOrder.Prepend) => Current.RotateTransform(angle, order);
        public void ScaleTransform(float sx, float sy, MatrixOrder order = MatrixOrder.Prepend) => Current.ScaleTransform(sx, sy, order);
        public void TranslateTransform(float dx, float dy, MatrixOrder order = MatrixOrder.Prepend) => Current.TranslateTransform(dx, dy, order);

        public void SetClip(RectangleF rect, CombineMode mode = CombineMode.Replace) => Current.SetClip(rect, mode);
        public void SetClip(GraphicsPath path, CombineMode mode = CombineMode.Replace) => Current.SetClip(path, mode);
        public void SetClip(Region region, CombineMode mode = CombineMode.Replace) => Current.SetClip(region, mode);
        public void IntersectClip(RectangleF rect) => Current.IntersectClip(rect);
        public void IntersectClip(Region region) => Current.IntersectClip(region);
        public void ExcludeClip(Rectangle rect) => Current.ExcludeClip(rect);
        public void ExcludeClip(Region region) => Current.ExcludeClip(region);
        public void ResetClip() => Current.ResetClip();
        public void TranslateClip(float dx, float dy) => Current.TranslateClip(dx, dy);

        public GraphicsState Save() => Current.Save();
        public void Restore(GraphicsState state) => Current.Restore(state);
        public GraphicsContainer BeginContainer() => Current.BeginContainer();
        public GraphicsContainer BeginContainer(RectangleF dst, RectangleF src, GraphicsUnit unit) => Current.BeginContainer(dst, src, unit);
        public void EndContainer(GraphicsContainer container) => Current.EndContainer(container);

        public void Clear(Color color) => Current.Clear(color);
        public void DrawPath(Pen pen, GraphicsPath path) => Current.DrawPath(pen, path);
        public void FillPath(Brush brush, GraphicsPath path) => Current.FillPath(brush, path);
        public void FillPath(Brush brush, GraphicsPath path, FillMode fillMode) => Current.FillPath(brush, path, fillMode);
        public void DrawImage(Image image, RectangleF destRect, RectangleF srcRect, GraphicsUnit srcUnit, ImageAttributes? attr)
            => Current.DrawImage(image, destRect, srcRect, srcUnit, attr);
        public void DrawImage(Image image, PointF[] destPoints, RectangleF srcRect, GraphicsUnit srcUnit, ImageAttributes? attr)
            => Current.DrawImage(image, destPoints, srcRect, srcUnit, attr);
        public void DrawString(string s, Text.Font font, Brush brush, RectangleF layoutRect, StringFormat? format)
            => Current.DrawString(s, font, brush, layoutRect, format);
        public void DrawString(string s, Text.Font font, Brush brush, RectangleF layoutRect, StringFormat? format, IReadOnlyList<float> advances)
            => Current.DrawString(s, font, brush, layoutRect, format, advances);

        public void Dispose()
        {
            _recorder?.Dispose();
            _beginTransform?.Dispose();
            _beginClip?.Dispose();
        }
    }
}
