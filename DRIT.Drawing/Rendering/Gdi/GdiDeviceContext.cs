using System;
using System.Collections.Generic;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Rendering.Gdi
{
    /// <summary>
    /// The state of a GDI device context that a metafile changes: mapping (map mode, window, viewport, world transform), the selected objects, the text and
    /// drawing attributes. <see cref="Clone"/> is what SAVEDC keeps.
    /// </summary>
    internal sealed class GdiDeviceContext
    {
        public const int MM_TEXT = 1, MM_LOMETRIC = 2, MM_HIMETRIC = 3, MM_LOENGLISH = 4, MM_HIENGLISH = 5, MM_TWIPS = 6, MM_ISOTROPIC = 7, MM_ANISOTROPIC = 8;

        public int MapMode = MM_TEXT;
        public double WindowOrgX, WindowOrgY, WindowExtX = 1, WindowExtY = 1;
        public double ViewportOrgX, ViewportOrgY, ViewportExtX = 1, ViewportExtY = 1;
        /// <summary>Set when the metafile states an extent: a WMF without one is shown over its whole frame.</summary>
        public bool ExtentSet;
        public Affine World = Affine.Identity;

        public int BackgroundMode = 2; // OPAQUE
        public Color BackgroundColor = Color.White;
        public Color TextColor = Color.Black;
        public int TextAlign;
        public double TextCharExtra;
        public int PolyFillMode = 1; // ALTERNATE
        public int Rop2 = 13; // R2_COPYPEN
        public int StretchMode = 1;
        public PointF CurrentPoint;
        public PointF BrushOrigin;

        public GdiPen Pen = new GdiPen { Color = Color.Black, Width = 0 };
        public GdiBrush Brush = new GdiBrush { Color = Color.White };
        public GdiFont Font = new GdiFont();

        public GdiDeviceContext Clone()
        {
            var c = (GdiDeviceContext)MemberwiseClone();
            return c;
        }

        /// <summary>
        /// The map from the logical units of the metafile to output pixels: world transform, then the page transform of the map mode, then the map from the
        /// device to the output.
        /// </summary>
        /// <param name="deviceToOutput">Device units of the reference device to pixels of the output.</param>
        /// <param name="devicePerMmX">Device units per millimetre, for the fixed map modes.</param>
        /// <param name="devicePerMmY">Device units per millimetre.</param>
        /// <param name="windowViewportOnly">True for a metafile whose map modes are all read as window and viewport (a WMF).</param>
        public Affine LogicalToOutput(Affine deviceToOutput, double devicePerMmX, double devicePerMmY, bool windowViewportOnly)
            => Affine.Then(Affine.Then(World, PageToDevice(devicePerMmX, devicePerMmY, windowViewportOnly)), deviceToOutput);

        public Affine PageToDevice(double devicePerMmX, double devicePerMmY, bool windowViewportOnly)
        {
            double sx, sy;
            int mode = MapMode;
            if (!windowViewportOnly && mode >= MM_LOMETRIC && mode <= MM_TWIPS)
            {
                double mm = mode switch
                {
                    MM_LOMETRIC => 0.1,
                    MM_HIMETRIC => 0.01,
                    MM_LOENGLISH => 0.254,
                    MM_HIENGLISH => 0.0254,
                    _ => 25.4 / 1440.0,
                };
                sx = devicePerMmX * mm;
                sy = -devicePerMmY * mm;
            }
            else if (!windowViewportOnly && mode == MM_TEXT)
            {
                sx = 1; sy = 1;
            }
            else
            {
                sx = SafeRatio(ViewportExtX, WindowExtX);
                sy = SafeRatio(ViewportExtY, WindowExtY);
                if (mode == MM_ISOTROPIC)
                {
                    // the system makes the two axes equal: the smaller scale wins, the signs stay
                    double s = Math.Min(Math.Abs(sx), Math.Abs(sy));
                    sx = Math.Sign(sx == 0 ? 1 : sx) * s;
                    sy = Math.Sign(sy == 0 ? 1 : sy) * s;
                }
            }

            // device = (logical - window origin) * scale + viewport origin
            return new Affine(sx, 0, 0, sy, ViewportOrgX - WindowOrgX * sx, ViewportOrgY - WindowOrgY * sy);
        }

        private static double SafeRatio(double a, double b) => Math.Abs(b) < 1e-12 ? 1 : a / b;
    }
}
