using System;
using System.Collections.Generic;
using System.Xml;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Vector.Svg
{
    /// <summary>
    /// Parses SVG <c>&lt;text&gt;</c> and <c>&lt;tspan&gt;</c> elements into
    /// text rendering information (best-effort). Complex text flow features
    /// (textLength, writing-mode, complex BiDi) fall back to approximate positioning.
    /// </summary>
    internal sealed class SvgTextReader
    {
        private readonly Dictionary<string, object> _defs;

        public SvgTextReader(Dictionary<string, object> defs)
        {
            _defs = defs;
        }

        /// <summary>
        /// Reads a <c>&lt;text&gt;</c> element and returns the text content,
        /// font, brush, and layout rectangle for a <c>DrawString</c> call.
        /// The reader must be positioned on the text start element; reads
        /// through the end element.
        /// </summary>
        public (string Text, DRIT.Drawing.Text.Font Font, Brush? Brush, RectangleF LayoutRect, StringFormat? Format, float[]? Advances)?
            ReadText(XmlReader reader, SvgStyle style)
        {
            var attrs = SvgStyleParser.ApplyAttributes(reader, style);

            // x is a list when every character has a position of its own
            float[] xs = ParseList(SvgShapeReader.GetValue(attrs, "x"));
            float x = xs.Length > 0 ? xs[0] : 0f;
            float y = ParseList(SvgShapeReader.GetValue(attrs, "y")) is { Length: > 0 } ys ? ys[0] : 0f;
            bool positioned = xs.Length > 0 || attrs.ContainsKey("y");
            float dx = SvgShapeReader.GetFloat(attrs, "dx");
            float dy = SvgShapeReader.GetFloat(attrs, "dy");

            // Font
            float fontSize = SvgStyleParser.ParseLength(style.FontSize, 16f);
            FontStyle fontStyle = ParseFontStyle(style.FontStyleVal, style.FontWeight);
            var font = new DRIT.Drawing.Text.Font(ResolveFontFamily(style.FontFamily), fontSize, fontStyle, GraphicsUnit.Pixel);

            // Brush
            float fillOpacity = SvgStyleParser.ParseFloat(style.FillOpacity, 1f) *
                                SvgStyleParser.ParseFloat(style.Opacity, 1f);
            Brush? brush = SvgBrushReader.ResolveBrush(style.Fill, _defs);
            brush = SvgBrushReader.ApplyOpacity(brush, fillOpacity);

            // String format from text-anchor
            var format = new StringFormat
            {
                Alignment = style.TextAnchor.ToLowerInvariant() switch
                {
                    "middle" => StringAlignment.Center,
                    "end"    => StringAlignment.Far,
                    _        => StringAlignment.Near,
                },
            };

            // Read text content (including tspans)
            float textX = x + dx;
            float textY = y + dy;
            var sb = new System.Text.StringBuilder();
            float curX = textX;
            bool firstTspan = true;

            if (!reader.IsEmptyElement)
            {
                while (reader.Read())
                {
                    if (reader.NodeType == XmlNodeType.EndElement) break;

                    if (reader.NodeType == XmlNodeType.Text ||
                        reader.NodeType == XmlNodeType.Whitespace ||
                        reader.NodeType == XmlNodeType.SignificantWhitespace)
                    {
                        sb.Append(reader.Value);
                    }
                    else if (reader.NodeType == XmlNodeType.Element &&
                             reader.LocalName == "tspan")
                    {
                        var tspanAttrs = SvgStyleParser.ApplyAttributes(reader, style.Clone());
                        var tsXs = ParseList(SvgShapeReader.GetValue(tspanAttrs, "x"));
                        float tsX = tsXs.Length > 0 ? tsXs[0] : curX;
                        float tsY = ParseList(SvgShapeReader.GetValue(tspanAttrs, "y")) is { Length: > 0 } tsYs ? tsYs[0] : textY;
                        if (firstTspan && !positioned)
                        {
                            // the text is placed by its first span
                            xs = tsXs;
                            textX = tsX + dx;
                            textY = tsY + dy;
                        }

                        firstTspan = false;

                        if (sb.Length > 0 && !sb[sb.Length - 1].Equals(' '))
                            sb.Append(' ');

                        string tspanText = ReadElementText(reader);
                        sb.Append(tspanText);
                        // Approximate advance width
                        curX = tsX + tspanText.Length * fontSize * 0.5f;
                    }
                }
            }

            string raw = sb.ToString();
            string text = raw.Trim();
            if (string.IsNullOrEmpty(text) || brush == null)
            {
                font.Dispose();
                brush?.Dispose();
                return null;
            }

            // Layout rect: wide enough for the text, with the anchor point (textX, textY) at its left edge (start),
            // its middle (middle) or its right edge (end), so that the alignment of the format puts the text on the anchor
            const float layoutWidth = 10000f;
            float layoutX = format.Alignment == StringAlignment.Center ? textX - layoutWidth / 2
                          : format.Alignment == StringAlignment.Far ? textX - layoutWidth
                          : textX;
            var family = font.FontFamily;
            float ascent = family.GetCellAscent(font.Style) * font.Size / Math.Max(1, family.GetEmHeight(font.Style));
            var layoutRect = new RectangleF(layoutX, textY - ascent, layoutWidth, font.CellHeight);

            // a position for every character: the advances are the distances between them (the last one is the font's own)
            float[]? advances = null;
            // (SVG lists a position for each Unicode character; the advances have one entry for each UTF-16 unit, and a surrogate pair
            // has its whole advance in the first entry)
            int characters = CountCharacters(text);
            if (xs.Length > 1 && xs.Length == characters && raw == text)
            {
                var perCharacter = new float[xs.Length];
                for (int i = 0; i + 1 < xs.Length; i++) perCharacter[i] = xs[i + 1] - xs[i];
                perCharacter[xs.Length - 1] = perCharacter[xs.Length - 2];
                advances = new float[text.Length];
                for (int unit = 0, character = 0; unit < text.Length; unit++, character++)
                {
                    advances[unit] = perCharacter[character];
                    if (char.IsHighSurrogate(text[unit]) && unit + 1 < text.Length && char.IsLowSurrogate(text[unit + 1]))
                        unit++;
                }
                format = new StringFormat(format) { Alignment = StringAlignment.Near };
                layoutRect = new RectangleF(textX, textY - ascent, layoutWidth, font.CellHeight);
            }

            return (text, font, brush, layoutRect, format, advances);
        }

        private static int CountCharacters(string text)
        {
            int count = 0;
            for (int i = 0; i < text.Length; i++, count++)
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    i++;
            return count;
        }

        private static float[] ParseList(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return Array.Empty<float>();
            var parts = value!.Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var result = new List<float>(parts.Length);
            foreach (var part in parts) result.Add(SvgStyleParser.ParseFloat(part));
            return result.ToArray();
        }

        private static string ReadElementText(XmlReader reader)
        {
            if (reader.IsEmptyElement) return "";
            var sb = new System.Text.StringBuilder();
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement) break;
                if (reader.NodeType == XmlNodeType.Text ||
                    reader.NodeType == XmlNodeType.Whitespace ||
                    reader.NodeType == XmlNodeType.SignificantWhitespace)
                {
                    sb.Append(reader.Value);
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Resolves a CSS <c>font-family</c> list to a family: the first entry is used, quotes are removed,
        /// and the CSS generic keywords map to the generic families.
        /// </summary>
        internal static DRIT.Drawing.Text.FontFamily ResolveFontFamily(string? cssFamilyList)
        {
            string first = (cssFamilyList ?? string.Empty).Split(',')[0].Trim().Trim('\'', '"').Trim();
            switch (first.ToLowerInvariant())
            {
                case "":
                    return new DRIT.Drawing.Text.FontFamily("Arial");
                case "serif":
                    return DRIT.Drawing.Text.FontFamily.GenericSerif;
                case "monospace":
                    return DRIT.Drawing.Text.FontFamily.GenericMonospace;
                case "sans-serif":
                case "sans serif":
                case "system-ui":
                    return DRIT.Drawing.Text.FontFamily.GenericSansSerif;
                default:
                    return new DRIT.Drawing.Text.FontFamily(first);
            }
        }

        private static FontStyle ParseFontStyle(string fontStyle, string fontWeight)
        {
            var result = FontStyle.Regular;
            if (fontStyle.Equals("italic", StringComparison.OrdinalIgnoreCase) ||
                fontStyle.Equals("oblique", StringComparison.OrdinalIgnoreCase))
                result |= FontStyle.Italic;
            if (fontWeight.Equals("bold", StringComparison.OrdinalIgnoreCase) ||
                (int.TryParse(fontWeight, out int w) && w >= 600))
                result |= FontStyle.Bold;
            return result;
        }
    }
}