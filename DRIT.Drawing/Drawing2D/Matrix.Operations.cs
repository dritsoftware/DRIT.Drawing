using System;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Drawing2D
{
    // Named operations whose order is part of the name. Translate, Scale, Rotate and Shear take a MatrixOrder that defaults to Prepend, as in GDI+; WPF's
    // Matrix methods default to the opposite (Translate, Scale, Rotate and Skew append). A migrated sequence of calls therefore builds a different matrix
    // unless every call is changed; these members say which one is meant and read the same in both libraries.
    public sealed partial class Matrix
    {
        /// <summary>
        /// Multiplies this matrix by another one so that the other one is applied after this one: <c>result = this * matrix</c> in row-vector notation
        /// (<see cref="MatrixOrder.Append"/>).
        /// </summary>
        /// <param name="matrix">The matrix to apply after this one.</param>
        /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
        public void Append(Matrix matrix) => Multiply(matrix, MatrixOrder.Append);

        /// <summary>
        /// Multiplies this matrix by another one so that the other one is applied before this one: <c>result = matrix * this</c> in row-vector notation
        /// (<see cref="MatrixOrder.Prepend"/>).
        /// </summary>
        /// <param name="matrix">The matrix to apply before this one.</param>
        /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
        public void Prepend(Matrix matrix) => Multiply(matrix, MatrixOrder.Prepend);

        /// <summary>Adds a translation that is applied after everything already in this matrix.</summary>
        /// <param name="offsetX">The horizontal translation.</param>
        /// <param name="offsetY">The vertical translation.</param>
        public void AppendTranslate(float offsetX, float offsetY) => Translate(offsetX, offsetY, MatrixOrder.Append);

        /// <summary>Adds a translation that is applied before everything already in this matrix.</summary>
        /// <param name="offsetX">The horizontal translation.</param>
        /// <param name="offsetY">The vertical translation.</param>
        public void PrependTranslate(float offsetX, float offsetY) => Translate(offsetX, offsetY, MatrixOrder.Prepend);

        /// <summary>Adds a scaling about the origin that is applied after everything already in this matrix.</summary>
        /// <param name="scaleX">The horizontal scale factor.</param>
        /// <param name="scaleY">The vertical scale factor.</param>
        public void AppendScale(float scaleX, float scaleY) => Scale(scaleX, scaleY, MatrixOrder.Append);

        /// <summary>Adds a scaling about the origin that is applied before everything already in this matrix.</summary>
        /// <param name="scaleX">The horizontal scale factor.</param>
        /// <param name="scaleY">The vertical scale factor.</param>
        public void PrependScale(float scaleX, float scaleY) => Scale(scaleX, scaleY, MatrixOrder.Prepend);

        /// <summary>Adds a scaling about a point that is applied after everything already in this matrix.</summary>
        /// <param name="scaleX">The horizontal scale factor.</param>
        /// <param name="scaleY">The vertical scale factor.</param>
        /// <param name="center">The point that stays where it is.</param>
        public void AppendScaleAt(float scaleX, float scaleY, PointF center) => ScaleAt(scaleX, scaleY, center, MatrixOrder.Append);

        /// <summary>Adds a scaling about a point that is applied before everything already in this matrix.</summary>
        /// <param name="scaleX">The horizontal scale factor.</param>
        /// <param name="scaleY">The vertical scale factor.</param>
        /// <param name="center">The point that stays where it is.</param>
        public void PrependScaleAt(float scaleX, float scaleY, PointF center) => ScaleAt(scaleX, scaleY, center, MatrixOrder.Prepend);

        /// <summary>Adds a clockwise rotation about the origin that is applied after everything already in this matrix.</summary>
        /// <param name="angle">The angle in degrees.</param>
        public void AppendRotate(float angle) => Rotate(angle, MatrixOrder.Append);

        /// <summary>Adds a clockwise rotation about the origin that is applied before everything already in this matrix.</summary>
        /// <param name="angle">The angle in degrees.</param>
        public void PrependRotate(float angle) => Rotate(angle, MatrixOrder.Prepend);

        /// <summary>Adds a clockwise rotation about a point that is applied after everything already in this matrix.</summary>
        /// <param name="angle">The angle in degrees.</param>
        /// <param name="center">The center of the rotation.</param>
        public void AppendRotateAt(float angle, PointF center) => RotateAt(angle, center, MatrixOrder.Append);

        /// <summary>Adds a clockwise rotation about a point that is applied before everything already in this matrix.</summary>
        /// <param name="angle">The angle in degrees.</param>
        /// <param name="center">The center of the rotation.</param>
        public void PrependRotateAt(float angle, PointF center) => RotateAt(angle, center, MatrixOrder.Prepend);

        /// <summary>
        /// Adds a skew, given as angles, that is applied after everything already in this matrix: <c>x' = x + tan(angleX) * y</c> and <c>y' = y + tan(angleY) * x</c>.
        /// </summary>
        /// <param name="angleX">The horizontal skew angle in degrees (the angle by which the y-axis leans).</param>
        /// <param name="angleY">The vertical skew angle in degrees (the angle by which the x-axis leans).</param>
        /// <remarks><see cref="Matrix.Shear(float, float, MatrixOrder)"/> takes the factors, which are the tangents of these angles.</remarks>
        public void AppendSkew(float angleX, float angleY) => Shear(Tan(angleX), Tan(angleY), MatrixOrder.Append);

        /// <summary>
        /// Adds a skew, given as angles, that is applied before everything already in this matrix.
        /// </summary>
        /// <param name="angleX">The horizontal skew angle in degrees.</param>
        /// <param name="angleY">The vertical skew angle in degrees.</param>
        public void PrependSkew(float angleX, float angleY) => Shear(Tan(angleX), Tan(angleY), MatrixOrder.Prepend);

        private void ScaleAt(float scaleX, float scaleY, PointF center, MatrixOrder order)
        {
            if (order == MatrixOrder.Prepend)
            {
                Translate(center.X, center.Y, MatrixOrder.Prepend);
                Scale(scaleX, scaleY, MatrixOrder.Prepend);
                Translate(-center.X, -center.Y, MatrixOrder.Prepend);
            }
            else
            {
                Translate(-center.X, -center.Y, MatrixOrder.Append);
                Scale(scaleX, scaleY, MatrixOrder.Append);
                Translate(center.X, center.Y, MatrixOrder.Append);
            }
        }

        private static float Tan(float degrees) => (float)Math.Tan(degrees * (Math.PI / 180.0));
    }
}
