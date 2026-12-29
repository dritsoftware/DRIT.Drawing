using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Rendering;

namespace DRIT.Drawing
{
    public partial class Graphics
    {
        // ── Layers ─────────────────────────────────────────────────────────────────────────────────────────────────────
        //
        // A layer on a bitmap surface is an off-screen bitmap with a Graphics of its own (the child) that everything drawn between BeginLayer and EndLayer is
        // forwarded to: the child has the same world transform, clip and hints (copied before each forwarded call, the clip only when it changed) and a device matrix
        // that moves the surface pixels of this Graphics into the pixels of the off-screen bitmap. EndLayer scales the alpha of the bitmap by the opacity and by the
        // alpha of the mask (which was rendered when the layer began) and draws it, one pixel to one pixel, with the clip that was current at BeginLayer.
        // Layers nest: a layer inside a layer is forwarded to the child, which has layers of its own.

        private sealed class LayerFrame
        {
            internal LayerFrame? Parent;           // the layer that was innermost when this one began
            internal Rectangle Area;               // the surface pixels of this Graphics that the layer covers
            internal Bitmap? Bitmap;               // null when the area is empty
            internal Graphics? Child;
            internal Bitmap? Mask;
            internal float Opacity = 1f;
            internal Region? BeginClip;            // the clip at BeginLayer, in the coordinates of this Graphics
            internal int ChildClipVersion = -1;
        }

        private sealed class LayerRecord
        {
            internal int StateDepth;               // _stateStack.Count at BeginLayer: Save and Restore must be balanced inside the layer
            internal LayerFrame? Frame;            // null when the layer does not change how the content is drawn
        }

        private readonly List<LayerRecord> _layerRecords = new List<LayerRecord>();
        private LayerFrame? _layerFrame;           // the innermost layer that has an off-screen bitmap
        private Matrix? _device;                   // surface pixels = world transform, then this (null: nothing)
        private Region? _surfaceClip;
        private int _surfaceClipVersion = -1;

        /// <summary>
        /// Begins a layer: everything drawn until the matching <see cref="EndLayer"/> is composited as one object, source-over, with the alpha
        /// <see cref="LayerOptions.Opacity"/> times the alpha of <see cref="LayerOptions.OpacityMask"/> at each pixel. The world transform and the clip that are current
        /// now apply to the composition. Layers nest. <see cref="Save"/> and <see cref="Restore"/> must be balanced inside a layer.
        /// </summary>
        /// <param name="options">How the layer is composited.</param>
        public void BeginLayer(LayerOptions options)
        {
            ThrowIfDisposed();
            if (options == null) throw new ArgumentNullException(nameof(options));
            _layerRecords.Add(new LayerRecord { StateDepth = _stateStack.Count });
            BeginLayerCore(options);
        }

        /// <summary>
        /// Ends the innermost layer and draws it. <see cref="InvalidOperationException"/> when no layer is open, or when <see cref="Save"/> and <see cref="Restore"/>
        /// are not balanced since the layer began.
        /// </summary>
        public void EndLayer()
        {
            ThrowIfDisposed();
            if (_layerRecords.Count == 0)
                throw new InvalidOperationException("EndLayer was called without a BeginLayer.");
            if (_stateStack.Count != _layerRecords[_layerRecords.Count - 1].StateDepth)
                throw new InvalidOperationException("Save and Restore are not balanced inside the layer: call EndLayer when the graphics state is the one that BeginLayer saw.");

            try
            {
                EndLayerCore();
            }
            finally
            {
                _layerRecords.RemoveAt(_layerRecords.Count - 1);
            }
        }

        /// <summary>The number of layers that are open (begun and not ended).</summary>
        internal int OpenLayerCount => _layerRecords.Count;

        /// <summary>
        /// Core implementation of <see cref="BeginLayer"/>. Override in a recording surface to capture the layer instead of compositing it (the bookkeeping of open
        /// layers is done by <see cref="BeginLayer"/> and <see cref="EndLayer"/>).
        /// </summary>
        protected virtual void BeginLayerCore(LayerOptions options)
        {
            var record = _layerRecords[_layerRecords.Count - 1];
            if (options.IsTransparent)
            {
                return; // drawing a group at full opacity is drawing its parts in order
            }

            var frame = new LayerFrame { Parent = _layerFrame, Opacity = options.Opacity, BeginClip = _clip.Clone() };
            frame.Area = LayerArea(options);
            if (frame.Area.Width > 0 && frame.Area.Height > 0)
            {
                frame.Bitmap = new Bitmap(frame.Area.Width, frame.Area.Height);
                var child = new Graphics(frame.Bitmap);
                child._device = DeviceFor(frame.Area);
                frame.Child = child;
                if (options.OpacityMask != null)
                {
                    frame.Mask = RenderMask(options.OpacityMask, frame.Area);
                }
            }

            record.Frame = frame;
            _layerFrame = frame;
        }

        /// <summary>Core implementation of <see cref="EndLayer"/>.</summary>
        protected virtual void EndLayerCore()
        {
            var frame = _layerRecords[_layerRecords.Count - 1].Frame;
            if (frame == null)
            {
                return;
            }

            _layerFrame = frame.Parent;
            try
            {
                if (frame.Bitmap != null && frame.Child != null)
                {
                    frame.Child.Dispose();
                    ScaleAlpha(frame.Bitmap, frame.Opacity, frame.Mask);
                    var current = _clip;
                    _clip = frame.BeginClip!;
                    _clipVersion++;
                    try
                    {
                        ComposeSurfaceRect(frame.Bitmap, frame.Area);
                    }
                    finally
                    {
                        _clip = current;
                        _clipVersion++;
                    }
                }
            }
            finally
            {
                frame.Bitmap?.Dispose();
                frame.Mask?.Dispose();
                if (!ReferenceEquals(frame.BeginClip, _clip))
                {
                    frame.BeginClip?.Dispose();
                }
            }
        }

        // the device matrix of a layer's child: this Graphics' own device matrix, then the move of the layer's area to the origin of its bitmap
        private Matrix DeviceFor(Rectangle area)
        {
            var m = _device != null ? _device.Clone() : new Matrix();
            m.Translate(-area.X, -area.Y, MatrixOrder.Append);
            return m;
        }

        // the surface pixels that a layer can change: the visible part of the clip, cut to the hint when there is one
        private Rectangle LayerArea(LayerOptions options)
        {
            var surface = new RectangleF(0f, 0f, _target!.Width, _target.Height);
            var visible = RectangleF.Intersect(SurfaceClip().GetBounds(), surface);
            if (options.Bounds is RectangleF hint)
            {
                using var m = SurfaceTransform();
                var corners = new[]
                {
                    new PointF(hint.Left, hint.Top), new PointF(hint.Right, hint.Top), new PointF(hint.Right, hint.Bottom), new PointF(hint.Left, hint.Bottom),
                };
                m.TransformPoints(corners);
                float left = corners[0].X, right = corners[0].X, top = corners[0].Y, bottom = corners[0].Y;
                foreach (var c in corners)
                {
                    left = Math.Min(left, c.X);
                    right = Math.Max(right, c.X);
                    top = Math.Min(top, c.Y);
                    bottom = Math.Max(bottom, c.Y);
                }

                visible = RectangleF.Intersect(visible, new RectangleF(left - 1f, top - 1f, right - left + 2f, bottom - top + 2f));
            }

            if (visible.IsEmpty || float.IsNaN(visible.Left) || float.IsNaN(visible.Top) || float.IsNaN(visible.Width) || float.IsNaN(visible.Height))
            {
                return Rectangle.Empty;
            }

            var area = Rectangle.FromLTRB(
                Math.Max(0, (int)Math.Floor(visible.Left)),
                Math.Max(0, (int)Math.Floor(visible.Top)),
                Math.Min(_target.Width, (int)Math.Ceiling(visible.Right)),
                Math.Min(_target.Height, (int)Math.Ceiling(visible.Bottom)));
            return area.Width <= 0 || area.Height <= 0 ? Rectangle.Empty : area;
        }

        // The alpha of a mask brush at every pixel of a layer's area: the brush is drawn over the whole area with the world transform that is current now.
        private Bitmap RenderMask(Brush brush, Rectangle area)
        {
            var bitmap = new Bitmap(area.Width, area.Height);
            using (var g = new Graphics(bitmap))
            {
                g._device = DeviceFor(area);
                g._clip.MakeInfinite(); // the clip of a new Graphics is its bitmap, which is not where the surface pixels of the area are
                g._clipVersion++;
                g._transform.Dispose();
                g._transform = _transform.Clone();
                g._pageUnit = _pageUnit;
                g._pageScale = _pageScale;
                g._interpolationMode = _interpolationMode;
                g._smoothingMode = SmoothingMode.None;

                using var toSurface = g.SurfaceTransform();
                if (toSurface.IsInvertible)
                {
                    using var inverse = toSurface.Clone();
                    inverse.Invert();
                    var corners = new[]
                    {
                        new PointF(-1f, -1f), new PointF(area.Width + 1f, -1f), new PointF(area.Width + 1f, area.Height + 1f), new PointF(-1f, area.Height + 1f),
                    };
                    inverse.TransformPoints(corners);
                    using var cover = new GraphicsPath();
                    cover.AddPolygonCore(corners);
                    g.FillPathCore(brush, cover, FillMode.Winding);
                }
            }

            return bitmap;
        }

        // The pixels of a layer scaled by the opacity and the mask's alpha (both of which only lower the alpha).
        private static void ScaleAlpha(Bitmap layer, float opacity, Bitmap? mask)
        {
            if (opacity >= 1f && mask == null)
            {
                return;
            }

            int width = layer.Width, height = layer.Height;
            var rect = new Rectangle(0, 0, width, height);
            var data = layer.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            BitmapData? maskData = mask?.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[width * 4];
                var maskRow = mask != null ? new byte[width * 4] : null;
                for (var y = 0; y < height; y++)
                {
                    var address = IntPtr.Add(data.Scan0, y * data.Stride);
                    Marshal.Copy(address, row, 0, row.Length);
                    if (maskRow != null)
                    {
                        Marshal.Copy(IntPtr.Add(maskData!.Scan0, y * maskData.Stride), maskRow, 0, maskRow.Length);
                    }

                    for (var x = 0; x < width; x++)
                    {
                        var a = row[x * 4 + 3];
                        if (a == 0)
                        {
                            continue;
                        }

                        var scaled = a * opacity;
                        if (maskRow != null)
                        {
                            scaled *= maskRow[x * 4 + 3] / 255f;
                        }

                        row[x * 4 + 3] = (byte)(scaled + 0.5f);
                    }

                    Marshal.Copy(row, 0, address, row.Length);
                }
            }
            finally
            {
                layer.UnlockBits(data);
                if (maskData != null)
                {
                    mask!.UnlockBits(maskData);
                }
            }
        }

        // Draws a bitmap pixel for pixel at a rectangle of this Graphics' surface (inside a layer: of the surface of the innermost layer), with the current clip.
        private void ComposeSurfaceRect(Bitmap bitmap, Rectangle area)
        {
            if (_layerFrame != null)
            {
                var frame = _layerFrame;
                var child = LayerChild();
                child?.ComposeSurfaceRect(bitmap, new Rectangle(area.X - frame.Area.X, area.Y - frame.Area.Y, area.Width, area.Height));
                return;
            }

            ImageRenderer.Render(
                _target!, bitmap, new RectangleF(area.X, area.Y, area.Width, area.Height), new RectangleF(0f, 0f, bitmap.Width, bitmap.Height),
                GetClipRect(), InterpolationMode.NearestNeighbor, CompositingMode.SourceOver, null);
        }

        // The Graphics that drawing goes to while a layer is open (null: the layer has no area, so nothing is drawn), brought up to date with this one's state.
        private Graphics? LayerChild()
        {
            var frame = _layerFrame!;
            var child = frame.Child;
            if (child == null)
            {
                return null;
            }

            child._transform.Dispose();
            child._transform = _transform.Clone();
            child._pageUnit = _pageUnit;
            child._pageScale = _pageScale;
            child._smoothingMode = _smoothingMode;
            child._interpolationMode = _interpolationMode;
            child._compositingMode = _compositingMode;
            child._compositingQuality = _compositingQuality;
            child._pixelOffsetMode = _pixelOffsetMode;
            child._antiAliasAtCorners = _antiAliasAtCorners;
            child._textRenderingHint = _textRenderingHint;
            child._renderingOrigin = _renderingOrigin;
            child.FontFallback = FontFallback;
            if (frame.ChildClipVersion != _clipVersion)
            {
                child.ReplaceClip(_clip.Clone());
                frame.ChildClipVersion = _clipVersion;
            }

            return child;
        }

        // ── Device matrix (surface pixels from the pixels of the coordinate system the clip and the images are in) ──────────

        /// <summary>Makes this Graphics draw into a surface whose pixels are those of its coordinate system moved and scaled by <paramref name="matrix"/> (used to render a part of a scene, or a scene at another resolution).</summary>
        internal void SetDeviceMatrix(Matrix matrix)
        {
            _device?.Dispose();
            _device = matrix.Clone();
            _clipVersion++;
        }

        /// <summary>
        /// The world-to-surface matrix that shapes are rasterised with: <see cref="SurfaceTransform"/> and the pixel offset. In GDI+ a pixel
        /// is centred on its coordinate unless <see cref="PixelOffsetMode.Half"/> (or <c>HighQuality</c>) is set, so an anti-aliased shape
        /// lies half a pixel up and to the left of where its coordinates put it (a rectangle from 2 to 6 half-covers the pixels 1 and 5 and
        /// covers 2 to 4); the shapes drawn without anti-aliasing are not moved, except by <c>Half</c>, which moves what they cover half a
        /// pixel the other way. <see cref="_antiAliasAtCorners"/> keeps the squares of the pixels at their coordinates for the surfaces
        /// that the library draws itself (scenes, metafiles, glyph runs).
        /// </summary>
        private Matrix ShapeTransform()
        {
            var m = SurfaceTransform();
            if (_glyphFill)
                return m; // text is not moved by the pixel offset mode
            bool antiAlias = _smoothingMode == SmoothingMode.AntiAlias || _smoothingMode == SmoothingMode.HighQuality;
            float shift = antiAlias
                ? (PixelOffsetIsHalf || _antiAliasAtCorners ? 0f : 0.5f)
                : (PixelOffsetIsHalf ? -0.5f : 0f);
            if (shift != 0f)
                m.Translate(shift, shift, MatrixOrder.Append);
            return m;
        }

        private Matrix SurfaceTransform()
        {
            var m = _transform.Clone();
            if (_device != null)
            {
                m.Multiply(_device, MatrixOrder.Append);
            }

            return m;
        }

        // the clip in surface pixels (the clip itself when there is no device matrix)
        private Region SurfaceClip()
        {
            if (_device == null)
            {
                return _clip;
            }

            if (_surfaceClip == null || _surfaceClipVersion != _clipVersion)
            {
                _surfaceClip?.Dispose();
                _surfaceClip = _clip.Clone();
                _surfaceClip.Transform(_device);
                _surfaceClipVersion = _clipVersion;
            }

            return _surfaceClip;
        }

        private RectangleF DeviceRect(RectangleF r)
        {
            if (_device == null)
            {
                return r;
            }

            var corners = new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Bottom) };
            _device.TransformPoints(corners);
            return new RectangleF(
                Math.Min(corners[0].X, corners[1].X), Math.Min(corners[0].Y, corners[1].Y), Math.Abs(corners[1].X - corners[0].X), Math.Abs(corners[1].Y - corners[0].Y));
        }

        private PointF[] DevicePoints(PointF[] points)
        {
            if (_device != null)
            {
                _device.TransformPoints(points);
            }

            return points;
        }

        private void DisposeLayers()
        {
            foreach (var record in _layerRecords)
            {
                var frame = record.Frame;
                if (frame == null)
                {
                    continue;
                }

                frame.Child?.Dispose();
                frame.Bitmap?.Dispose();
                frame.Mask?.Dispose();
                frame.BeginClip?.Dispose();
            }

            _layerFrame = null;
            _surfaceClip?.Dispose();
            _device?.Dispose();
        }
    }
}
