using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    // Tables AutoCAD 2021 broke and saved: 8 rows of 3 columns 30 wide broken at 30 into pieces of 3, 3 and 2 rows, 24.75
    // apart, and a table of 8 rows never broken. In the file each later piece is an ACAD_TABLE of its own.
    public class DxfTableBrokenTests
    {
        internal static byte[] Sample(string name)
        {
            using (
                Stream packed = typeof(DxfTableBrokenTests).Assembly.GetManifestResourceStream(
                    "GeometryHelper.UnitTest.Dxf.Data.Tables." + name + ".dxf.gz"
                )
            )
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                return copy.ToArray();
            }
        }

        internal static DxfDatabase Open(byte[] bytes) => DxfDatabase.Open(new MemoryStream(bytes));

        internal static byte[] Saved(DxfDatabase database)
        {
            var stream = new MemoryStream();
            database.Save(stream);
            return stream.ToArray();
        }

        internal static List<DxfTable> Tables(DxfDatabase database) => database.ModelSpace.OfType<DxfTable>().ToList();

        // The ACAD_TABLEs of a saved file as their records hold them: the point and the number of rows of each.
        internal static List<(double X, double Y, int Rows)> Records(byte[] bytes)
        {
            string[] lines = Encoding.UTF8.GetString(bytes).Replace("\r", string.Empty).Split('\n');
            var found = new List<(double, double, int)>();
            var groups = new Dictionary<string, string>();
            bool table = false;
            bool entities = false;

            void Close()
            {
                if (table)
                {
                    found.Add(
                        (
                            double.Parse(groups["10"], CultureInfo.InvariantCulture),
                            double.Parse(groups["20"], CultureInfo.InvariantCulture),
                            int.Parse(groups["91"], CultureInfo.InvariantCulture)
                        )
                    );
                }

                groups.Clear();
            }

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                string value = lines[i + 1].Trim();

                if (code == "0")
                {
                    Close();
                    table = entities && value == "ACAD_TABLE";
                }
                else if (code == "2" && value == "ENTITIES")
                {
                    entities = true;
                }
                else if (!groups.ContainsKey(code))
                {
                    groups.Add(code, value);
                }
            }

            return found;
        }

        private static void AssertRecords(byte[] bytes, params (double X, double Y, int Rows)[] expected)
        {
            List<(double X, double Y, int Rows)> found = Records(bytes);
            Assert.Equal(expected.Length, found.Count);

            foreach ((double x, double y, int rows) in expected)
            {
                Assert.Contains(found, f => Math.Abs(f.X - x) < 1E-6 && Math.Abs(f.Y - y) < 1E-6 && f.Rows == rows);
            }
        }

        [Fact]
        public void ABrokenTableIsOneTableWithAllItsRows()
        {
            List<DxfTable> tables = Tables(Open(Sample("broken")));

            Assert.Equal(2, tables.Count);
            DxfTable broken = tables[0];
            Assert.Equal(8, broken.NumRows);

            for (int r = 1; r < 8; r++)
            {
                Assert.Equal("r" + r + "c2", broken.TextString(r, 2));
            }
        }

        [Fact]
        public void PiecesThatRepeatTheLabelsGiveTheirRowsOnce()
        {
            DxfTable broken = Tables(Open(Sample("broken-repeat")))[0];

            Assert.Equal(8, broken.NumRows);
            Assert.Equal("r0c0", broken.TextString(0, 0));

            for (int r = 1; r < 8; r++)
            {
                Assert.Equal("r" + r + "c0", broken.TextString(r, 0));
            }
        }

        [Theory]
        [InlineData("broken")]
        [InlineData("broken-repeat")]
        public void ADrawingNobodyTouchedIsWrittenByteForByte(string name)
        {
            byte[] read = Sample(name);

            Assert.Equal(read, Saved(Open(read)));
        }

        [Theory]
        [InlineData("broken")]
        [InlineData("broken-repeat")]
        public void TheTableNobodyTouchedKeepsItsRecordsWhereAnotherEntityIsAdded(string name)
        {
            byte[] read = Sample(name);
            DxfDatabase database = Open(read);
            database.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 500, 0), new GeoPoint3(1, 500, 0)));

            byte[] saved = Saved(database);

            string Entities(byte[] bytes)
            {
                string text = Encoding.UTF8.GetString(bytes);
                int from = text.IndexOf("ENTITIES", StringComparison.Ordinal);
                return text.Substring(from, text.IndexOf("ENDSEC", from, StringComparison.Ordinal) - from);
            }

            // Everything from the first table to the last record read stands as it was, the line after it.
            string before = Entities(read);
            before = before.Substring(0, before.LastIndexOf('0'));
            Assert.StartsWith(before.TrimEnd(), Entities(saved), StringComparison.Ordinal);
        }

        [Fact]
        public void ABrokenTableMovedTakesItsPiecesWithIt()
        {
            DxfDatabase database = Open(Sample("broken"));
            Tables(database)[0].TransformBy(GeoTransform3.Translation(new GeoVector3(100, 50, 0)));

            byte[] saved = Saved(database);

            AssertRecords(saved, (100, 50, 3), (214.75, 50, 3), (329.5, 50, 2), (0, -300, 8));
            Assert.Equal(2, Tables(Open(saved)).Count);
            Assert.Equal(8, Tables(Open(saved))[0].NumRows);
        }

        [Fact]
        public void ABrokenTableTurnedTurnsWhereItsPiecesStand()
        {
            DxfDatabase database = Open(Sample("broken"));
            Tables(database)[0].TransformBy(GeoTransform3.RotationZ(Math.PI / 2));

            AssertRecords(Saved(database), (0, 0, 3), (0, 114.75, 3), (0, 229.5, 2), (0, -300, 8));
        }

        [Fact]
        public void ABrokenTableScaledScalesItsSpacingAndItsBreakHeight()
        {
            DxfDatabase database = Open(Sample("broken"));
            Tables(database)[0].TransformBy(GeoTransform3.Scaling(2.0));

            AssertRecords(Saved(database), (0, 0, 3), (229.5, 0, 3), (459, 0, 2), (0, -300, 8));
        }

        [Fact]
        public void ACopyOfABrokenTableHasPiecesOfItsOwnAndErasingLeavesNone()
        {
            DxfDatabase database = Open(Sample("broken"));
            DxfTable broken = Tables(database)[0];
            var copy = (DxfTable)broken.Clone();
            database.ModelSpace.AppendEntity(copy);
            copy.TransformBy(GeoTransform3.Translation(new GeoVector3(0, -600, 0)));

            AssertRecords(
                Saved(database),
                (0, 0, 3),
                (114.75, 0, 3),
                (229.5, 0, 2),
                (0, -600, 3),
                (114.75, -600, 3),
                (229.5, -600, 2),
                (0, -300, 8)
            );

            broken.Erase();
            byte[] saved = Saved(database);

            AssertRecords(saved, (0, -600, 3), (114.75, -600, 3), (229.5, -600, 2), (0, -300, 8));
            Assert.Equal(2, Tables(Open(saved)).Count);
        }

        [Fact]
        public void ABrokenTableCopiedIntoAnotherDrawingIsBrokenThere()
        {
            DxfDatabase source = Open(Sample("broken"));
            var target = new DxfDatabase("AC1032");
            target.ModelSpace.AppendEntity((DxfTable)Tables(source)[0].Clone());

            byte[] saved = Saved(target);

            AssertRecords(saved, (0, 0, 3), (114.75, 0, 3), (229.5, 0, 2));
            Assert.Equal(8, Assert.Single(Tables(Open(saved))).NumRows);
        }

        [Fact]
        public void RowsPutInAndTakenOutMoveRowsFromPieceToPiece()
        {
            DxfDatabase database = Open(Sample("broken"));
            DxfTable broken = Tables(database)[0];
            broken.DeleteRows(1, 3);

            byte[] saved = Saved(database);
            AssertRecords(saved, (0, 0, 3), (114.75, 0, 2), (0, -300, 8));
            Assert.Equal("r4c0", Tables(Open(saved))[0].TextString(1, 0));

            broken.InsertRows(1, 9.0, 4);
            saved = Saved(database);
            AssertRecords(saved, (0, 0, 3), (114.75, 0, 3), (229.5, 0, 3), (0, -300, 8));
            Assert.Equal(9, Tables(Open(saved))[0].NumRows);
        }

        [Fact]
        public void AStateOfAnUndoListKeepsTheTableBroken()
        {
            byte[] read = Sample("broken");
            DxfDatabase database = Open(read);
            var state = new MemoryStream();
            database.SaveState(state);
            DxfDatabase back = DxfDatabase.Parse(Encoding.UTF8.GetString(state.ToArray()));
            back.CarryUnread(database);

            Assert.Equal(8, Tables(back)[0].NumRows);
            Assert.Equal(2, Tables(back).Count);
            Assert.Equal(read, Saved(back));
        }

        // The pieces gone, the blocks they were drawn with are no longer used here, so a purge takes them.
        [Theory]
        [InlineData("broken")]
        [InlineData("broken-repeat")]
        public void ATableWhoseBlocksOfPiecesArePurgedIsSavedWithBlocksThatAreThere(string name)
        {
            DxfDatabase database = Open(Sample(name));

            foreach (DxfDBObject block in database.Purge(database.BlockTable.Cast<DxfDBObject>().ToList()))
            {
                block.Erase();
            }

            byte[] saved = Saved(database);

            string[] lines = Encoding.UTF8.GetString(saved).Replace("\r", string.Empty).Split('\n');
            var blocks = new HashSet<string>();
            var used = new List<string>();
            string record = string.Empty;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                record = code == "0" ? lines[i + 1].Trim() : record;

                if (code == "2" && record == "BLOCK")
                {
                    blocks.Add(lines[i + 1].Trim());
                }
                else if (code == "2" && record == "ACAD_TABLE")
                {
                    used.Add(lines[i + 1].Trim());
                }
            }

            Assert.All(used, block => Assert.Contains(block, blocks));
            Assert.Equal(8, Tables(Open(saved))[0].NumRows);
        }

        // A drawing of R2004 holds its words in the code page of its header: the table style, whose reactors lose the pieces
        // of an erased table while the other's stay, keeps its own.
        [Fact]
        public void ATableStyleOfAnOlderDrawingKeepsItsWordsWhereOneOfItsBrokenTablesIsErased()
        {
            const string words = "Kh\u00f4ng \u00e9 caf\u00e9";
            DxfDatabase database = Open(Sample("broken"));
            var second = (DxfTable)Tables(database)[0].Clone();
            database.ModelSpace.AppendEntity(second);
            second.TransformBy(GeoTransform3.Translation(new GeoVector3(0, -600, 0)));
            ((DxfTableStyle)second.TableStyle).Description = words;
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dxf");

            try
            {
                database.Save(path, "AC1018");
                DxfDatabase read = DxfDatabase.Open(path);
                Tables(read).Last(t => t.BreakEnabled).Erase();

                DxfDatabase back = Open(Saved(read));

                Assert.Equal(words, ((DxfTableStyle)Tables(back)[0].TableStyle).Description);
            }
            finally
            {
                File.Delete(path);
            }
        }

        // AutoCAD 2021 joins the pieces of a DWG only where the content of the table holds every row of theirs.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ABrokenTableSavedAsADwgKeepsEveryRowInItsContent(string version)
        {
            DxfDatabase database = Open(Sample("broken"));
            Tables(database)[0].TransformBy(GeoTransform3.Translation(new GeoVector3(100, 50, 0)));
            var stream = new MemoryStream();
            DwgWriter.Write(database, stream, version);
            stream.Position = 0;

            DxfDatabase back = DwgReader.Open(stream);

            Assert.Equal(8, Tables(back)[0].NumRows);
            string text = back.ToText();

            // The content of the broken table and that of the other hold 8 rows each.
            Assert.Equal(16, text.Split(new[] { "LINKEDTABLEDATAROW_BEGIN" }, StringSplitOptions.None).Length - 1);
        }
    }
}
