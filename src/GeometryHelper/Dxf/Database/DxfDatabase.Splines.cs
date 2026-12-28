namespace GeometryHelper.Dxf
{
    public sealed partial class DxfDatabase
    {
        // The splines in the periodic form, as a DXF and a DWG hold a periodic one, clamped as the drawing opens; of a DXF
        // file or text, those AutoCAD 2021 reads otherwise than their records say too.
        private void ReadSplinesAsAutoCad(bool asFile)
        {
            foreach (string handle in File.SplinesToRead(asFile))
            {
                if (Found(handle) is DxfSpline spline)
                {
                    spline.ReadRecord(asFile);
                }
            }
        }

        /// <summary>
        /// The file with each periodic spline in the periodic form, the one AutoCAD 2021 reads as periodic from a DXF, in a
        /// copy; null where there is none. A drawing keeps such a spline clamped at its seam, as a DWG holds it.
        /// </summary>
        internal DxfFile WithPeriodicSplines(DxfFile file)
        {
            System.Collections.Generic.List<string> handles = file.PeriodicSplines();

            if (handles.Count == 0)
            {
                return null;
            }

            var copy = new DxfDatabase(file.Copy(), true);
            bool changed = false;

            foreach (string handle in handles)
            {
                changed |= copy.Found(handle) is DxfSpline spline && spline.WritePeriodicForm();
            }

            return changed ? copy.File : null;
        }
    }
}
