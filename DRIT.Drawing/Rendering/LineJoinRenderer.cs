using System;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// Adds the join at a vertex of a stroke: the wedge that fills the gap on the outer side of a corner where two segments of a stroked line meet.
    /// The stroke is built from one rectangle per segment, so without a join the outer side of every corner has a notch.
    /// </summary>
    internal static class LineJoinRenderer
    {
        /// <summary>A turn that is not larger than this (in radians, about 0.3 degrees) needs no join: the notch is far below a pixel.</summary>
        private const float NegligibleTurn = 0.005f;

        /// <summary>The angle of a round join is split into pieces of at most this many radians (about 11 degrees).</summary>
        private const float RoundStep = 0.2f;

        /// <summary>
        /// Adds the join at <paramref name="vertex"/> of a line that arrives with direction <paramref name="incoming"/> and leaves with direction
        /// <paramref name="outgoing"/> (neither needs to be a unit vector). <paramref name="halfWidth"/> is half the width of the stroke.
        /// A miter whose length exceeds <paramref name="miterLimit"/> times the stroke width (the ratio of the PostScript, SVG and XPS definitions)
        /// is cut off to a bevel.
        /// </summary>
        public static void AddJoin(GraphicsPath outline, PointF vertex, PointF incoming, PointF outgoing, LineJoin join, float miterLimit, float halfWidth)
        {
            float l0 = (float)Math.Sqrt(incoming.X * incoming.X + incoming.Y * incoming.Y);
            float l1 = (float)Math.Sqrt(outgoing.X * outgoing.X + outgoing.Y * outgoing.Y);
            if (l0 < 1e-6f || l1 < 1e-6f || halfWidth <= 0f)
                return;

            float ux0 = incoming.X / l0, uy0 = incoming.Y / l0;
            float ux1 = outgoing.X / l1, uy1 = outgoing.Y / l1;
            float cross = ux0 * uy1 - uy0 * ux1;
            float dot = ux0 * ux1 + uy0 * uy1;
            float turn = (float)Math.Atan2(Math.Abs(cross), dot); // 0 straight on, pi a reversal
            if (turn <= NegligibleTurn)
                return;

            // the outer side of the corner: the left normal (-uy, ux) is on the inside of a turn with a positive cross product
            float side = cross > 0f ? -1f : 1f;
            PointF p0 = new PointF(vertex.X + side * halfWidth * -uy0, vertex.Y + side * halfWidth * ux0);
            PointF p1 = new PointF(vertex.X + side * halfWidth * -uy1, vertex.Y + side * halfWidth * ux1);

            if (join == LineJoin.Round)
            {
                AddRoundJoin(outline, vertex, p0, p1, turn, side, halfWidth);
                return;
            }

            if (join == LineJoin.Miter || join == LineJoin.MiterClipped)
            {
                // the miter reaches 1 / cos(turn / 2) half widths from the vertex; its length against the stroke width is the same number
                float cosHalf = (float)Math.Cos(turn / 2f);
                float ratio = cosHalf > 1e-6f ? 1f / cosHalf : float.PositiveInfinity;
                if (ratio <= miterLimit && !float.IsInfinity(ratio))
                {
                    // the tip is where the two outer edges meet: the vertex plus the sum of the two outer offsets, scaled
                    float mx = (p0.X - vertex.X) + (p1.X - vertex.X);
                    float my = (p0.Y - vertex.Y) + (p1.Y - vertex.Y);
                    float scale = 1f / (1f + dot);
                    PointF tip = new PointF(vertex.X + mx * scale, vertex.Y + my * scale);
                    AddPolygon(outline, vertex, p0, tip, p1);
                    return;
                }
            }

            AddPolygon(outline, vertex, p0, p1);
        }

        private static void AddRoundJoin(GraphicsPath outline, PointF vertex, PointF p0, PointF p1, float turn, float side, float halfWidth)
        {
            // an arc of the circle around the vertex, from the outer offset of the first segment to that of the second, through the turn angle
            float a0 = (float)Math.Atan2(p0.Y - vertex.Y, p0.X - vertex.X);
            // the angle between the two offsets is the signed turn of the line (positive cross product: side is -1), and the arc between them
            // through that angle is the outer one
            float sweep = side > 0f ? -turn : turn;
            int pieces = Math.Max(1, (int)Math.Ceiling(turn / RoundStep));
            var points = new PointF[pieces + 2];
            points[0] = vertex;
            for (int i = 0; i <= pieces; i++)
            {
                float a = a0 + sweep * i / pieces;
                points[i + 1] = new PointF(vertex.X + halfWidth * (float)Math.Cos(a), vertex.Y + halfWidth * (float)Math.Sin(a));
            }

            points[pieces + 1] = p1; // land exactly on the offset of the second segment
            AddPolygon(outline, points);
        }

        // The rectangles of the stroke all wind the same way and the outline is filled with the winding rule: a polygon that winds the other way would
        // cancel them where they overlap, so every polygon is added with the positive orientation.
        private static void AddPolygon(GraphicsPath outline, params PointF[] points)
        {
            double area = 0;
            for (int i = 0; i < points.Length; i++)
            {
                PointF a = points[i];
                PointF b = points[(i + 1) % points.Length];
                area += (double)a.X * b.Y - (double)b.X * a.Y;
            }

            if (Math.Abs(area) < 1e-12)
                return;

            if (area < 0)
                Array.Reverse(points);

            outline.AddPolygonCore(points);
        }
    }
}
