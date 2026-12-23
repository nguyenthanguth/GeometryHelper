using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A block properties table read, changed, audited and removed, as AutoCAD 2021's BTABLE does. The faults of the audit
    /// are those AutoCAD 2021's <c>Audit</c> found on faulty copies of the table of its Parking sample.
    /// </summary>
    public class DxfBlockPropertiesTableEditTests
    {
        private static DxfDatabase Reopened(DxfDatabase db) => DxfDatabase.Parse(db.ToText());

        private static DxfDatabase Plate(
            out DxfBlockTableRecord block,
            out DxfBlockLinearParameter width,
            out DxfBlockLinearParameter height,
            out DxfAttributeDefinition mark
        ) => DxfDynamicBlockD26Tests.Plate(true, out block, out width, out height, out mark);

        private static List<DxfItem> Nodes(DxfBlockTableRecord block)
        {
            DxfDBObject graph = block.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK");
            return graph
                .Item.Groups.Where(g => g.TypeCode == 360)
                .Select(g => graph.Item.File.ObjectItem(g.Value))
                .ToList();
        }

        private static DxfItem TableNode(DxfBlockTableRecord block) =>
            Nodes(block).Single(n => n.Type == "BLOCKPROPERTIESTABLE");

        private static bool HasReactor(DxfItem target, DxfItem table) =>
            target.Groups.Any(g => g.TypeCode == 330 && DxfDatabase.SameHandle(g.Value.Trim(), table.Handle));

        private static DxfItem Item(DxfBlockTableRecord block, string handle) => block.File.ObjectItem(handle);

        private static void Set(DxfBlockTableRecord block, DxfBlockPropertiesTable table) =>
            block.SetBlockPropertiesTable(table.Name, table.Description, table.MustMatch, table.Columns, table.Rows);

        private static List<string> Cells(DxfBlockPropertiesTable table) =>
            table.Rows.Select(r => string.Join("|", r.Values.Select(v => v ?? "-"))).ToList();

        private static short RowOf(DxfBlockReference insert, string name = "Block Table1") =>
            (short)insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value;

        private static void SetRow(DxfBlockReference insert, int row) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Block Table1").Value =
                (short)row;

        private static DxfBlockReference Insert(DxfDatabase db) => db.ModelSpace.OfType<DxfBlockReference>().First();

        // ---- 1. what a column is ------------------------------------------------------------------------------------------------

        [Fact]
        public void ATableRead_SaysWhatEachColumnSets()
        {
            DxfDatabase db = Plate(
                out _,
                out DxfBlockLinearParameter width,
                out DxfBlockLinearParameter height,
                out DxfAttributeDefinition mark
            );
            DxfBlockPropertiesTable table = Reopened(db).BlockTable["PLATE"].BlockPropertiesTable;

            Assert.Equal(
                new[]
                {
                    DxfBlockPropertiesTableColumnKind.Distance,
                    DxfBlockPropertiesTableColumnKind.Distance,
                    DxfBlockPropertiesTableColumnKind.Attribute,
                },
                table.Columns.Select(c => c.Kind)
            );
            Assert.Equal(new[] { "Width", "Height", "MARK" }, table.Columns.Select(c => c.Name));
            Assert.Equal(new[] { width.Handle, height.Handle, mark.Handle }, table.Columns.Select(c => c.Handle));
            Assert.Equal(string.Empty, table.Description);
            Assert.All(table.Columns, c => Assert.Null(c.UnmatchedValue));
        }

        [Fact]
        public void ATableHandedBackAsRead_LeavesTheFileAsItWas()
        {
            DxfDatabase db = Reopened(Plate(out _, out _, out _, out _));
            DxfBlockTableRecord block = db.BlockTable["PLATE"];
            string before = db.ToText();

            Set(block, block.BlockPropertiesTable);

            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void AColumnOfAConstraintParameter_IsKeptWhileTheRestChanges()
        {
            DxfDatabase db = DxfDynamicBlockD27Tests.Rectangle(table: true);
            DxfBlockTableRecord block = db.BlockTable["RECT"];
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;

            Assert.All(table.Columns, c => Assert.Equal(DxfBlockPropertiesTableColumnKind.Other, c.Kind));
            string before = db.ToText();
            Set(block, table);
            Assert.Equal(before, db.ToText());

            var rows = table.Rows.ToList();
            rows.Add(new DxfBlockPropertiesTableRow(300.0, 90.0));
            block.SetBlockPropertiesTable(
                table.Name,
                table.Description,
                table.MustMatch,
                table.Columns.Reverse(),
                rows.Select(r => new DxfBlockPropertiesTableRow(r.Values.Reverse().ToArray()))
            );

            DxfBlockPropertiesTable changed = Reopened(db).BlockTable["RECT"].BlockPropertiesTable;
            Assert.Equal(table.ColumnNames.Reverse(), changed.ColumnNames);
            Assert.Equal("90|300", Cells(changed).Last());
        }

        // ---- 2. changing -------------------------------------------------------------------------------------------------------

        [Fact]
        public void TheRowsChanged_AreReadBack_AndAPlacedInsertReadsItsRowAnew()
        {
            DxfDatabase db = Plate(out DxfBlockTableRecord block, out _, out _, out _);
            SetRow(Insert(db), 1);
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;

            block.SetBlockPropertiesTable(
                table.Name,
                table.Description,
                false,
                table.Columns,
                new[] { table.Rows[1], table.Rows[0], new DxfBlockPropertiesTableRow(300.0, 90.0, "P300") }
            );

            Assert.Equal(new[] { "200|80|P200", "100|50|P100", "300|90|P300" }, Cells(block.BlockPropertiesTable));
            Assert.Equal((short)0, RowOf(Insert(db)));
            DxfDatabase again = Reopened(db);
            Assert.Equal((short)0, RowOf(Insert(again)));
            SetRow(Insert(again), 2);
            Assert.Equal("P300", Insert(again).AttributeCollection.Cast<DxfAttributeReference>().Single().TextString);
        }

        [Fact]
        public void ARowsIdentifier_StaysWithTheRow_AndTheNextOneIsOneAboveTheLast()
        {
            Plate(out DxfBlockTableRecord block, out _, out _, out _);
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;

            block.SetBlockPropertiesTable(
                table.Name,
                table.Description,
                false,
                table.Columns,
                new[] { table.Rows[2], new DxfBlockPropertiesTableRow(300.0, 90.0, "P300"), table.Rows[0] }
            );

            List<DxfTypedValue> own = TableNode(block)
                .Groups.SkipWhile(g => !(g.TypeCode == 100 && g.Value == "AcDbBlockPropertiesTable"))
                .ToList();
            List<string> after92 = own.SkipWhile(g => g.TypeCode != 92)
                .Where(g => g.TypeCode == 90 || g.TypeCode == 93)
                .Select(g => g.TypeCode + ":" + g.Value.Trim())
                .ToList();
            Assert.Equal(new[] { "90:2", "90:3", "90:0", "93:4" }, after92);
        }

        [Fact]
        public void AColumnTakenOut_TakesItsTiesWithIt_AndTheParameterCanThenBeErased()
        {
            DxfDatabase db = Plate(
                out DxfBlockTableRecord block,
                out DxfBlockLinearParameter width,
                out DxfBlockLinearParameter height,
                out DxfAttributeDefinition mark
            );
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            Assert.True(HasReactor(Item(block, width.Handle), TableNode(block)));

            block.SetBlockPropertiesTable(
                table.Name,
                table.Description,
                false,
                new[] { table.Columns[1] },
                new[] { new DxfBlockPropertiesTableRow(50.0), new DxfBlockPropertiesTableRow(80.0) }
            );

            Assert.False(HasReactor(Item(block, width.Handle), TableNode(block)));
            Assert.True(HasReactor(Item(block, height.Handle), TableNode(block)));
            Assert.False(HasReactor(mark.Item, TableNode(block)));
            Assert.Equal(new[] { "Height" }, Reopened(db).BlockTable["PLATE"].BlockPropertiesTable.ColumnNames);
            DxfDynamicBlockWriter.Erase(block, width.Node);
            Assert.Throws<NotSupportedException>(() => DxfDynamicBlockWriter.Erase(block, height.Node));
        }

        [Fact]
        public void ColumnsAddedAndReordered_TieTheTableToItsParameters_AsATableWrittenSo()
        {
            DxfDatabase db = Plate(
                out DxfBlockTableRecord block,
                out DxfBlockLinearParameter width,
                out DxfBlockLinearParameter height,
                out DxfAttributeDefinition mark
            );
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            block.SetBlockPropertiesTable(
                table.Name,
                table.Description,
                false,
                new[] { table.Columns[1] },
                new[] { new DxfBlockPropertiesTableRow(50.0) }
            );

            block.SetBlockPropertiesTable(
                table.Name,
                table.Description,
                false,
                new[]
                {
                    DxfBlockPropertiesTableColumn.Attribute(mark),
                    DxfBlockPropertiesTableColumn.Distance(height),
                    DxfBlockPropertiesTableColumn.Distance(width),
                },
                new[]
                {
                    new DxfBlockPropertiesTableRow("A", 50.0, 100.0),
                    new DxfBlockPropertiesTableRow("B", 80.0, 200.0),
                }
            );

            Assert.True(HasReactor(Item(block, width.Handle), TableNode(block)));
            Assert.True(HasReactor(mark.Item, TableNode(block)));
            DxfDatabase again = Reopened(db);
            DxfBlockReference insert = Insert(again);
            SetRow(insert, 1);
            Assert.Equal((short)1, RowOf(insert));
            Assert.Equal("B", insert.AttributeCollection.Cast<DxfAttributeReference>().Single().TextString);
            Assert.Equal(
                200.0,
                (double)insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value,
                9
            );
        }

        [Fact]
        public void TheNameTheDescriptionMustMatchAndTheValueOfNoMatch_AreChanged()
        {
            DxfDatabase db = DxfDynamicBlockD27Tests.Rectangle(table: true);
            DxfBlockTableRecord block = db.BlockTable["RECT"];
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;

            block.SetBlockPropertiesTable(
                "Sizes",
                "The sizes we make",
                true,
                new[] { table.Columns[0].WithUnmatchedValue(123.0), table.Columns[1] },
                table.Rows
            );

            DxfBlockPropertiesTable read = Reopened(db).BlockTable["RECT"].BlockPropertiesTable;
            Assert.Equal("Sizes", read.Name);
            Assert.Equal("The sizes we make", read.Description);
            Assert.True(read.MustMatch);
            Assert.Equal(123.0, read.Columns[0].UnmatchedValue);
            Assert.Null(read.Columns[1].UnmatchedValue);

            DxfBlockPropertiesTable held = block.BlockPropertiesTable;
            block.SetBlockPropertiesTable(held.Name, held.Description, false, held.Columns, held.Rows);
            Assert.False(block.BlockPropertiesTable.MustMatch);
        }

        [Fact]
        public void AChangeTakenBack_GivesTheFileByteForByte()
        {
            DxfDatabase db = Reopened(Plate(out _, out _, out _, out _));
            DxfBlockTableRecord block = db.BlockTable["PLATE"];
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            string before = db.ToText();

            block.SetBlockPropertiesTable(
                "Sizes",
                "d",
                true,
                table.Columns,
                new[] { table.Rows[0], new DxfBlockPropertiesTableRow(300.0, 90.0, "P300") }
            );
            Assert.NotEqual(before, db.ToText());
            Set(block, table);

            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void AStateOfTheUndoList_GivesTheFileByteForByte()
        {
            DxfDatabase db = Reopened(Plate(out _, out _, out _, out _));
            var state = new MemoryStream();
            db.SaveState(state);
            DxfBlockTableRecord block = db.BlockTable["PLATE"];
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;

            block.SetBlockPropertiesTable("Sizes", null, false, new[] { table.Columns[0] }, Rows(100, 200));
            var changed = new MemoryStream();
            db.SaveState(changed);
            Assert.NotEqual(state.ToArray(), changed.ToArray());

            DxfDatabase back = DxfDatabase.Open(new MemoryStream(state.ToArray()));
            var again = new MemoryStream();
            back.SaveState(again);
            Assert.Equal(state.ToArray(), again.ToArray());
        }

        private static DxfBlockPropertiesTableRow[] Rows(params double[] values) =>
            values.Select(v => new DxfBlockPropertiesTableRow(v)).ToArray();

        [Fact]
        public void AChangeRefused_NamesTheRowAndTheColumn_AndWritesNothing()
        {
            DxfDatabase db = Plate(out DxfBlockTableRecord block, out _, out _, out _);
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            string before = db.ToText();

            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                block.SetBlockPropertiesTable(
                    table.Name,
                    table.Description,
                    false,
                    table.Columns,
                    new[] { table.Rows[0], new DxfBlockPropertiesTableRow(200.0, "tall", "P") }
                )
            );
            Assert.Contains("The row 1 gives Height a text, not a number.", refused.Message);
            Assert.Throws<ArgumentException>(() =>
                block.SetBlockPropertiesTable(table.Name, null, false, table.Columns, new DxfBlockPropertiesTableRow[0])
            );
            Assert.Throws<ArgumentException>(() =>
                block.SetBlockPropertiesTable(
                    table.Name,
                    null,
                    false,
                    new[] { table.Columns[0], table.Columns[0] },
                    new[] { new DxfBlockPropertiesTableRow(1.0, 1.0) }
                )
            );
            Assert.Throws<ArgumentException>(() =>
                block.SetBlockPropertiesTable("Width", null, false, table.Columns, table.Rows)
            );
            Assert.Throws<ArgumentException>(() =>
                block.SetBlockPropertiesTable(" ", null, false, table.Columns, table.Rows)
            );
            Assert.Throws<ArgumentException>(() =>
                block.SetBlockPropertiesTable(
                    table.Name,
                    null,
                    false,
                    new[] { table.Columns[0].WithUnmatchedValue("x"), table.Columns[1], table.Columns[2] },
                    table.Rows
                )
            );
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void AColumnOfAParameterErasedSince_IsRefused()
        {
            DxfDatabase db = Plate(out DxfBlockTableRecord block, out DxfBlockLinearParameter width, out _, out _);
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            block.SetBlockPropertiesTable(table.Name, null, false, new[] { table.Columns[1] }, Rows(50));
            DxfDynamicBlockWriter.Erase(block, width.Node);
            string before = db.ToText();

            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                block.SetBlockPropertiesTable(table.Name, null, false, new[] { table.Columns[0] }, Rows(100))
            );

            Assert.Contains("Width is no longer in the evaluation graph", refused.Message);
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void ABlockOfNoTable_IsRefusedAChange_AndRemovingSaysThereWasNone()
        {
            DxfDynamicBlockD26Tests.Plate(false, out DxfBlockTableRecord block, out var width, out _, out _);

            Assert.False(block.RemoveBlockPropertiesTable());
            Assert.Throws<InvalidOperationException>(() =>
                block.SetBlockPropertiesTable(
                    "Block Table1",
                    null,
                    false,
                    new[] { DxfBlockPropertiesTableColumn.Distance(width) },
                    Rows(100)
                )
            );
        }

        // ---- 5. audit ----------------------------------------------------------------------------------------------------------

        [Fact]
        public void TheAudit_ListsEachFaultByItsRowAndColumn()
        {
            Plate(out DxfBlockTableRecord block, out _, out _, out _);
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;

            IReadOnlyList<DxfBlockPropertiesTableFault> faults = block.AuditBlockPropertiesTable(
                table.Columns,
                new[]
                {
                    new DxfBlockPropertiesTableRow(100.0, 50.0, "P100"),
                    new DxfBlockPropertiesTableRow(null, null, null),
                    new DxfBlockPropertiesTableRow(null, -7.0, 3.0),
                    new DxfBlockPropertiesTableRow("x", 50.0, null),
                    new DxfBlockPropertiesTableRow(100.0, 50.0, "P100"),
                    new DxfBlockPropertiesTableRow(100.0, 50.0),
                },
                false
            );

            Assert.Equal(
                new[]
                {
                    "InvalidCell 1 0",
                    "InvalidCell 1 1",
                    "InvalidCell 2 0",
                    "NotInValueSet 2 1",
                    "InvalidCell 2 2",
                    "InvalidCell 3 0",
                    "DuplicateRow 4 -1",
                    "InvalidCell 5 -1",
                },
                faults.Select(f => f.Kind + " " + f.Row + " " + f.Column)
            );
            Assert.All(faults, f => Assert.StartsWith("The row " + f.Row + " ", f.Message));
            Assert.Empty(block.AuditBlockPropertiesTable(table.Columns, table.Rows, false));
        }

        [Fact]
        public void TheAudit_NamesAValueOutsideTheValueSet_AndAValueOfNoMatchOfAnotherKind()
        {
            DxfDatabase db = DxfDynamicBlockD27Tests.Rectangle(
                widths: DxfBlockParameterValueSet.Increments(100, 300, 50),
                table: false
            );
            DxfBlockTableRecord block = db.BlockTable["RECT"];
            var plate = DxfDynamicBlockD26Tests.Plate(false, out DxfBlockTableRecord other, out _, out _, out _);
            DxfBlockLinearParameter length = other.AddLinearParameter(
                "Length",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -30,
                DxfBlockParameterValueSet.Increments(100, 300, 50)
            );
            var columns = new[] { DxfBlockPropertiesTableColumn.Distance(length).WithUnmatchedValue("x") };

            IReadOnlyList<DxfBlockPropertiesTableFault> faults = other.AuditBlockPropertiesTable(
                columns,
                Rows(150, 170),
                false
            );

            Assert.Equal(
                new[] { "InvalidUnmatchedValue -1 0", "NotInValueSet 1 0" },
                faults.Select(f => f.Kind + " " + f.Row + " " + f.Column)
            );
            Assert.NotNull(plate);
            Assert.NotNull(block);
        }

        [Fact]
        public void ATableToMatch_OfNoRowOfTheBlocksOwnValues_IsAFault_AndRefused()
        {
            Plate(out DxfBlockTableRecord block, out _, out _, out _);
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            var others = new[] { table.Rows[1], table.Rows[2] };

            Assert.Empty(block.AuditBlockPropertiesTable(table.Columns, table.Rows, true));
            Assert.Empty(block.AuditBlockPropertiesTable(table.Columns, others, false));
            DxfBlockPropertiesTableFault fault = Assert.Single(
                block.AuditBlockPropertiesTable(table.Columns, others, true)
            );
            Assert.Equal(DxfBlockPropertiesTableFaultKind.NoMatchingRow, fault.Kind);
            Assert.Equal(-1, fault.Row);

            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                block.SetBlockPropertiesTable(table.Name, null, true, table.Columns, others)
            );
            Assert.Contains("must match a row", refused.Message);
        }

        // ---- 3. removing -------------------------------------------------------------------------------------------------------

        [Fact]
        public void ATableRemoved_LeavesNoNodeRecordOrTie_AndAnotherCanBeAdded()
        {
            DxfDatabase db = Plate(
                out DxfBlockTableRecord block,
                out DxfBlockLinearParameter width,
                out DxfBlockLinearParameter height,
                out DxfAttributeDefinition mark
            );
            SetRow(Insert(db), 1);
            DxfItem table = TableNode(block);
            int nodes = Nodes(block).Count;

            Assert.True(block.RemoveBlockPropertiesTable());

            Assert.Null(block.BlockPropertiesTable);
            Assert.Equal(nodes - 4, Nodes(block).Count);
            DxfDatabase again = Reopened(db);
            Assert.DoesNotContain(
                "BLOCKPROPERTIESTABLE\r\n  5",
                again.ToText().Replace("\r\n", "\n").Replace("\n", "\r\n")
            );
            Assert.Null(again.BlockTable["PLATE"].BlockPropertiesTable);
            Assert.DoesNotContain(Insert(again).DynamicBlockReferencePropertyCollection, p =>
                p.PropertyName == "Block Table1"
            );

            foreach (DxfItem target in new[] { Item(block, width.Handle), Item(block, height.Handle), mark.Item })
            {
                Assert.False(HasReactor(target, table));
            }

            Assert.Empty(
                block
                    .ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK")
                    .GetXDataForApplication("AcadBPTGraphNodeId")
                    ?.Skip(1)
                    ?? Enumerable.Empty<DxfTypedValue>()
            );
            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -20, 0),
                DxfDynamicBlockD26Tests.Columns(width, height, mark),
                DxfDynamicBlockD26Tests.Rows()
            );
            Assert.Equal(3, block.BlockPropertiesTable.Rows.Count);
        }

        // ---- 6. with a lookup and with a visibility state ----------------------------------------------------------------------

        [Fact]
        public void ATableBesideALookupAndAVisibilityState_IsChangedAndRemoved_AndTheyStay()
        {
            DxfDatabase db = Plate(
                out DxfBlockTableRecord block,
                out DxfBlockLinearParameter width,
                out _,
                out DxfAttributeDefinition mark
            );
            block.AddVisibilityParameter(
                "Look",
                null,
                new GeoPoint3(0, 60, 0),
                new[]
                {
                    new DxfBlockVisibilityState("A", new DxfEntity[] { block.OfType<DxfLine>().First() }),
                    new DxfBlockVisibilityState("B", new DxfEntity[0]),
                }
            );
            block.AddLookupParameter(
                "Size",
                null,
                new GeoPoint3(0, 70, 0),
                new[] { DxfBlockLookupInput.Distance(width) },
                new[] { new DxfBlockLookupRow("Small", 100), new DxfBlockLookupRow("Large", 200) }
            );
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;

            block.SetBlockPropertiesTable(
                table.Name,
                null,
                false,
                new[] { table.Columns[0], DxfBlockPropertiesTableColumn.Visibility(block) },
                new[] { new DxfBlockPropertiesTableRow(100.0, "A"), new DxfBlockPropertiesTableRow(200.0, "B") }
            );

            DxfDatabase again = Reopened(db);
            DxfBlockReference insert = Insert(again);
            SetRow(insert, 1);
            Assert.Equal(
                new[] { "Block Table1=1", "Look=B", "Size=Large" },
                insert
                    .DynamicBlockReferencePropertyCollection.Where(p =>
                        p.PropertyName == "Block Table1" || p.PropertyName == "Look" || p.PropertyName == "Size"
                    )
                    .Select(p => p.PropertyName + "=" + p.Value)
                    .OrderBy(s => s, StringComparer.Ordinal)
            );
            Assert.Equal(
                new[] { DxfBlockPropertiesTableColumnKind.Distance, DxfBlockPropertiesTableColumnKind.Visibility },
                again.BlockTable["PLATE"].BlockPropertiesTable.Columns.Select(c => c.Kind)
            );

            Assert.True(block.RemoveBlockPropertiesTable());

            DxfBlockReference left = Insert(Reopened(db));
            Assert.Contains(left.DynamicBlockReferencePropertyCollection, p => p.PropertyName == "Size");
            Assert.Contains(left.DynamicBlockReferencePropertyCollection, p => p.PropertyName == "Look");
        }

        // AutoCAD 2021 takes a column of a parameter of two properties by its 170, the property's place, not by its
        // connection: of 170 0 it set DX to the DY column's cell, and a polar parameter's distance to its angle column's.
        [Fact]
        public void AColumnOfTheSecondPropertyOfItsParameter_IsWrittenOfThatPlace()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "PEG", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var arm = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            block.AppendEntity(arm);
            DxfBlockXYParameter xy = block.AddXYParameter(
                "DX",
                null,
                "DY",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 10, 0),
                null,
                null
            );
            block.AddMoveAction(xy, new DxfEntity[] { arm });
            DxfBlockPolarParameter polar = block.AddPolarParameter(
                "Reach",
                null,
                "Swing",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                10,
                null,
                null
            );
            var columns = new[]
            {
                DxfBlockPropertiesTableColumn.X(xy),
                DxfBlockPropertiesTableColumn.Y(xy),
                DxfBlockPropertiesTableColumn.Distance(polar),
                DxfBlockPropertiesTableColumn.Angle(polar),
            };

            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -20, 0),
                columns,
                new[] { new DxfBlockPropertiesTableRow(10.0, 10.0, 100.0, 0.0) }
            );

            Assert.Equal(new[] { "0", "1", "0", "1" }, Places(db));

            // and of a column added again from a table read
            DxfDatabase again = Reopened(db);
            DxfBlockTableRecord peg = again.BlockTable["PEG"];
            DxfBlockPropertiesTable read = peg.BlockPropertiesTable;
            peg.RemoveBlockPropertiesTable();
            peg.AddBlockPropertiesTable(new GeoPoint3(0, -20, 0), read.Columns, read.Rows);

            Assert.Equal(new[] { "0", "1", "0", "1" }, Places(again));
        }

        [Fact]
        public void ATableWrittenOfPlacesNought_IsPutRightWhenItIsSet()
        {
            // The library wrote 0 at every place before: AutoCAD 2021 put the DY cells into DX.
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "PEG", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            DxfBlockXYParameter xy = block.AddXYParameter(
                "DX",
                null,
                "DY",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 10, 0),
                null,
                null
            );
            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -20, 0),
                new[] { DxfBlockPropertiesTableColumn.X(xy), DxfBlockPropertiesTableColumn.Y(xy) },
                new[] { new DxfBlockPropertiesTableRow(10.0, 10.0) }
            );
            string[] lines = db.ToText().Split('\n');
            int y = Array.FindLastIndex(lines, l => l.Trim() == "UpdatedDistanceY");
            Assert.Equal("1", lines[y - 6].Trim());
            lines[y - 6] = lines[y - 6].Replace("1", "0");
            DxfDatabase old = DxfDatabase.Parse(string.Join("\n", lines));
            Assert.Equal(new[] { "0", "0" }, Places(old));

            Set(old.BlockTable["PEG"], old.BlockTable["PEG"].BlockPropertiesTable);

            Assert.Equal(new[] { "0", "1" }, Places(old));
        }

        [Theory]
        [InlineData(-1E-6)]
        [InlineData(-1.0)]
        [InlineData(7.0)]
        public void TheAudit_NamesAnAngleOutsideATurn_AsAutoCADDid(double angle)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "PEG", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            DxfBlockRotationParameter turn = block.AddRotationParameter(
                "Turn",
                null,
                new GeoPoint3(0, 0, 0),
                20,
                0,
                null
            );
            var columns = new[] { DxfBlockPropertiesTableColumn.Angle(turn) };
            var good = new[] { new DxfBlockPropertiesTableRow(0.0), new DxfBlockPropertiesTableRow(2.0 * Math.PI) };

            Assert.Empty(block.AuditBlockPropertiesTable(columns, good, false));
            DxfBlockPropertiesTableFault fault = Assert.Single(
                block.AuditBlockPropertiesTable(
                    columns,
                    new[] { new DxfBlockPropertiesTableRow(0.5), new DxfBlockPropertiesTableRow(angle) },
                    false
                )
            );

            Assert.Equal(DxfBlockPropertiesTableFaultKind.NotInValueSet, fault.Kind);
            Assert.Equal(1, fault.Row);
            Assert.Equal(0, fault.Column);
        }

        [Fact]
        public void ARenamedState_IsRenamedInTheTable_AndAColumnReadBeforeTakesTheStatesThereAre()
        {
            DxfDatabase db = Plate(out DxfBlockTableRecord block, out DxfBlockLinearParameter width, out _, out _);
            block.RemoveBlockPropertiesTable();
            DxfEntity edge = block.OfType<DxfLine>().First();
            block.AddVisibilityParameter(
                "Look",
                null,
                new GeoPoint3(0, -40, 0),
                new[]
                {
                    new DxfBlockVisibilityState("Open", new[] { edge }),
                    new DxfBlockVisibilityState("Closed", new DxfEntity[0]),
                }
            );
            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -20, 0),
                new[]
                {
                    DxfBlockPropertiesTableColumn.Distance(width),
                    DxfBlockPropertiesTableColumn.Visibility(block),
                },
                new[] { new DxfBlockPropertiesTableRow(100.0, "Open"), new DxfBlockPropertiesTableRow(200.0, "Closed") }
            );
            DxfBlockPropertiesTable before = block.BlockPropertiesTable;

            DxfBlockVisibility.Rename(block, "Closed", "Shut");

            DxfBlockPropertiesTable after = Reopened(db).BlockTable["PLATE"].BlockPropertiesTable;
            Assert.Equal(new[] { "100|Open", "200|Shut" }, Cells(after));

            // rows and columns read before the state was renamed name a state there is not
            var refused = Assert.Throws<ArgumentException>(() => Set(block, before));
            Assert.Contains("The row 1 gives the visibility parameter Look", refused.Message, StringComparison.Ordinal);
            DxfBlockPropertiesTableFault fault = Assert.Single(
                block.AuditBlockPropertiesTable(before.Columns, before.Rows, false)
            );
            Assert.Equal(1, fault.Row);

            // and the columns read before take the rows of now
            block.SetBlockPropertiesTable("Block Table1", null, false, before.Columns, after.Rows);
            Assert.Equal(new[] { "100|Open", "200|Shut" }, Cells(block.BlockPropertiesTable));
        }

        // The 170 before each column's connection, as the written table has them.
        private static string[] Places(DxfDatabase db)
        {
            string[] lines = db.ToText().Split('\n').Select(l => l.Trim()).ToArray();
            return Enumerable
                .Range(8, lines.Length - 8)
                .Where(i => lines[i].StartsWith("Updated", StringComparison.Ordinal) && lines[i - 7] == "170")
                .Where(i => lines[i - 9] == "340" && lines[i - 5] == "171")
                .Select(i => lines[i - 6])
                .ToArray();
        }

        // ---- round 1: as AutoCAD 2021 takes a table ----------------------------------------------------------------------------

        // A plate of one line with a visibility parameter of the states Open and Closed, and a table of Width and Look.
        private static DxfDatabase Doors(out DxfBlockTableRecord block)
        {
            DxfDatabase db = Plate(out block, out DxfBlockLinearParameter width, out _, out _);
            block.RemoveBlockPropertiesTable();
            block.AddVisibilityParameter(
                "Look",
                null,
                new GeoPoint3(0, -40, 0),
                new[]
                {
                    new DxfBlockVisibilityState("Open", new[] { block.OfType<DxfLine>().First() }),
                    new DxfBlockVisibilityState("Closed", new DxfEntity[0]),
                }
            );
            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -20, 0),
                new[]
                {
                    DxfBlockPropertiesTableColumn.Distance(width),
                    DxfBlockPropertiesTableColumn.Visibility(block),
                },
                new[]
                {
                    new DxfBlockPropertiesTableRow(100.0, "Open"),
                    new DxfBlockPropertiesTableRow(200.0, "Closed"),
                    new DxfBlockPropertiesTableRow(150.0, "Closed"),
                }
            );
            return db;
        }

        [Fact]
        public void AStateRowsOfTheTableName_IsNotDeleted()
        {
            DxfDatabase db = Doors(out DxfBlockTableRecord block);
            string before = db.ToText();

            var refused = Assert.Throws<InvalidOperationException>(() => DxfBlockVisibility.Delete(block, "closed"));

            Assert.Contains("Closed", refused.Message, StringComparison.Ordinal);
            Assert.Contains("rows 1 and 2", refused.Message, StringComparison.Ordinal);
            Assert.Equal(before, db.ToText());

            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            block.SetBlockPropertiesTable(table.Name, null, false, table.Columns, new[] { table.Rows[0] });
            DxfBlockVisibility.Delete(block, "Closed");
            Assert.Single(block.BlockPropertiesTable.Rows);
        }

        [Fact]
        public void AnErasedAttributeDefinitionsColumn_LeavesTheOtherColumnsToTheRows()
        {
            DxfDatabase db = Plate(out DxfBlockTableRecord block, out _, out _, out DxfAttributeDefinition mark);
            mark.Erase();

            DxfDatabase again = Reopened(db);
            DxfBlockReference insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), again.BlockTable["PLATE"]);
            again.ModelSpace.AppendEntity(insert);
            SetRow(insert, 1);

            Assert.Equal(1, RowOf(insert));
            Assert.Equal(
                200.0,
                (double)insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value,
                9
            );
            // and the table is changed as any other
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            block.SetBlockPropertiesTable(table.Name, null, false, table.Columns, table.Rows.Take(2));
            Assert.Equal(2, block.BlockPropertiesTable.Rows.Count);
        }

        [Fact]
        public void TheAudit_NamesAnUnknownStateNotInTheValueSet_AndAnEmptyOneInvalid()
        {
            Doors(out DxfBlockTableRecord block);

            IReadOnlyList<DxfBlockPropertiesTableFault> faults = block.AuditBlockPropertiesTable(
                block.BlockPropertiesTable.Columns,
                new[] { new DxfBlockPropertiesTableRow(100.0, "Ajar"), new DxfBlockPropertiesTableRow(120.0, null) },
                false
            );

            Assert.Equal(
                new[] { "NotInValueSet 0 1", "InvalidCell 1 1" },
                faults.Select(f => f.Kind + " " + f.Row + " " + f.Column)
            );
        }

        // AutoCAD 2021's audit took rows 9.9E-8 apart for one, and rows 1E-7 apart for two; an angle of nought and of a
        // full turn for two.
        [Theory]
        [InlineData(1E-9, 0.0, 1)]
        [InlineData(5E-8, 0.0, 1)]
        [InlineData(1E-6, 0.0, 0)]
        [InlineData(0.0, 1E-8, 1)]
        [InlineData(0.0, 1E-6, 0)]
        public void TheAudit_TakesRowsForOne_AsNearAsAutoCadDid(double length, double angle, int faults)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "PEG", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            DxfBlockPolarParameter polar = block.AddPolarParameter(
                "Reach",
                null,
                "Swing",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                10,
                null,
                null
            );
            var columns = new[]
            {
                DxfBlockPropertiesTableColumn.Distance(polar),
                DxfBlockPropertiesTableColumn.Angle(polar),
            };

            Assert.Equal(
                faults,
                block
                    .AuditBlockPropertiesTable(
                        columns,
                        new[]
                        {
                            new DxfBlockPropertiesTableRow(60.0, 0.5),
                            new DxfBlockPropertiesTableRow(60.0 + length, 0.5 + angle),
                        },
                        false
                    )
                    .Count(f => f.Kind == DxfBlockPropertiesTableFaultKind.DuplicateRow)
            );
            Assert.Empty(
                block.AuditBlockPropertiesTable(
                    columns,
                    new[]
                    {
                        new DxfBlockPropertiesTableRow(60.0, 0.0),
                        new DxfBlockPropertiesTableRow(60.0, 2.0 * Math.PI),
                    },
                    false
                )
            );
        }

        [Fact]
        public void ADistanceOfNought_IsTakenOfALinearAndAnXYParameter_AndNotOfAPolarOne()
        {
            DxfDatabase db = Plate(out DxfBlockTableRecord block, out _, out DxfBlockLinearParameter height, out _);
            block.RemoveBlockPropertiesTable();
            block.AppendEntity(new DxfLine(new GeoPoint3(60, 10, 0), new GeoPoint3(70, 10, 0)));
            DxfBlockXYParameter xy = block.AddXYParameter(
                "DX",
                null,
                "DY",
                null,
                new GeoPoint3(60, 10, 0),
                new GeoPoint3(70, 20, 0),
                null,
                null
            );
            DxfBlockPolarParameter polar = block.AddPolarParameter(
                "Reach",
                null,
                "Swing",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                30,
                null,
                null
            );
            var columns = new[]
            {
                DxfBlockPropertiesTableColumn.Distance(height),
                DxfBlockPropertiesTableColumn.X(xy),
                DxfBlockPropertiesTableColumn.Y(xy),
            };

            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -20, 0),
                columns,
                new[] { new DxfBlockPropertiesTableRow(0.0, 0.0, 0.0) }
            );
            DxfBlockPropertiesTable read = Reopened(db).BlockTable["PLATE"].BlockPropertiesTable;
            Assert.Equal(new[] { "0|0|0" }, Cells(read));

            var negative = new[] { new DxfBlockPropertiesTableRow(-1E-12, 1.0, 1.0) };
            Assert.Equal(
                DxfBlockPropertiesTableFaultKind.NotInValueSet,
                Assert.Single(block.AuditBlockPropertiesTable(columns, negative, false)).Kind
            );
            Assert.Equal(
                DxfBlockPropertiesTableFaultKind.InvalidCell,
                Assert
                    .Single(
                        block.AuditBlockPropertiesTable(
                            new[] { DxfBlockPropertiesTableColumn.Distance(polar) },
                            new[] { new DxfBlockPropertiesTableRow(0.0) },
                            false
                        )
                    )
                    .Kind
            );
        }

        [Fact]
        public void TheColumnsOfAPointParameter_SetItsXAndY_OfAnySign()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "TAGGED", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var circle = new DxfCircle(new GeoPoint3(80, 20, 0), GeoVector3.ZAxis, 5);
            block.AppendEntity(circle);
            DxfBlockPointParameter tag = block.AddPointParameter("Tag", null, new GeoPoint3(80, 20, 0));
            block.AddMoveAction(tag, new DxfEntity[] { circle });

            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -20, 0),
                new[] { DxfBlockPropertiesTableColumn.X(tag), DxfBlockPropertiesTableColumn.Y(tag) },
                new[] { new DxfBlockPropertiesTableRow(80.0, 20.0), new DxfBlockPropertiesTableRow(-30.0, 0.0) }
            );

            Assert.Equal(new[] { "0", "1" }, Places(db));
            DxfDatabase again = Reopened(db);
            DxfBlockPropertiesTable read = again.BlockTable["TAGGED"].BlockPropertiesTable;
            Assert.Equal(
                new[] { DxfBlockPropertiesTableColumnKind.X, DxfBlockPropertiesTableColumnKind.Y },
                read.Columns.Select(c => c.Kind)
            );
            Assert.Equal(new[] { "Tag X", "Tag Y" }, read.Columns.Select(c => c.Name));
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), again.BlockTable["TAGGED"]);
            again.ModelSpace.AppendEntity(insert);
            SetRow(insert, 1);
            DxfCircle moved = insert.BlockTableRecord.OfType<DxfCircle>().Single();
            Assert.Equal(-30.0, moved.Center.X, 9);
            Assert.Equal(0.0, moved.Center.Y, 9);
        }

        [Fact]
        public void AColumnOfAnotherDrawing_IsRefused()
        {
            DxfDatabase db = Plate(out DxfBlockTableRecord block, out _, out _, out _);
            Plate(out DxfBlockTableRecord other, out _, out _, out DxfAttributeDefinition mark);
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            DxfBlockPropertiesTable theirs = other.BlockPropertiesTable;
            string before = db.ToText();

            Assert.Throws<ArgumentException>(() =>
                block.SetBlockPropertiesTable(table.Name, null, false, theirs.Columns, theirs.Rows)
            );
            Assert.Throws<ArgumentException>(() =>
                block.SetBlockPropertiesTable(
                    table.Name,
                    null,
                    false,
                    new[] { table.Columns[0], DxfBlockPropertiesTableColumn.Attribute(mark) },
                    new[] { new DxfBlockPropertiesTableRow(100.0, "P100") }
                )
            );
            Assert.Throws<ArgumentException>(() =>
                block.SetBlockPropertiesTable(
                    table.Name,
                    null,
                    false,
                    new[] { table.Columns[0], table.Columns[1], theirs.Columns[2] },
                    table.Rows
                )
            );
            Assert.Equal(before, db.ToText());
        }

        // ---- the value of no match ----------------------------------------------------------------------------------------------

        private static DxfBlockPropertiesTable Unmatched(DxfBlockTableRecord block, params object[] values)
        {
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            block.SetBlockPropertiesTable(
                table.Name,
                null,
                false,
                table.Columns.Select((c, i) => c.WithUnmatchedValue(values[i])),
                table.Rows
            );
            return block.BlockPropertiesTable;
        }

        [Fact]
        public void AValueOfNoMatchTheParameterCannotTake_IsRefused()
        {
            DxfDatabase db = Doors(out DxfBlockTableRecord block);
            string before = db.ToText();

            foreach (object[] values in new[] { new object[] { -5.0, null }, new object[] { null, "Ajar" } })
            {
                var refused = Assert.Throws<ArgumentException>(() => Unmatched(block, values));
                Assert.StartsWith("The value of no match gives ", refused.Message, StringComparison.Ordinal);
                Assert.Equal(before, db.ToText());
            }

            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            DxfBlockPropertiesTableFault fault = Assert.Single(
                block.AuditBlockPropertiesTable(
                    new[] { table.Columns[0], table.Columns[1].WithUnmatchedValue("Ajar") },
                    table.Rows,
                    false
                )
            );
            Assert.Equal(DxfBlockPropertiesTableFaultKind.InvalidUnmatchedValue, fault.Kind);
            Assert.Equal(-1, fault.Row);
            Assert.Equal(1, fault.Column);
        }

        [Fact]
        public void AStateTheValueOfNoMatchNames_IsNotDeleted()
        {
            DxfDatabase db = Doors(out DxfBlockTableRecord block);
            DxfBlockPropertiesTable table = Unmatched(block, null, "Closed");
            block.SetBlockPropertiesTable(table.Name, null, false, table.Columns, new[] { table.Rows[0] });
            string before = db.ToText();

            var refused = Assert.Throws<InvalidOperationException>(() => DxfBlockVisibility.Delete(block, "Closed"));

            Assert.Contains("the value of no match", refused.Message, StringComparison.Ordinal);
            Assert.Equal(before, db.ToText());
        }

        // AutoCAD 2021 set Width to 170, off the rows, showed the state of no match, and left Width; the state set, it took
        // Width to its own; a property of no column left both.
        [Fact]
        public void AValueOffTheRows_GivesTheOtherParametersTheirValuesOfNoMatch()
        {
            DxfDatabase db = Doors(out DxfBlockTableRecord block);
            block.AddPointParameter("Tag", null, new GeoPoint3(80, 20, 0));
            Unmatched(block, 130.0, "Closed");
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);

            DxfDynamicBlockReferenceProperty Of(string name) =>
                insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name);

            SetRow(insert, 0);
            Of("Width").Value = 170.0;
            Assert.Equal(-1, RowOf(insert));
            Assert.Equal("Closed", Of("Look").Value);
            Assert.Equal(170.0, (double)Of("Width").Value, 9);

            Of("Tag X").Value = 90.0;
            Assert.Equal(170.0, (double)Of("Width").Value, 9);

            Of("Look").Value = "Open";
            Assert.Equal("Open", Of("Look").Value);
            Assert.Equal(130.0, (double)Of("Width").Value, 9);
        }

        [Fact]
        public void TwoErasedDefinitionsColumns_AreHandedBack_AfterADwg()
        {
            DxfDatabase db = Plate(
                out DxfBlockTableRecord block,
                out DxfBlockLinearParameter width,
                out _,
                out DxfAttributeDefinition mark
            );
            var other = new DxfAttributeDefinition(new GeoPoint3(5, 5, 0), "x", "OTHER", "Other", null) { Height = 5 };
            block.AppendEntity(other);
            block.RemoveBlockPropertiesTable();
            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -20, 0),
                new[]
                {
                    DxfBlockPropertiesTableColumn.Distance(width),
                    DxfBlockPropertiesTableColumn.Attribute(mark),
                    DxfBlockPropertiesTableColumn.Attribute(other),
                },
                new[]
                {
                    new DxfBlockPropertiesTableRow(100.0, "a", "b"),
                    new DxfBlockPropertiesTableRow(200.0, "c", "d"),
                }
            );
            mark.Erase();
            other.Erase();
            var dwg = new MemoryStream();
            GeometryHelper.Dwg.DwgWriter.Write(db, dwg, "AC1032");
            DxfBlockTableRecord back = GeometryHelper.Dwg.DwgReader.Open(new MemoryStream(dwg.ToArray())).BlockTable[
                "PLATE"
            ];

            Set(back, back.BlockPropertiesTable);

            Assert.Equal(new[] { "100|a|b", "200|c|d" }, Cells(back.BlockPropertiesTable));
        }
    }
}
