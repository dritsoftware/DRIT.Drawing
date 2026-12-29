namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Specifies the data type of an <see cref="EncoderParameter"/>.
    /// </summary>
    public enum EncoderParameterValueType
    {
        /// <summary>An 8-bit unsigned integer.</summary>
        ValueTypeByte = 1,

        /// <summary>A null-terminated ASCII string.</summary>
        ValueTypeAscii = 2,

        /// <summary>A 16-bit unsigned integer.</summary>
        ValueTypeShort = 3,

        /// <summary>A 32-bit unsigned integer.</summary>
        ValueTypeLong = 4,

        /// <summary>Two longs: a numerator and a denominator.</summary>
        ValueTypeRational = 5,

        /// <summary>Two longs: the low and the high end of a range.</summary>
        ValueTypeLongRange = 6,

        /// <summary>An 8-bit byte that can have any value.</summary>
        ValueTypeUndefined = 7,

        /// <summary>Four longs: two rationals that give the low and the high end of a range.</summary>
        ValueTypeRationalRange = 8,

        /// <summary>A pointer to a block of custom metadata.</summary>
        ValueTypePointer = 9,
    }
}
