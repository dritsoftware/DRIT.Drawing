namespace DRIT.Drawing.Drawing2D
{
    /// <summary>Specifies the overall quality when rendering GDI+ objects.</summary>
    public enum QualityMode
    {
        /// <summary>An invalid quality mode.</summary>
        Invalid = -1,

        /// <summary>The default quality mode.</summary>
        Default = 0,

        /// <summary>Low quality, high speed.</summary>
        Low = 1,

        /// <summary>High quality, low speed.</summary>
        High = 2,
    }
}
