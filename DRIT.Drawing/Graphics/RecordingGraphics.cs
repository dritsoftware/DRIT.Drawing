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

namespace DRIT.Drawing
{
    /// <summary>
    /// A <see cref="Graphics"/> surface that records drawing operations into a
    /// <see cref="Vector.VectorScene"/> instead of rasterizing. Same public API
    /// as <see cref="Graphics"/>. Reuses all convenience overloads unchanged;
    /// only primitives and state hooks are intercepted.
    /// </summary>
    public sealed class RecordingGraphics : Graphics
    {
        private readonly Vector.VectorScene _scene;
        private readonly int _width;
        private readonly int _height;
        private readonly float _dpiX;
        private readonly float _dpiY;
        private bool _suppressRecording;
        private readonly Dictionary<GraphicsState, SaveStateCommand> _saveCommands
            = new Dictionary<GraphicsState, SaveStateCommand>();

        /// <summary>
        /// Initializes a new <see cref="RecordingGraphics"/> bound to the specified scene.
        /// </summary>
        /// <param name="scene">The scene to record into.</param>
        /// <param name="width">The canvas width.</param>
        /// <param name="height">The canvas height.</param>
        internal RecordingGraphics(Vector.VectorScene scene, int width, int height)
            : base()
        {
            _scene  = scene;
            _width  = width;
            _height = height;
            _dpiX   = scene.DpiX;
            _dpiY   = scene.DpiY;
        }

        /// <inheritdoc/>
        protected override bool IsRecording => true;

        /// <inheritdoc/>
        public override int Width  => _width;

        /// <inheritdoc/>
        public override int Height => _height;

        /// <inheritdoc/>
        public override float DpiX => _dpiX;

        /// <inheritdoc/>
        public override float DpiY => _dpiY;

        internal override bool PaintsPixels => false;

        // ── Primitive overrides: record instead of rasterize ──────────────────

        /// <inheritdoc/>
        protected override void DrawPathCore(Pen pen, GraphicsPath path)
            => _scene.Add(new DrawPathCommand(pen, path));

        /// <inheritdoc/>
        protected override void FillPathCore(Brush brush, GraphicsPath path, FillMode fillMode)
            => _scene.Add(new FillPathCommand(brush, path, fillMode));

        /// <inheritdoc/>
        protected override void DrawImageCore(Image image, RectangleF destRect, RectangleF srcRect,
                                             GraphicsUnit srcUnit, ImageAttributes? attr)
            => _scene.Add(new DrawImageCommand(image, ToRectangleF(destRect), srcRect, srcUnit, attr));

        /// <inheritdoc/>
        protected override void DrawImageCore(Image image, PointF[] destPoints, RectangleF srcRect,
                                             GraphicsUnit srcUnit, ImageAttributes? attr)
        {
            var devicePoints = new PointF[destPoints.Length];
            for (int index = 0; index < destPoints.Length; index++)
                devicePoints[index] = ToPointF(destPoints[index]);
            _scene.Add(new DrawImageAffineCommand(image, devicePoints, srcRect, srcUnit, attr));
        }

        /// <inheritdoc/>
        protected override void DrawStringCore(string s, Text.Font font, Brush brush,
                                                RectangleF layoutRect, StringFormat? format)
            => _scene.Add(new DrawStringCommand(s, font, brush,
                ToRectangleF(layoutRect), format));

        /// <inheritdoc/>
        protected override void DrawStringCore(string s, Text.Font font, Brush brush,
                                                RectangleF layoutRect, StringFormat? format, IReadOnlyList<float> advances)
            => _scene.Add(new DrawStringCommand(s, font, brush,
                ToRectangleF(layoutRect), format, ScaleAdvances(advances)));

        // advances are distances along x in page units; the scene holds pixels
        private float[] ScaleAdvances(IReadOnlyList<float> advances)
        {
            var scaled = new float[advances.Count];
            for (int i = 0; i < scaled.Length; i++)
                scaled[i] = ToPointF(new PointF(advances[i], 0)).X;
            return scaled;
        }

        /// <inheritdoc/>
        protected override void ClearCore(Color color)
            => _scene.Add(new ClearCommand(color));

        // ── Layers: recorded as commands; the bookkeeping (open layers, balanced Save and Restore) is the base class's ──

        /// <inheritdoc/>
        protected override void BeginLayerCore(Drawing2D.LayerOptions options)
            => _scene.Add(new BeginLayerCommand(options));

        /// <inheritdoc/>
        protected override void EndLayerCore()
            => _scene.Add(new EndLayerCommand());

        // ── State hooks: record state commands ─────────────────────────────────

        /// <inheritdoc/>
        protected override void OnTransformChanged()
        {
            if (_suppressRecording) return;
            _scene.Add(new SetTransformCommand(Transform));
        }

        /// <inheritdoc/>
        protected override void OnClipChanged()
        {
            if (_suppressRecording) return;
            _scene.Add(new SetClipCommand(DeviceClip, CombineMode.Replace));
        }

        /// <inheritdoc/>
        protected override void OnHintChanged(object hintValue)
        {
            if (_suppressRecording) return;
            _scene.Add(new SetHintCommand(hintValue));
        }

        // ── State stack: record Save/Restore commands ──────────────────────────

        /// <inheritdoc/>
        public override GraphicsState Save()
        {
            var state = base.Save();
            var cmd = new SaveStateCommand();
            _scene.Add(cmd);
            _saveCommands[state] = cmd;
            return state;
        }

        /// <inheritdoc/>
        public override void Restore(GraphicsState graphicsState)
        {
            if (graphicsState == null) throw new ArgumentNullException(nameof(graphicsState));

            if (_saveCommands.TryGetValue(graphicsState, out var saveCmd))
                _scene.Add(new RestoreStateCommand(saveCmd));

            _suppressRecording = true;
            try
            {
                base.Restore(graphicsState);
            }
            finally
            {
                _suppressRecording = false;
            }
        }
    }
}