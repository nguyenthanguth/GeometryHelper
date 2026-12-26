namespace GeometryHelper.Dxf
{
    /// <summary>
    /// One thing the reading of a drawing left out of it, or mended: see <see cref="DxfDatabase.Unread"/>.
    /// </summary>
    public sealed class DxfUnread
    {
        internal DxfUnread(string objectType, string handle, string reason)
        {
            ObjectType = objectType;
            Handle = handle;
            Reason = reason;
        }

        /// <summary>
        /// Gets the kind of object, its DXF name, as LINE or MATERIAL; ACDSDATA for the data of the 3D solids; null where
        /// what was found is of no one object, as a section of the file that is broken.
        /// </summary>
        public string ObjectType { get; }

        /// <summary>Gets the object's handle in the file, hexadecimal; null where there is none to tell.</summary>
        public string Handle { get; }

        /// <summary>Gets why, in a sentence, as "its type is not read yet and it was left out."</summary>
        public string Reason { get; }

        /// <summary>Gives the kind, the handle and the reason.</summary>
        /// <returns>As "MATERIAL 1F: its type is not read yet and it was left out."</returns>
        public override string ToString() =>
            (ObjectType ?? "drawing") + (Handle == null ? "" : " " + Handle) + ": " + Reason;
    }
}
