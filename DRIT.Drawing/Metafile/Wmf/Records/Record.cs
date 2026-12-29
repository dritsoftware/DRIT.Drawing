using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DRIT.Drawing.Metafile.Wmf.Records
{
    internal class Record
    {
                public RecordHeader Header;

        public virtual void Read(BinaryReader reader)
        {
        }

        public virtual void Write(BinaryWriter writer)
        {
        }

        /// <summary>
        /// Where the parameters of this record end in the stream (call before reading any of them, with the reader at the first parameter). A record can have fewer parameters than the
        /// specification lists (a reserved word that a writer left out) or more (a trailing array), so a record class asks instead of assuming.
        /// </summary>
        protected long ParametersEnd(BinaryReader reader) => reader.BaseStream.Position + (long)Header.RecordSize * 2 - 6;
    }
}
