using System;
using System.Collections.Generic;
using DRIT.Drawing.Colors;

namespace DRIT.Drawing.Brushes
{
    /// <summary>
    /// Each property of the <see cref="Colors.SystemColors"/> class as a brush (Brushes).
    /// </summary>
    /// <remarks>
    /// The objects are created once and shared; do not dispose them. Their colors are the fixed defaults of
    /// <see cref="Colors.SystemColors"/>, not the colors of the current Windows theme.
    /// </remarks>
    public static class SystemBrushes
    {
        private static readonly Dictionary<KnownColor, Brush> s_cache = new Dictionary<KnownColor, Brush>();

        private static Brush Get(KnownColor color)
        {
            lock (s_cache)
            {
                if (!s_cache.TryGetValue(color, out Brush? value))
                {
                    value = new SolidBrush(Color.FromKnownColor(color)).AsReadOnly();
                    s_cache[color] = value;
                }
                return value;
            }
        }

        /// <summary>
        /// Gets the brush of a system color.
        /// </summary>
        /// <param name="c">A color that <see cref="Color.IsSystemColor"/> is true for.</param>
        /// <returns>The shared brush of the color.</returns>
        /// <exception cref="ArgumentException"><paramref name="c"/> is not a system color.</exception>
        public static Brush FromSystemColor(Color c)
        {
            if (!c.IsSystemColor)
                throw new ArgumentException("The color " + c.Name + " is not a system color.", nameof(c));
            return Get(c.ToKnownColor());
        }

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.ActiveBorder"/>.</summary>
        public static Brush ActiveBorder => Get(KnownColor.ActiveBorder);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.ActiveCaption"/>.</summary>
        public static Brush ActiveCaption => Get(KnownColor.ActiveCaption);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.ActiveCaptionText"/>.</summary>
        public static Brush ActiveCaptionText => Get(KnownColor.ActiveCaptionText);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.AppWorkspace"/>.</summary>
        public static Brush AppWorkspace => Get(KnownColor.AppWorkspace);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.ButtonFace"/>.</summary>
        public static Brush ButtonFace => Get(KnownColor.ButtonFace);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.ButtonHighlight"/>.</summary>
        public static Brush ButtonHighlight => Get(KnownColor.ButtonHighlight);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.ButtonShadow"/>.</summary>
        public static Brush ButtonShadow => Get(KnownColor.ButtonShadow);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.Control"/>.</summary>
        public static Brush Control => Get(KnownColor.Control);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.ControlDark"/>.</summary>
        public static Brush ControlDark => Get(KnownColor.ControlDark);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.ControlDarkDark"/>.</summary>
        public static Brush ControlDarkDark => Get(KnownColor.ControlDarkDark);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.ControlLight"/>.</summary>
        public static Brush ControlLight => Get(KnownColor.ControlLight);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.ControlLightLight"/>.</summary>
        public static Brush ControlLightLight => Get(KnownColor.ControlLightLight);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.ControlText"/>.</summary>
        public static Brush ControlText => Get(KnownColor.ControlText);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.Desktop"/>.</summary>
        public static Brush Desktop => Get(KnownColor.Desktop);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.GradientActiveCaption"/>.</summary>
        public static Brush GradientActiveCaption => Get(KnownColor.GradientActiveCaption);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.GradientInactiveCaption"/>.</summary>
        public static Brush GradientInactiveCaption => Get(KnownColor.GradientInactiveCaption);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.GrayText"/>.</summary>
        public static Brush GrayText => Get(KnownColor.GrayText);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.Highlight"/>.</summary>
        public static Brush Highlight => Get(KnownColor.Highlight);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.HighlightText"/>.</summary>
        public static Brush HighlightText => Get(KnownColor.HighlightText);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.HotTrack"/>.</summary>
        public static Brush HotTrack => Get(KnownColor.HotTrack);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.InactiveBorder"/>.</summary>
        public static Brush InactiveBorder => Get(KnownColor.InactiveBorder);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.InactiveCaption"/>.</summary>
        public static Brush InactiveCaption => Get(KnownColor.InactiveCaption);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.InactiveCaptionText"/>.</summary>
        public static Brush InactiveCaptionText => Get(KnownColor.InactiveCaptionText);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.Info"/>.</summary>
        public static Brush Info => Get(KnownColor.Info);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.InfoText"/>.</summary>
        public static Brush InfoText => Get(KnownColor.InfoText);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.Menu"/>.</summary>
        public static Brush Menu => Get(KnownColor.Menu);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.MenuBar"/>.</summary>
        public static Brush MenuBar => Get(KnownColor.MenuBar);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.MenuHighlight"/>.</summary>
        public static Brush MenuHighlight => Get(KnownColor.MenuHighlight);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.MenuText"/>.</summary>
        public static Brush MenuText => Get(KnownColor.MenuText);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.ScrollBar"/>.</summary>
        public static Brush ScrollBar => Get(KnownColor.ScrollBar);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.Window"/>.</summary>
        public static Brush Window => Get(KnownColor.Window);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.WindowFrame"/>.</summary>
        public static Brush WindowFrame => Get(KnownColor.WindowFrame);

        /// <summary>Gets the brush of <see cref="Colors.SystemColors.WindowText"/>.</summary>
        public static Brush WindowText => Get(KnownColor.WindowText);
    }
}
