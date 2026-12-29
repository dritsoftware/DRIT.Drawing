using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Pens;
using DRIT.Drawing.Rendering;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Vector.Svg
{
    /// <summary>
    /// Top-level SVG reader: parses an SVG document from a stream using a
    /// forward-only <see cref="XmlReader"/> and produces a
    /// <see cref="VectorScene"/> by driving a <see cref="RecordingGraphics"/>.
    /// </summary>
    internal static class SvgReader
    {
        /// <summary>
        /// Reads an SVG document from the specified stream and returns a
        /// <see cref="VectorScene"/>.
        /// </summary>
        public static VectorScene Read(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));

            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                IgnoreComments = true,
                IgnoreWhitespace = true,
            };

            using var reader = XmlReader.Create(stream, settings);
            var ctx = new SvgReadContext();
            ctx.Parse(reader);
            return ctx.Scene;
        }

        /// <summary>
        /// Reads an SVG document from a string.
        /// </summary>
        public static VectorScene ReadString(string svg)
        {
            using var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(svg));
            return Read(ms);
        }
    }

    /// <summary>
    /// Internal parsing context that maintains the state stack, defs table,
    /// and the recording graphics surface.
    /// </summary>
    // a <mask>: its content, drawn when a group uses it (in the coordinates of that group), and whether it masks by the alpha of its content instead of the luminance
    internal sealed class SvgMaskDef
    {
        internal SvgMaskDef(System.Xml.Linq.XElement content, SvgStyle style, bool userSpace, string? x, string? y, string? width, string? height, bool alphaOnly)
        {
            Content = content;
            Style = style;
            UserSpace = userSpace;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            AlphaOnly = alphaOnly;
        }

        internal System.Xml.Linq.XElement Content { get; }

        /// <summary>The style the content inherits: that of the place of the mask, with the presentation attributes of the mask itself.</summary>
        internal SvgStyle Style { get; }

        /// <summary><c>maskUnits="userSpaceOnUse"</c>: <c>x</c>, <c>y</c>, <c>width</c> and <c>height</c> (lengths, as written) are the area of the mask; otherwise it is the area of the group.</summary>
        internal bool UserSpace { get; }

        internal string? X { get; }
        internal string? Y { get; }
        internal string? Width { get; }
        internal string? Height { get; }

        /// <summary><c>mask-type="alpha"</c>: the mask is the alpha of its content; otherwise its luminance times its alpha.</summary>
        internal bool AlphaOnly { get; }
    }

    internal sealed class SvgReadContext : IDisposable
    {
        public VectorScene Scene { get; } = new VectorScene();
        public Dictionary<string, object> Defs { get; }
        public SvgStyle CurrentStyle { get; private set; } = new SvgStyle();

        private RecordingGraphics? _graphics;
        private readonly Stack<(SvgStyle Style, GraphicsState? State)> _stateStack
            = new Stack<(SvgStyle, GraphicsState?)>();

        private bool _disposed;

        // the masks that are being drawn, in this context and the contexts inside it: a mask that uses itself is not drawn again
        private readonly HashSet<SvgMaskDef> _activeMasks;

        public SvgReadContext()
        {
            _activeMasks = new HashSet<SvgMaskDef>();
            Defs = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        }

        // the content of a pattern is read into a scene of its own, with the defs of the document
        private SvgReadContext(Dictionary<string, object> defs, HashSet<SvgMaskDef>? activeMasks = null)
        {
            Defs = defs;
            _activeMasks = activeMasks ?? new HashSet<SvgMaskDef>();
        }

        // ── Top-level parse ────────────────────────────────────────────────────

        public void Parse(XmlReader reader)
        {
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    string name = reader.LocalName;
                    if (name.Equals("svg", StringComparison.OrdinalIgnoreCase))
                    {
                        ReadRootSvg(reader);
                    }
                    else if (_graphics != null)
                    {
                        ReadElement(reader, name);
                    }
                }
            }
        }

        // ── Root <svg> ────────────────────────────────────────────────────────

        private void ReadRootSvg(XmlReader reader)
        {
            var style = new SvgStyle();
            var attrs = SvgStyleParser.ApplyAttributes(reader, style);

            // Dimensions
            int width = ResolveDimension(attrs, "width", 0);
            int height = ResolveDimension(attrs, "height", 0);

            // If no width/height, use viewBox
            if (width <= 0 || height <= 0)
            {
                string? viewBox = GetValue(attrs, "viewBox");
                if (!string.IsNullOrWhiteSpace(viewBox))
                {
                    var parts = viewBox.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 4)
                    {
                        float vbW = SvgStyleParser.ParseFloat(parts[2]);
                        float vbH = SvgStyleParser.ParseFloat(parts[3]);
                        if (width <= 0) width = (int)Math.Round(vbW);
                        if (height <= 0) height = (int)Math.Round(vbH);
                    }
                }
            }

            if (width <= 0) width = 800;
            if (height <= 0) height = 600;

            Scene.Width = width;
            Scene.Height = height;

            _graphics = new RecordingGraphics(Scene, width, height);
            CurrentStyle = style;

            // Root transform
            string? transform = GetValue(attrs, "transform");
            if (!string.IsNullOrWhiteSpace(transform))
            {
                var m = SvgTransformParser.Parse(transform);
                _graphics.MultiplyTransform(m, MatrixOrder.Prepend);
                m.Dispose();
            }

            // Process children
            if (!reader.IsEmptyElement)
            {
                ReadChildren(reader);
            }
        }

        // ── Element dispatch ──────────────────────────────────────────────────

        private void ReadElement(XmlReader reader, string name)
        {
            // Save current style and apply this element's attributes
            var savedStyle = CurrentStyle;
            var style = savedStyle.Clone();
            var attrs = SvgStyleParser.ApplyAttributes(reader, style);

            // Check display/visibility
            if (style.Display.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                SkipChildren(reader);
                CurrentStyle = savedStyle;
                return;
            }

            switch (name)
            {
                case "g":
                    PushGroup(reader, attrs, style, savedStyle);
                    break;

                case "svg":
                    ReadNestedSvg(reader, attrs, style, savedStyle);
                    break;

                case "defs":
                    ReadDefs(reader);
                    CurrentStyle = savedStyle;
                    break;

                case "linearGradient":
                case "radialGradient":
                    ReadGradientDef(reader, name == "radialGradient");
                    CurrentStyle = savedStyle;
                    break;

                case "clipPath":
                    ReadClipPathDef(reader);
                    CurrentStyle = savedStyle;
                    break;

                case "use":
                    ReadUse(reader, attrs, style);
                    CurrentStyle = savedStyle;
                    break;

                case "image":
                    ReadImageElement(attrs, style);
                    SkipChildren(reader);
                    CurrentStyle = savedStyle;
                    break;

                case "text":
                    ReadTextElement(reader, style);
                    CurrentStyle = savedStyle;
                    break;

                case "rect":
                case "circle":
                case "ellipse":
                case "line":
                case "polyline":
                case "polygon":
                case "path":
                    ReadShapeElement(name, attrs, style);
                    SkipChildren(reader);
                    CurrentStyle = savedStyle;
                    break;

                case "mask":
                    ReadMaskDef(reader, style);
                    CurrentStyle = savedStyle;
                    break;

                case "title":
                case "desc":
                case "metadata":
                    SkipChildren(reader);
                    CurrentStyle = savedStyle;
                    break;

                case "symbol":
                    // Skip non-rendering elements
                    SkipChildren(reader);
                    CurrentStyle = savedStyle;
                    break;

                default:
                    // Unknown element: skip gracefully
                    SkipChildren(reader);
                    CurrentStyle = savedStyle;
                    break;
            }
        }

        // ── <g> group ────────────────────────────────────────────────────────

        private void PushGroup(XmlReader reader, Dictionary<string, string> attrs,
            SvgStyle style, SvgStyle savedStyle)
        {
            GraphicsState? state = null;

            // Save graphics state for transform/clip
            state = _graphics!.Save();
            CurrentStyle = style;

            // Apply transform
            string? transform = GetValue(attrs, "transform");
            if (!string.IsNullOrWhiteSpace(transform))
            {
                var m = SvgTransformParser.Parse(transform);
                _graphics.MultiplyTransform(m, MatrixOrder.Prepend);
                m.Dispose();
            }

            // Apply clip-path
            ApplyClipPath(style.ClipPath);
            style.ClipPath = "none"; // clip-path is not inherited: the children are inside the clip already, and under their own transform it would be applied again, moved

            // The opacity of a group and its mask apply to the group as one object (a layer), not to each of its children: they are not inherited.
            bool layer = false;
            float groupOpacity = SvgStyleParser.ParseFloat(style.Opacity, 1f);
            string? maskRef = GetValue(attrs, "mask");
            Brush? maskBrush = null;
            if (!string.IsNullOrWhiteSpace(maskRef))
            {
                string maskId = maskRef.Trim();
                if (maskId.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
                {
                    maskId = maskId.Substring(4).TrimEnd(')').Trim().Trim('\'', '"').TrimStart('#');
                }

                if (Defs.TryGetValue(maskId, out var maskDef) && maskDef is SvgMaskDef mask)
                {
                    maskBrush = BuildMaskBrush(mask);
                }
            }

            if (groupOpacity < 1f || maskBrush != null)
            {
                var options = new LayerOptions { Opacity = groupOpacity, OpacityMask = maskBrush };
                _graphics.BeginLayer(options);
                layer = true;
                style.Opacity = "1";
            }

            _stateStack.Push((savedStyle, state));

            // Process children
            if (!reader.IsEmptyElement)
            {
                ReadChildren(reader);
            }

            if (layer)
            {
                _graphics.EndLayer();
            }

            // Pop: restore state
            _stateStack.Pop();
            CurrentStyle = savedStyle;
            _graphics.Restore(state!);
        }

        // A nested <svg> is a viewport: it moves its content to x and y, clips it to its width and height, and maps its viewBox to that box.
        private void ReadNestedSvg(XmlReader reader, Dictionary<string, string> attrs, SvgStyle style, SvgStyle savedStyle)
        {
            GraphicsState state = _graphics!.Save();
            CurrentStyle = style;

            float x = SvgStyleParser.ParseFloat(GetValue(attrs, "x"), 0f), y = SvgStyleParser.ParseFloat(GetValue(attrs, "y"), 0f);
            float width = SvgStyleParser.ParseFloat(GetValue(attrs, "width"), 0f), height = SvgStyleParser.ParseFloat(GetValue(attrs, "height"), 0f);
            _graphics.TranslateTransform(x, y, MatrixOrder.Prepend);
            if (width > 0f && height > 0f)
                _graphics.SetClip(new RectangleF(0f, 0f, width, height), CombineMode.Intersect);

            if (TryParseViewBox(GetValue(attrs, "viewBox"), out RectangleF box) && width > 0f && height > 0f)
            {
                _graphics.ScaleTransform(width / box.Width, height / box.Height, MatrixOrder.Prepend);
                _graphics.TranslateTransform(-box.X, -box.Y, MatrixOrder.Prepend);
            }

            _stateStack.Push((savedStyle, state));
            if (!reader.IsEmptyElement)
                ReadChildren(reader);
            _stateStack.Pop();
            CurrentStyle = savedStyle;
            _graphics.Restore(state);
        }

        private static bool TryParseViewBox(string? text, out RectangleF box)
        {
            box = RectangleF.Empty;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text!.Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) return false;
            float w = SvgStyleParser.ParseFloat(parts[2], 0f), h = SvgStyleParser.ParseFloat(parts[3], 0f);
            if (!(w > 0f) || !(h > 0f)) return false;
            box = new RectangleF(SvgStyleParser.ParseFloat(parts[0], 0f), SvgStyleParser.ParseFloat(parts[1], 0f), w, h);
            return true;
        }

        // ── <defs> ────────────────────────────────────────────────────────────

        private void ReadDefs(XmlReader reader)
        {
            if (reader.IsEmptyElement) return;

            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement) break;
                if (reader.NodeType != XmlNodeType.Element) continue;

                string name = reader.LocalName;
                switch (name)
                {
                    case "linearGradient":
                        ReadGradientDef(reader, isRadial: false);
                        break;
                    case "radialGradient":
                        ReadGradientDef(reader, isRadial: true);
                        break;
                    case "clipPath":
                        ReadClipPathDef(reader);
                        break;
                    case "pattern":
                        ReadPatternDef(reader);
                        break;
                    case "mask":
                    {
                        var maskStyle = CurrentStyle.Clone();
                        SvgStyleParser.ApplyAttributes(reader, maskStyle);
                        ReadMaskDef(reader, maskStyle);
                        break;
                    }
                    default:
                        // Store other defs (shapes for <use>) by id
                        string? id = reader.GetAttribute("id");
                        if (!string.IsNullOrEmpty(id))
                        {
                            StoreUseTarget(reader, id, name);
                        }
                        else
                        {
                            SkipChildren(reader);
                        }
                        break;
                }
            }
        }

        // A <pattern> that holds one <image> that fills its tile (what the writer makes for an image texture brush) is a texture brush. A pattern with anything
        // else in it (shapes, text, several images, an image that does not fill the tile) is a scene that is tiled: it is read into a scene of its own.
        private void ReadPatternDef(XmlReader reader)
        {
            string? id = reader.GetAttribute("id");
            float tileWidth = SvgStyleParser.ParseFloat(reader.GetAttribute("width"), 0f);
            float tileHeight = SvgStyleParser.ParseFloat(reader.GetAttribute("height"), 0f);
            float originX = SvgStyleParser.ParseFloat(reader.GetAttribute("x"), 0f);
            float originY = SvgStyleParser.ParseFloat(reader.GetAttribute("y"), 0f);
            string? transformText = reader.GetAttribute("patternTransform");
            string? viewBoxText = reader.GetAttribute("viewBox");
            if (reader.IsEmptyElement)
            {
                return;
            }

            System.Xml.Linq.XElement element;
            using (var subtree = reader.ReadSubtree())
            {
                element = System.Xml.Linq.XElement.Load(subtree);
            }

            if (string.IsNullOrEmpty(id) || !(tileWidth > 0f) || !(tileHeight > 0f))
            {
                return;
            }

            var matrix = string.IsNullOrWhiteSpace(transformText) ? new Matrix() : SvgTransformParser.Parse(transformText!);
            var children = new List<System.Xml.Linq.XElement>(element.Elements());
            if (children.Count == 1 && children[0].Name.LocalName == "image" && viewBoxText == null)
            {
                DRIT.Drawing.Imaging.Image? image = null;
                RectangleF rect = RectangleF.Empty;
                using (var childReader = children[0].CreateReader())
                {
                    childReader.Read();
                    var read = SvgImageReader.ReadImage(SvgStyleParser.ApplyAttributes(childReader, new SvgStyle()));
                    if (read != null && read.Value.Image != null)
                    {
                        image = read.Value.Image;
                        rect = read.Value.DestRect;
                    }
                }

                const float Tolerance = 0.01f;
                bool fills = image != null && image.Width > 0 && image.Height > 0
                    && Math.Abs(rect.X) < Tolerance && Math.Abs(rect.Y) < Tolerance
                    && Math.Abs(rect.Width - tileWidth) < Tolerance && Math.Abs(rect.Height - tileHeight) < Tolerance;
                if (fills && originX == 0f && originY == 0f)
                {
                    Defs[id!] = new SvgPatternDef(image!, rect, tileWidth, tileHeight, matrix);
                    return;
                }

                image?.Dispose();
            }

            if (children.Count == 0)
            {
                return;
            }

            // The content is in the units of the viewBox (the tile when there is none); the scene is that box moved to the origin, and the brush scales it to the tile.
            if (!TryParseViewBox(viewBoxText, out RectangleF box))
            {
                box = new RectangleF(0f, 0f, tileWidth, tileHeight);
            }

            int sceneWidth = (int)Math.Max(1.0, Math.Min(16384.0, Math.Ceiling(box.Width)));
            int sceneHeight = (int)Math.Max(1.0, Math.Min(16384.0, Math.Ceiling(box.Height)));
            var nested = new SvgReadContext(Defs);
            nested.BeginScene(sceneWidth, sceneHeight, -box.X, -box.Y);
            using (var contentReader = element.CreateReader())
            {
                contentReader.Read();
                nested.ReadChildren(contentReader);
            }

            var brushSpace = new Matrix();
            brushSpace.Scale(tileWidth / box.Width, tileHeight / box.Height);
            brushSpace.Translate(originX, originY, MatrixOrder.Append);
            brushSpace.Multiply(matrix, MatrixOrder.Append);
            Defs[id!] = new SvgScenePatternDef(new DRIT.Drawing.Imaging.SvgImage(nested.Scene), new RectangleF(0f, 0f, box.Width, box.Height), brushSpace);
        }

        private void BeginScene(int width, int height, float dx, float dy, SvgStyle? style = null)
        {
            Scene.Width = width;
            Scene.Height = height;
            _graphics = new RecordingGraphics(Scene, width, height);
            CurrentStyle = style?.Clone() ?? new SvgStyle();
            if (dx != 0f || dy != 0f)
            {
                _graphics.TranslateTransform(dx, dy, MatrixOrder.Prepend);
            }
        }

        private void ReadGradientDef(XmlReader reader, bool isRadial)
        {
            var gd = SvgBrushReader.ReadGradient(reader, isRadial);
            if (!string.IsNullOrEmpty(gd.Id))
                Defs[gd.Id] = gd;
        }

        // A <mask>: kept as it is and drawn where a group uses it, because what it masks is in the coordinates of that group.
        private void ReadMaskDef(XmlReader reader, SvgStyle style)
        {
            string? id = reader.GetAttribute("id");
            string? maskType = reader.GetAttribute("mask-type");
            string? styleText = reader.GetAttribute("style");
            if (styleText != null)
            {
                foreach (var declaration in styleText.Split(';'))
                {
                    int colon = declaration.IndexOf(':');
                    if (colon > 0 && declaration.Substring(0, colon).Trim().Equals("mask-type", StringComparison.OrdinalIgnoreCase))
                        maskType = declaration.Substring(colon + 1).Trim();
                }
            }

            bool userSpace = string.Equals(reader.GetAttribute("maskUnits"), "userSpaceOnUse", StringComparison.OrdinalIgnoreCase);
            string? x = reader.GetAttribute("x"), y = reader.GetAttribute("y"), width = reader.GetAttribute("width"), height = reader.GetAttribute("height");

            System.Xml.Linq.XElement element;
            if (reader.IsEmptyElement)
            {
                element = new System.Xml.Linq.XElement("mask");
            }
            else
            {
                using var subtree = reader.ReadSubtree();
                element = System.Xml.Linq.XElement.Load(subtree);
                // ReadSubtree leaves the reader on the end element; the caller reads on from there
            }

            // the opacity and the clip of the mask element are not inherited by what it draws
            var inherited = style.Clone();
            inherited.Opacity = "1";
            inherited.ClipPath = "none";
            if (!string.IsNullOrEmpty(id))
                Defs[id!] = new SvgMaskDef(element, inherited, userSpace, x, y, width, height, string.Equals(maskType?.Trim(), "alpha", StringComparison.OrdinalIgnoreCase));
        }

        // A length of the mask area in user units: units are converted at 96 per inch, a percentage is of the viewport (its size in the units of the group is given)
        private static float MaskLength(string? text, float viewport, float fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            string s = text!.Trim();
            float value = SvgStyleParser.ParseLength(s, float.NaN);
            if (float.IsNaN(value))
            {
                // a percentage, or text that is not a length
                if (!s.EndsWith("%", StringComparison.Ordinal)) return fallback;
                return SvgStyleParser.ParseFloat(s.Substring(0, s.Length - 1), 0f) * viewport / 100f;
            }

            if (s.EndsWith("pt", StringComparison.OrdinalIgnoreCase)) return value * 96f / 72f;
            if (s.EndsWith("pc", StringComparison.OrdinalIgnoreCase)) return value * 16f;
            if (s.EndsWith("in", StringComparison.OrdinalIgnoreCase)) return value * 96f;
            if (s.EndsWith("cm", StringComparison.OrdinalIgnoreCase)) return value * 96f / 2.54f;
            if (s.EndsWith("mm", StringComparison.OrdinalIgnoreCase)) return value * 96f / 25.4f;
            return value;
        }

        // The brush that masks a layer: what the mask draws, over the part of the group's own coordinates that can be seen (or the area of the mask), as white with the
        // coverage of the mask for alpha. Outside what the mask draws it is transparent, so it hides the group there.
        private Brush? BuildMaskBrush(SvgMaskDef mask)
        {
            // a mask that is drawing itself (it holds a group that uses it): the inner use hides what it masks
            if (!_activeMasks.Add(mask)) return new SolidBrush(Color.FromArgb(0, 255, 255, 255));
            try
            {
                return BuildMaskBrushCore(mask);
            }
            finally
            {
                _activeMasks.Remove(mask);
            }
        }

        private Brush? BuildMaskBrushCore(SvgMaskDef mask)
        {
            if (_graphics == null) return null;
            Brush Hide() => new SolidBrush(Color.FromArgb(0, 255, 255, 255));

            using var toDevice = _graphics.Transform;
            var e = toDevice.Elements;
            double determinant = Math.Abs((double)e[0] * e[3] - (double)e[1] * e[2]);
            if (!toDevice.IsInvertible || !(determinant > 1e-12)) return Hide();

            using var inverse = toDevice.Clone();
            inverse.Invert();
            var corners = new[] { new PointF(0f, 0f), new PointF(Scene.Width, 0f), new PointF(Scene.Width, Scene.Height), new PointF(0f, Scene.Height) };
            inverse.TransformPoints(corners);
            float left = Math.Min(Math.Min(corners[0].X, corners[1].X), Math.Min(corners[2].X, corners[3].X));
            float top = Math.Min(Math.Min(corners[0].Y, corners[1].Y), Math.Min(corners[2].Y, corners[3].Y));
            float right = Math.Max(Math.Max(corners[0].X, corners[1].X), Math.Max(corners[2].X, corners[3].X));
            float bottom = Math.Max(Math.Max(corners[0].Y, corners[1].Y), Math.Max(corners[2].Y, corners[3].Y));

            // the area of the mask when it has one: what it draws outside it does not count
            RectangleF? area = null;
            if (mask.UserSpace && mask.Width != null && mask.Height != null)
            {
                float viewportWidth = right - left, viewportHeight = bottom - top;
                area = new RectangleF(
                    MaskLength(mask.X, viewportWidth, 0f), MaskLength(mask.Y, viewportHeight, 0f),
                    MaskLength(mask.Width, viewportWidth, 0f), MaskLength(mask.Height, viewportHeight, 0f));
                if (!(area.Value.Width > 0f) || !(area.Value.Height > 0f)) return Hide();
                left = Math.Max(left, area.Value.Left); top = Math.Max(top, area.Value.Top);
                right = Math.Min(right, area.Value.Right); bottom = Math.Min(bottom, area.Value.Bottom);
            }

            // whole units of the group's coordinates, so that a mask drawn at the scale of the page falls on the pixels of the page
            left = (float)Math.Floor(left); top = (float)Math.Floor(top); right = (float)Math.Ceiling(right); bottom = (float)Math.Ceiling(bottom);
            if (!(right > left) || !(bottom > top)) return Hide();
            if (right - left > 1e6f || bottom - top > 1e6f) return null;
            var clip = area ?? new RectangleF(left, top, right - left, bottom - top);

            // a transparent margin: a clamped texture repeats its edge pixels, and the mask must not go on outside what it draws
            left -= 1f; top -= 1f; right += 1f; bottom += 1f;

            int sceneWidth = (int)(right - left), sceneHeight = (int)(bottom - top);
            double scale = Math.Sqrt(determinant);
            const double MaxPixels = 16_000_000;
            if ((double)sceneWidth * scale * sceneHeight * scale > MaxPixels) scale = Math.Sqrt(MaxPixels / ((double)sceneWidth * sceneHeight));
            int bitmapWidth = (int)Math.Max(1.0, Math.Min(16384.0, Math.Ceiling(sceneWidth * scale)));
            int bitmapHeight = (int)Math.Max(1.0, Math.Min(16384.0, Math.Ceiling(sceneHeight * scale)));

            // the content in the coordinates of the group, clipped to the area of the mask, and drawn with a device matrix (a world transform that the content sets
            // cannot take the place of the scale of the bitmap)
            using var nested = new SvgReadContext(Defs, _activeMasks);
            nested.BeginScene(sceneWidth, sceneHeight, 0f, 0f, mask.Style);
            nested.ClipTo(clip);
            using (var contentReader = mask.Content.CreateReader())
            {
                contentReader.Read();
                nested.ReadChildren(contentReader);
            }

            var drawn = new DRIT.Drawing.Imaging.Bitmap(bitmapWidth, bitmapHeight);
            using (var g = Graphics.FromImage(drawn))
            {
                g.AntiAliasAtCorners = true;
                using (var toBitmap = new Matrix())
                {
                    toBitmap.Translate(-left, -top);
                    toBitmap.Scale(bitmapWidth / (float)sceneWidth, bitmapHeight / (float)sceneHeight, MatrixOrder.Append);
                    g.SetDeviceMatrix(toBitmap);
                }

                g.Clip = new Region();
                VectorScenePlayer.Play(nested.Scene, g);
            }

            var rect = new Rectangle(0, 0, bitmapWidth, bitmapHeight);
            var data = drawn.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[bitmapWidth * 4];
                for (int y = 0; y < bitmapHeight; y++)
                {
                    var line = IntPtr.Add(data.Scan0, y * data.Stride);
                    System.Runtime.InteropServices.Marshal.Copy(line, row, 0, row.Length);
                    for (int x = 0; x < bitmapWidth; x++)
                    {
                        int i = x * 4;
                        byte alpha = row[i + 3];
                        byte value = alpha;
                        if (!mask.AlphaOnly && alpha != 0)
                        {
                            // luminance of the colour (sRGB coefficients of the SVG specification) times the alpha
                            double luminance = 0.2125 * row[i + 2] + 0.7154 * row[i + 1] + 0.0721 * row[i];
                            value = (byte)Math.Min(255.0, Math.Round(luminance * alpha / 255.0));
                        }

                        row[i] = row[i + 1] = row[i + 2] = 255;
                        row[i + 3] = value;
                    }

                    System.Runtime.InteropServices.Marshal.Copy(row, 0, line, row.Length);
                }
            }
            finally
            {
                drawn.UnlockBits(data);
            }

            var brush = new TextureBrush(drawn, WrapMode.Clamp);
            var placement = new Matrix();
            placement.Scale(sceneWidth / (float)bitmapWidth, sceneHeight / (float)bitmapHeight);
            placement.Translate(left, top, MatrixOrder.Append);
            brush.Transform = placement;
            return brush;
        }

        // what is drawn from here on is drawn only inside the rectangle (in the coordinates of the scene)
        private void ClipTo(RectangleF rectangle)
        {
            if (_graphics == null) return;
            using var region = new Region(rectangle);
            _graphics.Clip = region;
        }

        private void ReadClipPathDef(XmlReader reader)
        {
            string? id = reader.GetAttribute("id");
            var clipPath = SvgClipReader.ReadClipPath(reader);
            if (!string.IsNullOrEmpty(id))
                Defs[id] = clipPath;
            else
                clipPath.Region.Dispose();
        }

        // ── <use> ──────────────────────────────────────────────────────────────

        private void StoreUseTarget(XmlReader reader, string id, string elementName)
        {
            // For shapes in defs, parse and store the path + style
            var style = new SvgStyle();
            var attrs = SvgStyleParser.ApplyAttributes(reader, style);
            var path = SvgShapeReader.ReadShape(elementName, attrs, style);
            if (path != null)
            {
                Defs[id] = (path, style);
            }
            SkipChildren(reader);
        }

        private void ReadUse(XmlReader reader, Dictionary<string, string> attrs, SvgStyle style)
        {
            string? href = GetValue(attrs, "href") ?? GetValue(attrs, "xlink:href");
            if (string.IsNullOrWhiteSpace(href)) return;

            // Extract id from url(#id) or #id
            string id = href.Trim();
            if (id.StartsWith("#")) id = id.Substring(1);

            if (!Defs.TryGetValue(id, out var def))
                return;

            // Apply use's transform (x, y → translate, plus transform attr)
            GraphicsState? state = _graphics!.Save();

            float useX = SvgShapeReader.GetFloat(attrs, "x");
            float useY = SvgShapeReader.GetFloat(attrs, "y");
            if (useX != 0 || useY != 0)
                _graphics.TranslateTransform(useX, useY, MatrixOrder.Prepend);

            string? transform = GetValue(attrs, "transform");
            if (!string.IsNullOrWhiteSpace(transform))
            {
                var m = SvgTransformParser.Parse(transform);
                _graphics.MultiplyTransform(m, MatrixOrder.Prepend);
                m.Dispose();
            }

            if (def is ValueTuple<GraphicsPath, SvgStyle> shapeDef)
            {
                // Draw the referenced shape with the use's style (or the shape's style)
                var effectiveStyle = style.Clone();
                // Use the shape's own style where the use doesn't override
                // (simplified: use current style)
                DrawShape(shapeDef.Item1, effectiveStyle);
            }
            else if (def is GraphicsPath clipPath)
            {
                DrawShape(clipPath, style);
            }

            _graphics.Restore(state);
        }

        // ── Shape elements ─────────────────────────────────────────────────────

        private void ReadShapeElement(string name, Dictionary<string, string> attrs, SvgStyle style)
        {
            GraphicsPath? path = SvgShapeReader.ReadShape(name, attrs, style);
            if (path == null || path.PointCount == 0) return;

            // the transform attribute of the shape itself (groups, <use> and <image> have their own handling)
            string? transform = GetValue(attrs, "transform");
            if (string.IsNullOrWhiteSpace(transform))
            {
                DrawShape(path, style);
                return;
            }

            var state = _graphics!.Save();
            try
            {
                using var m = SvgTransformParser.Parse(transform);
                _graphics.MultiplyTransform(m, MatrixOrder.Prepend);
                DrawShape(path, style);
            }
            finally
            {
                _graphics.Restore(state);
            }
        }

        private void DrawShape(GraphicsPath path, SvgStyle style)
        {
            // shape-rendering="crispEdges" is aliased edges: the shape is drawn with SmoothingMode.None, and the mode comes back afterwards
            GraphicsState? smoothingState = null;
            if (style.IsCrisp)
            {
                smoothingState = _graphics!.Save();
                _graphics.SmoothingMode = SmoothingMode.None;
            }

            try
            {
                DrawShapeContent(path, style);
            }
            finally
            {
                if (smoothingState != null)
                {
                    _graphics!.Restore(smoothingState);
                }
            }
        }

        private void DrawShapeContent(GraphicsPath path, SvgStyle style)
        {
            float fillOpacity = SvgStyleParser.ParseFloat(style.FillOpacity, 1f) *
                                SvgStyleParser.ParseFloat(style.Opacity, 1f);
            float strokeOpacity = SvgStyleParser.ParseFloat(style.StrokeOpacity, 1f) *
                                   SvgStyleParser.ParseFloat(style.Opacity, 1f);

            // Fill
            if (style.HasFill)
            {
                Brush? fillBrush = SvgBrushReader.ResolveBrush(style.Fill, Defs);
                fillBrush = SvgBrushReader.ApplyOpacity(fillBrush, fillOpacity);
                if (fillBrush != null)
                {
                    FillMode fillMode = string.Equals(style.FillRule, "evenodd",
                        StringComparison.OrdinalIgnoreCase)
                        ? FillMode.Alternate : FillMode.Winding;
                    _graphics!.FillPath(fillBrush, path, fillMode);
                    fillBrush.Dispose();
                }
            }

            // Stroke
            if (style.HasStroke)
            {
                Pen? pen = CreatePen(style, strokeOpacity);
                if (pen != null)
                {
                    _graphics!.DrawPath(pen, path);
                    pen.Dispose();
                }
            }
        }

        private Pen? CreatePen(SvgStyle style, float opacity)
        {
            Brush? strokeBrush = SvgBrushReader.ResolveBrush(style.Stroke, Defs);
            strokeBrush = SvgBrushReader.ApplyOpacity(strokeBrush, opacity);
            if (strokeBrush == null) return null;

            float width = SvgStyleParser.ParseFloat(style.StrokeWidth, 1f);
            var pen = new Pen(strokeBrush, width);

            // Line cap
            pen.StartCap = ParseLineCap(style.StrokeLinecap);
            pen.EndCap = pen.StartCap;

            // Line join
            pen.LineJoin = style.StrokeLinejoin.ToLowerInvariant() switch
            {
                "round" => LineJoin.Round,
                "bevel" => LineJoin.Bevel,
                _       => LineJoin.Miter,
            };

            // Miter limit
            pen.MiterLimit = SvgStyleParser.ParseFloat(style.StrokeMiterlimit, 4f);

            // Dash array
            if (!string.IsNullOrWhiteSpace(style.StrokeDashArray) &&
                !style.StrokeDashArray.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                var dashParts = style.StrokeDashArray.Split(new[] { ' ', ',' },
                    StringSplitOptions.RemoveEmptyEntries);
                if (dashParts.Length > 0)
                {
                    var pattern = new float[dashParts.Length];
                    bool allZero = true;
                    for (int i = 0; i < dashParts.Length; i++)
                    {
                        pattern[i] = SvgStyleParser.ParseFloat(dashParts[i], 0f);
                        if (pattern[i] > 0) allZero = false;
                    }
                    if (!allZero)
                    {
                        pen.DashStyle = DashStyle.Custom;
                        pen.SetDashPatternCore(pattern);
                    }
                }
            }

            // Dash offset
            float dashOffset = SvgStyleParser.ParseFloat(style.StrokeDashoffset, 0f);
            if (dashOffset != 0f)
                pen.DashOffset = dashOffset;

            strokeBrush.Dispose();
            return pen;
        }

        private static LineCap ParseLineCap(string s)
        {
            return s.ToLowerInvariant() switch
            {
                "round"  => LineCap.Round,
                "square" => LineCap.Square,
                _        => LineCap.Flat,
            };
        }

        // ── <image> ────────────────────────────────────────────────────────────

        private void ReadImageElement(Dictionary<string, string> attrs, SvgStyle style)
        {
            var result = SvgImageReader.ReadImage(attrs);
            if (result == null) return;

            var (image, destRect) = result.Value;
            if (image == null) return;

            GraphicsState? state = null;
            bool needRestore = false;

            string? transform = GetValue(attrs, "transform");
            if (!string.IsNullOrWhiteSpace(transform))
            {
                state = _graphics!.Save();
                needRestore = true;
                var m = SvgTransformParser.Parse(transform);
                _graphics.MultiplyTransform(m, MatrixOrder.Prepend);
                m.Dispose();
            }

            var srcRect = new RectangleF(0, 0, image.Width, image.Height);
            _graphics!.DrawImage(image, destRect, srcRect, GraphicsUnit.Pixel, null);

            if (needRestore)
                _graphics.Restore(state!);

            image.Dispose();
        }

        // ── <text> ─────────────────────────────────────────────────────────────

        private void ReadTextElement(XmlReader reader, SvgStyle style)
        {
            var textReader = new SvgTextReader(Defs);
            var result = textReader.ReadText(reader, style);
            if (result == null) return;

            var (text, font, brush, layoutRect, format, advances) = result.Value;
            if (brush != null)
            {
                if (advances != null) _graphics!.DrawString(text, font, brush, layoutRect, format, advances);
                else _graphics!.DrawString(text, font, brush, layoutRect, format);
                brush.Dispose();
            }
            font.Dispose();
            format?.Dispose();
        }

        // ── Clip path ──────────────────────────────────────────────────────────

        private void ApplyClipPath(string? clipPathRef)
        {
            if (string.IsNullOrWhiteSpace(clipPathRef) ||
                clipPathRef.Equals("none", StringComparison.OrdinalIgnoreCase))
                return;

            // Extract id from url(#id)
            string id = clipPathRef;
            int hash = id.IndexOf('#');
            if (hash >= 0)
            {
                int end = id.IndexOf(')', hash);
                id = end >= 0
                    ? id.Substring(hash + 1, end - hash - 1)
                    : id.Substring(hash + 1);
            }

            // the clip is in the user space of the element (its own transform included), the clip of the graphics is in device space
            using var clip = SvgClipReader.Resolve(id, Defs);
            if (clip != null)
            {
                using var ctm = _graphics!.Transform;
                clip.Transform(ctm);
                _graphics.ApplyDeviceClip(clip, CombineMode.Intersect);
            }
        }

        // ── Children reading ───────────────────────────────────────────────────

        private void ReadChildren(XmlReader reader)
        {
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement) break;
                if (reader.NodeType == XmlNodeType.Element)
                {
                    ReadElement(reader, reader.LocalName);
                }
            }
        }

        private static void SkipChildren(XmlReader reader)
        {
            if (reader.IsEmptyElement) return;
            int depth = reader.Depth;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
                    break;
            }
        }

        // ── Helpers ────────────────────────────────────────────────────────────

        private static int ResolveDimension(Dictionary<string, string> attrs, string name, int defaultVal)
        {
            string? val = GetValue(attrs, name);
            if (string.IsNullOrWhiteSpace(val)) return defaultVal;
            return (int)Math.Round(SvgStyleParser.ParseLength(val, defaultVal));
        }

        private static string? GetValue(Dictionary<string, string> attrs, string name)
        {
            attrs.TryGetValue(name, out string? v);
            return v;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _graphics?.Dispose();
        }
    }
}