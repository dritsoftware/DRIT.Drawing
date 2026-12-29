using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Vector;
using DRIT.Drawing.Vector.Commands;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Layers in the vector model: recorded as commands, replayed onto a bitmap, written to SVG (as a group with an opacity and a mask) and to EMF (which has neither:
    /// a layer that changes anything becomes one image, a layer that changes nothing stays vector).
    /// </summary>
    [TestClass]
    public class LayerSceneTests
    {
        private const int W = 100, H = 50;

        // The content that every test draws: a grey background, a layer with two overlapping rectangles (opacity or mask), and a rectangle after it.
        private static void Content(Graphics g, Action<Graphics> layer)
        {
            using var grey = new SolidBrush(Color.FromArgb(255, 230, 230, 230));
            using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
            using var blue = new SolidBrush(Color.FromArgb(255, 0, 0, 200));
            g.FillRectangle(grey, 0, 0, W, H);
            layer(g);
            g.FillRectangle(blue, 80, 40, 15, 8);
            _ = red;
        }

        private static void HalfOpaqueLayer(Graphics g)
        {
            using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
            g.BeginLayer(new LayerOptions { Opacity = 0.5f });
            g.FillRectangle(red, 10, 10, 40, 30);
            g.FillRectangle(red, 30, 15, 40, 30);
            g.EndLayer();
        }

        private static void MaskedLayer(Graphics g)
        {
            using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
            using var ramp = new LinearGradientBrush(new PointF(0, 0), new PointF(100, 0), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(255, 255, 255, 255));
            ramp.WrapMode = WrapMode.Clamp;
            g.BeginLayer(new LayerOptions { Opacity = 0.9f, OpacityMask = ramp });
            g.FillRectangle(red, 10, 10, 40, 30);
            g.FillRectangle(red, 30, 15, 40, 30);
            g.EndLayer();
        }

        private static Bitmap Direct(Action<Graphics> layer)
        {
            var bitmap = new Bitmap(W, H);
            using var g = Graphics.FromImage(bitmap);
            Content(g, layer);
            return bitmap;
        }

        private static SvgImage Recorded(Action<Graphics> layer)
        {
            var svg = new SvgImage(W, H);
            using (var g = svg.CreateGraphics())
            {
                Content(g, layer);
            }

            return svg;
        }

        private static void AssertSame(Bitmap expected, Bitmap actual, int tolerance, double allowedShareOff = 0)
        {
            Assert.AreEqual((expected.Width, expected.Height), (actual.Width, actual.Height));
            var off = 0;
            for (var y = 0; y < expected.Height; y++)
            {
                for (var x = 0; x < expected.Width; x++)
                {
                    var a = expected.GetPixel(x, y);
                    var b = actual.GetPixel(x, y);
                    if (Math.Abs(a.R - b.R) > tolerance || Math.Abs(a.G - b.G) > tolerance || Math.Abs(a.B - b.B) > tolerance)
                    {
                        off++;
                    }
                }
            }

            Assert.IsTrue(off <= allowedShareOff * expected.Width * expected.Height, off + " of " + expected.Width * expected.Height + " pixels differ by more than " + tolerance);
        }

        // ---- recording -------------------------------------------------------------------------------

        [TestMethod]
        public void RecordedLayer_ReplaysToTheSamePixelsAsDrawingDirectly()
        {
            using var direct = Direct(HalfOpaqueLayer);
            using var svg = Recorded(HalfOpaqueLayer);
            using var replayed = svg.RenderToBitmap();

            AssertSame(direct, replayed, 1);
        }

        [TestMethod]
        public void RecordedMaskedLayer_ReplaysToTheSamePixelsAsDrawingDirectly()
        {
            using var direct = Direct(MaskedLayer);
            using var svg = Recorded(MaskedLayer);
            using var replayed = svg.RenderToBitmap();

            AssertSame(direct, replayed, 1);
        }

        [TestMethod]
        public void TheSceneHoldsBeginAndEndLayerCommands_WithCopiesOfTheOptions()
        {
            var scene = new VectorScene { Width = W, Height = H };
            using var g = new RecordingGraphics(scene, W, H);
            var options = new LayerOptions { Opacity = 0.25f };
            g.BeginLayer(options);
            options.Opacity = 1f;
            g.EndLayer();

            var types = scene.Commands.Select(c => c.GetType()).ToList();
            CollectionAssert.AreEqual(new[] { typeof(BeginLayerCommand), typeof(EndLayerCommand) }, types);
            Assert.AreEqual(0.25f, ((BeginLayerCommand)scene.Commands[0]).Options.Opacity);
        }

        [TestMethod]
        public void SceneClone_CopiesTheLayerCommands()
        {
            var scene = new VectorScene { Width = W, Height = H };
            using (var g = new RecordingGraphics(scene, W, H))
            using (var mask = new SolidBrush(Color.FromArgb(100, 1, 2, 3)))
            {
                g.BeginLayer(new LayerOptions { Opacity = 0.5f, OpacityMask = mask });
                g.EndLayer();
            }

            var clone = scene.Clone();

            Assert.AreEqual(2, clone.Commands.Count);
            var begin = (BeginLayerCommand)clone.Commands[0];
            var original = (BeginLayerCommand)scene.Commands[0];
            Assert.AreNotSame(original, begin);
            Assert.AreNotSame(original.Options, begin.Options);
            Assert.AreNotSame(original.Options.OpacityMask, begin.Options.OpacityMask);
            Assert.AreEqual(0.5f, begin.Options.Opacity);
            Assert.IsInstanceOfType(clone.Commands[1], typeof(EndLayerCommand));
        }

        [TestMethod]
        public void RecordingGraphics_ChecksLayersLikeTheBitmapGraphics()
        {
            var scene = new VectorScene { Width = W, Height = H };
            var g = new RecordingGraphics(scene, W, H);

            Assert.ThrowsException<InvalidOperationException>(() => g.EndLayer());
            g.BeginLayer(new LayerOptions { Opacity = 0.5f });
            var state = g.Save();
            Assert.ThrowsException<InvalidOperationException>(() => g.EndLayer());
            g.Restore(state);
            g.EndLayer();
            g.BeginLayer(new LayerOptions());
            Assert.ThrowsException<InvalidOperationException>(() => g.Dispose());
        }

        [TestMethod]
        public void ClonedImage_RendersTheSame()
        {
            using var svg = Recorded(MaskedLayer);
            using var clone = (SvgImage)svg.Clone();
            using var a = svg.RenderToBitmap();
            using var b = clone.RenderToBitmap();

            AssertSame(a, b, 0);
        }

        // ---- SVG -------------------------------------------------------------------------------------

        private static string Svg(SvgImage svg)
        {
            using var stream = new MemoryStream();
            svg.Save(stream, ImageFormat.Svg);
            return System.Text.Encoding.UTF8.GetString(stream.ToArray()).TrimStart('﻿');
        }

        [TestMethod]
        public void Svg_LayerWithOpacity_IsAGroupWithAnOpacity()
        {
            using var svg = Recorded(HalfOpaqueLayer);
            var text = Svg(svg);
            var doc = XDocument.Parse(text); // well-formed
            var group = doc.Descendants().Single(e => e.Name.LocalName == "g" && e.Attribute("opacity") != null);

            Assert.AreEqual("0.5", group.Attribute("opacity")!.Value);
            Assert.AreEqual(2, group.Elements().Count(e => e.Name.LocalName == "path" || e.Name.LocalName == "g"), "the two rectangles are inside the group");
            Assert.IsFalse(text.Contains("<mask"), "no mask without a mask brush");
        }

        [TestMethod]
        public void Svg_LayerWithAMask_HasAMaskElementWithWhiteAlphaStops_AndTheGroupRefersToIt()
        {
            using var svg = Recorded(MaskedLayer);
            var text = Svg(svg);
            var doc = XDocument.Parse(text);
            var mask = doc.Descendants().Single(e => e.Name.LocalName == "mask");
            var group = doc.Descendants().Single(e => e.Name.LocalName == "g" && e.Attribute("mask") != null);

            Assert.AreEqual("url(#" + mask.Attribute("id")!.Value + ")", group.Attribute("mask")!.Value);
            Assert.AreEqual("0.9", group.Attribute("opacity")!.Value);
            Assert.AreEqual("userSpaceOnUse", mask.Attribute("maskUnits")!.Value);
            // the stops of the gradient that the mask uses are white (the mask is the alpha: white keeps it for a luminance mask too)
            var stops = doc.Descendants().Where(e => e.Name.LocalName == "stop").ToList();
            Assert.IsTrue(stops.Count >= 2);
            foreach (var stop in stops)
            {
                var color = (stop.Attribute("stop-color")?.Value ?? string.Empty).ToUpperInvariant();
                Assert.IsTrue(color == "#FFFFFF" || color == "WHITE" || color.StartsWith("RGB(255,255,255") || color.StartsWith("RGB(255, 255, 255"), "stop colour " + color);
            }
        }

        [TestMethod]
        public void Svg_LayerThatChangesNothing_IsNotAGroup()
        {
            using var svg = Recorded(g =>
            {
                using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
                g.BeginLayer(new LayerOptions());
                g.FillRectangle(red, 10, 10, 40, 30);
                g.EndLayer();
            });
            var text = Svg(svg);

            Assert.IsFalse(text.Contains("opacity="));
            Assert.IsFalse(text.Contains("<mask"));
            XDocument.Parse(text);
        }

        [TestMethod]
        public void Svg_NestedLayers_AreNestedGroups()
        {
            using var svg = Recorded(g =>
            {
                using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.BeginLayer(new LayerOptions { Opacity = 0.25f });
                g.FillRectangle(red, 10, 10, 40, 30);
                g.EndLayer();
                g.EndLayer();
            });
            var doc = XDocument.Parse(Svg(svg));
            var outer = doc.Descendants().Single(e => e.Name.LocalName == "g" && e.Attribute("opacity")?.Value == "0.5");

            Assert.AreEqual("0.25", outer.Descendants().Single(e => e.Name.LocalName == "g" && e.Attribute("opacity") != null).Attribute("opacity")!.Value);
        }

        [TestMethod]
        public void Svg_ReadBack_GivesTheSamePixels_ForOpacity()
        {
            using var direct = Direct(HalfOpaqueLayer);
            using var svg = Recorded(HalfOpaqueLayer);
            using var stream = new MemoryStream();
            svg.Save(stream, ImageFormat.Svg);
            stream.Position = 0;
            using var read = new SvgImage(stream);
            using var rendered = read.RenderToBitmap();

            AssertSame(direct, rendered, 2);
        }

        [TestMethod]
        public void Svg_ReadBack_GivesTheSamePixels_ForAMask()
        {
            using var direct = Direct(MaskedLayer);
            using var svg = Recorded(MaskedLayer);
            using var stream = new MemoryStream();
            svg.Save(stream, ImageFormat.Svg);
            stream.Position = 0;
            using var read = new SvgImage(stream);
            using var rendered = read.RenderToBitmap();

            AssertSame(direct, rendered, 4, 0.002);
        }

        [TestMethod]
        public void Svg_ReadBack_MaskInATransformedGroup_KeepsItsPlace()
        {
            void Layer(Graphics g)
            {
                using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
                using var ramp = new LinearGradientBrush(new PointF(0, 0), new PointF(50, 0), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(255, 255, 255, 255));
                ramp.WrapMode = WrapMode.Clamp;
                g.TranslateTransform(30, 5);
                g.BeginLayer(new LayerOptions { OpacityMask = ramp });
                g.FillRectangle(red, 0, 0, 60, 40);
                g.EndLayer();
                g.ResetTransform();
            }

            using var direct = Direct(Layer);
            using var svg = Recorded(Layer);
            using var stream = new MemoryStream();
            svg.Save(stream, ImageFormat.Svg);
            stream.Position = 0;
            using var rendered = new SvgImage(stream).RenderToBitmap();

            AssertSame(direct, rendered, 4, 0.002);
        }

        [TestMethod]
        public void Svg_ReadOpacityOnAGroup_IsALayerNotPerElementOpacity()
        {
            const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"50\" viewBox=\"0 0 100 50\">"
                + "<rect width=\"100\" height=\"50\" fill=\"#ffffff\"/>"
                + "<g opacity=\"0.5\"><rect x=\"10\" y=\"10\" width=\"40\" height=\"30\" fill=\"#000000\"/><rect x=\"30\" y=\"10\" width=\"40\" height=\"30\" fill=\"#000000\"/></g></svg>";
            using var read = new SvgImage(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(svg)));
            using var bitmap = read.RenderToBitmap();

            Assert.AreEqual(127.5, bitmap.GetPixel(20, 20).R, 2.5);
            Assert.AreEqual(127.5, bitmap.GetPixel(40, 20).R, 2.5, "the overlap is as grey as the rest: the group is one object");
            Assert.AreEqual(255, bitmap.GetPixel(80, 20).R);
        }

        [TestMethod]
        public void Svg_ReadMaskWithAGradient_ScalesTheGroup()
        {
            const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"50\" viewBox=\"0 0 100 50\">"
                + "<defs><linearGradient id=\"g1\" gradientUnits=\"userSpaceOnUse\" x1=\"0\" y1=\"0\" x2=\"100\" y2=\"0\"><stop offset=\"0\" stop-color=\"#ffffff\" stop-opacity=\"0\"/><stop offset=\"1\" stop-color=\"#ffffff\"/></linearGradient></defs>"
                + "<rect width=\"100\" height=\"50\" fill=\"#ffffff\"/>"
                + "<mask id=\"m1\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"100\" height=\"50\"><rect width=\"100\" height=\"50\" fill=\"url(#g1)\"/></mask>"
                + "<g mask=\"url(#m1)\"><rect width=\"100\" height=\"50\" fill=\"#000000\"/></g></svg>";
            using var read = new SvgImage(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(svg)));
            using var bitmap = read.RenderToBitmap();

            Assert.AreEqual(255 * (1 - 0.1), bitmap.GetPixel(10, 25).R, 5);
            Assert.AreEqual(255 * (1 - 0.9), bitmap.GetPixel(90, 25).R, 5);
        }

        // ---- SVG drawn by an independent renderer ------------------------------------------------------

        // A browser engine (Edge or Chrome, if one is installed) draws the SVG that we wrote, to be compared with our own bitmap. MuPDF cannot be the oracle here:
        // its SVG renderer applies the opacity of a group to each child and ignores a mask.
        private static string? Browser()
        {
            var candidates = new[]
            {
                Environment.GetEnvironmentVariable("DRIT_SVG_BROWSER"),
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            };
            return candidates.FirstOrDefault(c => !string.IsNullOrEmpty(c) && File.Exists(c));
        }

        // Without a browser the test is inconclusive, or a failure when DRIT_SVG_BROWSER_REQUIRED is "true" (the integration pipeline sets it,
        // so that a machine without a browser does not turn the gate into a silent skip).
        internal static void NoBrowser(string? reason)
        {
            if (string.Equals(Environment.GetEnvironmentVariable("DRIT_SVG_BROWSER_REQUIRED"), "true", StringComparison.OrdinalIgnoreCase))
                Assert.Fail(reason);
            Assert.Inconclusive(reason);
        }

        // Starts the browser on the file and waits for the screenshot (the browser may linger after writing it). Returns whether the image
        // exists. Whatever browser processes this call started are gone when it returns; other instances of the browser are left alone.
        private static bool RunBrowser(string browser, string file, string png, string profile, int waitSeconds, out string output)
        {
            var before = System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(browser)).Select(p => p.Id).ToHashSet();
            var start = new System.Diagnostics.ProcessStartInfo(browser)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList =
                {
                    "--headless=new", "--disable-gpu", "--no-sandbox", "--no-first-run", "--no-default-browser-check", "--disable-extensions",
                    "--disable-crash-reporter", "--disable-breakpad", "--disable-background-networking", "--disable-sync",
                    "--use-angle=swiftshader", "--enable-unsafe-swiftshader", "--disable-gpu-sandbox", "--virtual-time-budget=3000", "--run-all-compositor-stages-before-draw",
                    "--user-data-dir=" + profile,
                    "--hide-scrollbars", "--force-device-scale-factor=1", "--window-size=" + W + "," + H, "--screenshot=" + png, new Uri(file).AbsoluteUri,
                },
            };
            var text = new System.Text.StringBuilder();
            using var process = System.Diagnostics.Process.Start(start)!;
            // Read the output so that a full pipe cannot block the browser, and keep it for the failure message.
            process.OutputDataReceived += (_, e) => { lock (text) text.AppendLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { lock (text) text.AppendLine(e.Data); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            var deadline = DateTime.UtcNow.AddSeconds(waitSeconds);
            bool Written() { try { return File.Exists(png) && new FileInfo(png).Length > 0; } catch (IOException) { return false; } }
            while (DateTime.UtcNow < deadline && !process.HasExited && !Written())
                System.Threading.Thread.Sleep(200);
            var finished = Written();
            if (finished) System.Threading.Thread.Sleep(300);
            try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
            process.WaitForExit(5_000);
            // A browser can start helpers outside its own process tree: remove the ones that did not exist before this start.
            foreach (var other in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(browser)))
            {
                try { if (!before.Contains(other.Id) && !other.HasExited) other.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                other.Dispose();
            }

            lock (text) { var all = text.ToString().Trim(); output = all.Length > 1500 ? all[^1500..] : all; }
            return finished;
        }

        internal static Bitmap? RenderWithBrowser(SvgImage svg, out string? reason)
        {
            reason = null;
            var browser = Browser();
            if (browser == null || !OperatingSystem.IsWindows())
            {
                reason = "no browser (set DRIT_SVG_BROWSER to the path of msedge or chrome)";
                return null;
            }

            var folder = Path.Combine(Path.GetTempPath(), "drit-layer-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var file = Path.Combine(folder, "layer.svg");
                var png = Path.Combine(folder, "layer.png");
                using (var stream = File.Create(file)) svg.Save(stream, ImageFormat.Svg);
                // A private profile folder and no first-run work keep the browser from waiting for a dialog or for a profile that another
                // instance holds; that is what stops it in a service session (a build agent) with no desktop. --no-sandbox is for the same
                // reason (a service account cannot always create the sandbox), and the page is a file that we wrote. Even so a start
                // sometimes hangs on such an agent (the first one in a series works in a second, a later one waits for the Windows user
                // service), so a hung start is killed, with everything it started, and tried again with a new profile.
                const int attempts = 3;
                string? lastOutput = null;
                var finished = false;
                for (var attempt = 1; attempt <= attempts && !finished; attempt++)
                {
                    if (File.Exists(png)) File.Delete(png);
                    finished = RunBrowser(browser, file, png, Path.Combine(folder, "profile" + attempt), 20, out lastOutput);
                }

                if (!finished)
                {
                    reason = "the browser did not finish (" + browser + ", " + attempts + " attempts)" + (string.IsNullOrEmpty(lastOutput) ? "" : ": " + lastOutput);
                    return null;
                }

                if (!File.Exists(png))
                {
                    reason = "the browser wrote no image";
                    return null;
                }

                return new Bitmap(new MemoryStream(File.ReadAllBytes(png)));
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch (IOException) { }
            }
        }

        [DataTestMethod]
        [DataRow("opacity")]
        [DataRow("mask")]
        [TestCategory("BrowserOracle")]
        public void Svg_DrawnByABrowser_MatchesTheBitmap(string kind)
        {
            Action<Graphics> layer = kind == "mask" ? MaskedLayer : HalfOpaqueLayer;
            using var direct = Direct(layer);
            using var svg = Recorded(layer);
            using var browser = RenderWithBrowser(svg, out var reason);
            if (browser == null)
            {
                NoBrowser(reason);
                return;
            }

            AssertSame(direct, browser, 3, 0.001);
        }

        // the clip of a Graphics is in device space: under a transform the SVG must clip outside the transformed group
        private static void ClipUnderTransform(Graphics g)
        {
            using var black = new SolidBrush(Color.Black);
            g.SetClip(new RectangleF(0, 0, 30, 50));
            g.TranslateTransform(20, 0);
            g.FillRectangle(black, 0, 10, 80, 30);
        }

        [TestMethod]
        public void Svg_ClipUnderATransform_IsAGroupAroundTheTransformedGroup()
        {
            using var svg = Recorded(ClipUnderTransform);
            var doc = XDocument.Parse(Svg(svg));
            var path = doc.Descendants().Single(e => e.Name.LocalName == "path" && e.Attribute("fill")?.Value == "rgb(0,0,0)");
            var transformed = path.Parent!;
            var clipped = transformed.Parent!;

            Assert.IsNotNull(transformed.Attribute("transform"));
            Assert.IsNull(transformed.Attribute("clip-path"));
            Assert.IsNotNull(clipped.Attribute("clip-path"));
            Assert.IsNull(clipped.Attribute("transform"));
        }

        [TestMethod]
        [TestCategory("BrowserOracle")]
        public void Svg_ClipUnderATransform_DrawnByABrowser_IsWhereTheBitmapHasIt()
        {
            using var bitmap = new Bitmap(W, H);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.White);
                ClipUnderTransform(g);
            }

            using var svg = new SvgImage(W, H);
            using (var g = svg.CreateGraphics()) ClipUnderTransform(g);
            using var browser = RenderWithBrowser(svg, out var reason);
            if (browser == null)
            {
                NoBrowser(reason);
                return;
            }

            for (var x = 0; x < W; x++)
            {
                Assert.AreEqual(bitmap.GetPixel(x, 25).R < 128, browser.GetPixel(x, 25).R < 128, "column " + x);
            }
        }

        // ---- EMF -------------------------------------------------------------------------------------

        // the number of records of a type in an EMF (record: type, size, ...)
        private static int CountRecords(byte[] emf, uint type)
        {
            var count = 0;
            var offset = 0;
            while (offset + 8 <= emf.Length)
            {
                var recordType = BitConverter.ToUInt32(emf, offset);
                var size = (int)BitConverter.ToUInt32(emf, offset + 4);
                if (size < 8 || offset + size > emf.Length) break;
                if (recordType == type) count++;
                offset += size;
            }

            return count;
        }

        private const uint StretchDIBits = 81;
        private const uint AlphaBlend = 114; // what a rasterized layer is: the one image of a layer, with its alpha

        private static byte[] Emf(SvgImage svg)
        {
            using var stream = new MemoryStream();
            svg.Save(stream, ImageFormat.Emf);
            return stream.ToArray();
        }

        [TestMethod]
        public void Emf_MaskedLayer_IsExactlyOneImage()
        {
            using var svg = Recorded(MaskedLayer);

            Assert.AreEqual(1, CountRecords(Emf(svg), AlphaBlend));
        }

        [TestMethod]
        public void Emf_LayerWithOpacity_IsExactlyOneImage()
        {
            using var svg = Recorded(HalfOpaqueLayer);

            Assert.AreEqual(1, CountRecords(Emf(svg), AlphaBlend));
        }

        [TestMethod]
        public void Emf_LayerThatChangesNothing_StaysVector()
        {
            using var svg = Recorded(g =>
            {
                using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
                g.BeginLayer(new LayerOptions());
                g.FillRectangle(red, 10, 10, 40, 30);
                g.EndLayer();
            });

            var emf = Emf(svg);
            Assert.AreEqual(0, CountRecords(emf, AlphaBlend));
            Assert.AreEqual(0, CountRecords(emf, StretchDIBits));
        }

        [TestMethod]
        public void Emf_NestedLayers_AreOneImage()
        {
            using var svg = Recorded(g =>
            {
                using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(red, 10, 10, 40, 30);
                g.EndLayer();
                g.FillRectangle(red, 30, 15, 40, 30);
                g.EndLayer();
            });

            Assert.AreEqual(1, CountRecords(Emf(svg), AlphaBlend));
        }

        [TestMethod]
        public void Emf_TwoLayers_AreTwoImages_AndTheContentAroundThemIsVector()
        {
            using var svg = Recorded(g =>
            {
                HalfOpaqueLayer(g);
                MaskedLayer(g);
            });

            Assert.AreEqual(2, CountRecords(Emf(svg), AlphaBlend));
        }

        [TestMethod]
        public void Emf_PlayedBack_ShowsTheLayerAsItIsInTheBitmap()
        {
            using var direct = Direct(HalfOpaqueLayer);
            using var svg = Recorded(HalfOpaqueLayer);
            using var emf = new DRIT.Drawing.Imaging.Metafile(new MemoryStream(Emf(svg)));
            using var played = emf.RenderToBitmap(W, H);

            // inside the layer: both rectangles at half opacity, the overlap as grey as the rest; around it the grey page
            Assert.AreEqual(direct.GetPixel(20, 20).R, played.GetPixel(20, 20).R, 6);
            Assert.AreEqual(direct.GetPixel(40, 25).R, played.GetPixel(40, 25).R, 6);
            Assert.AreEqual(direct.GetPixel(60, 40).R, played.GetPixel(60, 40).R, 6);
            Assert.AreEqual(direct.GetPixel(20, 20).G, played.GetPixel(20, 20).G, 6);
            Assert.AreEqual(direct.GetPixel(5, 5).R, played.GetPixel(5, 5).R, 3);
            Assert.AreEqual(direct.GetPixel(85, 44).B, played.GetPixel(85, 44).B, 3);
        }

        [TestMethod]
        public void Emf_ALayerUnderAClip_IsClippedWhenPlayedBack()
        {
            void Layer(Graphics g)
            {
                using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
                g.SetClip(new RectangleF(0, 0, 30, 50));
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(red, 10, 10, 60, 30);
                g.EndLayer();
                g.ResetClip();
            }

            using var svg = Recorded(Layer);
            using var emf = new DRIT.Drawing.Imaging.Metafile(new MemoryStream(Emf(svg)));
            using var played = emf.RenderToBitmap(W, H);

            Assert.AreNotEqual(230, played.GetPixel(20, 20).G, "the layer is there inside the clip");
            Assert.AreEqual(230, played.GetPixel(50, 20).G, 3, "and cut off beyond it");
        }

        private static int AlphaBlendBytes(byte[] emf)
        {
            var offset = 0;
            while (offset + 8 <= emf.Length)
            {
                var type = BitConverter.ToUInt32(emf, offset);
                var size = (int)BitConverter.ToUInt32(emf, offset + 4);
                if (size < 8 || offset + size > emf.Length) break;
                if (type == AlphaBlend) return size;
                offset += size;
            }

            return 0;
        }

        [TestMethod]
        public void Emf_LayerRasterizeDpi_SetsTheResolutionOfTheImage()
        {
            using var low = Recorded(HalfOpaqueLayer);
            using var high = Recorded(HalfOpaqueLayer);
            low.LayerRasterizeDpi = 96f;
            high.LayerRasterizeDpi = 192f;

            var small = AlphaBlendBytes(Emf(low));
            var large = AlphaBlendBytes(Emf(high));

            Assert.IsTrue(small > 0 && large > 0);
            Assert.AreEqual(4.0, (large - 200.0) / (small - 200.0), 0.2, "twice the resolution is four times the pixels");
            using var clone = (SvgImage)high.Clone();
            Assert.AreEqual(192f, clone.LayerRasterizeDpi);
        }

        [TestMethod]
        public void Emf_LayerWithABoundsHint_OnlyRasterizesTheBounds()
        {
            using var svg = Recorded(g =>
            {
                using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
                g.BeginLayer(new LayerOptions { Opacity = 0.5f, Bounds = new RectangleF(10, 10, 20, 20) });
                g.FillRectangle(red, 0, 0, 100, 50);
                g.EndLayer();
            });
            using var emf = new DRIT.Drawing.Imaging.Metafile(new MemoryStream(Emf(svg)));
            using var played = emf.RenderToBitmap(W, H);

            Assert.AreNotEqual(230, played.GetPixel(20, 20).G);
            Assert.AreEqual(230, played.GetPixel(70, 30).G, 3);
        }
    }
}
