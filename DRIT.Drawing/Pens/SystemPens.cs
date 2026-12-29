using System;
using System.Collections.Generic;
using DRIT.Drawing.Colors;

namespace DRIT.Drawing.Pens
{
    /// <summary>
    /// Each property of the <see cref="Colors.SystemColors"/> class as a pen (Pens).
    /// </summary>
    /// <remarks>
    /// The objects are created once and shared; do not dispose them. Their colors are the fixed defaults of
    /// <see cref="Colors.SystemColors"/>, not the colors of the current Windows theme.
    /// </remarks>
    public static class SystemPens
    {
        private static readonly Dictionary<KnownColor, Pen> s_cache = new Dictionary<KnownColor, Pen>();

        private static Pen Get(KnownColor color)
        {
            lock (s_cache)
            {
                if (!s_cache.TryGetValue(color, out Pen? value))
                {
                    value = new Pen(Color.FromKnownColor(color), 1f).AsReadOnly();
                    s_cache[color] = value;
                }
                return value;
            }
        }

        /// <summary>
        /// Gets the pen of a system color.
        /// </summary>
        /// <param name="c">A color that <see cref="Color.IsSystemColor"/> is true for.</param>
        /// <returns>The shared pen of the color.</returns>
        /// <exception cref="ArgumentException"><paramref name="c"/> is not a system color.</exception>
        public static Pen FromSystemColor(Color c)
        {
            if (!c.IsSystemColor)
                throw new ArgumentException("The color " + c.Name + " is not a system color.", nameof(c));
            return Get(c.ToKnownColor());
        }

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.ActiveBorder"/>.</summary>
        public static Pen ActiveBorder => Get(KnownColor.ActiveBorder);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.ActiveCaption"/>.</summary>
        public static Pen ActiveCaption => Get(KnownColor.ActiveCaption);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.ActiveCaptionText"/>.</summary>
        public static Pen ActiveCaptionText => Get(KnownColor.ActiveCaptionText);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.AppWorkspace"/>.</summary>
        public static Pen AppWorkspace => Get(KnownColor.AppWorkspace);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.ButtonFace"/>.</summary>
        public static Pen ButtonFace => Get(KnownColor.ButtonFace);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.ButtonHighlight"/>.</summary>
        public static Pen ButtonHighlight => Get(KnownColor.ButtonHighlight);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.ButtonShadow"/>.</summary>
        public static Pen ButtonShadow => Get(KnownColor.ButtonShadow);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.Control"/>.</summary>
        public static Pen Control => Get(KnownColor.Control);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.ControlDark"/>.</summary>
        public static Pen ControlDark => Get(KnownColor.ControlDark);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.ControlDarkDark"/>.</summary>
        public static Pen ControlDarkDark => Get(KnownColor.ControlDarkDark);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.ControlLight"/>.</summary>
        public static Pen ControlLight => Get(KnownColor.ControlLight);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.ControlLightLight"/>.</summary>
        public static Pen ControlLightLight => Get(KnownColor.ControlLightLight);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.ControlText"/>.</summary>
        public static Pen ControlText => Get(KnownColor.ControlText);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.Desktop"/>.</summary>
        public static Pen Desktop => Get(KnownColor.Desktop);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.GradientActiveCaption"/>.</summary>
        public static Pen GradientActiveCaption => Get(KnownColor.GradientActiveCaption);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.GradientInactiveCaption"/>.</summary>
        public static Pen GradientInactiveCaption => Get(KnownColor.GradientInactiveCaption);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.GrayText"/>.</summary>
        public static Pen GrayText => Get(KnownColor.GrayText);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.Highlight"/>.</summary>
        public static Pen Highlight => Get(KnownColor.Highlight);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.HighlightText"/>.</summary>
        public static Pen HighlightText => Get(KnownColor.HighlightText);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.HotTrack"/>.</summary>
        public static Pen HotTrack => Get(KnownColor.HotTrack);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.InactiveBorder"/>.</summary>
        public static Pen InactiveBorder => Get(KnownColor.InactiveBorder);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.InactiveCaption"/>.</summary>
        public static Pen InactiveCaption => Get(KnownColor.InactiveCaption);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.InactiveCaptionText"/>.</summary>
        public static Pen InactiveCaptionText => Get(KnownColor.InactiveCaptionText);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.Info"/>.</summary>
        public static Pen Info => Get(KnownColor.Info);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.InfoText"/>.</summary>
        public static Pen InfoText => Get(KnownColor.InfoText);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.Menu"/>.</summary>
        public static Pen Menu => Get(KnownColor.Menu);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.MenuBar"/>.</summary>
        public static Pen MenuBar => Get(KnownColor.MenuBar);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.MenuHighlight"/>.</summary>
        public static Pen MenuHighlight => Get(KnownColor.MenuHighlight);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.MenuText"/>.</summary>
        public static Pen MenuText => Get(KnownColor.MenuText);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.ScrollBar"/>.</summary>
        public static Pen ScrollBar => Get(KnownColor.ScrollBar);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.Window"/>.</summary>
        public static Pen Window => Get(KnownColor.Window);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.WindowFrame"/>.</summary>
        public static Pen WindowFrame => Get(KnownColor.WindowFrame);

        /// <summary>Gets the pen of <see cref="Colors.SystemColors.WindowText"/>.</summary>
        public static Pen WindowText => Get(KnownColor.WindowText);
    }
}
