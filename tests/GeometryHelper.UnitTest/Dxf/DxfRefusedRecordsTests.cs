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
    /// What AutoCAD 2021 discards a drawing for and a file can hold all the same is put right in what is saved, DXF and DWG:
    /// a record of a name it refuses (a layer <c>A&lt;B</c>, a linetype <c>A;B</c>), a layer <c>*W</c> with no record, the
    /// head of a table of handle 0 and a handle given twice.
    /// </summary>
    public class DxfRefusedRecordsTests
    {
        // A drawing with a record of each table, each of a name that nothing else holds, and what names each.
        private static string Drawing()
        {
            var db = new DxfDatabase("AC1032");
            db.LinetypeTable.Add(new DxfLinetypeTableRecord { Name = "Qlt" });
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "Qlayer" });
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "Qstyle" });
            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "Qdim" });
            var block = new DxfBlockTableRecord { Name = "Qblock" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, 5, 0)));
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.Layer = "Qlayer";
            line.Linetype = "Qlt";
            line.XData = new[] { new DxfTypedValue(1001, "Qapp"), new DxfTypedValue(1000, "x") };
            var text = new DxfDBText
            {
                TextString = "a",
                Position = new GeoPoint3(0, 3, 0),
                Height = 2,
            };
            db.ModelSpace.AppendEntity(text);
            text.TextStyleName = "Qstyle";
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(20, 0, 0), block));

            using (var saved = new MemoryStream())
            {
                db.Save(saved);
                return System.Text.Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");
            }
        }

        private static string Renamed(string text, string from, string to) =>
            string.Join("\n", text.Split('\n').Select(line => line == from ? to : line));

        private static DxfDatabase Saved(DxfDatabase db)
        {
            using (var saved = new MemoryStream())
            {
                db.Save(saved);
                return DxfDatabase.Open(new MemoryStream(saved.ToArray()));
            }
        }

        private static DxfDatabase SavedDwg(DxfDatabase db) =>
            DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, "AC1032")));

        private static DxfLine Line(DxfDatabase db) => db.ModelSpace.OfType<DxfLine>().Single();

        [Theory]
        [InlineData("Qlayer", "A<B", "A_B")]
        [InlineData("Qlayer", " AB ", "AB")]
        // A | of the drawing's own: AutoCAD 2021 opens a DWG that keeps it, its AUDIT naming it as it does of AutoCAD's own,
        // and refuses a DXF with it, its own DXF too.
        [InlineData("Qlayer", "A|B", "A_B", "A|B")]
        public void ALayerOfARefusedName_IsRenamedWithWhatNamesIt(
            string record,
            string refused,
            string name,
            string inDwg = null
        )
        {
            DxfDatabase db = DxfDatabase.Parse(Renamed(Drawing(), record, refused));

            DxfDatabase dxf = Saved(db);
            DxfDatabase dwg = SavedDwg(db);

            Assert.True(dxf.LayerTable.Has(name));
            Assert.Equal(name, Line(dxf).Layer);
            Assert.True(dwg.LayerTable.Has(inDwg ?? name));
            Assert.Equal(inDwg ?? name, Line(dwg).Layer);
        }

        [Fact]
        public void ALinetypeAStyleADimStyleAndAnApplicationOfRefusedNames_AreRenamedWithWhatNamesThem()
        {
            string text = Drawing();
            text = Renamed(text, "Qlt", "*LT");
            text = Renamed(text, "Qstyle", "S;T");
            text = Renamed(text, "Qdim", "D=M");
            text = Renamed(text, "Qapp", "A?P");
            text = Renamed(text, "Qblock", "B|K");
            DxfDatabase db = DxfDatabase.Parse(text);

            foreach (DxfDatabase read in new[] { Saved(db), SavedDwg(db) })
            {
                Assert.Equal("_LT", Line(read).Linetype);
                Assert.Equal("S_T", read.ModelSpace.OfType<DxfDBText>().Single().TextStyleName);
                Assert.True(read.DimStyleTable.Has("D_M"));
                Assert.Equal("A_P", Line(read).XData[0].Value);
                Assert.Equal("B_K", read.ModelSpace.OfType<DxfBlockReference>().Single().Name);
            }
        }

        [Fact]
        public void TwoNamesThatComeToOne_AreNumbered()
        {
            string text = Renamed(Renamed(Drawing(), "Qlayer", "A<B"), "Qlt", "Continuous2");
            DxfDatabase db = DxfDatabase.Parse(text);
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "A_B" });

            Assert.Equal("A_B_1", Line(Saved(db)).Layer);
        }

        [Fact]
        public void ALayerThatBeginsWithAStarAndHasNoRecord_IsGivenOne()
        {
            string text = Drawing();
            string[] lines = text.Split('\n');

            // The line's layer alone: group 8 of the entity.
            for (int i = 0; i + 1 < lines.Length; i++)
            {
                if (lines[i].Trim() == "8" && lines[i + 1] == "Qlayer")
                {
                    lines[i + 1] = "*W";
                }
            }

            DxfDatabase db = DxfDatabase.Parse(string.Join("\n", lines));

            foreach (DxfDatabase read in new[] { Saved(db), SavedDwg(db) })
            {
                Assert.True(read.LayerTable.Has("*W"));
                Assert.Equal("*W", Line(read).Layer);
            }
        }

        // A DXF writes a control character as ^ and a letter (^I a tab), which AutoCAD refuses in a name, and a caret as
        // "^ ", which it takes.
        [Theory]
        [InlineData("A^IB", "A_IB")]
        [InlineData("A^ B", "A^ B")]
        public void ACaretThatWritesAControlCharacter_IsRefused_ACaretItselfIsNot(string written, string name)
        {
            DxfDatabase db = DxfDatabase.Parse(Renamed(Drawing(), "Qlayer", written));

            using (var saved = new MemoryStream())
            {
                db.Save(saved);
                string text = System.Text.Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");

                Assert.Contains("\n  2\n" + name + "\n", text);
                Assert.Contains("\n  8\n" + name + "\n", text);
            }
        }

        // A layout and a page setup name the view they plot (6).
        [Fact]
        public void AViewOfARefusedName_IsRenamedWithTheLayoutThatPlotsIt()
        {
            var made = new DxfDatabase("AC1032");
            made.ViewTable.Add(
                new DxfViewTableRecord
                {
                    Name = "Qview",
                    Height = 100,
                    Width = 100,
                }
            );
            var plan = new DxfLayout { LayoutName = "Plan" };
            plan.AddToLayoutDictionary(made, null);
            plan.PlotType = DxfPlotType.View;
            plan.PlotViewName = "Qview";
            DxfDatabase db = DxfDatabase.Parse(Renamed(made.ToText(), "Qview", "A<B"));

            foreach (DxfDatabase read in new[] { Saved(db), SavedDwg(db) })
            {
                Assert.True(read.ViewTable.Has("A_B"));
                Assert.Equal("A_B", read.Layouts.Single(l => l.LayoutName == "Plan").PlotViewName);
            }
        }

        // The group 70 of a BLOCK_RECORD is the insertion units, not the flags of a symbol: 16 (hectometres) does not make
        // grid|ARROW a block of an external reference, and AutoCAD discards the DXF ("Invalid symbol table record name").
        [Theory]
        [InlineData(DxfUnits.Millimeters)]
        [InlineData(DxfUnits.Hectometers)]
        [InlineData(DxfUnits.Astronomical)]
        public void ABlockRecordOfABar_IsRenamedWhateverItsInsertionUnits(DxfUnits units)
        {
            DxfDatabase made = DxfDatabase.Parse(Drawing());
            made.BlockTable["Qblock"].Units = units;
            DxfDatabase db = DxfDatabase.Parse(Renamed(made.ToText().Replace("\r\n", "\n"), "Qblock", "grid|ARROW"));

            foreach (DxfDatabase read in new[] { Saved(db), SavedDwg(db) })
            {
                Assert.Equal("grid_ARROW", read.ModelSpace.OfType<DxfBlockReference>().Single().Name);
            }
        }

        // What only the drawing in the memory holds goes into the DWG of a drawing put right as into any other.
        [Fact]
        public void ADrawingPutRightForADwg_KeepsItsCurrentTrueColour()
        {
            DxfDatabase db = DxfDatabase.Parse(Renamed(Drawing(), "Qlayer", "A<B"));
            db.CurrentColor = DxfColor.FromRgb(12, 34, 56);

            Assert.Equal(DxfColor.FromRgb(12, 34, 56), SavedDwg(db).CurrentColor);
        }

        // "AB " is AB to the library, which takes the spaces off a name where it reads one: what names the one cannot be
        // told from what names the other, so neither is renamed, and the sound record is left as it is.
        [Fact]
        public void TwoRecordsThatDifferByASpaceAtAnEndAlone_AreNotRenamed()
        {
            DxfDatabase made = DxfDatabase.Parse(Drawing());
            made.LayerTable.Add(new DxfLayerTableRecord { Name = "AB" });
            DxfDatabase db = DxfDatabase.Parse(Renamed(made.ToText().Replace("\r\n", "\n"), "Qlayer", "AB "));

            using (var saved = new MemoryStream())
            {
                db.Save(saved);
                string written = System.Text.Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");

                Assert.Contains("\n  2\nAB\n", written);
                Assert.DoesNotContain("AB_", written);
            }
        }

        // The group of the handle of the nth record of a type, as the index of its value.
        private static int HandleAt(string[] lines, string type, int nth)
        {
            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0" && lines[i + 1] == type && nth-- == 0)
                {
                    for (int j = i + 2; ; j += 2)
                    {
                        if (lines[j].Trim() == "5")
                        {
                            return j + 1;
                        }
                    }
                }
            }

            throw new ArgumentException(type);
        }

        private static List<string> Handles(DxfDatabase db)
        {
            using (var saved = new MemoryStream())
            {
                db.Save(saved);
                string[] lines = System.Text.Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n").Split('\n');
                var handles = new List<string>();
                bool first = false;
                bool header = true;

                for (int i = 0; i + 1 < lines.Length; i += 2)
                {
                    int code = int.Parse(lines[i].Trim());
                    header &= !(code == 0 && lines[i + 1] == "ENDSEC");

                    if (code == 0)
                    {
                        first = true;
                    }
                    else if (!header && first && (code == 5 || code == 105))
                    {
                        handles.Add(lines[i + 1]);
                        first = false;
                    }
                }

                return handles;
            }
        }

        [Theory]
        [InlineData("LINE", 1, "LAYER", 1)]
        [InlineData("LINE", 1, "TEXT", 0)]
        [InlineData("LAYER", 0, "LAYER", 1)]
        public void AHandleGivenTwice_IsGivenOnce(string one, int first, string other, int second)
        {
            string[] lines = Drawing().Split('\n');
            lines[HandleAt(lines, other, second)] = lines[HandleAt(lines, one, first)];
            DxfDatabase db = DxfDatabase.Parse(string.Join("\n", lines));

            List<string> handles = Handles(db);

            Assert.Equal(handles.Count, handles.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Equal("Qlayer", Line(Saved(db)).Layer);
            Assert.Equal("Qlayer", Line(SavedDwg(db)).Layer);
        }

        [Theory]
        [InlineData("LAYER")]
        [InlineData("APPID")]
        [InlineData("BLOCK_RECORD")]
        public void ATableOfHandle0_IsGivenAHandle(string table)
        {
            string[] lines = Drawing().Split('\n');

            for (int i = 0; i + 3 < lines.Length; i += 2)
            {
                if (lines[i + 1] == "TABLE" && lines[i + 3] == table)
                {
                    int at = i + 4;

                    while (lines[at].Trim() != "5")
                    {
                        at += 2;
                    }

                    lines[at + 1] = "0";
                    break;
                }
            }

            DxfDatabase db = DxfDatabase.Parse(string.Join("\n", lines));

            Assert.DoesNotContain("0", Handles(db));

            // Every record of the table names the head's new handle as its owner.
            using (var saved = new MemoryStream())
            {
                db.Save(saved);
                string[] written = System
                    .Text.Encoding.UTF8.GetString(saved.ToArray())
                    .Replace("\r\n", "\n")
                    .Split('\n');
                var handles = new HashSet<string>(Handles(db), StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i + 1 < written.Length; i += 2)
                {
                    if (written[i].Trim() == "330" && written[i + 1] != "0")
                    {
                        Assert.Contains(written[i + 1], handles);
                    }
                }
            }
            Assert.Equal("Qlayer", Line(SavedDwg(db)).Layer);
        }

        [Fact]
        public void AnApplicationWithANoBreakSpaceAtItsEnd_IsRegisteredWithIt()
        {
            string text = Drawing();
            string[] lines = text.Split('\n');

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "1001" && lines[i + 1] == "Qapp")
                {
                    lines[i + 1] = "AB\u00a0";
                }
            }

            DxfDatabase db = DxfDatabase.Parse(string.Join("\n", lines));

            using (var saved = new MemoryStream())
            {
                db.Save(saved);
                string written = System.Text.Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");

                // The record's name and the data's: a group 2 and a group 1001.
                Assert.Contains("\n  2\nAB\u00a0\n", written);
                Assert.Contains("\n1001\nAB\u00a0\n", written);
            }

            byte[] dwg = DwgWriter.ToDwg(db, "AC1032");
            var names = new List<string>();

            foreach (string line in DwgReader.Open(new MemoryStream(dwg)).ToText().Replace("\r\n", "\n").Split('\n'))
            {
                if (line.StartsWith("AB", StringComparison.Ordinal))
                {
                    names.Add(line);
                }
            }

            Assert.Equal(new[] { "AB\u00a0", "AB\u00a0" }, names);
        }
    }
}
