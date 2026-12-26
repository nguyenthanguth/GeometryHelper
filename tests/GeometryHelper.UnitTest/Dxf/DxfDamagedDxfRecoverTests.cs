using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>Damaged DXF files, which open or recover with nothing thrown that the readers do not document.</summary>
    public class DxfDamagedDxfRecoverTests
    {
        private static string G(int code, string value) => code + "\r\n" + value + "\r\n";

        // A dynamic block kept as *U1 under its true name, whose BLOCK and ENDBLK a damage took: its record alone is left.
        private static byte[] RecordWithoutItsBlock() =>
            Encoding.ASCII.GetBytes(
                G(0, "SECTION")
                    + G(2, "HEADER")
                    + G(9, "$ACADVER")
                    + G(1, "AC1032")
                    + G(0, "ENDSEC")
                    + G(0, "SECTION")
                    + G(2, "TABLES")
                    + G(0, "TABLE")
                    + G(2, "BLOCK_RECORD")
                    + G(5, "1")
                    + G(70, "1")
                    + G(0, "BLOCK_RECORD")
                    + G(5, "20")
                    + G(102, "{ACAD_XDICTIONARY")
                    + G(360, "21")
                    + G(102, "}")
                    + G(330, "1")
                    + G(100, "AcDbSymbolTableRecord")
                    + G(100, "AcDbBlockTableRecord")
                    + G(2, "*U1")
                    + G(1001, "AcDbDynamicBlockTrueName")
                    + G(1000, "PANEL")
                    + G(0, "ENDTAB")
                    + G(0, "ENDSEC")
                    + G(0, "SECTION")
                    + G(2, "ENTITIES")
                    + G(0, "LINE")
                    + G(5, "30")
                    + G(100, "AcDbEntity")
                    + G(8, "0")
                    + G(100, "AcDbLine")
                    + G(10, "0")
                    + G(20, "0")
                    + G(11, "100")
                    + G(21, "0")
                    + G(0, "ENDSEC")
                    + G(0, "SECTION")
                    + G(2, "OBJECTS")
                    + G(0, "DICTIONARY")
                    + G(5, "21")
                    + G(330, "20")
                    + G(100, "AcDbDictionary")
                    + G(3, "ACAD_ENHANCEDBLOCK")
                    + G(360, "22")
                    + G(0, "ENDSEC")
                    + G(0, "EOF")
            );

        [Fact]
        public void ADynamicBlockRecordWithoutItsBlock_Opens()
        {
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(RecordWithoutItsBlock()));

            Assert.Single(db.ModelSpace);
            Assert.Contains("PANEL", db.BlockTable.Select(block => block.Name));
        }

        [Fact]
        public void ADynamicBlockRecordWithoutItsBlock_IsRecoveredWhole()
        {
            DxfDatabase db = DxfDatabase.Recover(new MemoryStream(RecordWithoutItsBlock()), out DxfRepairReport report);

            Assert.Single(db.ModelSpace);
            Assert.Equal(0, report.CountOf(DxfRepairKind.Unreadable));
        }

        // A drawing of a line, with records among its entities that are parts of none: the INSERT or POLYLINE is lost.
        private static byte[] PartsOfNothing()
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)));
            var saved = new MemoryStream();
            db.Save(saved);
            string text = Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");
            string attribute =
                "  0\nATTRIB\n  5\nF001\n100\nAcDbEntity\n  8\n0\n100\nAcDbText\n 10\n0\n 20\n0\n 40\n2.5\n  1\nABC\n"
                + "100\nAcDbAttribute\n  2\nTAG\n 70\n0\n";
            string vertex =
                "  0\nVERTEX\n  5\nF002\n100\nAcDbEntity\n  8\n0\n100\nAcDbVertex\n100\nAcDb2dVertex\n 10\n0\n 20\n0\n";
            string end = "  0\nSEQEND\n  5\nF003\n100\nAcDbEntity\n  8\n0\n";
            int at = text.IndexOf("ENTITIES\n", System.StringComparison.Ordinal) + "ENTITIES\n".Length;
            return Encoding.UTF8.GetBytes(text.Insert(at, attribute + vertex + end).Replace("\n", "\r\n"));
        }

        [Fact]
        public void PartsThatFollowNoEntity_AreLeftOutAndNamed()
        {
            DxfDatabase db = DxfDatabase.Recover(new MemoryStream(PartsOfNothing()), out DxfRepairReport report);

            Assert.IsType<DxfLine>(Assert.Single(db.ModelSpace));
            Assert.Equal(3, report.Repairs.Count(repair => repair.Message.Contains("follows no entity")));
        }

        [Fact]
        public void TheStyleAndLayerOfAnAttributeWhoseRecordsAreLost_AreAdded()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            var attribute = new DxfAttributeReference
            {
                Tag = "TAG",
                TextString = "a",
                Height = 2.5,
            };
            insert.AttributeCollection.AppendAttribute(attribute);
            var saved = new MemoryStream();
            db.Save(saved);
            string text = Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");
            int at = text.IndexOf("\nATTRIB\n", System.StringComparison.Ordinal);
            int data = text.IndexOf("100\nAcDbText\n", at, System.StringComparison.Ordinal);
            int layer = text.IndexOf("\n  8\n0\n", at, System.StringComparison.Ordinal);
            text = text.Insert(data + "100\nAcDbText\n".Length, "  7\nLOSTSTYLE\n");
            text = text.Substring(0, layer) + "\n  8\nLOSTLAYER\n" + text.Substring(layer + "\n  8\n0\n".Length);

            DxfDatabase read = DxfDatabase.Recover(
                new MemoryStream(Encoding.UTF8.GetBytes(text.Replace("\n", "\r\n"))),
                out DxfRepairReport report
            );

            Assert.Equal(1, report.CountOf(DxfRepairKind.MissingTextStyle));
            Assert.Equal(1, report.CountOf(DxfRepairKind.MissingLayer));
            var other = new DxfDatabase("AC1032");
            Assert.NotEmpty(read.WblockCloneObjects(read.ModelSpace.ToList(), other.ModelSpace));
        }

        [Fact]
        public void ARecordOfAnExtensionDictionaryWithASecondHandle_IsStillCopied()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.CreateExtensionDictionary();
            line.ExtensionDictionary.SetAt("NOTE", new DxfXrecord());
            var saved = new MemoryStream();
            db.Save(saved);
            string text = Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");
            int record = text.IndexOf("\nXRECORD\n", System.StringComparison.Ordinal);
            int data = text.IndexOf("100\nAcDbXrecord\n", record, System.StringComparison.Ordinal);
            text = text.Insert(data, "  5\nFFF0\n");
            DxfDatabase read = DxfDatabase.Recover(
                new MemoryStream(Encoding.UTF8.GetBytes(text.Replace("\n", "\r\n"))),
                out _
            );
            var other = new DxfDatabase("AC1032");

            DxfEntity copy = Assert.Single(read.WblockCloneObjects(read.ModelSpace.ToList(), other.ModelSpace));

            Assert.True(copy.ExtensionDictionary.Contains("NOTE"));
        }

        [Fact]
        public void TablesWhoseSectionLinesAreLost_AreStillRead()
        {
            var db = new DxfDatabase("AC1032");
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "WALLS", Color = DxfColor.OfIndex(3) });
            db.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)) { Layer = "WALLS" }
            );
            var saved = new MemoryStream();
            db.Save(saved);
            string text = Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");
            string opening = "  0\nSECTION\n  2\nTABLES\n";
            Assert.Contains(opening, text);
            text = text.Replace(opening, string.Empty);

            DxfDatabase read = DxfDatabase.Recover(
                new MemoryStream(Encoding.UTF8.GetBytes(text.Replace("\n", "\r\n"))),
                out DxfRepairReport report
            );

            Assert.Equal(DxfColor.OfIndex(3), ((DxfLayerTableRecord)read.LayerTable["WALLS"]).Color);
            Assert.Equal(0, report.CountOf(DxfRepairKind.MissingLayer));
            Assert.NotEqual(0, report.CountOf(DxfRepairKind.SectionStructure));
        }
    }
}
