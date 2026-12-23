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
            "AC1032 seed 1 922F6D3BCD703EE85EC6171E B126DF469FB79DEA5D72BFE2",
            "AC1032 seed 1 again BAE8E8651E765A6B8F55D3C4 25D3F3A6E0661064D8AA25DA",
            "AC1032 seed 2 E32EE41DCDA407FD158D4C99 04276DB38CA69F89179301B9",
            "AC1032 seed 2 again 46DD42EFF52D2D5EFD23DEC8 25D3F3A6E0661064D8AA25DA",
            "AC1032 seed 3 408CB5E6BE7A8E8A753159ED 5A9215DC2D66F38DAD385B7C",
            "AC1032 seed 3 again 254D6ABA817834E8FF57D577 25D3F3A6E0661064D8AA25DA",
            "AC1027 seed 1 EC4D22E8CC127FBBD7F8B7F4 EC4D22E8CC127FBBD7F8B7F4",
            "AC1027 seed 1 again 2C0224DCAA4F73FC2895678F 25D3F3A6E0661064D8AA25DA",
            "AC1027 seed 2 8633E1290EAFE22825276619 8633E1290EAFE22825276619",
            "AC1027 seed 2 again B3CFB1CCA7B81D1D1C3488D5 25D3F3A6E0661064D8AA25DA",
            "AC1027 seed 3 3B7392BE62900E44A0BBF350 3B7392BE62900E44A0BBF350",
            "AC1027 seed 3 again EA2E74ACDC64E3CD6F561377 25D3F3A6E0661064D8AA25DA",
            "AC1021 seed 1 A3BB29BE09E2CDEECD83B0B9 F8C1AA89BBFCDDBCD9122CC7",
            "AC1021 seed 1 again 7F30AB9551A1384830EF468C 25D3F3A6E0661064D8AA25DA",
            "AC1021 seed 2 FBC6259A899CAE5588948F5F D67E3EAF392D9D156BCF9478",
            "AC1021 seed 2 again 0B14056C1264BAAEBD42DF54 25D3F3A6E0661064D8AA25DA",
            "AC1021 seed 3 22A7B8150092D5AF47EE9FD9 16569DCB7D36FCABC340283B",
            "AC1021 seed 3 again B8F7C109C6B131E49386A053 25D3F3A6E0661064D8AA25DA",
            "AC1018 seed 1 2219883BEF975C0272895D13 C091D630ABB76A91082EAA66",
            "AC1018 seed 1 again 427096247A55D2653AE416CE 3250D161F46A3E35C952E53E",
            "AC1018 seed 2 D22FFCE0F115348D98FD90B0 F56E6911AD01AAD53EB1A36A",
            "AC1018 seed 2 again 652F34EE661B96590F7C967E 83950777A6D2A38F501A38E1",
            "AC1018 seed 3 5A05196D083BD044A4622AA8 88B0FBD7A3C4E48899E11A7F",
            "AC1018 seed 3 again 958759CEE9E206CA5ABA2FCB 1C324F20B5560075A8FE50BB",
            "AC1015 seed 1 8EA5A4639D60540EA360E019 3EAEF22175372D9FCD33FB9B",
            "AC1015 seed 1 again 3250D161F46A3E35C952E53E 3250D161F46A3E35C952E53E",
            "AC1015 seed 2 51E173A85A7CC3FB9D58EC97 4D4AA671EDFAE3376495DAAE",
            "AC1015 seed 2 again 83950777A6D2A38F501A38E1 83950777A6D2A38F501A38E1",
            "AC1015 seed 3 30F4EE78F9DDFC953C6BF9EA A8461029D13B1110AB8CD72D",
            "AC1015 seed 3 again 1C324F20B5560075A8FE50BB 1C324F20B5560075A8FE50BB",
        };

        private static readonly string[] PlacedLines =
        {
            "placed 0 CBC9513936BC58CA25C3646B 7F0A92E95F019912CF7A8C4B",
            "placed 1 29BD7661C2914F21B3396F5F 00152C988EE5A03726673B79",
            "placed 2 C5F28287554B80D407A67AC7 E5CAA3B9CE700D3B5720C65A",
            "placed 3 A60B7937B7D2138D957DFE9E 29A3754918A3762874FE230D",
            "placed 4 38A2399BF155DCEDB487BD82 39F24AC5B0BDCED8696E3C30",
            "placed 5 6E6F033D65716975F3F0D9F8 2AFC9751D5B0C91189F4DAAA",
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
