using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A clip boundary made and changed in public, as AutoCAD's <c>new SpatialFilter()</c> and its <c>Definition</c>
    /// (probed in accoreconsole), and the layer filter beside it kept in a DWG.
    /// </summary>
    public class DxfSpatialFilterDefineTests
    {
        private static DxfBlockReference Reference(DxfDatabase db)
        {
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            db.BlockTable["B"].AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 100, 0)));
            var reference = new DxfBlockReference(new GeoPoint3(500, 300, 0), db.BlockTable["B"]);
            db.ModelSpace.AppendEntity(reference);
            return reference;
        }

        private static DxfDBDictionary Filters(DxfBlockReference reference)
        {
            reference.CreateExtensionDictionary();
            reference.ExtensionDictionary.SetAt("ACAD_FILTER", new DxfDBDictionary());
            return (DxfDBDictionary)reference.ExtensionDictionary.GetAt("ACAD_FILTER");
        }

        private static DxfDatabase Saved(DxfDatabase db, bool dwg)
        {
            var stream = new MemoryStream();

            if (dwg)
            {
                DwgWriter.Write(db, stream);
                stream.Position = 0;
                return DwgReader.Open(stream);
            }

            db.Save(stream);
            return DxfDatabase.Open(new MemoryStream(stream.ToArray()));
        }

        private static readonly double[] Unchanged = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 };

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFilterMadeInCode_IsAsAutoCadMakesOne(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference reference = Reference(db);
            var filter = new DxfSpatialFilter();
            var points = new[] { new GeoPoint2(20, 20), new GeoPoint2(60, 20), new GeoPoint2(60, 60) };
            filter.Define(points, new GeoVector3(0, 1, 1), 5, 8, -3);
            Filters(reference).SetAt("SPATIAL", filter);
            var read = (DxfBlockReference)Saved(db, dwg).GetObject(reference.Handle);
            DxfSpatialFilter clip = read.SpatialFilter;

            Assert.Equal(points, clip.Points);
            Assert.Equal(8.0, clip.FrontClip);
            Assert.Equal(-3.0, clip.BackClip);
            Assert.Equal(Unchanged, clip.InverseBlockTransform);
            double r = Math.Sqrt(0.5);
            double[] world = { -1, 0, 0, 0, 0, -r, r, 0, 0, r, r, -5 };

            for (int i = 0; i < 12; i++)
            {
                Assert.Equal(world[i], clip.WorldToClip[i], 12);
            }
        }

        [Fact]
        public void AFilterDefinedAnew_KeepsItsBlockMatrixAndItsInversion()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference reference = Reference(db);
            reference.ClipTo(new[] { new GeoPoint2(520, 320), new GeoPoint2(560, 360) }, GeoTransform3.Identity);
            DxfSpatialFilter filter = reference.SpatialFilter;
            double[] block = filter.InverseBlockTransform.ToArray();
            filter.IsInverted = true;
            var points = new[] { new GeoPoint2(1, 2), new GeoPoint2(30, 40) };

            filter.Define(points, GeoVector3.ZAxis, 2);
            DxfSpatialFilter read = ((DxfBlockReference)Saved(db, false).GetObject(reference.Handle)).SpatialFilter;

            Assert.True(read.IsInverted);
            Assert.Equal(points, read.InvertedBoundary);
            Assert.Equal(block, read.InverseBlockTransform);
            Assert.Equal(-2.0, read.WorldToClip[11]);
            Assert.Null(read.FrontClip);
        }

        [Fact]
        public void TheMatrices_AreSet_AndAWrongCountRefused()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference reference = Reference(db);
            var filter = new DxfSpatialFilter();
            filter.Define(new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 10) }, GeoVector3.ZAxis, 0);
            Filters(reference).SetAt("SPATIAL", filter);
            double[] moved = { 1, 0, 0, -500, 0, 1, 0, -300, 0, 0, 1, 0 };

            filter.InverseBlockTransform = moved;
            filter.WorldToClip = moved;

            Assert.Equal(moved, reference.SpatialFilter.InverseBlockTransform);
            Assert.Equal(moved, reference.SpatialFilter.WorldToClip);
            Assert.Throws<ArgumentException>(() => filter.WorldToClip = new double[9]);
        }

        [Fact]
        public void ALayerFilter_IsKeptInADwg()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference reference = Reference(db);
            DxfDBDictionary filters = Filters(reference);
            filters.SetAt("LAYER", new DxfXrecord());
            string text = db.ToText().Replace("\r\n", "\n");

            // The XRECORD made the LAYER_FILTER AutoCAD writes, which the library has no class of.
            string handle = filters.GetAt("LAYER").Handle;
            int record = text.IndexOf("\n  5\n" + handle + "\n", StringComparison.Ordinal);
            int at = text.LastIndexOf("\n  0\nXRECORD\n", record, StringComparison.Ordinal);
            int body = text.IndexOf("\n100\nAcDbXrecord\n", at, StringComparison.Ordinal);
            int end = text.IndexOf("\n  0\n", body, StringComparison.Ordinal);
            Assert.True(at > 0);
            text =
                text.Substring(0, at)
                + text.Substring(at, body - at).Replace("XRECORD", "LAYER_FILTER")
                + "\n100\nAcDbFilter\n100\nAcDbLayerFilter\n  8\n0\n  8\nDefpoints"
                + text.Substring(end);
            DxfDatabase read = Saved(DxfDatabase.Parse(text), true);

            string written = read.ToText().Replace("\r\n", "\n");
            Assert.Matches(
                "\n *0\nLAYER_FILTER\n(?:(?!\n *0\n).|\n)*?\n100\nAcDbLayerFilter\n *8\n0\n *8\nDefpoints\n",
                written
            );
        }
    }
}
