using System;
using System.Globalization;
using System.Text;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Vector.Svg
{
    /// <summary>
    /// Writes SVG brush representations: inline color for solid brushes, and
    /// <c>&lt;linearGradient&gt;</c>/<c>&lt;radialGradient&gt;</c>/
    /// <c>&lt;pattern&gt;</c> defs for gradient/hatch/texture brushes.
    /// </summary>
    internal static class SvgBrushWriter
    {
        // ── Inline fill/stroke color ──────────────────────────────────────────

        /// <summary>
        /// Returns the inline <c>fill</c> or <c>stroke</c> value for a brush.
        /// Solid brushes return <c>rgb(r,g,b)</c>; non-solid brushes return
        /// <c>url(#id)</c> (the def must already be registered). Null brush
        /// returns <c>none</c>.
        /// </summary>
        public static string WriteFillRef(Brush? brush, SvgDefTable defs)
        {
            if (brush == null) return "none";
            if (brush is SolidBrush sb)
                return ColorToCss(sb.Color);

            string? id = defs?.RegisterBrush(brush);
            return id != null ? "url(#" + id + ")" : "none";
        }

        /// <summary>
        /// Returns the opacity (0–1) for a brush, or "1" if fully opaque.
        /// </summary>
        public static string? WriteFillOpacity(Brush? brush)
        {
            if (brush is SolidBrush sb)
            {
                if (sb.Color.A < 255)
                    return Fmt(sb.Color.A / 255f);
            }
            return null;
        }

        // ── Def emission ──────────────────────────────────────────────────────

        /// <summary>
        /// Emits all registered defs as SVG <c>&lt;defs&gt;</c> children.
        /// </summary>
        public static void WriteDefs(SvgXmlWriter w, SvgDefTable defs, SvgEncoderParameters? parameters = null)
        {
            if (defs == null || defs.Defs.Count == 0) return;
            w.WriteStartElement("defs");
            foreach (var def in defs.Defs)
                WriteDef(w, def, defs, parameters ?? SvgEncoderParameters.Default);
            w.WriteEndElement();
        }

        private static void WriteDef(SvgXmlWriter w, SvgDef def, SvgDefTable defs, SvgEncoderParameters parameters)
        {
            switch (def.Kind)
            {
                case SvgDefKind.LinearGradient:
                    WriteLinearGradient(w, (LinearGradientBrush)def.Source!, def.Id);
                    break;
                case SvgDefKind.RadialGradient:
                    if (def.Source is RadialGradientBrush ellipse)
                        WriteRadialGradient(w, ellipse, def.Id);
                    else
                        WriteRadialGradient(w, (PathGradientBrush)def.Source!, def.Id);
                    break;
                case SvgDefKind.HatchPattern:
                    WriteHatchPattern(w, (HatchBrush)def.Source!, def.Id);
                    break;
                case SvgDefKind.TexturePattern:
                    if (((TextureBrush)def.Source!).Scene != null)
                        WriteScenePattern(w, (TextureBrush)def.Source!, def.Id, defs, parameters);
                    else
                        WriteTexturePattern(w, (TextureBrush)def.Source!, def.Id);
                    break;
                case SvgDefKind.ClipPath:
                    WriteClipPath(w, def);
                    break;
            }
        }

        // ── Linear gradient ───────────────────────────────────────────────────

        private static void WriteLinearGradient(SvgXmlWriter w, LinearGradientBrush lg, string id)
        {
            w.WriteStartElement("linearGradient");
            w.WriteAttribute("id", id);
            w.WriteAttribute("x1", lg.Point1.X);
            w.WriteAttribute("y1", lg.Point1.Y);
            w.WriteAttribute("x2", lg.Point2.X);
            w.WriteAttribute("y2", lg.Point2.Y);
            w.WriteAttribute("gradientUnits", "userSpaceOnUse");
            WriteSpreadMethod(w, lg.WrapMode);
            var matrix = lg.Transform;
            if (matrix != null && !matrix.IsIdentity)
                w.WriteAttribute("gradientTransform", SvgTransformWriter.WriteTransform(matrix));

            var blend = lg.InterpolationColors;
            if (blend != null && blend.Colors.Length >= 2)
            {
                for (int i = 0; i < blend.Colors.Length; i++)
                    WriteStop(w, blend.Positions[i], blend.Colors[i]);
            }
            else
            {
                var colors = lg.LinearColors;
                WriteStop(w, 0f, colors[0]);
                WriteStop(w, 1f, colors[1]);
            }
            w.WriteEndElement();
        }

        // ── Radial gradient ───────────────────────────────────────────────────

        private static void WriteRadialGradient(SvgXmlWriter w, RadialGradientBrush rg, string id)
        {
            w.WriteStartElement("radialGradient");
            w.WriteAttribute("id", id);
            PointF c = rg.Center, o = rg.GradientOrigin;
            w.WriteAttribute("cx", c.X);
            w.WriteAttribute("cy", c.Y);
            w.WriteAttribute("r", rg.RadiusX);
            if (o.X != c.X || o.Y != c.Y)
            {
                // the origin is given in the drawing; the file wants it in the circle's own space, before the vertical stretch below
                w.WriteAttribute("fx", o.X);
                w.WriteAttribute("fy", c.Y + (o.Y - c.Y) * (rg.RadiusX / rg.RadiusY));
            }
            w.WriteAttribute("gradientUnits", "userSpaceOnUse");

            // SVG gradients are circles; an ellipse is the circle stretched vertically about its center, before the brush's own transformation
            using (var matrix = new Matrix())
            {
                if (rg.RadiusY != rg.RadiusX)
                {
                    matrix.Translate(c.X, c.Y);
                    matrix.Scale(1f, rg.RadiusY / rg.RadiusX);
                    matrix.Translate(-c.X, -c.Y);
                }
                matrix.Multiply(rg.Transform, MatrixOrder.Append);
                if (!matrix.IsIdentity)
                    w.WriteAttribute("gradientTransform", SvgTransformWriter.WriteTransform(matrix));
            }

            WriteSpreadMethod(w, rg.WrapMode);
            var stops = rg.InterpolationColors;
            for (int i = 0; i < stops.Colors.Length; i++)
                WriteStop(w, stops.Positions[i], stops.Colors[i]);
            w.WriteEndElement();
        }

        private static void WriteRadialGradient(SvgXmlWriter w, PathGradientBrush pg, string id)
        {
            w.WriteStartElement("radialGradient");
            w.WriteAttribute("id", id);

            var rect = pg.Rectangle;
            float cx = pg.CenterPoint.X;
            float cy = pg.CenterPoint.Y;
            // radius = max distance from center to bounds edge
            float r = Math.Max(
                Math.Max(Math.Abs(rect.Right - cx), Math.Abs(cx - rect.X)),
                Math.Max(Math.Abs(rect.Bottom - cy), Math.Abs(cy - rect.Y)));
            if (r <= 0f) r = 1f;

            w.WriteAttribute("cx", cx);
            w.WriteAttribute("cy", cy);
            w.WriteAttribute("r", r);
            // Focus point (fx, fy): FocusScales is the offset from the centre in units of the radius; only emitted when it differs from the centre
            float fx = cx + pg.FocusScales.X * r;
            float fy = cy + pg.FocusScales.Y * r;
            if (Math.Abs(fx - cx) > 0.001f || Math.Abs(fy - cy) > 0.001f)
            {
                w.WriteAttribute("fx", fx);
                w.WriteAttribute("fy", fy);
            }
            w.WriteAttribute("gradientUnits", "userSpaceOnUse");
            var matrix = pg.Transform;
            if (matrix != null && !matrix.IsIdentity)
                w.WriteAttribute("gradientTransform", SvgTransformWriter.WriteTransform(matrix));

            WriteSpreadMethod(w, pg.WrapMode);

            var blend = pg.InterpolationColors;
            if (blend != null && blend.Colors.Length >= 2 && blend.Positions.Length >= blend.Colors.Length)
            {
                // the colours at their distance from the centre (0) to the edge (1)
                for (int i = 0; i < blend.Colors.Length; i++)
                    WriteStop(w, blend.Positions[i], blend.Colors[i]);
                w.WriteEndElement();
                return;
            }

            WriteStop(w, 0f, pg.CenterColor);
            var surround = pg.SurroundColors;
            if (surround.Length > 0)
            {
                // Single surround color → stop at 1
                if (surround.Length == 1)
                    WriteStop(w, 1f, surround[0]);
                else
                    for (int i = 0; i < surround.Length; i++)
                        WriteStop(w, (float)(i + 1) / surround.Length, surround[i]);
            }
            w.WriteEndElement();
        }

        // ── Hatch pattern ─────────────────────────────────────────────────────

        private static void WriteHatchPattern(SvgXmlWriter w, HatchBrush hb, string id)
        {
            w.WriteStartElement("pattern");
            w.WriteAttribute("id", id);
            w.WriteAttribute("width", 8);
            w.WriteAttribute("height", 8);
            w.WriteAttribute("patternUnits", "userSpaceOnUse");

            // Background rect
            w.WriteStartElement("rect");
            w.WriteAttribute("x", 0);
            w.WriteAttribute("y", 0);
            w.WriteAttribute("width", 8);
            w.WriteAttribute("height", 8);
            w.WriteAttribute("fill", ColorToCss(hb.BackgroundColor));
            w.WriteEndElement();

            // Foreground hatch geometry (simplified: a few common styles)
            WriteHatchForeground(w, hb);
            w.WriteEndElement();
        }

        private static void WriteHatchForeground(SvgXmlWriter w, HatchBrush hb)
        {
            string fg = ColorToCss(hb.ForegroundColor);
            switch (hb.HatchStyle)
            {
                case HatchStyle.Horizontal:
                    WriteLine(w, 0, 0, 8, 0, fg);
                    break;
                case HatchStyle.Vertical:
                    WriteLine(w, 0, 0, 0, 8, fg);
                    break;
                case HatchStyle.ForwardDiagonal:
                    WriteLine(w, 0, 0, 8, 8, fg);
                    break;
                case HatchStyle.BackwardDiagonal:
                    WriteLine(w, 0, 8, 8, 0, fg);
                    break;
                case HatchStyle.Cross:
                    WriteLine(w, 0, 0, 8, 0, fg);
                    WriteLine(w, 0, 0, 0, 8, fg);
                    break;
                case HatchStyle.DiagonalCross:
                    WriteLine(w, 0, 0, 8, 8, fg);
                    WriteLine(w, 0, 8, 8, 0, fg);
                    break;
                default:
                    // Default: solid foreground fill for unknown styles
                    w.WriteStartElement("rect");
                    w.WriteAttribute("x", 0); w.WriteAttribute("y", 0);
                    w.WriteAttribute("width", 8); w.WriteAttribute("height", 8);
                    w.WriteAttribute("fill", fg);
                    w.WriteEndElement();
                    break;
            }
        }

        private static void WriteLine(SvgXmlWriter w, float x1, float y1, float x2, float y2, string stroke)
        {
            w.WriteStartElement("line");
            w.WriteAttribute("x1", x1); w.WriteAttribute("y1", y1);
            w.WriteAttribute("x2", x2); w.WriteAttribute("y2", y2);
            w.WriteAttribute("stroke", stroke);
            w.WriteAttribute("stroke-width", 1);
            w.WriteEndElement();
        }

        // ── Scene pattern ─────────────────────────────────────────────────────

        // The tile is the viewbox of the scene; the commands of the scene are the content of the pattern, so the tile stays vector. SVG has no flipped tiling:
        // a flip mode is a tile of two by two copies of the scene (the copies mirrored), each clipped to its own cell by a nested svg element.
        private static void WriteScenePattern(SvgXmlWriter w, TextureBrush tb, string id, SvgDefTable defs, SvgEncoderParameters parameters)
        {
            var scene = tb.Scene!;
            var box = tb.SceneViewbox;
            bool flipX = tb.WrapMode == WrapMode.TileFlipX || tb.WrapMode == WrapMode.TileFlipXY;
            bool flipY = tb.WrapMode == WrapMode.TileFlipY || tb.WrapMode == WrapMode.TileFlipXY;
            int columns = flipX ? 2 : 1, rows = flipY ? 2 : 1;

            w.WriteStartElement("pattern");
            w.WriteAttribute("id", id);
            w.WriteAttribute("width", box.Width * columns);
            w.WriteAttribute("height", box.Height * rows);
            w.WriteAttribute("patternUnits", "userSpaceOnUse");
            w.WriteAttribute("viewBox", Fmt(box.X) + " " + Fmt(box.Y) + " " + Fmt(box.Width * columns) + " " + Fmt(box.Height * rows));
            var matrix = tb.Transform;
            if (matrix != null && !matrix.IsIdentity)
                w.WriteAttribute("patternTransform", SvgTransformWriter.WriteTransform(matrix));

            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    bool mirrorX = flipX && column == 1, mirrorY = flipY && row == 1;
                    if (columns * rows > 1)
                    {
                        // one cell of the tile: a viewport that clips, with the scene in it
                        w.WriteStartElement("svg");
                        w.WriteAttribute("x", box.X + column * box.Width);
                        w.WriteAttribute("y", box.Y + row * box.Height);
                        w.WriteAttribute("width", box.Width);
                        w.WriteAttribute("height", box.Height);
                        w.WriteAttribute("viewBox", Fmt(box.X) + " " + Fmt(box.Y) + " " + Fmt(box.Width) + " " + Fmt(box.Height));
                        w.WriteAttribute("overflow", "hidden");
                    }

                    bool mirror = mirrorX || mirrorY;
                    if (mirror)
                    {
                        w.WriteStartElement("g");
                        w.WriteAttribute("transform",
                            "matrix(" + (mirrorX ? "-1" : "1") + " 0 0 " + (mirrorY ? "-1" : "1") + " "
                            + (mirrorX ? Fmt(2 * box.X + box.Width) : "0") + " " + (mirrorY ? Fmt(2 * box.Y + box.Height) : "0") + ")");
                    }

                    using (var context = new SvgDrawingContext(w, defs, parameters, scene.Width, scene.Height))
                        VectorScenePlayer.Play(scene.Scene, context);

                    if (mirror)
                        w.WriteEndElement();
                    if (columns * rows > 1)
                        w.WriteEndElement();
                }
            }

            w.WriteEndElement();
        }

        // ── Texture pattern ───────────────────────────────────────────────────

        private static void WriteTexturePattern(SvgXmlWriter w, TextureBrush tb, string id)
        {
            w.WriteStartElement("pattern");
            w.WriteAttribute("id", id);
            w.WriteAttribute("width", tb.Image.Width);
            w.WriteAttribute("height", tb.Image.Height);
            w.WriteAttribute("patternUnits", "userSpaceOnUse");
            var matrix = tb.Transform;
            if (matrix != null && !matrix.IsIdentity)
                w.WriteAttribute("patternTransform", SvgTransformWriter.WriteTransform(matrix));

            // Embedded image
            w.WriteStartElement("image");
            w.WriteAttribute("x", 0);
            w.WriteAttribute("y", 0);
            w.WriteAttribute("width", tb.Image.Width);
            w.WriteAttribute("height", tb.Image.Height);
            w.WriteXLinkHref(SvgImageWriter.EmbedImage(tb.Image));
            w.WriteEndElement();

            w.WriteEndElement();
        }

        // ── Clip path ─────────────────────────────────────────────────────────

        private static void WriteClipPath(SvgXmlWriter w, SvgDef def)
        {
            if (def.Source is Region region)
            {
                SvgClipTree.Write(w, region, def.Id);
                return;
            }

            w.WriteStartElement("clipPath");
            w.WriteAttribute("id", def.Id);
            if (def.ClipPath != null)
            {
                w.WriteStartElement("path");
                w.WriteAttribute("d", SvgPathWriter.WritePathData(def.ClipPath));
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static void WriteStop(SvgXmlWriter w, float offset, Color color)
        {
            w.WriteStartElement("stop");
            w.WriteAttribute("offset", Fmt(offset));
            w.WriteAttribute("stop-color", ColorToCss(color));
            if (color.A < 255)
                w.WriteAttribute("stop-opacity", Fmt(color.A / 255f));
            w.WriteEndElement();
        }

        private static void WriteSpreadMethod(SvgXmlWriter w, WrapMode wrap)
        {
            string s = wrap switch
            {
                WrapMode.Tile      => "repeat",
                WrapMode.Clamp     => "pad",
                WrapMode.TileFlipX => "reflect",
                WrapMode.TileFlipY => "reflect",
                WrapMode.TileFlipXY => "reflect",
                _ => "pad",
            };
            w.WriteAttribute("spreadMethod", s);
        }

        /// <summary>Converts a Color to an SVG CSS color string: <c>rgb(r,g,b)</c>.</summary>
        public static string ColorToCss(Color color)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "rgb({0},{1},{2})", color.R, color.G, color.B);
        }

        private static string Fmt(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) v = 0f;
            string s = v.ToString("F4", CultureInfo.InvariantCulture);
            if (s.IndexOf('.') >= 0)
                s = s.TrimEnd('0').TrimEnd('.');
            if (s.Length == 0 || s == "-") s = "0";
            return s;
        }
    }
}