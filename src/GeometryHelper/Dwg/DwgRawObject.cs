using System.Collections.Generic;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// An object of a class the reader does not decode, kept as the file holds it so that a DWG saved of the drawing holds
    /// it again: what every object carries (handle, owner, reactors, extension dictionary) as values, and its extended
    /// data and the data of its class as the bits of the file. The handles keep their numbers from reading to writing, so
    /// the handles inside the bits still name the same objects. Such an object is no part of the DXF of the drawing.
    /// </summary>
    internal sealed class DwgRawObject
    {
        /// <summary>The DXF name of its class, such as <c>VLO-VL_U</c>, what <c>vlax-ldata-put</c> writes.</summary>
        public string Name;

        /// <summary>The version of the file it was read from, as a number: 1032 for AC1032.</summary>
        public int Version;

        /// <summary>The handle.</summary>
        public ulong Handle;

        /// <summary>The handle of the owner.</summary>
        public ulong Owner;

        /// <summary>The handles of the persistent reactors; null for none.</summary>
        public List<ulong> Reactors;

        /// <summary>The handle of the extension dictionary; 0 for none.</summary>
        public ulong XDictionary;

        /// <summary>The extended data: for each application the handle of its APPID and its bytes; null for none.</summary>
        public List<KeyValuePair<ulong, byte[]>> ExtendedData;

        /// <summary>The object as the file holds it, from its first byte to its last.</summary>
        public byte[] Bytes;

        /// <summary>Where in <see cref="Bytes"/> the data of the class are, in bits: their first and how many.</summary>
        public int DataAt,
            DataBits;

        /// <summary>Where its texts are (from R2007), in bits.</summary>
        public int StringsAt,
            StringBits;

        /// <summary>Where the handles of the class are, past those every object carries, in bits.</summary>
        public int HandlesAt,
            HandleBits;

        /// <summary>
        /// Whether a file of <paramref name="version"/> holds the same bits. Its own version does, and AC1027 and AC1032 (R2013
        /// and R2018) between themselves. R2010 lays several classes out otherwise (ACDBPERSSUBENTMANAGER has 54 bits where
        /// R2013 has 28); the records of <c>vlax-ldata-put</c> are the same in R2010, R2013 and R2018, and cross among them.
        /// </summary>
        public bool IsWrittenIn(int version) =>
            version == Version
            || (version >= 1027 && Version >= 1027)
            || (Name == "VLO-VL_U" && version >= 1024 && Version >= 1024);
    }
}
