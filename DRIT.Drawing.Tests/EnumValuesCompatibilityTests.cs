using System;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>The numeric values of enumerations, which code stores and passes to native APIs. Recorded from System.Drawing.Common 8.0.</summary>
    [TestClass]
    public class EnumValuesCompatibilityTests
    {
        [TestMethod]
        public void ContentAlignment_Values()
        {
            Assert.AreEqual(1, (int)ContentAlignment.TopLeft);
            Assert.AreEqual(2, (int)ContentAlignment.TopCenter);
            Assert.AreEqual(4, (int)ContentAlignment.TopRight);
            Assert.AreEqual(16, (int)ContentAlignment.MiddleLeft);
            Assert.AreEqual(32, (int)ContentAlignment.MiddleCenter);
            Assert.AreEqual(64, (int)ContentAlignment.MiddleRight);
            Assert.AreEqual(256, (int)ContentAlignment.BottomLeft);
            Assert.AreEqual(512, (int)ContentAlignment.BottomCenter);
            Assert.AreEqual(1024, (int)ContentAlignment.BottomRight);
        }

        [TestMethod]
        public void ImagingEnums_Values()
        {
            Assert.AreEqual(1, (int)PaletteFlags.HasAlpha);
            Assert.AreEqual(2, (int)PaletteFlags.GrayScale);
            Assert.AreEqual(4, (int)PaletteFlags.Halftone);
            Assert.AreEqual(0, (int)ColorMode.Argb32Mode);
            Assert.AreEqual(1, (int)ColorMode.Argb64Mode);
            Assert.AreEqual(0, (int)ColorMapType.Default);
            Assert.AreEqual(1, (int)ColorMapType.Brush);
            Assert.AreEqual(2, (int)ColorMatrixFlag.AltGrays);
            Assert.AreEqual(0, (int)ColorChannelFlag.ColorChannelC);
            Assert.AreEqual(1, (int)ColorChannelFlag.ColorChannelM);
            Assert.AreEqual(2, (int)ColorChannelFlag.ColorChannelY);
            Assert.AreEqual(3, (int)ColorChannelFlag.ColorChannelK);
            Assert.AreEqual(4, (int)ColorChannelFlag.ColorChannelLast);
        }

        [TestMethod]
        public void EncoderParameterValueType_Values_AndTheTypeOfAParameter()
        {
            Assert.AreEqual(1, (int)EncoderParameterValueType.ValueTypeByte);
            Assert.AreEqual(2, (int)EncoderParameterValueType.ValueTypeAscii);
            Assert.AreEqual(3, (int)EncoderParameterValueType.ValueTypeShort);
            Assert.AreEqual(4, (int)EncoderParameterValueType.ValueTypeLong);
            Assert.AreEqual(5, (int)EncoderParameterValueType.ValueTypeRational);
            Assert.AreEqual(6, (int)EncoderParameterValueType.ValueTypeLongRange);
            Assert.AreEqual(7, (int)EncoderParameterValueType.ValueTypeUndefined);
            Assert.AreEqual(8, (int)EncoderParameterValueType.ValueTypeRationalRange);
            Assert.AreEqual(9, (int)EncoderParameterValueType.ValueTypePointer);

            Assert.AreEqual(EncoderParameterValueType.ValueTypeLong, new EncoderParameter(Encoder.Quality, 50L).ValueType);
            Assert.AreEqual(EncoderParameterValueType.ValueTypeByte, new EncoderParameter(Encoder.Quality, new byte[] { 1 }).ValueType);
        }

        [TestMethod]
        public void Encoder_NewCategories_AndTheGuidConstructor()
        {
            Assert.AreEqual(new Guid("ae7a62a0-ee2c-49d8-9d07-1ba8a927596e"), Encoder.ColorSpace.Guid);
            Assert.AreEqual(new Guid("63875e13-1f1d-45ab-9195-a29b6066a650"), Encoder.ImageItems.Guid);
            Assert.AreEqual(new Guid("a219bbc9-0a9d-4005-a3ee-3a421b8bb06c"), Encoder.SaveAsCmyk.Guid);
            var custom = Guid.NewGuid();
            Assert.AreEqual(custom, new Encoder(custom).Guid);
        }

        [TestMethod]
        public void PenAlignment_HasTheFiveSystemDrawingValues()
        {
            Assert.AreEqual(0, (int)PenAlignment.Center);
            Assert.AreEqual(1, (int)PenAlignment.Inset);
            Assert.AreEqual(2, (int)PenAlignment.Outset);
            Assert.AreEqual(3, (int)PenAlignment.Left);
            Assert.AreEqual(4, (int)PenAlignment.Right);
        }

        [TestMethod]
        public void RotateFlipType_AliasesShareTheValueOfTheSameTransform()
        {
            Assert.AreEqual(RotateFlipType.RotateNoneFlipNone, RotateFlipType.Rotate180FlipXY);
            Assert.AreEqual(RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipXY);
            Assert.AreEqual(RotateFlipType.Rotate180FlipNone, RotateFlipType.RotateNoneFlipXY);
            Assert.AreEqual(RotateFlipType.Rotate270FlipNone, RotateFlipType.Rotate90FlipXY);
            Assert.AreEqual(RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipY);
            Assert.AreEqual(RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate270FlipY);
            Assert.AreEqual(RotateFlipType.Rotate180FlipX, RotateFlipType.RotateNoneFlipY);
            Assert.AreEqual(RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate90FlipY);
        }

        [TestMethod]
        public void RotateFlipType_Alias_DoesTheSameAsTheNamedTransform()
        {
            using (var a = new Bitmap(3, 2))
            using (var b = new Bitmap(3, 2))
            {
                a.SetPixel(0, 0, DRIT.Drawing.Colors.Color.FromArgb(255, 1, 2, 3));
                b.SetPixel(0, 0, DRIT.Drawing.Colors.Color.FromArgb(255, 1, 2, 3));
                a.RotateFlip(RotateFlipType.RotateNoneFlipY);
                b.RotateFlip(RotateFlipType.Rotate180FlipX);
                Assert.AreEqual(a.Width, b.Width);
                Assert.AreEqual(a.GetPixel(0, 1).ToArgb(), b.GetPixel(0, 1).ToArgb());
            }
        }
    }
}
