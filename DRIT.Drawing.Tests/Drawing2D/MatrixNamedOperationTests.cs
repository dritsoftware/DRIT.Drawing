using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Drawing2D
{
    [TestClass]
    public class MatrixNamedOperationTests
    {
        private static PointF Apply(Matrix m, float x, float y)
        {
            var pts = new[] { new PointF(x, y) };
            m.TransformPoints(pts);
            return pts[0];
        }

        private static void AssertPoint(float x, float y, PointF actual, float delta = 0.001f)
        {
            Assert.AreEqual(x, actual.X, delta, "X");
            Assert.AreEqual(y, actual.Y, delta, "Y");
        }

        [TestMethod]
        public void AppendOperations_ApplyInTheOrderOfTheCalls()
        {
            using var m = new Matrix();
            m.AppendTranslate(3f, 4f);
            m.AppendScale(2f, 3f);
            AssertPoint(8f, 18f, Apply(m, 1f, 2f));
        }

        [TestMethod]
        public void PrependOperations_ApplyInTheReverseOrderOfTheCalls()
        {
            using var m = new Matrix();
            m.PrependTranslate(3f, 4f);
            m.PrependScale(2f, 3f);
            AssertPoint(5f, 10f, Apply(m, 1f, 2f));
        }

        [TestMethod]
        public void AppendAndPrepend_AgreeWithTheMatrixOrderOverloads()
        {
            using var named = new Matrix();
            named.AppendRotate(30f);
            named.PrependTranslate(5f, -2f);
            named.AppendRotateAt(15f, new PointF(4f, 4f));
            named.PrependScaleAt(2f, 0.5f, new PointF(1f, 1f));
            named.AppendSkew(10f, 5f);

            using var plain = new Matrix();
            plain.Rotate(30f, MatrixOrder.Append);
            plain.Translate(5f, -2f, MatrixOrder.Prepend);
            plain.RotateAt(15f, new PointF(4f, 4f), MatrixOrder.Append);
            plain.Translate(1f, 1f, MatrixOrder.Prepend); plain.Scale(2f, 0.5f, MatrixOrder.Prepend); plain.Translate(-1f, -1f, MatrixOrder.Prepend);
            plain.Shear((float)System.Math.Tan(10 * System.Math.PI / 180), (float)System.Math.Tan(5 * System.Math.PI / 180), MatrixOrder.Append);

            CollectionAssert.AreEqual(plain.Elements, named.Elements);
        }

        [TestMethod]
        public void ScaleAt_KeepsTheCenterInPlace()
        {
            using var append = new Matrix();
            append.AppendScaleAt(3f, 2f, new PointF(10f, 20f));
            AssertPoint(10f, 20f, Apply(append, 10f, 20f));
            AssertPoint(13f, 22f, Apply(append, 11f, 21f));

            using var prepend = new Matrix();
            prepend.PrependScaleAt(3f, 2f, new PointF(10f, 20f));
            AssertPoint(10f, 20f, Apply(prepend, 10f, 20f));
            AssertPoint(13f, 22f, Apply(prepend, 11f, 21f));
        }

        [TestMethod]
        public void RotateAt_RotatesClockwiseAboutTheCenter()
        {
            using var m = new Matrix();
            m.AppendRotateAt(90f, new PointF(1f, 1f));
            AssertPoint(1f, 1f, Apply(m, 1f, 1f));
            AssertPoint(1f, 2f, Apply(m, 2f, 1f));
        }

        [TestMethod]
        public void Skew_TakesAnglesNotFactors()
        {
            using var m = new Matrix();
            m.AppendSkew(30f, 0f);
            AssertPoint(1.1547f, 2f, Apply(m, 0f, 2f));

            using var y = new Matrix();
            y.PrependSkew(0f, 45f);
            AssertPoint(2f, 2f, Apply(y, 2f, 0f));
        }

        [TestMethod]
        public void AppendAndPrependMatrix_ComposeTwoMatrices()
        {
            using var translate = new Matrix(1f, 0f, 0f, 1f, 10f, 0f);
            using var scale = new Matrix(2f, 0f, 0f, 2f, 0f, 0f);

            using var a = translate.Clone();
            a.Append(scale);
            AssertPoint(22f, 2f, Apply(a, 1f, 1f));

            using var b = translate.Clone();
            b.Prepend(scale);
            AssertPoint(12f, 2f, Apply(b, 1f, 1f));
        }
    }
}
