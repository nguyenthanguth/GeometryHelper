namespace GeometryHelper.IfcConvert.Core
{
    /// <summary>
    /// The part of a read that an <see cref="IfcConvertProgress"/> report belongs to.
    /// </summary>
    public enum IfcConvertPhase
    {
        /// <summary>
        /// xBIM is reading the IFC file. <see cref="IfcConvertProgress.Completed"/> is a percentage of the file, with
        /// <see cref="IfcConvertProgress.Total"/> 100.
        /// </summary>
        Opening = 0,

        /// <summary>
        /// The products of the file are being converted to geometry. <see cref="IfcConvertProgress.Completed"/> is the
        /// number of products done, out of <see cref="IfcConvertProgress.Total"/>.
        /// </summary>
        Converting = 1,
    }
}
