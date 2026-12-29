using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Font;
using DRIT.Drawing.Font.Cff;
using DRIT.Drawing.Font.Core;
using DRIT.Drawing.Font.Glyphs;
using DRIT.Drawing.Font.Rendering;
using DRIT.Drawing.Font.Sources;
using DRIT.Drawing.Font.Ttf;

namespace DRIT.Drawing.Tests;

/// <summary>An OpenType font with CFF outlines ('OTTO') is a <see cref="CffFont"/> however it is opened; it used to come out as a TrueType font with no outlines.</summary>
[TestClass]
public class OpenTypeCffFontTests
{
    private static byte[] Bytes(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestAssets", "Fonts", name));

    private sealed class Collector : IGlyphOutlinePainter
    {
        public readonly List<string> Commands = new();
        public void MoveTo(MoveTo cmd) => Commands.Add("M");
        public void LineTo(LineTo cmd) => Commands.Add("L");
        public void CurveTo(CurveTo cmd) => Commands.Add("C");
        public void ClosePath() => Commands.Add("Z");
    }

    private static int Contours(IFont font, uint glyph)
    {
        var painter = new Collector();
        new GlyphOutlineRenderer(font).RenderGlyph(new GlyphUInt32Id(glyph), painter);
        return painter.Commands.FindAll(c => c == "M").Count;
    }

    [TestMethod]
    public void OpenCollection_OnACffOpenTypeFont_GivesACffFontWithOutlines()
    {
        var faces = FontFactory.OpenCollection(new ByteContentStreamSource(Bytes("BoxCff.otf")));

        Assert.AreEqual(1, faces.Count);
        Assert.IsInstanceOfType(faces[0], typeof(CffFont));
        Assert.AreEqual(1, Contours(faces[0], 1), "A is one box");
        Assert.AreEqual(2, Contours(faces[0], 3), "C is a box with a hole");
        Assert.AreEqual(7, faces[0].NumGlyphs);
        Assert.AreEqual(1000, faces[0].Metrics.UnitsPerEM);
    }

    [TestMethod]
    public void Open_WithTheOtfFontType_GivesACffFontWithOutlines()
    {
        var definition = new FontDefinition(FontType.OTF, new FontFileDefinition("otf", new ByteContentStreamSource(Bytes("BoxCff.otf"))));

        var font = FontFactory.Open(definition);

        Assert.IsInstanceOfType(font, typeof(CffFont));
        Assert.AreEqual(2, Contours(font, 3));
    }

    [TestMethod]
    public void Open_WithTheTtfFontTypeOnACffFile_StillFindsTheOutlines()
    {
        // callers cannot always tell: the format is in the data, not in the extension
        var definition = new FontDefinition(FontType.TTF, new FontFileDefinition("ttf", new ByteContentStreamSource(Bytes("BoxCff.otf"))));

        Assert.AreEqual(1, Contours(FontFactory.Open(definition), 1));
    }

    [TestMethod]
    public void TrueTypeFonts_AreStillTrueTypeFonts()
    {
        var faces = FontFactory.OpenCollection(new ByteContentStreamSource(Bytes("BoxTrueType.ttf")));
        var definition = new FontDefinition(FontType.TTF, new FontFileDefinition("ttf", new ByteContentStreamSource(Bytes("BoxTrueType.ttf"))));

        Assert.IsInstanceOfType(faces[0], typeof(TtfFont));
        Assert.IsInstanceOfType(FontFactory.Open(definition), typeof(TtfFont));
        Assert.AreEqual(2, Contours(faces[0], 3));
    }

    [TestMethod]
    public void CharacterMapAndAdvances_WorkForTheCffFont()
    {
        var font = FontFactory.OpenCollection(new ByteContentStreamSource(Bytes("BoxCff.otf")))[0];

        Assert.IsTrue(font.Encoding.TryGetGlyph('B', out var glyph));
        Assert.AreEqual(2u, glyph);
        Assert.AreEqual(500, font.Metrics.GetGlyphWidth(new GlyphUInt32Id(2)));
    }
}
