using System;
using System.Collections.Generic;
using System.Xml;
using DRIT.Drawing.Drawing2D;

namespace DRIT.Drawing.Vector.Svg
{
    /// <summary>A <c>&lt;clipPath&gt;</c>: the union of its shapes, intersected with the clip path that its own <c>clip-path</c> attribute names.</summary>
    internal sealed class SvgClipDef
    {
        internal SvgClipDef(Region region, string? intersectWith)
        {
            Region = region;
            IntersectWith = intersectWith;
        }

        /// <summary>The union of the shapes (in the user space of the element that is clipped).</summary>
        internal Region Region { get; }

        /// <summary>The id of the clip path that this one is intersected with, or <see langword="null"/>.</summary>
        internal string? IntersectWith { get; }
    }

    /// <summary>
    /// Parses SVG <c>&lt;clipPath&gt;</c> def elements into <see cref="Region"/> objects for use as clipping regions: shapes (with their <c>clip-rule</c> and
    /// <c>transform</c>) are united, and a <c>clip-path</c> attribute on the element is an intersection.
    /// </summary>
    internal static class SvgClipReader
    {
        /// <summary>
        /// Reads a <c>&lt;clipPath&gt;</c> element. The reader must be positioned on the clipPath start element; reads through the end element.
        /// </summary>
        public static SvgClipDef ReadClipPath(XmlReader reader)
        {
            var region = new Region();
            region.MakeEmpty();
            string? intersectWith = ReferencedId(reader.GetAttribute("clip-path"));
            string? clipRule = reader.GetAttribute("clip-rule");

            if (reader.IsEmptyElement)
                return new SvgClipDef(region, intersectWith);

            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement) break;
                if (reader.NodeType != XmlNodeType.Element) continue;

                string name = reader.LocalName;
                var style = new SvgStyle();
                var attrs = SvgStyleParser.ApplyAttributes(reader, style);

                GraphicsPath? shape = SvgShapeReader.ReadShape(name, attrs, style);
                if (shape != null && shape.PointCount > 0)
                {
                    string? rule = attrs.TryGetValue("clip-rule", out var own) ? own : clipRule;
                    shape.FillMode = string.Equals(rule, "evenodd", StringComparison.OrdinalIgnoreCase) ? FillMode.Alternate : FillMode.Winding;
                    if (attrs.TryGetValue("transform", out var transform) && !string.IsNullOrWhiteSpace(transform))
                    {
                        using var matrix = SvgTransformParser.Parse(transform);
                        shape.Transform(matrix);
                    }

                    using (var part = new Region(shape))
                    {
                        region.Union(part);
                    }
                }

                shape?.Dispose();
                if (!reader.IsEmptyElement && reader.NodeType == XmlNodeType.Element)
                {
                    // a shape has no children that matter: leave its end element
                    int depth = reader.Depth;
                    while (reader.Read() && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)) { }
                }
            }

            return new SvgClipDef(region, intersectWith);
        }

        /// <summary>The id in <c>url(#id)</c>, or <see langword="null"/>.</summary>
        internal static string? ReferencedId(string? reference)
        {
            if (string.IsNullOrWhiteSpace(reference) || reference.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
                return null;
            int hash = reference.IndexOf('#');
            if (hash < 0) return null;
            int end = reference.IndexOf(')', hash);
            return (end >= 0 ? reference.Substring(hash + 1, end - hash - 1) : reference.Substring(hash + 1)).Trim().Trim('\'', '"');
        }

        /// <summary>The region that clip path <paramref name="id"/> stands for with every clip path it names intersected in (a chain longer than 64 or a loop stops).</summary>
        internal static Region? Resolve(string id, IDictionary<string, object> defs)
        {
            Region? result = null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (string? next = id; next != null && seen.Add(next) && seen.Count <= 64;)
            {
                if (!defs.TryGetValue(next, out var def) || !(def is SvgClipDef clip))
                    break;
                if (result == null)
                {
                    result = clip.Region.Clone();
                }
                else
                {
                    result.Intersect(clip.Region);
                }

                next = clip.IntersectWith;
            }

            return result;
        }
    }
}
