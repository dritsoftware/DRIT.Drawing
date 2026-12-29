namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// The pages of a multi-page image file (TIFF), decoded one at a time when <see cref="Bitmap.SelectActiveFrame"/>
    /// selects one in <see cref="FrameDimension.Page"/>.
    /// </summary>
    internal interface IPagedImageSource
    {
        int PageCount { get; }

        Bitmap DecodePage(int index);
    }
}
