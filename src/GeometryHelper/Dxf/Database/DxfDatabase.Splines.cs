using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfDatabase
    {
        // The splines in the periodic form, as a DXF and a DWG hold a periodic one, clamped as the drawing opens; of a DXF
        // file or text, those AutoCAD 2021 reads otherwise than their records say too.
        private void ReadSplinesAsAutoCad(bool asFile)
        {
            List<string> handles = File.SplinesToRead(asFile, out bool unnamed);

            foreach (string handle in handles)
            {
                if (Found(handle) is DxfSpline spline)
                {
                    spline.ReadRecord(asFile);
                }
            }

            if (unnamed)
            {
                foreach (DxfSpline spline in UnnamedSplines())
                {
                    if (File.IsSplineToRead(spline.Item, asFile))
                    {
                        spline.ReadRecord(asFile);
                    }
                }
            }
        }

        // The splines with no handle, found by no index: by the blocks of the drawing, each once.
        private List<DxfSpline> UnnamedSplines()
        {
            var splines = new List<DxfSpline>();

            foreach (DxfBlockTableRecord block in BlockTable)
            {
                foreach (DxfEntity entity in block)
                {
                    if (entity is DxfSpline spline && string.IsNullOrEmpty(spline.Handle))
                    {
                        splines.Add(spline);
                    }
                }
            }

            return splines;
        }

        /// <summary>
        /// The file with each periodic spline in the periodic form, the one AutoCAD 2021 reads as periodic from a DXF, in a
        /// copy; null where there is none. A drawing keeps such a spline clamped at its seam, as a DWG holds it.
        /// </summary>
        internal DxfFile WithPeriodicSplines(DxfFile file)
        {
            List<string> handles = file.PeriodicSplines(out bool unnamed);

            if (handles.Count == 0 && !unnamed)
            {
                return null;
            }

            var copy = new DxfDatabase(file.Copy(), true);
            bool changed = false;

            foreach (string handle in handles)
            {
                changed |= copy.Found(handle) is DxfSpline spline && spline.WritePeriodicForm();
            }

            if (unnamed)
            {
                foreach (DxfSpline spline in copy.UnnamedSplines())
                {
                    changed |= spline.WritePeriodicForm();
                }
            }

            return changed ? copy.File : null;
        }
    }
}
