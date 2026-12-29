using System;
using System.Collections.Generic;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Vector.Svg
{
    /// <summary>
    /// Writes the clip of a <see cref="Region"/> as SVG that keeps its geometry: a rectangle is a <c>&lt;rect&gt;</c>, a path is a <c>&lt;path&gt;</c> with its
    /// <c>clip-rule</c>, a union of those is one <c>&lt;clipPath&gt;</c> with all of them, and an intersection (what clipping inside a clip makes) is a chain of
    /// <c>&lt;clipPath&gt;</c> elements each of which refers to the next with a <c>clip-path</c> attribute, which SVG defines as their intersection. A region that is
    /// anything else (a difference, an exclusive or, a union that holds an intersection) is written as the rectangles of its scan lines, which is exact for it but
    /// not smooth. Infinite and empty parts are removed first: an infinite region intersected with a path is the path.
    /// </summary>
    internal static class SvgClipTree
    {
        /// <summary>Writes the <c>&lt;clipPath&gt;</c> elements for <paramref name="region"/>; the first has the id <paramref name="id"/>.</summary>
        internal static void Write(SvgXmlWriter w, Region region, string id)
        {
            var operands = new List<RegionNode>();
            Flatten(Simplify(region.Root), operands);
            if (operands.Count == 0)
            {
                WriteClipPath(w, id, null, new List<RegionNode>());
                return;
            }

            // the chain is written from its last link so that every reference points at an element that is already there
            for (var i = operands.Count - 1; i >= 0; i--)
            {
                var link = i == 0 ? id : id + "_" + i;
                var next = i + 1 < operands.Count ? id + "_" + (i + 1) : null;
                WriteClipPath(w, link, next, new List<RegionNode> { operands[i] });
            }
        }

        // an infinite operand of an intersection and an empty operand of a union change nothing; an empty operand of an intersection empties it
        internal static RegionNode Simplify(RegionNode node)
        {
            if (!(node is OpRegionNode op))
            {
                return node;
            }

            var left = Simplify(op.Left);
            var right = Simplify(op.Right);
            switch (op.Op)
            {
                case SetOp.Intersect:
                    if (left is InfiniteRegionNode) return right;
                    if (right is InfiniteRegionNode) return left;
                    if (left is EmptyRegionNode || right is EmptyRegionNode) return EmptyRegionNode.Instance;
                    break;
                case SetOp.Union:
                    if (left is EmptyRegionNode) return right;
                    if (right is EmptyRegionNode) return left;
                    if (left is InfiniteRegionNode || right is InfiniteRegionNode) return InfiniteRegionNode.Instance;
                    break;
            }

            return new OpRegionNode(left, right, op.Op);
        }

        // the operands of a tree of intersections (the node itself when it is not one)
        internal static void Flatten(RegionNode node, List<RegionNode> operands)
        {
            if (node is InfiniteRegionNode)
            {
                return;
            }

            if (node is OpRegionNode op && op.Op == SetOp.Intersect)
            {
                Flatten(op.Left, operands);
                Flatten(op.Right, operands);
                return;
            }

            operands.Add(node);
        }

        private static void WriteClipPath(SvgXmlWriter w, string id, string? next, List<RegionNode> nodes)
        {
            w.WriteStartElement("clipPath");
            w.WriteAttribute("id", id);
            if (next != null)
            {
                w.WriteAttribute("clip-path", "url(#" + next + ")");
            }

            foreach (var node in nodes)
            {
                WriteShapes(w, node);
            }

            w.WriteEndElement();
        }

        private static void WriteShapes(SvgXmlWriter w, RegionNode node)
        {
            switch (node)
            {
                case EmptyRegionNode _:
                    return;
                case LeafRectNode rect:
                    WriteRect(w, rect.Rect);
                    return;
                case LeafPathNode path:
                    w.WriteStartElement("path");
                    w.WriteAttribute("d", SvgPathWriter.WritePathData(path.Path));
                    if (path.Path.FillMode == FillMode.Alternate)
                    {
                        w.WriteAttribute("clip-rule", "evenodd");
                    }

                    w.WriteEndElement();
                    return;
                case OpRegionNode op when op.Op == SetOp.Union && IsUnionOfLeaves(op):
                    WriteShapes(w, op.Left);
                    WriteShapes(w, op.Right);
                    return;
            }

            // anything else: the scan lines of the region
            using (var region = new Region(node.DeepClone()))
            {
                foreach (var scan in region.GetRegionScans(new Matrix()))
                {
                    WriteRect(w, scan);
                }
            }
        }

        private static bool IsUnionOfLeaves(RegionNode node)
        {
            if (node is LeafRectNode || node is LeafPathNode || node is EmptyRegionNode) return true;
            return node is OpRegionNode op && op.Op == SetOp.Union && IsUnionOfLeaves(op.Left) && IsUnionOfLeaves(op.Right);
        }

        private static void WriteRect(SvgXmlWriter w, RectangleF r)
        {
            w.WriteStartElement("rect");
            w.WriteAttribute("x", r.X);
            w.WriteAttribute("y", r.Y);
            w.WriteAttribute("width", r.Width);
            w.WriteAttribute("height", r.Height);
            w.WriteEndElement();
        }

        /// <summary>A key that is the same for regions with the same tree (the serialized tree, so that the scan lines of a large region need not be computed).</summary>
        internal static string Key(Region region)
        {
            return Convert.ToBase64String(region.GetRegionData().Data);
        }
    }
}
