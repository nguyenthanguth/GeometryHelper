using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A table copied by <see cref="DxfEntity.Clone"/> and appended by itself, as many programs copy one: it is given fields
    /// of its own, as AutoCAD 2021's deep clone gives them, so that the original erased leaves them and another drawing has
    /// them too.
    /// </summary>
    public class DxfClonedTableFieldTests
    {
        private static DxfDatabase Read(DxfDatabase db, bool dwg)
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
                return dwg ? DwgReader.Open(stream) : DxfDatabase.Open(stream);
            }
        }

        private static DxfTable Last(DxfDatabase db) => db.ModelSpace.OfType<DxfTable>().Last();

        private static string Words(DxfTable table) =>
            string.Join(";", table.GetFieldCells().Select(c => table.GetFieldCode(c.TopRow, c.LeftColumn, 0)))
            + "|"
            + table.TextString(1, 0)
            + "|"
            + table.TextString(2, 0);

        [Theory]
        [InlineData("AC1018", "own", false)]
        [InlineData("AC1032", "own", false)]
        [InlineData("AC1032", "own", true)]
        [InlineData("AC1021", "another", false)]
        [InlineData("AC1032", "another", false)]
        [InlineData("AC1032", "another", true)]
        public void ATableClonedAndAppended_HasFieldsOfItsOwn(string version, string way, bool erasedFirst)
        {
            var source = new DxfDatabase(version);
            var made = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 3, 2, 10.0, 30.0);
            source.ModelSpace.AppendEntity(made);
            made.SetFormula(1, 0, 0, "=A3+1");
            made.SetFieldValue(1, 0, 3);
            made.SetFieldCode(2, 0, 0, "%<\\AcVar Lastsavedby>%");
            made.SetFieldValue(2, 0, "A-01");
            // Read back, the cells hold no words of their own: the fields do.
            source = Read(source, true);
            DxfTable table = Last(source);
            DxfDatabase target = way == "own" ? source : new DxfDatabase(version);
            string expected = Words(table);
            var clone = (DxfTable)table.Clone();

            if (erasedFirst)
            {
                table.Erase();
            }

            target.ModelSpace.AppendEntity(clone);

            if (!erasedFirst && way == "own")
            {
                Assert.All(clone.GetFieldCells(), c =>
                    Assert.NotEqual(
                        table.FieldPointers().Single(p => p.Row == c.TopRow).Handle,
                        clone.FieldPointers().Single(p => p.Row == c.TopRow).Handle
                    )
                );
            }

            if (!erasedFirst)
            {
                table.Erase();
            }

            Assert.Equal(expected, Words(clone));
            Assert.Equal(expected, Words(Last(Read(target, false))));
            Assert.Equal(expected, Words(Last(Read(target, true))));
        }

        // Cells of the form before R2007 are read empty by AutoCAD 2021 from a DXF of R2007 on: a copy takes the newer form.
        [Theory]
        [InlineData("wblock")]
        [InlineData("clone")]
        public void ATableOfR2004_CopiedIntoANewerDrawing_HasItsCellsInTheNewerForm(string way)
        {
            var source = new DxfDatabase("AC1018");
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 3, 2, 10.0, 30.0);
            source.ModelSpace.AppendEntity(table);
            table.SetValue(1, 0, 7);
            table.SetFormula(2, 0, 0, "=A2+1");
            table.SetFieldValue(2, 0, 8);
            var target = new DxfDatabase("AC1027");

            if (way == "clone")
            {
                target.ModelSpace.AppendEntity(table.Clone());
            }
            else
            {
                source.WblockCloneObjects(new DxfEntity[] { table }, target.ModelSpace);
            }

            DxfTable copy = Last(target);
            Assert.Equal(DxfDataType.String, copy.DataType(1, 0));
            Assert.Equal("7", copy.TextString(1, 0));
            Assert.Equal("=A3+1", copy.GetFormula(2, 0, 0).Replace("=A2", "=A3"));
            copy.SetDataType(1, 0, DxfDataType.Long, DxfUnitType.Unitless);
            Assert.Equal(DxfDataType.Long, Last(Read(target, false)).DataType(1, 0));
        }

        // AutoCAD 2021 reads no field of the form of R2007 in a drawing of R2004, and shows its cell ----.
        [Fact]
        public void TheFieldsOfATableCopiedIntoR2004_AreOfTheFormOfR2004()
        {
            var source = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 3, 2, 10.0, 30.0);
            source.ModelSpace.AppendEntity(table);
            table.SetFormula(1, 0, 0, "=A3+1");
            table.SetFieldValue(1, 0, 3);
            var target = new DxfDatabase("AC1018");

            source.WblockCloneObjects(new DxfEntity[] { table }, target.ModelSpace);

            using (var stream = new MemoryStream())
            {
                target.Save(stream, "AC1018");
                string text = System.Text.Encoding.ASCII.GetString(stream.ToArray()).Replace("\r", string.Empty);
                string field = text.Substring(text.IndexOf("\nFIELD\n  5\n", StringComparison.Ordinal));
                field = field.Substring(0, field.IndexOf("\n  0\n", 1, StringComparison.Ordinal));
                // Of the form of R2004 a value has its type and value alone, no flags (93) before them.
                Assert.DoesNotMatch(@"ACFD_FIELD_VALUE\n 93\n", field);
                Assert.Matches(@"ACFD_FIELD_VALUE\n 90\n", field);
            }

            Assert.Equal("=A3+1", Last(Read(target, false)).GetFormula(1, 0, 0));
            Assert.Equal("=A3+1", Last(Read(target, true)).GetFormula(1, 0, 0));
        }

        // A cell of R2004 holds its text in the groups of the cell alone, which a DWG of R2007 keeps as a value.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATableOfR2004_InADwgOfR2007_KeepsItsWords(bool copied)
        {
            var source = new DxfDatabase("AC1018");
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 3, 2, 10.0, 30.0);
            source.ModelSpace.AppendEntity(table);
            table.SetValue(1, 0, 7);
            table.SetTextString(2, 1, new string('w', 600));
            source = Read(source, false);
            DxfDatabase target = source;

            if (copied)
            {
                target = new DxfDatabase("AC1021");
                source.WblockCloneObjects(new DxfEntity[] { Last(source) }, target.ModelSpace);
            }

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(target, stream, "AC1021");
                stream.Position = 0;
                DxfTable read = Last(DwgReader.Open(stream));
                Assert.Equal("7", read.TextString(1, 0));
                Assert.Equal(new string('w', 600), read.TextString(2, 1));
            }
        }
    }
}
