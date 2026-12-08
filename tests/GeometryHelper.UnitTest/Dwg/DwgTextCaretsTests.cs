using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// TEXT, ATTDEF, ATTRIB and MTEXT strings containing carets or control characters are stored unescaped inside a DWG
    /// (measured against AutoCAD 2021) and caret-escaped only in DXF. Also pins the structure of a fresh database written
    /// to every supported DWG version.
    /// </summary>
    public class DwgTextCaretsTests
    {
        private static readonly string[] AllVersions = { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };

        public static IEnumerable<object[]> Versions() => AllVersions.Select(v => new object[] { v });

        private static List<string> GroupValues(byte[] dxfBytes, string entityType, int groupCode)
        {
            string[] lines = Encoding.UTF8.GetString(dxfBytes).Replace("\r\n", "\n").Split('\n');
            var values = new List<string>();
            string current = null;
            string wantedCode = groupCode.ToString();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    current = lines[i + 1].Trim();
                }
                else if (current == entityType && code == wantedCode)
                {
                    values.Add(lines[i + 1]);
                }
            }

            return values;
        }

        [Theory]
        [MemberData(nameof(Versions))]
        public void TextWithCaretsAndTabs_RoundTripsThroughEveryDwgVersion(string version)
        {
            string[] expected = { "T^2 x", "A^ B", "A\tB", "A^^B^" };
            string[] expectedDxf = { "T^ 2 x", "A^  B", "A^IB", "A^ ^ B^ " };

            var db = new DxfDatabase("AC1032");

            for (int i = 0; i < expected.Length; i++)
            {
                db.ModelSpace.AppendEntity(
                    new DxfDBText
                    {
                        Position = new GeoPoint3(0, i * 10.0, 0),
                        Height = 2.5,
                        TextString = expected[i],
                    }
                );
            }

            byte[] dwg = DwgWriter.ToDwg(db, version);
            byte[] dxfBack = DwgReader.ToDxf(dwg);

            Assert.Equal(expectedDxf, GroupValues(dxfBack, "TEXT", 1));

            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));
            string[] actual = reopened.ModelSpace.OfType<DxfDBText>().Select(t => t.TextString).ToArray();
            Assert.Equal(expected, actual);
        }

        [Theory]
        [MemberData(nameof(Versions))]
        public void AttributeDefinitionAndReferenceWithCarets_RoundTripThroughEveryDwgVersion(string version)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "CARET_BLK" };
            db.BlockTable.Add(block);
            block.AppendEntity(
                new DxfAttributeDefinition(
                    new GeoPoint3(0, 0, 0),
                    "D^2\tval",
                    "TAG1",
                    "Prompt",
                    db.TextStyleTable["Standard"]
                )
            );

            var insert = new DxfBlockReference(new GeoPoint3(50, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            insert.AttributeCollection.AppendAttribute(
                new DxfAttributeReference(new GeoPoint3(50, 0, 0), "A^2\tval", "TAG1", db.TextStyleTable["Standard"])
            );

            db.ModelSpace.AppendEntity(
                new DxfAttributeDefinition(
                    new GeoPoint3(0, 20, 0),
                    "FREE^2\tv",
                    "TAG2",
                    "Prompt2",
                    db.TextStyleTable["Standard"]
                )
            );

            byte[] dwg = DwgWriter.ToDwg(db, version);
            byte[] dxfBack = DwgReader.ToDxf(dwg);

            Assert.Equal(new[] { "D^ 2^Ival", "FREE^ 2^Iv" }, GroupValues(dxfBack, "ATTDEF", 1));
            Assert.Equal(new[] { "A^ 2^Ival" }, GroupValues(dxfBack, "ATTRIB", 1));

            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));
            DxfAttributeDefinition blkDef = Assert.Single(
                reopened.BlockTable["CARET_BLK"].OfType<DxfAttributeDefinition>()
            );
            Assert.Equal("D^2\tval", blkDef.TextString);

            DxfBlockReference reopenedInsert = Assert.Single(reopened.ModelSpace.OfType<DxfBlockReference>());
            DxfAttributeReference reopenedAttrib = Assert.Single(reopenedInsert.AttributeCollection);
            Assert.Equal("A^2\tval", reopenedAttrib.TextString);

            DxfAttributeDefinition freeDef = Assert.Single(reopened.ModelSpace.OfType<DxfAttributeDefinition>());
            Assert.Equal("FREE^2\tv", freeDef.TextString);
        }

        [Theory]
        [MemberData(nameof(Versions))]
        public void MTextWithCaretsTabsAndStackedFraction_RoundTripsThroughEveryDwgVersion(string version)
        {
            string shortContents = "M^2 x\\P\\S1^2;\\PA\tB";
            string longContents = new string('a', 245) + "M^2\tB" + new string('z', 20) + "\\S3^4;";

            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfMText { Location = new GeoPoint3(0, 0, 0), Contents = shortContents });
            db.ModelSpace.AppendEntity(new DxfMText { Location = new GeoPoint3(0, 20, 0), Contents = longContents });

            byte[] dwg = DwgWriter.ToDwg(db, version);
            byte[] dxfBack = DwgReader.ToDxf(dwg);

            List<string> g1 = GroupValues(dxfBack, "MTEXT", 1);
            Assert.Equal("M^ 2 x\\P\\S1^ 2;\\PA^IB", g1[0]);

            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));
            DxfMText[] mtexts = reopened.ModelSpace.OfType<DxfMText>().ToArray();
            Assert.Equal(2, mtexts.Length);
            Assert.Equal(shortContents, mtexts[0].Contents);
            Assert.Equal(longContents, mtexts[1].Contents);
        }

        [Theory]
        [MemberData(nameof(Versions))]
        public void FreshDatabaseWithOneLine_RoundTripsThroughEveryDwgVersionWithRequiredStructure(string version)
        {
            var db = new DxfDatabase(version);
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));

            byte[] dwg = DwgWriter.ToDwg(db, version);
            Assert.Equal(version, DwgContainer.VersionOf(dwg));

            DwgContainer container = DwgContainer.Read(dwg);
            DwgHeaderVariables header = DwgHeaderVariables.Read(container);
            ulong maxHandle = container.ObjectMap.Max(entry => entry.Key);
            Assert.True(header.Handle("HANDSEED") > maxHandle);

            foreach (
                string tableHandle in new[]
                {
                    "_BLOCKS",
                    "_LAYERS",
                    "_STYLES",
                    "_LTYPES",
                    "_VIEWS",
                    "_UCSS",
                    "_VPORTS",
                    "_APPIDS",
                    "_DIMSTYLES",
                    "_NAMEDOBJECTS",
                    "_GROUPS",
                    "_LAYOUTS",
                    "_PLOTSTYLES",
                    "_MODELSPACE",
                    "_PAPERSPACE",
                    "_BYLAYER",
                    "_BYBLOCK",
                    "_CONTINUOUS",
                }
            )
            {
                Assert.NotEqual(0UL, header.Handle(tableHandle));
            }

            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));
            Assert.True(reopened.ViewportTable.Has("*Active"));
            Assert.True(reopened.LayerTable.Has("0"));
            Assert.True(reopened.TextStyleTable.Has("Standard"));
            Assert.True(reopened.DimStyleTable.Has("Standard"));
            Assert.True(reopened.DimStyleTable.Has("ISO-25"));

            DxfLine line = Assert.Single(reopened.ModelSpace.OfType<DxfLine>());
            Assert.Equal(new GeoPoint3(0, 0, 0), line.StartPoint);
            Assert.Equal(new GeoPoint3(10, 0, 0), line.EndPoint);
        }
    }
}
