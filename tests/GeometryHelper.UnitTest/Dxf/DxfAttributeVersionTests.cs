using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The groups 280 of an attribute saved as a later version: from R2007 the lock of its position after its tag, and from
    /// R2010 its version before it, as AutoCAD 2021 saves a drawing of R2000 again. A drawing of R2000 keeps both in the
    /// extended data of <c>AcDbAttr</c>, and nothing for an attribute whose position is free; saved as R2018, it was written
    /// without the version, and a free one without either.
    /// </summary>
    public class DxfAttributeVersionTests
    {
        // A block of two attribute definitions, the first free and the second locked, and an INSERT with their attributes.
        private static DxfDatabase Older(string version)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "MARKS", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);

            foreach (string tag in new[] { "FREE", "LOCKED" })
            {
                var definition = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), "a", tag, "p", null);
                block.AppendEntity(definition);
                definition.LockPositionInBlock = tag == "LOCKED";
            }

            db.ModelSpace.AppendEntity(insert);

            foreach (DxfAttributeDefinition definition in block.OfType<DxfAttributeDefinition>())
            {
                var attribute = new DxfAttributeReference();
                attribute.SetAttributeFromBlock(definition, insert.BlockTransform);
                insert.AttributeCollection.AppendAttribute(attribute);
            }

            var bytes = new MemoryStream();
            db.Save(bytes, version);
            bytes.Position = 0;
            return DxfDatabase.Open(bytes);
        }

        // The groups 280 after each attribute's subclass marker, those before its tag and those after it apart: "0|1".
        private static List<string> Flags(DxfDatabase db, string version)
        {
            var bytes = new MemoryStream();
            db.Save(bytes, version);
            return Flags(bytes.ToArray());
        }

        private static List<string> Flags(byte[] dxf)
        {
            var flags = new List<string>();

            foreach (
                DwgAnswerKey.Record record in DwgAnswerKey
                    .Parse(dxf)
                    .Where(r => r.Type == "ATTDEF" || r.Type == "ATTRIB")
            )
            {
                var groups = record.Groups.ToList();
                int from = groups.FindIndex(g => g.Key == 100 && g.Value.Trim().StartsWith("AcDbAttribute"));
                int tag = groups.FindIndex(from, g => g.Key == 2);
                string Join(IEnumerable<KeyValuePair<int, string>> some) =>
                    string.Join(",", some.Where(g => g.Key == 280).Select(g => g.Value.Trim()));
                flags.Add(Join(groups.Skip(from).Take(tag - from)) + "|" + Join(groups.Skip(tag)));
            }

            return flags.OrderBy(f => f, System.StringComparer.Ordinal).ToList();
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        public void AnAttributeOfAnOlderDxf_SavedAsR2018_HasItsVersionAndItsLock(string older)
        {
            Assert.Equal(new[] { "0|0", "0|0", "0|1", "0|1" }, Flags(Older(older), "AC1032"));
            Assert.Equal(new[] { "0|0", "0|0", "0|1", "0|1" }, Flags(Older(older), "AC1024"));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void AnAttributeOfAnOlderDxf_SavedAsR2007_HasItsLockAlone(string older) =>
            Assert.Equal(new[] { "|0", "|0", "|1", "|1" }, Flags(Older(older), "AC1021"));

        [Fact]
        public void AnAttributeOfAnR2000Dwg_SavedAsAnR2018Dxf_HasItsVersionAndItsLock()
        {
            var dwg = new MemoryStream();
            DwgWriter.Write(Older("AC1015"), dwg, "AC1015");

            using var stream = new MemoryStream(dwg.ToArray());
            Assert.Equal(new[] { "0|0", "0|0", "0|1", "0|1" }, Flags(DwgReader.Open(stream), "AC1032"));
        }

        // The groups 280 of a dimension's part AcDbDimension, its version.
        private static string Version(DxfDatabase db, string version)
        {
            var bytes = new MemoryStream();
            db.Save(bytes, version);
            var groups = DwgAnswerKey.Parse(bytes.ToArray()).Single(r => r.Type == "DIMENSION").Groups.ToList();
            int from = groups.FindIndex(g => g.Key == 100 && g.Value.Trim() == "AcDbDimension");
            int to = groups.FindIndex(from + 1, g => g.Key == 100);
            return string.Join(
                ",",
                groups.Skip(from).Take(to - from).Where(g => g.Key == 280).Select(g => g.Value.Trim())
            );
        }

        [Fact]
        public void ADimension_HasItsVersionFromR2010_AndNoneBefore()
        {
            var db = new DxfDatabase("AC1032");
            var picture = new DxfBlockTableRecord { Name = "PICTURE", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, 5, 0), new GeoPoint3(10, 5, 0)));
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 0, 0),
                new GeoPoint3(5, 5, 0),
                string.Empty,
                null
            )
            {
                DimBlock = picture,
            };
            db.ModelSpace.AppendEntity(dimension);
            var bytes = new MemoryStream();
            db.Save(bytes, "AC1015");
            bytes.Position = 0;
            var older = DxfDatabase.Open(bytes);

            Assert.Equal("0", Version(older, "AC1032"));
            Assert.Equal("", Version(older, "AC1021"));
            Assert.Equal("", Version(db, "AC1021"));
            Assert.Equal("", Version(db, "AC1015"));
        }
    }
}
