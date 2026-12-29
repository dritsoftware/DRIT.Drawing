using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Drawing2D
{
    /// <summary>Helpers for opacity masks of layers.</summary>
    internal static class LayerMasks
    {
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LayerOptions, Brush> Cache = new System.Runtime.CompilerServices.ConditionalWeakTable<LayerOptions, Brush>();

        /// <summary>The alpha-only brush of the mask of <paramref name="options"/>, made once per options object (null when it has no mask).</summary>
        internal static Brush? AlphaOnlyOf(LayerOptions options)
        {
            if (options.OpacityMask == null)
            {
                return null;
            }

            lock (Cache)
            {
                if (!Cache.TryGetValue(options, out var brush))
                {
                    brush = AlphaOnly(options.OpacityMask);
                    Cache.Add(options, brush);
                }

                return brush;
            }
        }

        /// <summary>
        /// A copy of <paramref name="brush"/> in which every colour is white and the alpha is kept. An opacity mask uses only the alpha of its brush; written out as
        /// white-with-alpha it means the same to a consumer that uses the alpha (the mask is the brush's alpha) and to one that uses the luminance (white is 1, times
        /// the alpha), which is what SVG's <c>mask</c> does by default.
        /// </summary>
        internal static Brush AlphaOnly(Brush brush)
        {
            switch (brush)
            {
                case SolidBrush solid:
                    return new SolidBrush(White(solid.Color));

                case LinearGradientBrush linear:
                {
                    var copy = (LinearGradientBrush)linear.Clone();
                    var colors = linear.LinearColors;
                    copy.LinearColors = new[] { White(colors[0]), White(colors[1]) };
                    var blend = linear.InterpolationColors;
                    if (blend != null && blend.Colors.Length >= 2)
                    {
                        copy.SetInterpolationColorsCore(new ColorBlend { Colors = Whiten(blend.Colors), Positions = (float[])blend.Positions.Clone() });
                    }

                    return copy;
                }

                case PathGradientBrush radial:
                {
                    var copy = (PathGradientBrush)radial.Clone();
                    copy.CenterColor = White(radial.CenterColor);
                    copy.SurroundColors = Whiten(radial.SurroundColors);
                    if (radial.InterpolationColors is { } blend && blend.Colors.Length >= 2)
                    {
                        copy.SetInterpolationColorsCore(new ColorBlend { Colors = Whiten(blend.Colors), Positions = (float[])blend.Positions.Clone() });
                    }

                    return copy;
                }

                case RadialGradientBrush ellipse:
                {
                    var copy = (RadialGradientBrush)ellipse.Clone();
                    var stops = ellipse.InterpolationColors;
                    copy.InterpolationColors = new ColorBlend(stops.Colors.Length) { Colors = Whiten(stops.Colors), Positions = stops.Positions };
                    return copy;
                }

                case HatchBrush hatch:
                    return new HatchBrush(hatch.HatchStyle, White(hatch.ForegroundColor), White(hatch.BackgroundColor));

                case TextureBrush texture when texture.Image is Bitmap source:
                {
                    var white = new Bitmap(source.Width, source.Height);
                    var rect = new Rectangle(0, 0, source.Width, source.Height);
                    var from = source.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    var to = white.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        var row = new byte[source.Width * 4];
                        for (var y = 0; y < source.Height; y++)
                        {
                            System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(from.Scan0, y * from.Stride), row, 0, row.Length);
                            for (var x = 0; x < source.Width; x++)
                            {
                                row[x * 4] = row[x * 4 + 1] = row[x * 4 + 2] = 255;
                            }

                            System.Runtime.InteropServices.Marshal.Copy(row, 0, IntPtr.Add(to.Scan0, y * to.Stride), row.Length);
                        }
                    }
                    finally
                    {
                        source.UnlockBits(from);
                        white.UnlockBits(to);
                    }

                    var copy = new TextureBrush(white, texture.WrapMode);
                    copy.Transform = texture.Transform.Clone();
                    return copy;
                }

                default:
                    return brush.Clone();
            }
        }

        private static Color White(Color color) => Color.FromArgb(color.A, 255, 255, 255);

        private static Color[] Whiten(Color[] colors)
        {
            var result = new Color[colors.Length];
            for (var i = 0; i < colors.Length; i++)
            {
                result[i] = White(colors[i]);
            }

            return result;
        }
    }
}
