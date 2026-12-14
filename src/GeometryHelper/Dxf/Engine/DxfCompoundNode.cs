using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// One entry of a compound file's directory read whole: a storage with the entries under it, or a stream with its bytes.
    /// <see cref="DxfCompoundFile.ReadTree"/> gives the root, and <see cref="DxfCompoundFileWriter.Write(DxfCompoundNode)"/>
    /// writes a tree back, every storage and stream of it with the name, class, state bits and times it was read with, so that
    /// an object's data can be changed in one stream and the rest left as it was.
    /// </summary>
    internal sealed class DxfCompoundNode
    {
        /// <summary>The name, at most 31 letters.</summary>
        internal string Name { get; set; }

        /// <summary>Whether it is a storage (the root among them); false for a stream.</summary>
        internal bool IsStorage { get; set; }

        /// <summary>The class (CLSID) of a storage, or of a stream as the entry holds it.</summary>
        internal Guid ClassId { get; set; }

        /// <summary>The state bits of the entry (MS-CFB 2.6.1), as it holds them.</summary>
        internal uint StateBits { get; set; }

        /// <summary>The creation time of the entry, 64 bits as it holds them.</summary>
        internal ulong Created { get; set; }

        /// <summary>The modified time of the entry, 64 bits as it holds them.</summary>
        internal ulong Modified { get; set; }

        /// <summary>The bytes of a stream; empty for a storage.</summary>
        internal byte[] Data { get; set; } = new byte[0];

        /// <summary>The entries under a storage; empty for a stream.</summary>
        internal List<DxfCompoundNode> Children { get; } = new List<DxfCompoundNode>();
    }
}
