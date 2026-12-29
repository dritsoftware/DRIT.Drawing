using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Contains attributes and dimensions of a metafile.
    /// </summary>
    /// <remarks>
    /// The members have the shape System.Drawing uses (<c>IsWmf()</c> and the other tests are methods). System.Drawing's
    /// <c>Type</c>, <c>EmfPlusHeaderSize</c>, <c>LogicalDpiX</c>, <c>LogicalDpiY</c> and <c>WmfHeader</c> are not provided:
    /// <see cref="Type"/> is an <see cref="EmfType"/>, and the other four are union fields that System.Drawing fills with
    /// meaningless numbers for most files.
    /// </remarks>
    public sealed class MetafileHeader
    {
        private readonly bool _isWmf;
        private readonly bool _isWmfPlaceable;
        private readonly bool _isEmf;
        private readonly bool _isEmfPlus;
        private readonly bool _isDisplay;

        /// <summary>
        /// Gets the bounding rectangle of the metafile.
        /// </summary>
        public Rectangle Bounds { get; }

        /// <summary>
        /// Gets the horizontal DPI of the metafile.
        /// </summary>
        public float DpiX { get; }

        /// <summary>
        /// Gets the vertical DPI of the metafile.
        /// </summary>
        public float DpiY { get; }

        /// <summary>
        /// Gets the frame unit of the metafile.
        /// </summary>
        public MetafileFrameUnit FrameUnit { get; }

        /// <summary>
        /// Gets the type of the metafile.
        /// </summary>
        public EmfType Type { get; }

        /// <summary>
        /// Gets the size of the metafile in bytes.
        /// </summary>
        public int MetafileSize { get; }

        /// <summary>
        /// Gets the version number of the header format: 0x10000 for enhanced metafiles and 0x300 for Windows metafiles.
        /// </summary>
        public int Version { get; }

        /// <summary>Gets a value indicating whether the metafile is a Windows metafile, placeable or not.</summary>
        public bool IsWmf() => _isWmf;

        /// <summary>Gets a value indicating whether the metafile is a placeable Windows metafile (it has a placeable header).</summary>
        public bool IsWmfPlaceable() => _isWmfPlaceable;

        /// <summary>Gets a value indicating whether the metafile is an enhanced metafile without EMF+ records.</summary>
        public bool IsEmf() => _isEmf;

        /// <summary>Gets a value indicating whether the metafile has EMF+ records, with or without EMF records beside them.</summary>
        public bool IsEmfPlus() => _isEmfPlus;

        /// <summary>Gets a value indicating whether the metafile has EMF+ and EMF records of the same drawing.</summary>
        public bool IsEmfPlusDual() => _isEmfPlus && Type == EmfType.EmfPlusDual;

        /// <summary>Gets a value indicating whether the metafile has only EMF+ records.</summary>
        public bool IsEmfPlusOnly() => _isEmfPlus && Type == EmfType.EmfPlusOnly;

        /// <summary>Gets a value indicating whether the metafile is an enhanced metafile with or without EMF+ records.</summary>
        public bool IsEmfOrEmfPlus() => _isEmf || _isEmfPlus;

        /// <summary>Gets a value indicating whether the metafile was recorded for a video display.</summary>
        public bool IsDisplay() => _isDisplay;

        internal MetafileHeader(
            Rectangle bounds,
            float dpiX,
            float dpiY,
            MetafileFrameUnit frameUnit,
            EmfType type,
            bool isWmf,
            bool isEmf,
            bool isEmfPlus,
            bool isWmfPlaceable = false,
            bool isDisplay = false,
            int metafileSize = 0,
            int version = 0)
        {
            Bounds = bounds;
            DpiX = dpiX;
            DpiY = dpiY;
            FrameUnit = frameUnit;
            Type = type;
            _isWmf = isWmf;
            _isEmf = isEmf;
            _isEmfPlus = isEmfPlus;
            _isWmfPlaceable = isWmfPlaceable;
            _isDisplay = isDisplay;
            MetafileSize = metafileSize;
            Version = version;
        }
    }
}
