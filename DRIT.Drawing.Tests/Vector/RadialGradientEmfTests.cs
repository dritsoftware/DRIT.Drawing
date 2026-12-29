using System.Linq;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Metafile;
using DRIT.Drawing.Metafile.Emf.Records.ObjectRecordTypes;
using DRIT.Drawing.Vector.Emf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Vector
{
    [TestClass]
    public class RadialGradientEmfTests
    {
        [TestMethod]
        public void RadialGradient_IsWrittenToEmfAsASampledPatternBrush_LikeTheOtherGradients()
        {
            using var brush = new RadialGradientBrush(new PointF(30f, 30f), 25f, 15f, Color.Red, Color.Blue);
            using var path = new GraphicsPath(FillMode.Winding);
            path.AddRectangle(new RectangleF(5, 10, 50, 40));
            using var context = new EmfDrawingContext(60, 60, 96f, 96f, 16f);
            context.FillPath(brush, path, FillMode.Winding);

            byte[] bytes = new MetafileWriter().WriteToBytes(context.ToDocument());
            var document = new MetafileReader().Read(bytes);

            // Without this the brush would have become a solid black one
            Assert.IsTrue(document.EmfRecords.Any(record => record is EMR_CREATEDIBPATTERNBRUSHPT), "no pattern brush was written");
            Assert.IsFalse(document.EmfRecords.OfType<EMR_CREATEBRUSHINDIRECT>().Any(), "a solid brush was written for the gradient");
        }
    }
}
