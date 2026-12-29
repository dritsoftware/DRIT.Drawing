using System;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Pens;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Small System.Drawing members: geometry properties and rounding helpers, value equality and text forms.
    /// Expected values were recorded from System.Drawing.Common 8.0 on Windows or follow its documented rules.
    /// </summary>
    [TestClass]
    public class SmallMembersCompatibilityTests
    {
        [TestMethod]
        public void GeometryStructs_ExposeCoordinatesAsProperties()
        {
            foreach (var (type, names) in new[]
            {
                (typeof(Point), new[] { "X", "Y" }), (typeof(PointF), new[] { "X", "Y" }),
                (typeof(Size), new[] { "Width", "Height" }), (typeof(SizeF), new[] { "Width", "Height" }),
                (typeof(Rectangle), new[] { "X", "Y", "Width", "Height" }), (typeof(RectangleF), new[] { "X", "Y", "Width", "Height" }),
            })
            {
                foreach (string name in names)
                {
                    Assert.IsNotNull(type.GetProperty(name), type.Name + "." + name + " is a property");
                    Assert.IsNull(type.GetField(name), type.Name + "." + name + " is not a field");
                }
            }
        }

        [TestMethod]
        public void PointSizeRectangle_RoundCeilingTruncate()
        {
            // Math.Round: halves go to the even integer.
            Assert.AreEqual(new Point(2, 4), Point.Round(new PointF(2.5f, 3.5f)));
            Assert.AreEqual(new Point(3, -2), Point.Ceiling(new PointF(2.1f, -2.9f)));
            Assert.AreEqual(new Point(2, -2), Point.Truncate(new PointF(2.9f, -2.9f)));

            Assert.AreEqual(new Size(2, 4), Size.Round(new SizeF(2.5f, 3.5f)));
            Assert.AreEqual(new Size(3, -2), Size.Ceiling(new SizeF(2.1f, -2.9f)));
            Assert.AreEqual(new Size(2, -2), Size.Truncate(new SizeF(2.9f, -2.9f)));

            var r = new RectangleF(1.5f, 2.5f, 3.2f, 4.8f);
            Assert.AreEqual(new Rectangle(2, 2, 3, 5), Rectangle.Round(r));
            Assert.AreEqual(new Rectangle(2, 3, 4, 5), Rectangle.Ceiling(r));
            Assert.AreEqual(new Rectangle(1, 2, 3, 4), Rectangle.Truncate(r));
        }

        [TestMethod]
        public void SizeOperators()
        {
            var s = new Size(3, 4);
            Assert.AreEqual(new Size(6, 8), s * 2);
            Assert.AreEqual(new Size(6, 8), 2 * s);
            Assert.AreEqual(new Size(1, 2), s / 2);
            Assert.AreEqual(new SizeF(7.5f, 10f), s * 2.5f);
            Assert.AreEqual(new SizeF(7.5f, 10f), 2.5f * s);
            Assert.AreEqual(new SizeF(1.5f, 2f), s / 2f);

            var f = new SizeF(3f, 4.5f);
            Assert.AreEqual(new SizeF(6f, 9f), f * 2f);
            Assert.AreEqual(new SizeF(6f, 9f), 2f * f);
            Assert.AreEqual(new SizeF(1.5f, 2.25f), f / 2f);
            Assert.AreEqual(new PointF(3f, 4.5f), (PointF)f);
        }

        [TestMethod]
        public void CharacterRange_ComparesFirstAndLength()
        {
            var a = new CharacterRange(1, 2);
            Assert.IsTrue(a.Equals(new CharacterRange(1, 2)));
            Assert.IsFalse(a.Equals(new CharacterRange(1, 3)));
            Assert.IsTrue(a == new CharacterRange(1, 2));
            Assert.IsTrue(a != new CharacterRange(2, 2));
            Assert.IsFalse(a.Equals("x"));
            Assert.AreEqual(a.GetHashCode(), new CharacterRange(1, 2).GetHashCode());
        }

        [TestMethod]
        public void StringFormat_ToString_ListsTheFlags()
        {
            Assert.AreEqual("[StringFormat, FormatFlags=0]", new StringFormat().ToString());
            Assert.AreEqual("[StringFormat, FormatFlags=DirectionRightToLeft, NoWrap]",
                new StringFormat(StringFormatFlags.DirectionRightToLeft | StringFormatFlags.NoWrap).ToString());
        }

        [TestMethod]
        public void StringFormat_DigitSubstitution_IsStoredAndCopied()
        {
            var sf = new StringFormat();
            Assert.AreEqual(0, sf.DigitSubstitutionLanguage);
            Assert.AreEqual(StringDigitSubstitute.User, sf.DigitSubstitutionMethod);

            sf.SetDigitSubstitution(1033, StringDigitSubstitute.National);
            Assert.AreEqual(1033, sf.DigitSubstitutionLanguage);
            Assert.AreEqual(StringDigitSubstitute.National, sf.DigitSubstitutionMethod);

            sf.SetDigitSubstitution(-5, StringDigitSubstitute.Traditional);
            Assert.AreEqual(65531, sf.DigitSubstitutionLanguage, "only the low 16 bits are kept");

            sf.SetDigitSubstitution(0, (StringDigitSubstitute)9);
            Assert.AreEqual((StringDigitSubstitute)9, sf.DigitSubstitutionMethod);

            sf.SetDigitSubstitution(1031, StringDigitSubstitute.None);
            var copy = sf.Clone();
            Assert.AreEqual(1031, copy.DigitSubstitutionLanguage);
            Assert.AreEqual(StringDigitSubstitute.None, copy.DigitSubstitutionMethod);
        }

        [TestMethod]
        public void AdjustableArrowCap_Clone_KeepsTheStrokeCaps()
        {
            using var cap = new AdjustableArrowCap(4, 5, true);
            cap.SetStrokeCaps(LineCap.Round, LineCap.Square);

            using var clone = (AdjustableArrowCap)cap.Clone();
            clone.GetStrokeCaps(out var start, out var end);
            Assert.AreEqual(LineCap.Round, start);
            Assert.AreEqual(LineCap.Square, end);
        }

        [TestMethod]
        public void CustomLineCap_StrokeCaps()
        {
            using var cap = new CustomLineCap(null, new GraphicsPath(), LineCap.Round);
            cap.GetStrokeCaps(out var start, out var end);
            Assert.AreEqual(LineCap.Flat, start);
            Assert.AreEqual(LineCap.Flat, end);

            cap.SetStrokeCaps(LineCap.Round, LineCap.Triangle);
            cap.GetStrokeCaps(out start, out end);
            Assert.AreEqual(LineCap.Round, start);
            Assert.AreEqual(LineCap.Triangle, end);
            Assert.AreEqual(LineCap.Round, cap.BaseCap, "the base cap is separate");

            using var clone = cap.Clone();
            clone.GetStrokeCaps(out start, out end);
            Assert.AreEqual(LineCap.Round, start);
            Assert.AreEqual(LineCap.Triangle, end);

            Assert.ThrowsException<ArgumentException>(() => cap.SetStrokeCaps((LineCap)99, LineCap.Flat));
            Assert.ThrowsException<ArgumentException>(() => cap.SetStrokeCaps(LineCap.ArrowAnchor, LineCap.Flat));
        }

        [TestMethod]
        public void Pen_SetLineCap_SetsAllThreeCaps()
        {
            using var pen = new Pen(global::DRIT.Drawing.Colors.Color.Black, 2f);
            pen.SetLineCap(LineCap.Round, LineCap.Square, DashCap.Triangle);
            Assert.AreEqual(LineCap.Round, pen.StartCap);
            Assert.AreEqual(LineCap.Square, pen.EndCap);
            Assert.AreEqual(DashCap.Triangle, pen.DashCap);
        }

        [TestMethod]
        public void Matrix_Equals_ComparesTheSixElements()
        {
            using var a = new Matrix(1, 2, 3, 4, 5, 6);
            using var b = new Matrix(1, 2, 3, 4, 5, 6);
            using var c = new Matrix(1, 2, 3, 4, 5, 7);
            Assert.IsTrue(a.Equals(b));
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
            Assert.IsFalse(a.Equals(c));
            Assert.IsFalse(a.Equals(null));
            Assert.IsFalse(a.Equals("x"));
            Assert.IsTrue(new Matrix().Equals(new Matrix()));
        }

        [TestMethod]
        public void Matrix_VectorTransformPoints_IgnoresTranslation()
        {
            using var m = new Matrix(1, 2, 3, 4, 5, 6);
            var pts = new[] { new Point(3, 4), new Point(-1, 2) };
            m.VectorTransformPoints(pts);
            Assert.AreEqual(new Point(15, 22), pts[0]);
            Assert.AreEqual(new Point(5, 6), pts[1]);
        }
    }
}
