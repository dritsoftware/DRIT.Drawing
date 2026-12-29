using System;
using System.Collections.Generic;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;

namespace DRIT.Drawing.Vector.Svg
{
    /// <summary>
    /// Writes SVG text in two modes:
    /// <list type="bullet">
    ///   <item><b>Path mode</b> (default): vectorizes glyphs via
    ///     <see cref="DRIT.Drawing.Font.Rendering.GlyphOutlineRenderer"/> into <c>&lt;path&gt;</c> elements.
    ///     Pixel-identical to the rasterizer; no font dependency on viewer.</item>
    ///   <item><b>Text mode</b> (opt-in): emits <c>&lt;text&gt;</c>/<c>&lt;tspan&gt;</c>
    ///     with font attributes. Editable but best-effort fidelity.</item>
    /// </list>
    /// </summary>
    internal sealed class SvgTextWriter
    {
        private readonly SvgXmlWriter _w;
        private readonly SvgDefTable _defs;
        private readonly SvgEncoderParameters _params;

        public SvgTextWriter(SvgXmlWriter w, SvgDefTable defs, SvgEncoderParameters parameters)
        {
            _w = w;
            _defs = defs;
            _params = parameters;
        }

        /// <summary>
        /// Writes text for a DrawString command. Dispatches to path or text
        /// mode based on <see cref="SvgEncoderParameters.TextMode"/>.
        /// </summary>
        public void WriteText(string text, DRIT.Drawing.Text.Font font, Brush brush,
                              RectangleF layoutRect, DRIT.Drawing.Text.StringFormat? format)
        {
            if (string.IsNullOrEmpty(text)) return;

            if (_params.TextMode == SvgTextMode.Text)
                WriteTextMode(text, font, brush, layoutRect, format);
            else
                WritePathMode(text, font, brush, layoutRect, format);
        }

        /// <summary>Writes text whose characters have the given advances: text mode gives the x of every character, path mode draws the characters one by one.</summary>
        public void WriteText(string text, DRIT.Drawing.Text.Font font, Brush brush,
                              RectangleF layoutRect, DRIT.Drawing.Text.StringFormat? format, IReadOnlyList<float> advances)
        {
            if (string.IsNullOrEmpty(text)) return;

            if (_params.TextMode != SvgTextMode.Text)
            {
                var capturedPaths = new List<GraphicsPath>();
                using var capture = new GlyphCaptureGraphics(capturedPaths);
                capture.DrawString(text, font, brush, layoutRect, format, advances);
                WriteCaptured(capturedPaths, brush);
                return;
            }

            float em = DRIT.Drawing.Text.TextLayoutEngine.FontSizeToPixels(font.Size, font.Unit, 96f);
            var family = font.FontFamily;
            var style = font.Style;
            float ascent = family.GetCellAscent(style) * em / Math.Max(1, family.GetEmHeight(style));
            var xs = new System.Text.StringBuilder();
            float x = layoutRect.X;
            // SVG positions are listed for Unicode characters, and the advances for UTF-16 units: a surrogate pair is one position, and
            // the next character starts after both of its advances
            for (int i = 0; i < text.Length; i++)
            {
                if (i > 0) xs.Append(' ');
                xs.Append(x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                x += advances[i];
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    x += advances[++i];
            }

            _w.WriteStartElement("text");
            WriteTextAttributes(font, brush);
            _w.WriteStartElement("tspan");
            _w.WriteAttribute("x", xs.ToString());
            _w.WriteAttribute("y", layoutRect.Y + ascent);
            _w.Underlying.WriteString(text);
            _w.WriteEndElement();
            _w.WriteEndElement();
        }

        private void WriteTextAttributes(DRIT.Drawing.Text.Font font, Brush brush)
        {
            string fill = SvgBrushWriter.WriteFillRef(brush, _defs);
            string? opacity = SvgBrushWriter.WriteFillOpacity(brush);
            _w.WriteAttribute("font-family", CssFontFamily(font.FontFamily.Name));
            _w.WriteAttribute("font-size", DRIT.Drawing.Text.TextLayoutEngine.FontSizeToPixels(font.Size, font.Unit, 96f));
            if ((font.Style & FontStyle.Bold) != 0)
                _w.WriteAttribute("font-weight", "bold");
            if ((font.Style & FontStyle.Italic) != 0)
                _w.WriteAttribute("font-style", "italic");
            _w.WriteAttribute("fill", fill);
            if (opacity != null)
                _w.WriteAttribute("fill-opacity", opacity);
        }

        // ── Path mode: vectorize glyphs ───────────────────────────────────────

        /// <summary>
        /// Path mode: replays DrawString onto a capture Graphics that intercepts
        /// FillPath calls (which the rasterizer uses for each glyph outline),
        /// then emits each captured path as an SVG <c>&lt;path&gt;</c>.
        /// </summary>
        private void WritePathMode(string text, DRIT.Drawing.Text.Font font, Brush brush,
                                   RectangleF layoutRect, DRIT.Drawing.Text.StringFormat? format)
        {
            var capturedPaths = new List<GraphicsPath>();
            using var capture = new GlyphCaptureGraphics(capturedPaths);
            capture.DrawString(text, font, brush, layoutRect, format);
            WriteCaptured(capturedPaths, brush);
        }

        private void WriteCaptured(List<GraphicsPath> capturedPaths, Brush brush)
        {
            string fill = SvgBrushWriter.WriteFillRef(brush, _defs);
            string? opacity = SvgBrushWriter.WriteFillOpacity(brush);

            foreach (var path in capturedPaths)
            {
                using (path)
                {
                    if (path.PointCount == 0) continue;
                    WriteFillPath(path, fill, opacity);
                }
            }
        }

        private void WriteFillPath(GraphicsPath path, string fill, string? opacity)
        {
            string d = SvgPathWriter.WritePathData(path, _params.CoordinatePrecision);
            if (string.IsNullOrEmpty(d)) return;

            _w.WriteStartElement("path");
            _w.WriteAttribute("d", d);
            _w.WriteAttribute("fill", fill);
            if (opacity != null)
                _w.WriteAttribute("fill-opacity", opacity);
            _w.WriteAttribute("stroke", "none");
            _w.WriteEndElement();
        }

        /// <summary>
        /// The generic families are named "Sans Serif", "Serif" and "Monospace" here; CSS only knows them
        /// as the keywords sans-serif, serif and monospace, and treats anything else as a missing font.
        /// </summary>
        internal static string CssFontFamily(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Arial";
            switch (name!.Trim().ToLowerInvariant())
            {
                case "sans serif": return "sans-serif";
                case "serif": return "serif";
                case "monospace": return "monospace";
                default: return name;
            }
        }

        // ── Text mode: <text>/<tspan> ─────────────────────────────────────────

        private void WriteTextMode(string text, DRIT.Drawing.Text.Font font, Brush brush,
                                   RectangleF layoutRect, DRIT.Drawing.Text.StringFormat? format)
        {
            var lines = DRIT.Drawing.Text.TextLayoutEngine.Layout(text, font, layoutRect, format, 96f, 96f);
            if (lines.Count == 0) return;

            // SVG font-size is in user units (pixels here); the layout above also runs at 96 dpi. A run is placed by its own start and baseline, so the anchor stays at the start and
            // the baseline is the alphabetic one.
            _w.WriteStartElement("text");
            WriteTextAttributes(font, brush);

            foreach (var line in lines)
            {
                foreach (var run in line.Runs)
                {
                    _w.WriteStartElement("tspan");
                    _w.WriteAttribute("x", run.X);
                    _w.WriteAttribute("y", run.Baseline);
                    _w.Underlying.WriteString(run.Text);
                    _w.WriteEndElement();
                }
            }

            _w.WriteEndElement();
        }

        /// <summary>
        /// A Graphics subclass that intercepts FillPathCore to capture glyph
        /// outline paths during DrawString rendering.
        /// </summary>
        private sealed class GlyphCaptureGraphics : Graphics
        {
            private readonly List<GraphicsPath> _captured;

            public GlyphCaptureGraphics(List<GraphicsPath> captured)
                : base(CreateBlankBitmap())
            {
                _captured = captured;
            }

            private static DRIT.Drawing.Imaging.Bitmap CreateBlankBitmap()
            {
                return new DRIT.Drawing.Imaging.Bitmap(1, 1, PixelFormat.Format32bppArgb);
            }

            internal override bool PaintsPixels => false;

            protected override void FillPathCore(Brush brush, GraphicsPath path, FillMode fillMode)
            {
                _captured.Add(path.Clone());
            }

            protected override void DrawPathCore(Pen pen, GraphicsPath path)
            {
            }
        }
    }
}