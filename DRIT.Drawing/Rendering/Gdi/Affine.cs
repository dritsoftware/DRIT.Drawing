using System;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Rendering.Gdi
{
    /// <summary>
    /// A 2D affine map in double precision, in the convention of a GDI <c>XFORM</c>: <c>x' = A x + C y + E</c>, <c>y' = B x + D y + F</c>.
    /// </summary>
    internal readonly struct Affine
    {
        public readonly double A, B, C, D, E, F;

        public Affine(double a, double b, double c, double d, double e, double f)
        {
            A = a; B = b; C = c; D = d; E = e; F = f;
        }

        public static Affine Identity => new Affine(1, 0, 0, 1, 0, 0);

        public static Affine Translation(double dx, double dy) => new Affine(1, 0, 0, 1, dx, dy);

        public static Affine Scaling(double sx, double sy) => new Affine(sx, 0, 0, sy, 0, 0);

        /// <summary>The map that applies <paramref name="first"/>, then <paramref name="second"/>.</summary>
        public static Affine Then(Affine first, Affine second) => new Affine(
            first.A * second.A + first.B * second.C,
            first.A * second.B + first.B * second.D,
            first.C * second.A + first.D * second.C,
            first.C * second.B + first.D * second.D,
            first.E * second.A + first.F * second.C + second.E,
            first.E * second.B + first.F * second.D + second.F);

        public double Determinant => A * D - B * C;

        /// <summary>The geometric mean of the scale of the two axes: what a width in logical units becomes.</summary>
        public double MeanScale => Math.Sqrt(Math.Abs(Determinant));

        public double ScaleX => Math.Sqrt(A * A + B * B);

        public double ScaleY => Math.Sqrt(C * C + D * D);

        public bool IsAxisAligned => Math.Abs(B) < 1e-9 && Math.Abs(C) < 1e-9;

        public bool IsInvertible => Math.Abs(Determinant) > 1e-12 && !double.IsNaN(Determinant) && !double.IsInfinity(Determinant);

        public PointF Apply(double x, double y) => new PointF((float)(A * x + C * y + E), (float)(B * x + D * y + F));

        public PointF Apply(PointF p) => Apply(p.X, p.Y);

        public Matrix ToMatrix() => new Matrix((float)A, (float)B, (float)C, (float)D, (float)E, (float)F);

        /// <summary>The bounding rectangle of the image of a rectangle given by two opposite corners.</summary>
        public RectangleF MapRect(double x1, double y1, double x2, double y2)
        {
            var p = new[] { Apply(x1, y1), Apply(x2, y1), Apply(x2, y2), Apply(x1, y2) };
            float minX = p[0].X, maxX = p[0].X, minY = p[0].Y, maxY = p[0].Y;
            for (int i = 1; i < 4; i++)
            {
                minX = Math.Min(minX, p[i].X); maxX = Math.Max(maxX, p[i].X);
                minY = Math.Min(minY, p[i].Y); maxY = Math.Max(maxY, p[i].Y);
            }

            return new RectangleF(minX, minY, maxX - minX, maxY - minY);
        }

        public Affine Inverse()
        {
            double det = Determinant;
            if (Math.Abs(det) < 1e-300) return Identity;
            double a = D / det, b = -B / det, c = -C / det, d = A / det;
            return new Affine(a, b, c, d, -(E * a + F * c), -(E * b + F * d));
        }
    }
}
