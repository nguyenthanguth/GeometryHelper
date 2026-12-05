using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The work of dxfver12, held to give what it gave before: the completed copy of a drawing opened from the bytes it saves as
    /// and its tables found in its records, cells written apart from the record and put in it once it is read, and the setters
    /// of a format, a kind of value, a fill, overrides and a reset on the path of one cell. The speed is held by the bytes
    /// allocated, which do not vary with the machine as a time does.
    /// </summary>
    public class DxfSpeed12Tests
    {
        #region The saved bytes

        // Pins updated when the *Active VPORT group 72 (circle zoom) became 1000.
        // AC1015/AC1018 pins updated when R2000/R2004 table append padded group 177 as DxfVersionConverter/AutoCAD does (audit14 #42).
        private static readonly string[] RunsLines =
        {
            "AC1032 seed 1 ABE7D3A77D4A4500D90552B4 2707108CCEF5217F91205367",
            "AC1032 seed 1 again C1383CED3DCA60669C80BC61 441B8F3534EEB59B7449096F",
            "AC1032 seed 2 BE84A61F96E589E76AEBAEA1 E53FD829CE1409C9CC3415B8",
            "AC1032 seed 2 again 95882541C77E75B479A4F7F5 441B8F3534EEB59B7449096F",
            "AC1032 seed 3 DD572340D907E768BA505DDE E4CF96D01D0E90D6CDA1DE8F",
            "AC1032 seed 3 again 51A74E2DFE4438E0A989D5D5 441B8F3534EEB59B7449096F",
            "AC1027 seed 1 B48416940A53E4DFDC5074E8 B48416940A53E4DFDC5074E8",
            "AC1027 seed 1 again 96EDE4020B87782897A355BA 441B8F3534EEB59B7449096F",
            "AC1027 seed 2 D7528CE019BB40BC40A1F1C8 D7528CE019BB40BC40A1F1C8",
            "AC1027 seed 2 again A7D8C3F6C2FA9437B48453D4 441B8F3534EEB59B7449096F",
            "AC1027 seed 3 008B15CB95F80242CB0679FB 008B15CB95F80242CB0679FB",
            "AC1027 seed 3 again E9E49170AD5C7A1090A0ADA8 441B8F3534EEB59B7449096F",
            "AC1021 seed 1 19A87D438CF374BD72495416 221E3B549719B3F8D461C77A",
            "AC1021 seed 1 again C607ABA8F595D9E617B23E70 441B8F3534EEB59B7449096F",
            "AC1021 seed 2 C1637C5ADC3E6F8CCD443384 E4D79E5E1CA16DBC86202485",
            "AC1021 seed 2 again 59498A439F929E4E65EC690F 441B8F3534EEB59B7449096F",
            "AC1021 seed 3 088FF589E43856227CACDE3D 8832E9FAE6840A0B2B6B2004",
            "AC1021 seed 3 again 4E97ECDA22BCFCD1579BCD27 441B8F3534EEB59B7449096F",
            "AC1018 seed 1 D414F5AB65C17E040386AF44 3EBDC127BEC22B558A418BCD",
            "AC1018 seed 1 again 5409A1AB7C0BF37EEF4FC583 DC1E91CBA7B208DDCDC4297A",
            "AC1018 seed 2 09DFA9C02E3495975A810334 9D03EA5F7C7C40BBA9F3705E",
            "AC1018 seed 2 again 3C6C4ED97C8C8137F5E406E2 F8CB9CB508B2C22D72F697D4",
            "AC1018 seed 3 B08DFF7D84E81AF71E284BFC A2DD8E3879B995DDB8ADE3BA",
            "AC1018 seed 3 again 832123868F878082E89542C4 C6084B2DAB7ADAAC5BBDA7FD",
            "AC1015 seed 1 9E025B71E1633B80BC34B597 7B814ED6C8905630E74F4DF7",
            "AC1015 seed 1 again DC1E91CBA7B208DDCDC4297A DC1E91CBA7B208DDCDC4297A",
            "AC1015 seed 2 0333A2388DA962C3C12DED46 6D553440271C4DAB164463B2",
            "AC1015 seed 2 again F8CB9CB508B2C22D72F697D4 F8CB9CB508B2C22D72F697D4",
            "AC1015 seed 3 2BA9A992786A96AAB998DE74 860489DE32C373E8EC51CD33",
            "AC1015 seed 3 again C6084B2DAB7ADAAC5BBDA7FD C6084B2DAB7ADAAC5BBDA7FD",
        };

        private static readonly string[] PlacedLines =
        {
            "placed 0 0B3B0FF44712E7BC6C1398B3 D9AE9AE2EFF3CCB5350A9842",
            "placed 1 1FA022AA81C4CAFF502373E0 4047193F17EDA1A372EBF946",
            "placed 2 3B3F47C8D35434B9B259F0DC 4C91DDDEB8DB80716F822AD6",
            "placed 3 3E9F38F764AC6AB228032438 C0055962D8FA665AB3A59376",
            "placed 4 134E5E8597D6956F44606F67 56FA279C2E59D784DD27BE07",
            "placed 5 5EA43D5161D4B8B78CD7A385 3ED60ED3D002FA6E54ACD134",
        };

        [Fact]
        public void RunsOfEditsOfEveryKindOfSetter_SaveToTheBytesTheyDidBefore_InEveryVersionTheyAreMadeIn()
        {
            Assert.Equal(RunsLines, DxfSpeed12Scenarios.Runs());
        }

        [Fact]
        public void TablesOfModelSpacePaperSpaceAndABlock_SaveToTheBytesTheyDidBefore()
        {
            Assert.Equal(PlacedLines, DxfSpeed12Scenarios.Placed());
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1027")]
        [InlineData("AC1021")]
        [InlineData("AC1018")]
        public void CellsSetInARun_SaveToTheBytesOfCellsSetWithAReadBetweenEach(string version)
        {
            // A read of the table puts into its record whatever was kept apart from it: the same edits, each read after, are the
            // record written cell by cell, as it was before the cells were kept apart.
            string[] saves = new string[2];

            for (int reads = 0; reads < 2; reads++)
            {
                DxfDatabase db = DxfSpeed12Scenarios.Metric(version);
                var table = new DxfTable(new GeoPoint3(0, 0, 0), 8, 6, 8.0, 30.0);
                db.ModelSpace.AppendEntity(table);
                DxfSpeed12Scenarios.Run(db, table, 250, 7, reads == 1);
                saves[reads] =
                    DxfSpeed12Scenarios.Hash(DxfSpeed12Scenarios.Saved(db))
                    + DxfSpeed12Scenarios.Hash(DxfSpeed12Scenarios.Saved(db, "AC1027"))
                    + db.ToText().Length;
            }

            Assert.Equal(saves[1], saves[0]);
        }

        #endregion

        #region Cells kept apart from the record

        private static DxfTable Filled(DxfDatabase db, int rows, int columns)
        {
            var table = new DxfTable(new GeoPoint3(0, 0, 0), rows, columns, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    table.SetTextString(r, c, "first " + r + "," + c);
                }
            }

            return table;
        }

        [Fact]
        public void CellsSetOneAfterAnother_AreReadBackAsSet_AndTheOnesNotSetAreAsTheyWere()
        {
            DxfDatabase db = DxfSpeed12Scenarios.Metric();
            DxfTable table = Filled(db, 12, 5);

            for (int r = 0; r < 12; r += 2)
            {
                table.SetTextString(r, 2, "second " + r);
                table.SetAlignment(r, 3, DxfCellAlignment.MiddleCenter);
            }

            for (int r = 0; r < 12; r++)
            {
                Assert.Equal(r % 2 == 0 ? "second " + r : "first " + r + ",2", table.TextString(r, 2));
                Assert.Equal("first " + r + ",1", table.TextString(r, 1));
                Assert.Equal("first " + r + ",4", table.TextString(r, 4));
                Assert.Equal(
                    r % 2 == 0 ? (DxfCellAlignment?)DxfCellAlignment.MiddleCenter : null,
                    table.Alignment(r, 3)
                );
            }
        }

        [Fact]
        public void CellsKeptApart_AreInTheText_TheSavedBytes_AndACopyInAnotherDrawing()
        {
            DxfDatabase db = DxfSpeed12Scenarios.Metric();
            DxfTable table = Filled(db, 6, 4);
            table.SetTextString(2, 1, "KEPT APART ONE");
            table.SetTextString(4, 3, "KEPT APART TWO");

            Assert.Contains("KEPT APART ONE", db.ToText());
            Assert.Contains("KEPT APART TWO", Encoding.UTF8.GetString(DxfSpeed12Scenarios.Saved(db)));

            table.SetTextString(3, 0, "KEPT APART THREE");
            DxfDatabase target = DxfSpeed12Scenarios.Metric();
            IReadOnlyList<DxfEntity> copies = db.WblockCloneObjects(new List<DxfEntity> { table }, target.ModelSpace);

            var copy = (DxfTable)Assert.Single(copies);
            Assert.Equal("KEPT APART THREE", copy.TextString(3, 0));
            Assert.Equal("KEPT APART ONE", copy.TextString(2, 1));
        }

        [Fact]
        public void AnotherChangeBetweenTwoCells_ThroughTheTableOrTheEntity_KeepsEveryCellSet()
        {
            DxfDatabase db = DxfSpeed12Scenarios.Metric();
            DxfTable table = Filled(db, 6, 4);

            table.SetTextString(1, 1, "BEFORE THE LAYER");
            table.Layer = "SCHEDULES";
            table.SetTextString(2, 2, "BEFORE THE ROW");
            table.InsertRows(3, 9.0, 1);
            table.SetTextString(3, 0, "IN THE NEW ROW");
            table.SetTextString(4, 3, "AFTER THE ROW");
            table.TransformBy(GeoTransform3.Translation(new GeoVector3(5.0, 0.0, 0.0)));
            table.SetTextString(5, 3, "AFTER THE MOVE");

            Assert.Equal("BEFORE THE LAYER", table.TextString(1, 1));
            Assert.Equal("BEFORE THE ROW", table.TextString(2, 2));
            Assert.Equal("IN THE NEW ROW", table.TextString(3, 0));
            Assert.Equal("AFTER THE ROW", table.TextString(4, 3));
            Assert.Equal("AFTER THE MOVE", table.TextString(5, 3));
            Assert.Equal("SCHEDULES", table.Layer);
            Assert.Equal(7, table.NumRows);
        }

        [Fact]
        public void ACellOutsideTheTable_IsRefusedAsBefore_WhileCellsAreKeptApart()
        {
            DxfDatabase db = DxfSpeed12Scenarios.Metric();
            DxfTable table = Filled(db, 4, 3);
            table.SetTextString(1, 1, "KEPT");

            Assert.Throws<ArgumentOutOfRangeException>(() => table.SetTextString(4, 0, "x"));
            Assert.Throws<ArgumentOutOfRangeException>(() => table.SetFormat(0, 3, "%lu2%pr2"));
            Assert.Equal("KEPT", table.TextString(1, 1));
        }

        [Fact]
        public void TheTextOfEveryCellOf4000Cells_SetOneByOne_AllocatesLessThanAGigabyte()
        {
            // Each cell copied the record, 2.2 GB for these 4 000 cells (13.5 GB for 10 000): the bytes allocated do not vary
            // with the machine as a time does.
            DxfDatabase db = DxfSpeed12Scenarios.Metric();
            var table = new DxfTable(new GeoPoint3(0, 0, 0), 80, 50, 9.0, 25.0);
            db.ModelSpace.AppendEntity(table);
            long before = GC.GetAllocatedBytesForCurrentThread();

            for (int r = 0; r < 80; r++)
            {
                for (int c = 0; c < 50; c++)
                {
                    table.SetTextString(r, c, "cell " + r + "," + c);
                }
            }

            long used = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal("cell 79,49", table.TextString(79, 49));
            Assert.Equal("cell 40,25", table.TextString(40, 25));
            Assert.True(used < 1_000_000_000L, "allocated " + used);
        }

        #endregion

        #region The setters of a format, a kind of value, a fill and overrides

        [Fact]
        public void TheFormatKindFillAndOverrides_OfEveryCellOf700Cells_AllocateLessThanAGigabyte()
        {
            // Each setter read and wrote every group of the record before tables8: 6.7 GB for the 700 cells' formats, as many for
            // their kinds. The bytes of the cells are kept apart from the record now, and put in it once.
            DxfDatabase db = DxfSpeed12Scenarios.Metric();
            DxfTable table = Filled(db, 50, 15);
            long before = GC.GetAllocatedBytesForCurrentThread();

            for (int r = 1; r < 50; r++)
            {
                for (int c = 0; c < 14; c++)
                {
                    table.SetValue(r, c, r * 100 + c + 0.5);
                    table.SetFormat(r, c, "%lu2%pr2");
                    table.SetBackgroundColorNone(r, c, false);

                    if (c % 3 == 0)
                    {
                        table.SetDataType(r, c, DxfDataType.Long, DxfUnitType.Unitless);
                    }
                    else if (c % 3 == 1)
                    {
                        table.SetOverrides(r, c, 0, DxfCellProperties.TextHeight | DxfCellProperties.ContentColor);
                    }
                }
            }

            long used = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(DxfDataType.Long, table.DataType(1, 0));
            Assert.Equal(DxfDataType.Double, table.DataType(1, 2));
            Assert.Equal("%lu2%pr2", table.Format(1, 2));
            Assert.True(
                table.GetOverrides(2, 1, 0).HasFlag(DxfCellProperties.TextHeight | DxfCellProperties.ContentColor)
            );
            Assert.True(used < 1_000_000_000L, "allocated " + used);
        }

        #endregion

        #region The completed copy

        private static DxfDatabase WithTablesIn(out DxfTable model, out DxfTable paper, out DxfTable inBlock)
        {
            DxfDatabase db = DxfSpeed12Scenarios.Metric();
            var block = new DxfBlockTableRecord { Name = "SCHEDULES" };
            db.BlockTable.Add(block);
            model = new DxfTable(new GeoPoint3(0, 0, 0), 3, 2, 9.0, 30.0);
            paper = new DxfTable(new GeoPoint3(100, 0, 0), 4, 3, 9.0, 30.0);
            inBlock = new DxfTable(new GeoPoint3(200, 0, 0), 5, 2, 9.0, 30.0);
            db.ModelSpace.AppendEntity(model);
            db.PaperSpace.AppendEntity(paper);
            block.AppendEntity(inBlock);
            model.SetTextString(1, 0, "MODEL");
            paper.SetTextString(1, 0, "PAPER");
            inBlock.SetTextString(1, 0, "BLOCK");
            return db;
        }

        /// <summary>How many objects of a type the text holds: those whose group 0 names it.</summary>
        private static int Objects(string text, string type) =>
            Regex.Matches(text, @"(?m)^\s*0\r?\n" + type + @"\r?$").Count;

        [Fact]
        public void TablesOfModelSpacePaperSpaceAndABlock_AreEachGivenTheirTableContent_WhenTheDrawingIsSaved()
        {
            DxfDatabase db = WithTablesIn(out _, out _, out _);

            string saved = Encoding.UTF8.GetString(DxfSpeed12Scenarios.Saved(db));
            DxfDatabase read = DxfDatabase.Parse(saved);

            // Each of the three tables, and the library's own text of the saved drawing's objects (a TABLECONTENT each).
            Assert.Equal(3, Objects(saved, "TABLECONTENT"));
            Assert.Equal(3, Objects(saved, "TABLEGEOMETRY"));
            Assert.Equal("PAPER", read.PaperSpace.OfType<DxfTable>().Single().TextString(1, 0));
            Assert.Equal("MODEL", read.ModelSpace.OfType<DxfTable>().Single().TextString(1, 0));
        }

        [Fact]
        public void TheDrawing_IsLeftAsItWas_ByTheSavingOfItsTables()
        {
            DxfDatabase db = WithTablesIn(out DxfTable model, out _, out _);
            string before = db.ToText();

            byte[] first = DxfSpeed12Scenarios.Saved(db);
            byte[] second = DxfSpeed12Scenarios.Saved(db, "AC1027");

            Assert.Equal(before, db.ToText());
            Assert.Equal(2, model.NumColumns);
            Assert.NotEmpty(first);
            Assert.NotEmpty(second);
        }

        [Fact]
        public void TheTablesOfASavedDrawingRead_AreFoundInItsRecords_WithTheirSpaces_AndATableOfABlockIsNot()
        {
            DxfDatabase db = WithTablesIn(out DxfTable model, out DxfTable paper, out DxfTable inBlock);
            DxfFile file = DxfFile.Parse(db.ToText());

            Dictionary<string, DxfItem> found = file.TableEntitiesByHandle(
                new List<string> { model.Handle, paper.Handle, inBlock.Handle, "FFFF", "zz" }
            );

            Assert.Equal(2, found.Count);
            Assert.Equal(4, ((DxfTable)DxfEntity.Of(found[paper.Handle])).NumRows);
            Assert.Equal(3, ((DxfTable)DxfEntity.Of(found[model.Handle])).NumRows);
            Assert.False(found[model.Handle].IsPaper);
            Assert.True(found[paper.Handle].IsPaper);
            Assert.False(found.ContainsKey(inBlock.Handle));
        }

        [Fact]
        public void ATableFoundInTheRecords_ChangedAsAnyEntityIs_IsSavedWithItsChange()
        {
            DxfDatabase db = WithTablesIn(out DxfTable model, out _, out _);
            DxfFile file = DxfFile.Parse(db.ToText());
            DxfItem item = file.TableEntitiesByHandle(new List<string> { model.Handle })[model.Handle];
            var table = (DxfTable)DxfEntity.Of(item);

            table.SetTextString(2, 1, "CHANGED");
            table.SetTextString(0, 0, "AND AGAIN");

            Assert.Equal("CHANGED", table.TextString(2, 1));
            Assert.Contains("AND AGAIN", file.ToText());
        }

        [Fact]
        public void TheFileOpenedFromTheBytesOfADrawing_HoldsTheTextOfTheDrawing_WhateverIsInIt()
        {
            DxfDatabase db = DxfSpeed12Scenarios.Metric();
            DxfTable table = Filled(db, 3, 3);
            table.SetTextString(1, 1, "café Đ A\\PB 𝄞");
            table.SetTextString(2, 2, new string('w', 300));

            DxfFile copy = db.File.CopyFromBytes();

            Assert.NotNull(copy);
            Assert.Equal(db.ToText(), copy.ToText());
            Assert.Equal(db.ToText(), DxfFile.Parse(db.ToText()).ToText());
        }

        [Fact]
        public void TheFileOfADrawingWithAMarkOfUtf8_IsCopiedFromItsText_AndItsTablesAreStillCompleted()
        {
            DxfDatabase db = WithTablesIn(out _, out _, out _);
            byte[] text = Encoding.UTF8.GetBytes(db.ToText());
            byte[] marked = new byte[] { 0xEF, 0xBB, 0xBF }
                .Concat(text)
                .ToArray();

            DxfDatabase read;

            using (var stream = new MemoryStream(marked))
            {
                read = DxfDatabase.Open(stream);
            }

            Assert.Null(read.File.CopyFromBytes());

            read.ModelSpace.OfType<DxfTable>().Single().SetTextString(2, 1, "EDITED");
            string saved = Encoding.UTF8.GetString(DxfSpeed12Scenarios.Saved(read));

            Assert.Contains("TABLECONTENT", saved);
            Assert.Contains("EDITED", saved);
        }

        [Fact]
        public void ATableStyleAndATableWrittenInTheSession_ShareOneCompletion_AndGetTheirMapsOfCellStyles()
        {
            DxfDatabase db = DxfSpeed12Scenarios.Metric();
            var style = new DxfTableStyle();
            db.TableStyleDictionary.SetAt("GH_SCHEDULE", style);
            var table = new DxfTable(new GeoPoint3(0, 0, 0), 3, 2, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.TableStyle = style;
            table.SetTextString(1, 0, "STYLED");

            string saved = Encoding.UTF8.GetString(DxfSpeed12Scenarios.Saved(db));

            Assert.Contains("ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP", saved);
            Assert.Contains("ACAD_ROUNDTRIP_2008_TABLE_ENTITY", saved);
        }

        #endregion
    }
}
