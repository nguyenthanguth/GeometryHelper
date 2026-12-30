using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What the reviews of G60 and M34 left: texts that name no style saved as read after what stands beside them changed, an
    /// annotative hatch in R12, layers named by group filters, letters past U+FFFF, and two lines in a cell of a table.
    /// </summary>
    public class DxfG61Tests
    {
        private const string Letters = "A\U0001F600\U00020000Z";

        #region Texts that name no style, saved as read

        // A line, a TEXT and another line, the first text style MY and the TEXT naming none.
        private static byte[] UnnamedBetweenLines()
        {
            var db = new DxfDatabase("AC1027");
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "MY", FileName = "txt.shx" });
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)));
            db.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    TextString = "text",
                    Height = 2.5,
                    Position = new GeoPoint3(1, 2, 0),
                }
            );
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(2, 2, 0), new GeoPoint3(3, 3, 0)));
            var completed = new MemoryStream();
            db.Save(completed);
            string text = Encoding.UTF8.GetString(completed.ToArray()).Replace("\r\n", "\n");
            text = Regex.Replace(text, @"\n  7\nStandard(?=\n)", string.Empty);
            int from = text.IndexOf("\n  0\nSTYLE\n", StringComparison.Ordinal);
            int to = text.IndexOf("\n  0\nENDTAB", from, StringComparison.Ordinal);
            string[] records = text.Substring(from, to - from)
                .Split(new[] { "\n  0\nSTYLE\n" }, StringSplitOptions.RemoveEmptyEntries);
            string ordered = string.Concat(
                new[] { "MY", "Standard" }.Select(s =>
                    "\n  0\nSTYLE\n" + records.Single(r => r.Contains("\n  2\n" + s + "\n"))
                )
            );
            return Encoding.UTF8.GetBytes(text.Substring(0, from) + ordered + text.Substring(to));
        }

        [Theory]
        [InlineData("nothing")]
        [InlineData("a line changed")]
        [InlineData("a line erased")]
        [InlineData("a line appended")]
        [InlineData("the text moved to the bottom")]
        public void ATextThatNamesNoStyle_IsSavedWithNone_WhateverStandsBesideIt(string change)
        {
            byte[] bytes = UnnamedBetweenLines();
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(bytes));
            DxfDBText text = db.ModelSpace.OfType<DxfDBText>().Single();
            DxfLine line = db.ModelSpace.OfType<DxfLine>().First();

            switch (change)
            {
                case "a line changed":
                    line.StartPoint = new GeoPoint3(5, 5, 0);
                    break;
                case "a line erased":
                    line.Erase();
                    break;
                case "a line appended":
                    db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(9, 9, 0)));
                    break;
                case "the text moved to the bottom":
                    db.ModelSpace.CreateDrawOrderTable().MoveToBottom(new DxfEntity[] { text });
                    break;
            }

            // Saved, as text and as a state: none of the three writes a group 7 for it, and it is MY still after each.
            var saved = new MemoryStream();
            db.Save(saved);
            var state = new MemoryStream();
            db.SaveState(state);

            foreach (
                string written in new[]
                {
                    Encoding.UTF8.GetString(saved.ToArray()),
                    db.ToText(),
                    Encoding.UTF8.GetString(state.ToArray()),
                }
            )
            {
                Assert.DoesNotContain("  7\nMY\n", written.Replace("\r\n", "\n"));
            }

            Assert.Equal("MY", text.TextStyleName);
            Assert.Equal(
                "MY",
                DxfDatabase
                    .OpenState(new MemoryStream(state.ToArray()))
                    .ModelSpace.OfType<DxfDBText>()
                    .Single()
                    .TextStyleName
            );

            if (change == "nothing")
            {
                Assert.Equal(bytes, saved.ToArray());
            }
        }

        #endregion

        #region R12

        private static DxfDatabase Scaled()
        {
            var db = new DxfDatabase("AC1032");
            db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                .AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:1",
                        PaperUnits = 1,
                        DrawingUnits = 1,
                    }
                );
            return db;
        }

        // AutoCAD 2021's DXF of R12 keeps the data of an annotative hatch on the INSERT it makes of it, saying it is not
        // annotative: ACADANNOTATIVE, AnnotativeData, 1070 1 and 1070 0.
        [Fact]
        public void TheInsertOfAnAnnotativeHatchInR12_HoldsTheMarkAsNotAnnotative()
        {
            DxfDatabase db = Scaled();
            var hatch = new DxfHatch();
            hatch.AppendLoop(
                DxfHatchLoopTypes.Default,
                new[] { new GeoPoint2(0, 0), new GeoPoint2(100, 0), new GeoPoint2(100, 100), new GeoPoint2(0, 100) },
                null
            );
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_U");
            db.ModelSpace.AppendEntity(hatch);
            hatch.Annotative = DxfAnnotativeStates.True;
            var saved = new MemoryStream();
            db.Save(saved, "AC1009");

            // The application of the mark is listed: AutoCAD discards a drawing of one that is not.
            Assert.Contains(
                "  0\nAPPID\n  2\nACADANNOTATIVE\n",
                Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n")
            );

            DxfDatabase read = DxfDatabase.Open(new MemoryStream(saved.ToArray()));
            DxfBlockReference insert = read.ModelSpace.OfType<DxfBlockReference>().Single();
            string[] data = insert
                .GetXDataForApplication("ACADANNOTATIVE")
                .Select(g => g.TypeCode + "=" + g.Value.Trim())
                .ToArray();

            Assert.Equal(
                new[] { "1001=ACADANNOTATIVE", "1000=AnnotativeData", "1002={", "1070=1", "1070=0", "1002=}" },
                data
            );
            Assert.Equal(DxfAnnotativeStates.True, hatch.Annotative);
        }

        #endregion

        #region A dimension style of no text style

        // AutoCAD 2021's Dimtxsty of a style of no group 340 is null; the library reads Standard (G60), and the record's own
        // text of the variable, which OpenCAD2D sees, is null where there is no group.
        [Fact]
        public void ADimensionStyleOfNo340_IsStillToldFromOneOfStandard()
        {
            var db = new DxfDatabase("AC1027");
            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "D" });
            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "E", Dimtxsty = db.TextStyleTable["Standard"] });
            string text = db.ToText().Replace("\r\n", "\n");
            int at = text.IndexOf("\n  2\nD\n", StringComparison.Ordinal);
            int end = text.IndexOf("\n  0\n", at, StringComparison.Ordinal);
            string record = Regex.Replace(text.Substring(at, end - at), @"\n340\n[0-9A-F]+", string.Empty);
            DxfDatabase read = DxfDatabase.Parse(text.Substring(0, at) + record + text.Substring(end));
            var variable = DxfDimVariable.Named("Dimtxsty");

            Assert.Null(((DxfDimStyleTableRecord)read.DimStyleTable["D"]).Text(variable));
            Assert.NotNull(((DxfDimStyleTableRecord)read.DimStyleTable["E"]).Text(variable));
        }

        #endregion

        #region Layers named by group filters

        // Layers Alone, Used (with a line) and Inner, the group filter G1 of the first two holding the group G2 of the third,
        // as AutoCAD 2021 keeps them.
        private static DxfDatabase Grouped()
        {
            var db = new DxfDatabase("AC1032");

            foreach (string name in new[] { "Alone", "Used", "Inner" })
            {
                db.LayerTable.Add(new DxfLayerTableRecord { Name = name });
            }

            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)) { Layer = "Used" });
            db.LayerTable.CreateExtensionDictionary();
            var kept = new DxfDBDictionary { TreatElementsAsHard = true };
            db.LayerTable.ExtensionDictionary.SetAt("ACLYDICTIONARY", kept);
            DxfXrecord outer = Group("G1", db.LayerTable["Alone"], db.LayerTable["Used"]);
            kept.SetAt("*A1", outer);
            outer.CreateExtensionDictionary();
            var nested = new DxfDBDictionary { TreatElementsAsHard = true };
            outer.ExtensionDictionary.SetAt("ACLYDICTIONARY", nested);
            nested.SetAt("*A1", Group("G2", db.LayerTable["Inner"]));
            var stream = new MemoryStream();
            db.Save(stream);
            return DxfDatabase.Open(new MemoryStream(stream.ToArray()));
        }

        private static DxfXrecord Group(string name, params DxfLayerTableRecord[] layers) =>
            new DxfXrecord
            {
                Data = new[]
                {
                    new DxfTypedValue(1, "AcLyLayerGroup"),
                    new DxfTypedValue(90, "1"),
                    new DxfTypedValue(300, name),
                }
                    .Concat(layers.Select(l => new DxfTypedValue(330, l.Handle)))
                    .ToArray(),
            };

        // The layers the XRECORD of a group names, by their handles, the file read again.
        private static string[] Members(DxfDatabase db, string group)
        {
            var kept = (DxfDBDictionary)db.LayerTable.ExtensionDictionary.GetAt("ACLYDICTIONARY");
            var outer = (DxfXrecord)kept.GetAt("*A1");
            DxfXrecord record =
                group == "G1"
                    ? outer
                    : (DxfXrecord)((DxfDBDictionary)outer.ExtensionDictionary.GetAt("ACLYDICTIONARY")).GetAt("*A1");
            return record.Data.Where(g => g.TypeCode == 330).Select(g => g.Value.Trim()).ToArray();
        }

        [Theory]
        [InlineData("purge")]
        [InlineData("erase")]
        [InlineData("erase together")]
        public void ALayerAGroupFilterNames_IsPurgedAndErased_AndTheFilterLetsGoOfIt(string how)
        {
            DxfDatabase db = Grouped();
            DxfLayerTableRecord[] layers = new[] { "Alone", "Used", "Inner" }.Select(n => db.LayerTable[n]).ToArray();
            string used = layers[1].Handle;

            Assert.Equal(new[] { layers[0], layers[2] }, db.Purge(layers.Cast<DxfDBObject>().ToList()));

            if (how == "erase together")
            {
                db.LayerTable.Erase(new[] { layers[0], layers[2] });
            }
            else
            {
                layers[0].Erase();
                layers[2].Erase();
            }

            foreach (bool dwg in new[] { false, true })
            {
                var stream = new MemoryStream();

                if (dwg)
                {
                    DwgWriter.Write(db, stream);
                    stream.Position = 0;
                }
                else
                {
                    db.Save(stream);
                    stream = new MemoryStream(stream.ToArray());
                }

                DxfDatabase read = dwg ? DwgReader.Open(stream) : DxfDatabase.Open(stream);

                Assert.Equal(new[] { used }, Members(read, "G1"));
                Assert.Empty(Members(read, "G2"));
                Assert.Equal("G1", read.LayerFilters.Root.NestedFilters[0].Name);
            }

            var state = new MemoryStream();
            db.SaveState(state);
            Assert.Equal(new[] { used }, Members(DxfDatabase.OpenState(new MemoryStream(state.ToArray())), "G1"));
        }

        [Fact]
        public void ALayerAViewportFreezes_IsStillKept_ThoughAGroupNamesItToo()
        {
            DxfDatabase db = Grouped();
            var viewport = new DxfViewport
            {
                CenterPoint = new GeoPoint3(100, 100, 0),
                Width = 50,
                Height = 50,
            };
            db.PaperSpace.AppendEntity(viewport);
            viewport.FreezeLayersInViewport(new[] { db.LayerTable["Alone"] });

            Assert.Empty(db.Purge(new DxfDBObject[] { db.LayerTable["Alone"] }));
            Assert.Throws<InvalidOperationException>(() => db.LayerTable["Alone"].Erase());
        }

        #endregion

        #region Letters past U+FFFF

        private static DxfDatabase Lettered()
        {
            var db = new DxfDatabase("AC1032");
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "L" + Letters });
            db.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    TextString = "t" + Letters,
                    Height = 2.5,
                    Layer = "L" + Letters,
                }
            );
            return db;
        }

        // A DWG from R2007 holds UTF-16: AutoCAD 2021 reads the escapes \U+D83D written there as eight letters each.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ADwgFromR2007_IsGivenTheLettersThemselves_NotTheirEscapes(bool asText)
        {
            DxfDatabase db = Lettered();
            DwgDrawing drawing;

            if (asText)
            {
                drawing = DwgDrawing.Parse(db.ToText());
            }
            else
            {
                var saved = new MemoryStream();
                db.Save(saved);
                drawing = DwgDrawing.Parse(DxfDatabase.Open(new MemoryStream(saved.ToArray())).File, null);
            }

            string[] values = drawing.All.SelectMany(r => r.Body).Select(g => g.Value).ToArray();

            Assert.Contains("L" + Letters, values);
            Assert.Contains("t" + Letters, values);
            Assert.DoesNotContain(values, v => v.Contains("\\U+D"));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1032")]
        public void LettersPastUFFFF_ComeBackFromADxfAndADwg(string version)
        {
            DxfDatabase db = Lettered();

            foreach (bool dwg in new[] { false, true })
            {
                var stream = new MemoryStream();

                if (dwg)
                {
                    DwgWriter.Write(db, stream, version);
                    stream.Position = 0;
                }
                else
                {
                    db.Save(stream, version);
                    stream = new MemoryStream(stream.ToArray());
                }

                DxfDatabase read = dwg ? DwgReader.Open(stream) : DxfDatabase.Open(stream);
                DxfDBText text = read.ModelSpace.OfType<DxfDBText>().Single();

                Assert.Equal("t" + Letters, text.TextString);
                Assert.Equal("L" + Letters, text.Layer);
                Assert.True(read.LayerTable.Has("L" + Letters));
            }
        }

        // AutoCAD 2021 writes each half of such a letter as one underscore in a name of R12: LA____Z.
        [Fact]
        public void ANameOfR12_HasAnUnderscoreForEachHalfOfSuchALetter()
        {
            var saved = new MemoryStream();
            Lettered().Save(saved, "AC1009");
            DxfDatabase read = DxfDatabase.Open(new MemoryStream(saved.ToArray()));

            Assert.True(read.LayerTable.Has("LA____Z"));
            Assert.Equal("LA____Z", read.ModelSpace.OfType<DxfDBText>().Single().Layer);
            Assert.Equal("t" + Letters, read.ModelSpace.OfType<DxfDBText>().Single().TextString);
        }

        #endregion

        #region Two lines, rows and columns of a table

        private static DxfTable Table(DxfDatabase db)
        {
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 4, 3, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.SetTextString(1, 1, "one");
            return table;
        }

        // The table of a drawing saved and read again, as a DXF, a DWG of R2010 and one of R2018, and as a state.
        private static IEnumerable<DxfTable> Again(DxfDatabase db)
        {
            var saved = new MemoryStream();
            db.Save(saved);
            yield return DxfDatabase.Open(new MemoryStream(saved.ToArray())).ModelSpace.OfType<DxfTable>().Single();

            foreach (string version in new[] { "AC1024", "AC1032" })
            {
                var dwg = new MemoryStream();
                DwgWriter.Write(db, dwg, version);
                yield return DwgReader.Open(new MemoryStream(dwg.ToArray())).ModelSpace.OfType<DxfTable>().Single();
            }

            var state = new MemoryStream();
            db.SaveState(state);
            yield return DxfDatabase
                .OpenState(new MemoryStream(state.ToArray()))
                .ModelSpace.OfType<DxfTable>()
                .Single();
        }

        [Fact]
        public void ATooltipAndWordsOfTwoLines_AreKept()
        {
            var db = new DxfDatabase("AC1032");
            DxfTable table = Table(db);
            table.SetToolTip(1, 1, "one\ntwo");
            table.SetToolTip(2, 1, "three\r\nfour^J");
            table.SetCustomData(1, 1, "Key", "seven\neight");
            table.SetCustomData(1, 1, "Two", "nine\r\nten^ ");

            // As AutoCAD 2021 writes them: ^J, ^M, and a caret as ^ and a space.
            string text = db.ToText().Replace("\r\n", "\n");
            Assert.Contains("\n300\none^Jtwo\n", text);
            Assert.Contains("\n  1\nnine^M^Jten^  \n", text);

            foreach (DxfTable read in Again(db).Concat(new[] { table }))
            {
                Assert.Equal("one\ntwo", read.GetToolTip(1, 1));
                Assert.Equal("three\r\nfour^J", read.GetToolTip(2, 1));
                Assert.Equal("seven\neight", read.GetCustomData(1, 1, "Key"));
                Assert.Equal("nine\r\nten^ ", read.GetCustomData(1, 1, "Two"));
                Assert.Equal("one", read.TextString(1, 1));
            }
        }

        [Fact]
        public void ARowAndAColumn_HoldTheirOwnStyleAndCustomData()
        {
            var db = new DxfDatabase("AC1032");
            DxfTable table = Table(db);

            Assert.Equal(0, table.GetColumnCellStyleId(2));
            Assert.Throws<KeyNotFoundException>(() => table.GetRowCustomData(3, "R"));
            Assert.Throws<ArgumentOutOfRangeException>(() => table.GetRowCellStyleId(4));
            Assert.Throws<ArgumentOutOfRangeException>(() => table.SetColumnCustomData(3, "C", 1));

            table.SetRowCellStyleId(2, 2);
            table.SetColumnCellStyleId(2, 1);
            table.SetRowCustomData(3, "R", "a row\nof two lines");
            table.SetColumnCustomData(1, "C", 5);
            table.SetColumnCustomData(1, "D", 2.5);

            foreach (DxfTable read in Again(db).Concat(new[] { table }))
            {
                Assert.Equal(2, read.GetRowCellStyleId(2));
                Assert.Equal(1, read.GetColumnCellStyleId(2));
                Assert.Equal(0, read.GetColumnCellStyleId(0));
                Assert.Equal("a row\nof two lines", read.GetRowCustomData(3, "R"));
                Assert.Equal(5, read.GetColumnCustomData(1, "C"));
                Assert.Equal(2.5, read.GetColumnCustomData(1, "D"));
                Assert.Throws<KeyNotFoundException>(() => read.GetCustomData(3, 1, "R"));
                Assert.Equal(DxfRowType.DataRow, read.RowType(2));
                Assert.Equal("one", read.TextString(1, 1));
            }

            // A row and a column put in before them leave each its own.
            table.InsertRows(2, 9.0, 1);
            table.InsertColumns(0, 30.0, 1);
            Assert.Equal("a row\nof two lines", table.GetRowCustomData(4, "R"));
            Assert.Equal(5, table.GetColumnCustomData(2, "C"));
            Assert.Equal(1, table.GetColumnCellStyleId(3));
        }

        [Theory]
        [InlineData("here")]
        [InlineData("elsewhere")]
        public void ACopyOfATable_KeepsWhatItsRowsAndColumnsHold(string where)
        {
            var db = new DxfDatabase("AC1032");
            DxfTable table = Table(db);
            table.SetColumnCellStyleId(2, 1);
            table.SetRowCellStyleId(2, 2);
            table.SetRowCustomData(3, "R", "row");
            table.SetColumnCustomData(1, "C", 5);
            DxfDatabase target = where == "here" ? db : new DxfDatabase("AC1032");
            var copy = (DxfTable)table.Clone();
            target.ModelSpace.AppendEntity(copy);

            Assert.Equal("row", copy.GetRowCustomData(3, "R"));
            Assert.Equal(5, copy.GetColumnCustomData(1, "C"));
            Assert.Equal(1, copy.GetColumnCellStyleId(2));
            Assert.Equal(2, copy.GetRowCellStyleId(2));
        }

        #endregion
    }
}
