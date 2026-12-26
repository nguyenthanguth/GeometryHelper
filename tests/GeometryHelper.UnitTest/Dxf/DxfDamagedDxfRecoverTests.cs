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

        // A drawing saved, its text changed, and recovered.
        private static DxfDatabase Recovered(
            DxfDatabase db,
            System.Func<string, string> damage,
            out DxfRepairReport report
        )
        {
            string text = damage(Saved(db));
            return DxfDatabase.Recover(
                new MemoryStream(Encoding.UTF8.GetBytes(text.Replace("\n", "\r\n"))),
                out report
            );
        }

        private static string Saved(DxfDatabase db)
        {
            var saved = new MemoryStream();
            db.Save(saved);
            return Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");
        }

        // The text with the value of the first group of a code after a place replaced.
        private static string Set(string text, int from, string code, string value)
        {
            int at = text.IndexOf("\n" + code + "\n", from, System.StringComparison.Ordinal) + code.Length + 2;
            return text.Substring(0, at) + value + text.Substring(text.IndexOf('\n', at));
        }

        private static int RecordOf(string text, string type) =>
            text.IndexOf("\n" + type + "\n", System.StringComparison.Ordinal);

        [Fact]
        public void AHandleOfExtendedDataThatNamesNothing_IsSetToNought()
        {
            var db = new DxfDatabase("AC1032");
            var first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            var second = new DxfLine(new GeoPoint3(0, 10, 0), new GeoPoint3(100, 10, 0));
            db.ModelSpace.AppendEntity(first);
            db.ModelSpace.AppendEntity(second);
            first.XData = new[] { new DxfTypedValue(1001, "MINE"), new DxfTypedValue(1005, "FFFFF") };
            second.XData = new[] { new DxfTypedValue(1001, "MINE"), new DxfTypedValue(1005, first.Handle) };

            DxfDatabase read = Recovered(db, text => text, out DxfRepairReport report);

            Assert.Equal(1, report.CountOf(DxfRepairKind.BrokenExtendedDataHandle));
            DxfEntity[] lines = read.ModelSpace.ToArray();
            Assert.Equal("0", lines[0].XData[1].Value);
            Assert.Equal(lines[0].Handle, lines[1].XData[1].Value);
        }

        [Theory]
        [InlineData("zz")]
        [InlineData("0")]
        [InlineData("FFFFFFF0")]
        public void AnOwnerThatIsNoHandle_IsTheDictionaryOrTheTableThatHoldsTheRecord(string damaged)
        {
            var db = new DxfDatabase("AC1032");
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "WALLS" });
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.CreateExtensionDictionary();
            line.ExtensionDictionary.SetAt("NOTE", new DxfXrecord());
            string dictionary = line.ExtensionDictionary.Handle;
            string table = db.LayerTable["WALLS"].OwnerHandle;

            DxfDatabase read = Recovered(
                db,
                text =>
                {
                    int brace = text.IndexOf("\n}\n", RecordOf(text, "XRECORD"), System.StringComparison.Ordinal);
                    text = Set(text, brace, "330", damaged);
                    int layer = text.LastIndexOf(
                        "\nLAYER\n",
                        text.IndexOf("\nWALLS\n", System.StringComparison.Ordinal)
                    );
                    return Set(text, layer, "330", damaged);
                },
                out DxfRepairReport report
            );

            Assert.Equal(2, report.CountOf(DxfRepairKind.BadOwner));
            string saved = Saved(read);
            int xrecord = RecordOf(saved, "XRECORD");
            Assert.Contains("\n}\n330\n" + dictionary + "\n", saved.Substring(xrecord));
            Assert.Equal(table, read.LayerTable["WALLS"].OwnerHandle);
        }

        [Fact]
        public void ASecondEndOfABlock_IsLeftOut()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)));

            DxfDatabase read = Recovered(
                db,
                text =>
                {
                    int end = text.IndexOf("  0\nENDBLK\n", System.StringComparison.Ordinal);
                    int next = text.IndexOf("  0\n", end + 4, System.StringComparison.Ordinal);
                    return text.Insert(next, text.Substring(end, next - end));
                },
                out DxfRepairReport report
            );

            Assert.Contains(report.Repairs, repair => repair.Message.Contains("ENDBLK"));
            string saved = Saved(read);
            Assert.Equal(Count(saved, "\nBLOCK\n"), Count(saved, "\nENDBLK\n"));
        }

        private static int Count(string text, string part) =>
            (text.Length - text.Replace(part, string.Empty).Length) / part.Length;

        // A hatch over a closed polyline, its source and the reactor of the source written by hand.
        private static DxfDatabase HatchOver(out DxfHatch hatch, out DxfEntity source)
        {
            var db = new DxfDatabase("AC1032");
            source = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            db.ModelSpace.AppendEntity(source);
            hatch = new DxfHatch();
            db.ModelSpace.AppendEntity(hatch);
            hatch.AppendLoop(
                DxfHatchLoopTypes.External | DxfHatchLoopTypes.Polyline,
                new[] { new GeoPoint2(0, 0), new GeoPoint2(100, 0), new GeoPoint2(100, 100) },
                null
            );
            return db;
        }

        private static string Associated(string text, string source)
        {
            int at = RecordOf(text, "HATCH");
            text = Set(text, at, " 71", "     1");
            int count = text.IndexOf("\n 97\n", at, System.StringComparison.Ordinal) + 1;
            int next = text.IndexOf('\n', count + 4) + 1;
            return text.Substring(0, count) + " 97\n        1\n330\n" + source + "\n" + text.Substring(next);
        }

        [Fact]
        public void AHatchThatFollowsAnObjectThatIsNotThere_IsNoLongerAssociative()
        {
            DxfDatabase db = HatchOver(out _, out _);

            DxfDatabase read = Recovered(db, text => Associated(text, "zz"), out DxfRepairReport report);

            DxfHatch hatch = read.ModelSpace.OfType<DxfHatch>().Single();
            Assert.False(hatch.Associative);
            Assert.DoesNotContain("\nzz\n", Saved(read));
            Assert.Equal(1, report.CountOf(DxfRepairKind.BrokenHatchAssociation));
        }

        [Fact]
        public void TheSourceOfAHatchThatLacksItsReactor_IsGivenIt()
        {
            DxfDatabase db = HatchOver(out DxfHatch made, out DxfEntity source);
            string line = source.Handle;

            DxfDatabase read = Recovered(db, text => Associated(text, line), out DxfRepairReport report);

            DxfHatch hatch = read.ModelSpace.OfType<DxfHatch>().Single();
            Assert.True(hatch.Associative);
            Assert.Equal(1, report.CountOf(DxfRepairKind.BrokenHatchAssociation));
            Assert.Contains("{ACAD_REACTORS\n330\n" + hatch.Handle + "\n", Saved(read));
        }

        [Fact]
        public void ANodeOfAnEvaluationGraphGivenTwice_IsKeptOnce()
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)));
            db.NamedObjectsDictionary.SetAt("GRAPH", new DxfXrecord());

            string Node(int index, int expression) =>
                " 91\n" + index + "\n 93\n32\n 95\n" + expression + "\n360\n0\n 92\n-1\n 92\n-1\n 92\n-1\n 92\n-1\n";

            DxfDatabase read = Recovered(
                db,
                text =>
                {
                    int at = RecordOf(text, "XRECORD");
                    int body = text.IndexOf("100\nAcDbXrecord\n", at, System.StringComparison.Ordinal);
                    int end = text.IndexOf("\n  0\n", body, System.StringComparison.Ordinal) + 1;
                    string graph = "100\nAcDbEvalGraph\n 96\n2\n 97\n2\n" + Node(0, 7) + Node(1, 8) + Node(0, 7);
                    text = text.Substring(0, body) + graph + text.Substring(end);
                    return text.Substring(0, at)
                        + "\nACAD_EVALUATION_GRAPH\n"
                        + text.Substring(at + "\nXRECORD\n".Length);
                },
                out DxfRepairReport report
            );

            string saved = Saved(read);
            int graphAt = RecordOf(saved, "ACAD_EVALUATION_GRAPH");
            string record = saved.Substring(
                graphAt,
                saved.IndexOf("\n  0\n", graphAt, System.StringComparison.Ordinal) - graphAt
            );
            Assert.Equal(2, Count(record, "\n 91\n"));
            Assert.Contains(report.Repairs, repair => repair.Message.Contains("node"));
        }

        [Fact]
        public void AnEntryThatPointsAtTheNamedObjectsDictionary_IsTakenOut()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.CreateExtensionDictionary();
            line.ExtensionDictionary.SetAt("NOTE", new DxfXrecord());
            string root = db.NamedObjectsDictionary.Handle;

            DxfDatabase read = Recovered(
                db,
                text => text.Replace("\n  3\nNOTE\n", "\n  3\nRING\n350\n" + root + "\n  3\nNOTE\n"),
                out DxfRepairReport report
            );

            Assert.Equal(1, report.CountOf(DxfRepairKind.BrokenDictionaryEntry));
            Assert.False(read.ModelSpace.Single().ExtensionDictionary.Contains("RING"));
        }

        [Fact]
        public void PurgeOfADrawingWithNoTables_GivesNothingOfTheSpaces()
        {
            byte[] bytes = Encoding.ASCII.GetBytes(G(0, "SECTION") + G(2, "ENTITIES") + G(0, "ENDSEC") + G(0, "EOF"));
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(bytes));

            Assert.Empty(db.Purge(db.BlockTable.Cast<DxfDBObject>().ToList()));
        }

        [Fact]
        public void AnAttributeAndATextOfAStyleOfNoName_AreCloned()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            insert.AttributeCollection.AppendAttribute(new DxfAttributeReference { Tag = "TAG", TextString = "a" });
            db.ModelSpace.AppendEntity(new DxfDBText { TextString = "b", Height = 2.5 });
            DxfDatabase read = Recovered(
                db,
                text =>
                {
                    foreach (string type in new[] { "ATTRIB", "TEXT" })
                    {
                        int data = text.IndexOf(
                            "100\nAcDbText\n",
                            RecordOf(text, type),
                            System.StringComparison.Ordinal
                        );
                        text = text.Insert(data + "100\nAcDbText\n".Length, "  7\n\n");
                    }

                    return text;
                },
                out _
            );
            var other = new DxfDatabase("AC1032");

            Assert.Equal(2, read.WblockCloneObjects(read.ModelSpace.ToList(), other.ModelSpace).Count);
        }

        [Fact]
        public void WhatARecoveryLeftOutOrMended_IsListedOnTheDrawing()
        {
            DxfDatabase db = DxfDatabase.Recover(new MemoryStream(PartsOfNothing()), out DxfRepairReport report);

            Assert.Equal(new[] { "ATTRIB", "VERTEX", "SEQEND" }, db.Unread.Select(unread => unread.ObjectType));
            Assert.Equal(new[] { "F001", "F002", "F003" }, db.Unread.Select(unread => unread.Handle));
            Assert.Equal(report.Repairs.Select(repair => repair.Message), db.Unread.Select(unread => unread.Reason));
        }

        [Fact]
        public void ADrawingReadWhole_HasNothingUnread()
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)));
            var saved = new MemoryStream();
            db.Save(saved);
            var dwg = new MemoryStream();
            GeometryHelper.Dwg.DwgWriter.Write(db, dwg, "AC1032");

            Assert.Empty(db.Unread);
            Assert.Empty(DxfDatabase.Open(new MemoryStream(saved.ToArray())).Unread);
            Assert.Empty(GeometryHelper.Dwg.DwgReader.Open(new MemoryStream(dwg.ToArray())).Unread);
        }
    }
}
