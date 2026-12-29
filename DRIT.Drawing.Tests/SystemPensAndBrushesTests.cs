using System;
using System.Linq;
using System.Reflection;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Pens;

namespace DRIT.Drawing.Tests
{
    [TestClass]
    public class SystemPensAndBrushesTests
    {
        private static readonly string[] Names = typeof(SystemColors)
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(Color))
            .Select(p => p.Name)
            .ToArray();

        [TestMethod]
        public void SystemPens_HasAPenForEverySystemColor()
        {
            Assert.AreEqual(33, Names.Length);
            foreach (string name in Names)
            {
                var pen = (Pen)typeof(SystemPens).GetProperty(name)!.GetValue(null)!;
                var color = (Color)typeof(SystemColors).GetProperty(name)!.GetValue(null)!;
                Assert.AreEqual(color, pen.Color, name);
                Assert.AreEqual(1f, pen.Width, name);
                Assert.AreSame(pen, typeof(SystemPens).GetProperty(name)!.GetValue(null), name + " is shared");
            }
        }

        [TestMethod]
        public void SystemBrushes_HasABrushForEverySystemColor()
        {
            foreach (string name in Names)
            {
                var brush = (SolidBrush)typeof(SystemBrushes).GetProperty(name)!.GetValue(null)!;
                var color = (Color)typeof(SystemColors).GetProperty(name)!.GetValue(null)!;
                Assert.AreEqual(color, brush.Color, name);
                Assert.AreSame(brush, typeof(SystemBrushes).GetProperty(name)!.GetValue(null), name + " is shared");
            }
        }

        [TestMethod]
        public void FromSystemColor_ReturnsTheSharedObject_AndRejectsOtherColors()
        {
            Assert.AreSame(SystemPens.Window, SystemPens.FromSystemColor(SystemColors.Window));
            Assert.AreSame(SystemBrushes.ControlText, SystemBrushes.FromSystemColor(SystemColors.ControlText));
            Assert.ThrowsException<ArgumentException>(() => SystemPens.FromSystemColor(Color.Red));
            Assert.ThrowsException<ArgumentException>(() => SystemBrushes.FromSystemColor(Color.FromArgb(1, 2, 3)));
        }

        [TestMethod]
        public void PensAndBrushes_HaveRebeccaPurple()
        {
            Assert.AreEqual(Color.RebeccaPurple, global::DRIT.Drawing.Pens.Pens.RebeccaPurple.Color);
            Assert.AreEqual(Color.RebeccaPurple, global::DRIT.Drawing.Brushes.Brushes.RebeccaPurple.Color);
        }
    }
}
