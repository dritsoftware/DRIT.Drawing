namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// How colours that a device cannot reproduce, and the white and black of the medium, are treated when a colour is converted between two profiles (the
    /// intents of the ICC specification). WPF: <c>ColorConvertedBitmap</c> has no intent; Windows Color System uses the same four.
    /// </summary>
    /// <remarks>
    /// An RGB matrix/TRC profile or a gray profile has one rendering: the intents differ only for a profile built on lookup tables, which can hold a separate
    /// table for each intent, and for <see cref="AbsoluteColorimetric"/>, which keeps the white of the source medium.
    /// </remarks>
    public enum RenderingIntent
    {
        /// <summary>The photographic intent: the table the profile provides for it, which compresses the whole gamut to keep the relations between colours.</summary>
        Perceptual = 0,

        /// <summary>The white of the source maps to the white of sRGB and colours inside the gamut are kept (the default).</summary>
        RelativeColorimetric = 1,

        /// <summary>The intent for business graphics: saturated colours stay saturated.</summary>
        Saturation = 2,

        /// <summary>Colours are kept as measured, so the tint of the source paper stays: the white of the source medium does not become the white of sRGB.</summary>
        AbsoluteColorimetric = 3,
    }
}
