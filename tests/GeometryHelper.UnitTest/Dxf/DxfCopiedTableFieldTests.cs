using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The fields and formulas of a table's cells, and those of the texts of a block brought along, copied by
    /// <see cref="DxfDatabase.WblockCloneObjects"/>, <c>CloneWithConstraints</c> and <c>Insert</c> as AutoCAD 2021's deep
    /// clone copies them: each copy has fields of its own, a field that reads a copied object reads the copy, and one that
    /// reads an object left behind reads none in another drawing.
    /// </summary>
    public class DxfCopiedTableFieldTests
    {
        private static DxfTable Table(DxfDatabase db) => db.ModelSpace.OfType<DxfTable>().First();

        private static DxfDatabase Source(string version, out DxfTable table)
        {
            var db = new DxfDatabase(version);
            table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 5, 2, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.SetValue(1, 0, 2);
            table.SetFormula(2, 0, 0, "=A2+1");
            table.SetFieldValue(2, 0, 3);
            table.SetFieldCode(3, 0, 0, "%<\\AcVar Lastsavedby>%");
            table.SetFieldValue(3, 0, "A-01");
            table.SetFormula(4, 0, 0, "=A2*3");
            table.SetFieldValue(4, 0, 6);
            return db;
        }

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

        private static string Fields(DxfTable table) =>
            string.Join(
                ";",
                table
                    .GetFieldCells()
                    .Select(c =>
                        c.TopRow.ToString(CultureInfo.InvariantCulture)
                        + " "
                        + table.GetFieldCode(c.TopRow, c.LeftColumn, 0)
                        + " = "
                        + table.TextString(c.TopRow, c.LeftColumn)
                    )
            );

        public static IEnumerable<object[]> Ways() =>
            from version in new[] { "AC1021", "AC1024", "AC1032" }
            from way in new[] { "wblock", "constraints", "insert", "own" }
            select new object[] { version, way };

        [Theory]
        [MemberData(nameof(Ways))]
        public void ATableCopied_KeepsItsFieldsAndFormulas(string version, string way)
        {
            DxfDatabase source = Source(version, out DxfTable table);
            var target = way == "own" ? source : new DxfDatabase(version);

            if (way == "insert")
            {
                target.Insert(GeoTransform3.Identity, source, false);
            }
            else if (way == "constraints")
            {
                source.CloneWithConstraints(
                    new DxfEntity[] { table },
                    target.ModelSpace,
                    GeoTransform3.Identity,
                    out _
                );
            }
            else
            {
                source.WblockCloneObjects(new DxfEntity[] { table }, target.ModelSpace);
            }

            DxfTable copy = target.ModelSpace.OfType<DxfTable>().Last();
            string expected = Fields(table);
            Assert.Contains("\\AcExpr (A2+1) = 3", expected, StringComparison.Ordinal);

            foreach (DxfDatabase db in new[] { target, Read(target, false), Read(target, true) })
            {
                DxfTable read = db.ModelSpace.OfType<DxfTable>().Last();
                Assert.Equal(expected, Fields(read));
                Assert.Equal("=A2+1", read.GetFormula(2, 0, 0));
                Assert.Equal(3, read.GetValue(2, 0, 0));
                Assert.Equal("=A2*3", read.GetFormula(4, 0, 0));
            }

            // The copy's fields are its own: the original erased, they stay.
            table.Erase();
            Assert.Equal(expected, Fields(copy));
            Assert.Equal(expected, Fields(Read(target, false).ModelSpace.OfType<DxfTable>().Last()));
        }

        // A field of an object's radius, as AutoCAD writes one: the object by its handle (331, and its ObjectPropertyId).
        private static DxfFieldDraft RadiusOf(DxfCircle circle)
        {
            var draft = new DxfFieldDraft
            {
                Evaluator = "AcObjProp",
                Code = "\\AcObjProp Object(%<\\_ObjIdx 0>%).Radius",
            };
            draft.Objects.Add(circle.Handle);
            draft.Data.Add(
                new KeyValuePair<string, DxfFieldValue>("ObjectPropertyId", DxfFieldValue.Object(circle.Handle))
            );
            return draft;
        }

        private static string[] Read(DxfEntity text) =>
            text.GetField()
                .GetChildren()
                .Concat(new[] { text.GetField() })
                .SelectMany(f => f.ToDraft().Objects)
                .ToArray();

        private static DxfDBText Text(DxfDatabase db, DxfCircle circle, double y)
        {
            var text = new DxfDBText
            {
                TextString = "5",
                Position = new GeoPoint3(0.0, y, 0.0),
                Height = 2.5,
            };
            db.ModelSpace.AppendEntity(text);
            text.SetField("TEXT", RadiusOf(circle));
            return text;
        }

        // AutoCAD 2021's WblockCloneObjects of a circle and two texts, one reading it and one reading a circle left behind:
        // the first copy read the circle's copy, the second none (331 0); within the drawing the second kept the circle.
        [Theory]
        [InlineData("another")]
        [InlineData("own")]
        public void AFieldThatReadsAnObject_ReadsItsCopy_OrNoneInAnotherDrawingWhereItWasLeftBehind(string way)
        {
            var source = new DxfDatabase("AC1032");
            var taken = new DxfCircle(new GeoPoint3(0, 0, 0), GeoVector3.ZAxis, 5.0);
            var left = new DxfCircle(new GeoPoint3(20, 0, 0), GeoVector3.ZAxis, 7.0);
            source.ModelSpace.AppendEntity(taken);
            source.ModelSpace.AppendEntity(left);
            DxfDBText first = Text(source, taken, -20);
            DxfDBText second = Text(source, left, -30);
            DxfDatabase target = way == "own" ? source : new DxfDatabase("AC1032");

            IReadOnlyList<DxfEntity> copies = source.WblockCloneObjects(
                new DxfEntity[] { taken, first, second },
                target.ModelSpace
            );

            Assert.Equal(new[] { ((DxfCircle)copies[0]).Handle }, Read(copies[1]));
            Assert.Equal(new[] { way == "own" ? left.Handle : "0" }, Read(copies[2]));
            Assert.Equal(new[] { taken.Handle }, Read(first));
        }

        [Fact]
        public void TheFieldOfATextInABlockBroughtAlong_ComesWithIt()
        {
            var source = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "STAMP" };
            source.BlockTable.Add(block);
            var text = new DxfMText { Contents = "x" };
            block.AppendEntity(text);
            text.SetField(new DxfField("By %<\\AcVar Lastsavedby>%", true));
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            source.ModelSpace.AppendEntity(insert);
            var target = new DxfDatabase("AC1032");

            source.WblockCloneObjects(new DxfEntity[] { insert }, target.ModelSpace);

            DxfMText copy = target.BlockTable["STAMP"].OfType<DxfMText>().Single();
            Assert.Equal("By %<\\AcVar Lastsavedby>%", copy.GetMTextWithFieldCodes());
            DxfMText back = Read(target, true).BlockTable["STAMP"].OfType<DxfMText>().Single();
            Assert.Equal("By %<\\AcVar Lastsavedby>%", back.GetMTextWithFieldCodes());
        }

        // AutoCAD keeps the field of a table's cell under the MTEXT of the table's block that shows it, not under the table.
        [Theory]
        [InlineData("another")]
        [InlineData("own")]
        public void AFieldOfACellThatTheTablesBlockHolds_IsCopiedWithTheTable(string way)
        {
            DxfDatabase source = Source("AC1032", out DxfTable table);
            table.RecomputeTableBlock();
            string cell = table.FieldPointers()[0].Handle;
            DxfMText words = table.BlockTableRecord.OfType<DxfMText>().First(t => t.Contents.Length > 0);
            DxfField.WriteCopy(words.FieldDictionary(true), "TEXT", (DxfField)source.GetObject(cell));
            table.PointFields(new[] { (2, 0, words.GetField().Handle) });
            DxfDatabase target = way == "own" ? source : new DxfDatabase("AC1032");

            source.WblockCloneObjects(new DxfEntity[] { table }, target.ModelSpace);

            DxfTable copy = target.ModelSpace.OfType<DxfTable>().Last();
            Assert.Equal("=A2+1", copy.GetFormula(2, 0, 0));
            Assert.NotEqual(words.GetField().Handle, copy.FieldPointers()[0].Handle);
            Assert.Equal("=A2+1", Read(target, true).ModelSpace.OfType<DxfTable>().Last().GetFormula(2, 0, 0));
        }

        [Fact]
        public void ATableCopiedIntoADrawingOlderThanR2004_KeepsItsWords_AndNoPointerToAField()
        {
            DxfDatabase source = Source("AC1032", out DxfTable table);
            var target = new DxfDatabase("AC1015");

            source.WblockCloneObjects(new DxfEntity[] { table }, target.ModelSpace);

            DxfTable copy = target.ModelSpace.OfType<DxfTable>().Single();
            Assert.Empty(copy.GetFieldCells());
            Assert.Equal("A-01", copy.TextString(3, 0));
        }

        // AutoCAD 2021's deep clone, WblockCloneObjects and Insert of a table linked over (1, 0) to (2, 0) each gave a copy
        // linked there, to the DATALINK Parts, which the other drawing was given.
        [Theory]
        [InlineData("wblock")]
        [InlineData("insert")]
        [InlineData("own")]
        public void ALinkedTableCopied_KeepsItsDataLink(string way)
        {
            DxfDatabase source = DxfDatabase.Parse(DxfTableDataLinkTests.Linked(DxfDimensionDrawings.R2018, 2));
            var table = new DxfTable(new GeoPoint3(100.0, 0.0, 0.0), 4, 3, 9.0, 30.0);
            source.ModelSpace.AppendEntity(table);
            table.SetTextString(1, 0, "a");
            table.SetDataLink(new DxfCellRange(1, 0, 2, 0), (DxfDataLink)source.DataLinkDictionary["Parts"]);
            DxfDatabase target = way == "own" ? source : new DxfDatabase("AC1032");

            if (way == "insert")
            {
                target.Insert(GeoTransform3.Identity, source, false);
            }
            else
            {
                source.WblockCloneObjects(new DxfEntity[] { table }, target.ModelSpace);
            }

            foreach (DxfDatabase db in new[] { target, Read(target, false), Read(target, true) })
            {
                DxfTable copy = db.ModelSpace.OfType<DxfTable>().Last();
                Assert.Equal("Parts", Assert.Single(copy.GetDataLink()).Name);
                Assert.Equal(new DxfCellRange(1, 0, 2, 0), copy.GetDataLinkRange(2, 0));
                Assert.Equal("a", copy.TextString(1, 0));
            }
        }

        [Theory]
        [InlineData("another")]
        [InlineData("own")]
        public void ABlockCellsAttributeValues_GoWithTheCopy(string way)
        {
            var source = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "TAG" };
            source.BlockTable.Add(block);
            var definition = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), "x", "N", "N", null);
            block.AppendEntity(definition);
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 3, 2, 10.0, 30.0);
            source.ModelSpace.AppendEntity(table);
            table.SetBlockTableRecord(2, 0, block, false);
            table.SetBlockAttributeValue(2, 0, definition, "A-7");
            DxfDatabase target = way == "own" ? source : new DxfDatabase("AC1032");

            source.WblockCloneObjects(new DxfEntity[] { table }, target.ModelSpace);

            foreach (DxfDatabase db in new[] { target, Read(target, false), Read(target, true) })
            {
                DxfTable copy = db.ModelSpace.OfType<DxfTable>().Last();
                DxfAttributeDefinition of = db.BlockTable["TAG"].OfType<DxfAttributeDefinition>().Single();
                Assert.Equal("A-7", copy.GetBlockAttributeValue(2, 0, of));
            }
        }
    }
}
