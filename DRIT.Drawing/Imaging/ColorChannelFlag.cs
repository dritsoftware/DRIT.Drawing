namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Specifies the CMYK channel that <see cref="Drawing2D.ImageAttributes.SetOutputChannel(ColorChannelFlag)"/> outputs.
    /// </summary>
    public enum ColorChannelFlag
    {
        /// <summary>The cyan colour channel.</summary>
        ColorChannelC = 0,

        /// <summary>The magenta colour channel.</summary>
        ColorChannelM = 1,

        /// <summary>The yellow colour channel.</summary>
        ColorChannelY = 2,

        /// <summary>The black colour channel.</summary>
        ColorChannelK = 3,

        /// <summary>The number of channels; not a valid output channel.</summary>
        ColorChannelLast = 4,
    }
}
