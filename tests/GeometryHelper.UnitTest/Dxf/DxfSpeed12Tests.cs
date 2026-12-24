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

        // Pins updated when the *Active VPORT group 72 (circle zoom) became 1000 and when adding a DxfTableStyle began listing TABLESTYLE in CLASSES.
        private static readonly string[] RunsLines =
        {
            "AC1032 seed 1 0EC1C0D93A729A0C8F56E626 5E00A17DE0F2B47DED65B6AB",
            "AC1032 seed 1 again 995BC3978825DC60DE970D95 893D854649490A92406DCFA6",
            "AC1032 seed 2 D7624B2AA7DFFF9115EC54FB 8921AA7A62245F55DADAE7AF",
            "AC1032 seed 2 again D2EC550A99913CE35877379E A36E5EE1EE9EEE6CBE8EFB19",
            "AC1032 seed 3 05F511DB73F04BF7F88636F8 549D3DE977569180CB626C3F",
            "AC1032 seed 3 again 387C052F9EC41FC5FDA266EB E79F2BDD5134493DB3D9646E",
            "AC1027 seed 1 9CCAC44675B65550FD139CC7 9CCAC44675B65550FD139CC7",
            "AC1027 seed 1 again 27817267094DC9797A1EF74F 893D854649490A92406DCFA6",
            "AC1027 seed 2 FAE8715F93908F1376BA2D6F FAE8715F93908F1376BA2D6F",
            "AC1027 seed 2 again B67938F7E1B0CFB25B7145D7 A36E5EE1EE9EEE6CBE8EFB19",
            "AC1027 seed 3 45AAC368A66D0F57A6347768 45AAC368A66D0F57A6347768",
            "AC1027 seed 3 again 1595E38A94EF431D91F77EF8 E79F2BDD5134493DB3D9646E",
            "AC1021 seed 1 DED4EDAE33614B4D518B9211 B2E2D81ADB3999236D0F1885",
            "AC1021 seed 1 again 32E73C14026C957AC4A9014D 893D854649490A92406DCFA6",
            "AC1021 seed 2 0CAC00862BD2E1CC06D685D2 CC2DFB28E65336071FBD8E1B",
            "AC1021 seed 2 again 3A3F75E8D5E0D1ACA5CDEA29 A36E5EE1EE9EEE6CBE8EFB19",
            "AC1021 seed 3 E43075F0DEB68EB493520C14 621D0BB2A4719AED9D492FAF",
            "AC1021 seed 3 again 7F139372104E6CEB6E2C06A6 E79F2BDD5134493DB3D9646E",
            "AC1018 seed 1 647221026C926EE36FCDD08F 43E42516558C5044C53595A8",
            "AC1018 seed 1 again 79C26E0BB480732DB4A4F153 42D4854C63861D4640FA57D0",
            "AC1018 seed 2 B104F2A4CA81CFE119C3D378 7A0BEFE82EF2FF5997DE13C7",
            "AC1018 seed 2 again BA1EF631E3223C160D9F6942 B0C5190B80CCBDFFFB29CE82",
            "AC1018 seed 3 4B7E4E3A23960B8CFF7FDDB9 BF76BCC1232F174B6F316C68",
            "AC1018 seed 3 again 2B7251FE4B8EB171C142BC47 9DD8AEC1D24242461053DF84",
            "AC1015 seed 1 67EA7F357FC67862919DB6B2 28225D7F2E1077CF1B8AB484",
            "AC1015 seed 1 again 42D4854C63861D4640FA57D0 42D4854C63861D4640FA57D0",
            "AC1015 seed 2 C330BEC2FA5793880CCB67CA 497C913BF0D880CB761C40B2",
            "AC1015 seed 2 again B0C5190B80CCBDFFFB29CE82 B0C5190B80CCBDFFFB29CE82",
            "AC1015 seed 3 5323157A4D386B304613C816 6DCF14F053C489C989104DD1",
            "AC1015 seed 3 again 9DD8AEC1D24242461053DF84 9DD8AEC1D24242461053DF84",
        };

        private static readonly string[] PlacedLines =
        {
            "placed 0 D833C1AE5C38B9604A7278B1 A2BDB3AB63404B046D392BD4",
            "placed 1 D2B281ED963B02CF0BA6AED1 7680082ECB6CE0B89166B9E6",
            "placed 2 D2ECE59BCF595605DE45BFD9 2B6DE6EC31613E4EA5DAE7ED",
            "placed 3 E9F258F873693BEB469A9E34 DC3D452794AA2B04D36F0109",
            "placed 4 F1D58E220961D96F92ADB225 8A16FFFFC95BA86FDA5E3AA5",
            "placed 5 4C4F7DB392F8BACEF59C3FAA 3A522C77CC9904A3E8449B07",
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
