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
        // G26: a drawing saying nothing of hidden texts and associative dimensions, saved across R2004, now says what was
        // read of them (1 and 2 from R2004 on, 0 and 1 before), as AutoCAD 2021 writes it: the pins of those saves moved.
        private static readonly string[] RunsLines =
        {
            "AC1032 seed 1 29C7E54FE820D273EC97AD73 E908931436DA697356EEE16F",
            "AC1032 seed 1 again D47E50B04AF4832B880C7FFB 8DC67AEF0E2D049051E6EAAF",
            "AC1032 seed 2 5A3DD8E3272A45A07D6B917B 9BA8B7CA76C6ADBD3447E91E",
            "AC1032 seed 2 again F60D89922606623EFE66ECFF E7275A3F4B58361FDB1D9BFB",
            "AC1032 seed 3 BA3DBC051F01763C1F1486D0 0D0D31ED6B0D71890E1948AA",
            "AC1032 seed 3 again 61C43BD896DD990F81CCF6FF E4015AAB38B523FB35F427AE",
            "AC1027 seed 1 1C2F830CDEB0C92B7C902FD6 1C2F830CDEB0C92B7C902FD6",
            "AC1027 seed 1 again 2EA0AF3D8E701BE058DC1B32 8DC67AEF0E2D049051E6EAAF",
            "AC1027 seed 2 B5759EF480A1EC381A6BD091 B5759EF480A1EC381A6BD091",
            "AC1027 seed 2 again D5046365DD299886E0991E83 E7275A3F4B58361FDB1D9BFB",
            "AC1027 seed 3 5E135411524FC31526669070 5E135411524FC31526669070",
            "AC1027 seed 3 again DA50D535F1ECDD3D3E45F7AF E4015AAB38B523FB35F427AE",
            "AC1021 seed 1 80DBB7EF4A35C280832E8A6D F082F483F414EA9C3F4C6CC2",
            "AC1021 seed 1 again FEBA202A4BC6F9028AB8BAD3 8DC67AEF0E2D049051E6EAAF",
            "AC1021 seed 2 B28FDB224B67E4320A98938B F54D2F6D156CAA5A1B590033",
            "AC1021 seed 2 again C9CBD1341D54F9A47FF032D8 E7275A3F4B58361FDB1D9BFB",
            "AC1021 seed 3 2A813E0D594761DB41E521EE 963AA724A7888D32D14219A8",
            "AC1021 seed 3 again 37F4B506D85F0280B07A3FDF E4015AAB38B523FB35F427AE",
            "AC1018 seed 1 2B4CD19A3870FBFD577FD349 56698E061B1BA3DE9167987E",
            "AC1018 seed 1 again F9445BA0ECD0C8E9D41A06F9 427DF2338C246F9DC1EBD4DA",
            "AC1018 seed 2 B100D8B7B6671373F494B4C8 05A1A055C90293E64A468FEA",
            "AC1018 seed 2 again A013F3F9BBE3DFEFB6D42A35 8C5C1BB78576314F3EF8DB14",
            "AC1018 seed 3 2246A52E5F84AA10B749FD3E 6862BEDA72FB9C2E3CC1F60F",
            "AC1018 seed 3 again 543145E36DE7026013F751C4 60C763ADE08DB84A28376A39",
            "AC1015 seed 1 1E94B117097AB1AAC600038D 6A8707C9AED507D51C1B5C65",
            "AC1015 seed 1 again A833BB44A044361D2E68B540 A833BB44A044361D2E68B540",
            "AC1015 seed 2 1C31BF8DB6AAC1F3055E46D2 A217A9C70774E992851A1AD5",
            "AC1015 seed 2 again 32FAC61F6402465707FD73F4 32FAC61F6402465707FD73F4",
            "AC1015 seed 3 2A2445CD7E94D72C543E26E6 5455396095577AACFDDD0B96",
            "AC1015 seed 3 again 250A6267A6F63C06C7F4DC8C 250A6267A6F63C06C7F4DC8C",
        };

        private static readonly string[] PlacedLines =
        {
            "placed 0 98FEDE29F1EE8122DE688CD9 BBBC7AA5C6306D633EBEBBCF",
            "placed 1 20907E5DD2E7B3684E3EA894 F4A7C2A8A0F878A26E7E65F0",
            "placed 2 A65524AC6D9154C33FECCC8C 0F2F34DF9FF50F747C9C8889",
            "placed 3 60FA32561347877C03A9B9B4 D145443ADBC58909DBB6F38A",
            "placed 4 F6AF50635E981D3ED053B46F BFC8D81D8842957C245A458D",
            "placed 5 EB7876D45267D738DB7E4BCE 7816DCAB68BF0D9BB08DB28A",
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
