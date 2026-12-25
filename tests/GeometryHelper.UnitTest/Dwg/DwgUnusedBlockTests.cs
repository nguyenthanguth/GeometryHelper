using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// AutoCAD 2021 leaves the anonymous blocks nothing places out of a DWG it saves, and keeps them in a DXF (measured with
    /// *U, *D, *T, *E, *A and *X blocks); one placed in a block left out stays, and so does a named block.
    /// </summary>
    public class DwgUnusedBlockTests
    {
        private static DxfBlockTableRecord Add(DxfDatabase db, string name, double length)
        {
            var block = new DxfBlockTableRecord { Name = name };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(length, 0, 0)));
            return block;
        }

        private static DxfDatabase Drawing()
        {
            var db = new DxfDatabase("AC1032");
            Add(db, "ANU1", 1);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), Add(db, "ANU2", 2)));
            DxfBlockTableRecord host = Add(db, "HOST", 30);
            host.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), Add(db, "ANU3", 3)));
            DxfBlockTableRecord outer = Add(db, "ANU4", 40);
            outer.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), Add(db, "ANU5", 4)));
            Add(db, "AND6", 6);
            Add(db, "ANT7", 7);
            Add(db, "NAMED", 8);

            // A block is not named with * in code: the names are made anonymous in the text.
            string text = db.ToText().Replace("\r\n", "\n");

            foreach (string name in new[] { "U1", "U2", "U3", "U4", "U5", "D6", "T7" })
            {
                text = text.Replace("\nAN" + name + "\n", "\n*" + name + "\n");
            }

            return DxfDatabase.Parse(text);
        }

        private static List<string> Blocks(DxfDatabase db) =>
            db.BlockTable.Select(b => b.Name).Where(n => !n.Contains("_Space")).OrderBy(n => n).ToList();

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ADwgLeavesOutTheAnonymousBlocksNothingPlaces_AsAutoCadDid(string version)
        {
            DxfDatabase db = Drawing();
            var stream = new MemoryStream();

            DwgWriter.Write(db, stream, version);
            DxfDatabase read = DxfDatabase.Open(new MemoryStream(DwgReader.ToDxf(stream.ToArray()), false));

            Assert.Equal(new[] { "*U2", "*U3", "*U5", "HOST", "NAMED" }.OrderBy(n => n), Blocks(read));
            // The drawing keeps them: they are only left out of the file.
            Assert.Equal(9, Blocks(db).Count);
        }

        [Fact]
        public void ADxfKeepsThem() => Assert.Equal(9, Blocks(DxfDatabase.Parse(Drawing().ToText())).Count);

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1021")]
        public void ADynamicBlockNoInsertPlaces_StaysInADwgBeforeR2010(string version)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Add(db, "DOOR", 100);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -10,
                null
            );
            block.AddStretchAction(
                width,
                new GeoPoint2(90, -5),
                new GeoPoint2(110, 5),
                new DxfEntity[] { block.OfType<DxfLine>().Single() }
            );
            var stream = new MemoryStream();

            DwgWriter.Write(db, stream, version);
            DxfDatabase read = DxfDatabase.Open(new MemoryStream(DwgReader.ToDxf(stream.ToArray()), false));

            Assert.Contains(read.BlockTable, b => b.Any(e => e is DxfLine line && line.EndPoint.X == 100));
        }
    }
}
