using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What a formula or a field in a table's cell came to, kept as AutoCAD 2021 keeps it: in the FIELD's own value, with its
    /// state once worked out. AutoCAD shows a formula cell of a FIELD not worked out as ####, whatever words the cell holds.
    /// </summary>
    public class DxfFormulaCellValueTests
    {
        private static DxfDatabase Drawing(string version, out DxfTable table)
        {
            var db = new DxfDatabase(version);
            table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 5, 2, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.SetValue(1, 0, 2);
            table.SetFormula(2, 0, 0, "=A2+1");
            return db;
        }

        private static DxfTable Read(DxfDatabase db, bool dwg)
        {
            using (var stream = new MemoryStream())
            {
                if (dwg)
                {
                    DwgWriter.Write(db, stream, db.Version);
                }
                else
                {
                    db.Save(stream, db.Version);
                }

                stream.Position = 0;
                DxfDatabase back = dwg ? DwgReader.Open(stream) : DxfDatabase.Open(stream);
                return back.ModelSpace.OfType<DxfTable>().Single();
            }
        }

        private static string Field(DxfDatabase db) =>
            Records(db.ToText()).Single(r => r.StartsWith("  0\nFIELD\n", StringComparison.Ordinal));

        [Theory]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void AFormulaGivenItsNumber_ReadsBackFromDxfAndDwg_InFourPlaces(string version)
        {
            DxfDatabase db = Drawing(version, out DxfTable table);

            table.SetFieldValue(2, 0, 3.0);

            foreach (DxfTable read in new[] { table, Read(db, false), Read(db, true) })
            {
                Assert.Equal(3.0, read.GetValue(2, 0, 0));
                Assert.Equal("3.0000", read.TextString(2, 0));
                Assert.Equal("%lu6", read.Format(2, 0));
                Assert.Equal(DxfDataType.Double, read.DataType(2, 0));
                Assert.Equal("=A2+1", read.GetFormula(2, 0, 0));
            }
        }

        [Fact]
        public void TheFieldHoldsTheNumberAsAutoCADsDoes_WorkedOut()
        {
            DxfDatabase db = Drawing("AC1032", out DxfTable table);

            table.SetFieldValue(2, 0, 3.0);

            // AutoCAD 2021's own: 94 59, 95 2, ACFD_FIELD_VALUE of 93 4, 90 2, 140 3.0, 300 %lu6, 302 3.0000.
            string field = Field(db);
            Assert.Contains("\n 94\n59\n 95\n2\n", field, StringComparison.Ordinal);
            Assert.Contains(
                "\n  7\nACFD_FIELD_VALUE\n 93\n4\n 90\n2\n140\n3.0\n 94\n0\n300\n%lu6\n302\n3.0000\n304\nACVALUE_END\n301\n3.0000\n 98\n6\n",
                field,
                StringComparison.Ordinal
            );
        }

        [Fact]
        public void AWholeNumberAndWords_AreKeptSoToo()
        {
            DxfDatabase db = Drawing("AC1032", out DxfTable table);
            table.SetFieldCode(3, 0, 0, "%<\\AcVar Lastsavedby>%");

            table.SetFieldValue(2, 0, 3);
            table.SetFieldValue(3, 0, "A-01");

            DxfTable read = Read(db, true);
            Assert.Equal(3, read.GetValue(2, 0, 0));
            Assert.Equal("3", read.TextString(2, 0));
            Assert.Equal("A-01", read.GetValue(3, 0, 0));
        }

        [Fact]
        public void AFormatGivenToAFormulaCell_IsTheNumbers_InTheDwgToo()
        {
            DxfDatabase db = Drawing("AC1032", out DxfTable table);
            table.SetFieldValue(2, 0, 3.0);

            table.SetFormat(2, 0, "%lu2%pr2");

            foreach (DxfTable read in new[] { table, Read(db, false), Read(db, true) })
            {
                Assert.Equal("3.00", read.TextString(2, 0));
                Assert.Equal("%lu2%pr2", read.Format(2, 0));
            }
        }

        [Fact]
        public void AFormatGivenBeforeTheNumber_IsTheNumbers()
        {
            DxfDatabase db = Drawing("AC1032", out DxfTable table);
            table.SetFormat(2, 0, "%lu2%pr2");
            Assert.Equal("%lu2%pr2", Read(db, true).Format(2, 0));

            table.SetFieldValue(2, 0, 3.0);

            Assert.Equal("3.00", Read(db, true).TextString(2, 0));
        }

        [Fact]
        public void AFormulaNotWorkedOut_ReadsNoNumber()
        {
            DxfDatabase db = Drawing("AC1032", out _);

            DxfTable read = Read(db, true);

            Assert.Equal(string.Empty, read.TextString(2, 0));
            Assert.Equal("=A2+1", read.GetFormula(2, 0, 0));
        }

        [Fact]
        public void ACellOfAFieldAndNoWordsOfItsOwn_AsAutoCADWritesOne_ShowsWhatItsFieldCameTo()
        {
            // AutoCAD 2021 writes the cell of a formula as an empty text (93 1, 90 4), the number in the FIELD alone.
            DxfDatabase db = Drawing("AC1032", out DxfTable table);
            table.SetFieldValue(2, 0, 3.0);
            string text = db.ToText().Replace("\r\n", "\n");
            const string Kept = " 93\n6\n 90\n2\n140\n3.0\n 94\n0\n300\n%lu6\n302\n3.0000\n304\nACVALUE_END\n";
            Assert.Contains(Kept, text, StringComparison.Ordinal);
            text = text.Replace(Kept, " 93\n1\n 90\n4\n 94\n0\n300\n\n302\n\n304\nACVALUE_END\n");

            DxfTable read = DxfDatabase.Parse(text).ModelSpace.OfType<DxfTable>().Single();

            Assert.Equal(3.0, read.GetValue(2, 0, 0));
            Assert.Equal("3.0000", read.TextString(2, 0));
            Assert.Equal("%lu6", read.Format(2, 0));
        }

        // AutoCAD 2021 keeps the formula of a cell in a text field under the MTEXT of the table's block, whose checksum is
        // that of the MTEXT's words: changed while the MTEXT keeps them, the cell of a DXF of R2007 read empty.
        [Fact]
        public void AValueGivenToACellOfATextField_LeavesTheChecksumOfTheWordsThatHoldIt()
        {
            var db = new DxfDatabase("AC1021");
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 3, 2, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.RecomputeTableBlock();
            var words = new DxfMText { Contents = "3" };
            table.BlockTableRecord.AppendEntity(words);
            words.SetField(new DxfField("%<\\AcExpr 1+2>%", true));
            // With the checksum AutoCAD 2021 writes for the words 3: each letter by its place.
            DxfFieldDraft draft = words.GetField().ToDraft();
            draft.Data.Add(
                new KeyValuePair<string, DxfFieldValue>("ACFD_FIELDTEXT_CHECKSUM", DxfFieldValue.Checksum(51))
            );
            DxfField.Write(words.FieldDictionary(true), "TEXT", draft);
            table.SetFormula(1, 0, 0, "=1+2");
            table.PointFields(new[] { (1, 0, words.GetField().Handle) });
            string Sum() =>
                Regex
                    .Match(db.ToText().Replace("\r", string.Empty), "ACFD_FIELDTEXT_CHECKSUM\n[\\s\\S]*?\n140\n(.*)\n")
                    .Groups[1]
                    .Value;
            string before = Sum();

            Assert.Equal("51.0", before);

            table.SetFieldValue(1, 0, 99);

            Assert.Equal("99", table.TextString(1, 0));
            Assert.Equal(before, Sum());
        }
    }
}
