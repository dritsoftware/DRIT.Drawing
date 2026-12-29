namespace DRIT.Drawing.Metafile.Wmf.Records.StateRecordTypes
{
    using DRIT.Drawing.Metafile.Wmf.Enumerations;

    /// <summary>Maps the entries of the current logical palette to the system palette (MS-WMF 2.3.5.8). It has no parameters.</summary>
    internal class META_REALIZEPALETTE : Record
    {
        public META_REALIZEPALETTE()
        {
            Header.RecordFunction = RecordType.META_REALIZEPALETTE;
        }
    }
}
