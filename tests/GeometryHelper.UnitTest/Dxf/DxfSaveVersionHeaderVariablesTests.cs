using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A drawing saved in a version whose header has no place for a variable keeps it where AutoCAD 2021 keeps it, measured by
    /// SAVEAS of one drawing to each version: a DICTIONARYVAR, or, for the dimension variables of R2007, an XRECORD of
    /// ACAD_2007HEADERVARS_RT; saved in a later version again, it is back in the header.
    /// </summary>
    public class DxfSaveVersionHeaderVariablesTests
    {
        private static readonly (string Name, int Code, string Value)[] Set =
        {
            ("$SORTENTS", 280, "96"),
            ("$HIDETEXT", 280, "1"),
            ("$HALOGAP", 280, "5"),
            ("$OBSCOLOR", 70, "3"),
            ("$INTERSECTIONDISPLAY", 280, "1"),
            ("$DIMASSOC", 280, "1"),
            ("$PROJECTNAME", 1, "P1"),
            ("$LENSLENGTH", 40, "35.0"),
            ("$PSOLWIDTH", 40, "7.0"),
            ("$PSOLHEIGHT", 40, "90.0"),
            ("$LOFTANG1", 40, "0.3"),
            ("$TIMEZONE", 70, "7000"),
            ("$SHOWHIST", 280, "2"),
            ("$DIMFXL", 40, "2.5"),
            ("$DIMFXLON", 70, "1"),
            ("$DIMTFILL", 70, "2"),
            ("$DIMTFILLCLR", 70, "3"),
            ("$INTERFERECOLOR", 62, "4"),
        };

        private static DxfDatabase Drawing()
        {
            var db = new DxfDatabase("AC1032");

            foreach ((string name, int code, string value) in Set)
            {
                db.SetHeader(name, new DxfTypedValue((short)code, value));
            }

            return db;
        }

        private static string Saved(DxfDatabase db, string version)
        {
            var stream = new MemoryStream();
            db.Save(stream, version);
            return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
        }

        private static DxfDatabase Read(string text) =>
            DxfDatabase.Open(new MemoryStream(Encoding.UTF8.GetBytes(text)));

        private static void SameHeader(DxfDatabase db, IEnumerable<string> names)
        {
            foreach ((string name, int _, string value) in Set.Where(s => names.Contains(s.Name)))
            {
                IReadOnlyList<DxfTypedValue> header = db.GetHeader(name);
                Assert.True(header != null, name + " is not in the header");
                Assert.Equal(double.Parse(value == "P1" ? "0" : value), Number(header[0]));

                if (value == "P1")
                {
                    Assert.Equal("P1", header[0].Value.ToString());
                }
            }
        }

        private static double Number(DxfTypedValue value) =>
            double.TryParse(
                value.Value.ToString(),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out double number
            )
                ? number
                : 0;

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void SavedDown_TheVariablesAreKeptAsAutoCadKeepsThem_AndComeBackUp(string version)
        {
            string down = Saved(Drawing(), version);
            DxfDatabase read = Read(down);

            Assert.Equal(1, read.HideText);
            Assert.Equal(1, read.DimAssoc);
            Assert.Equal(7.0, read.PsolWidth);
            Assert.Equal(90.0, read.PsolHeight);
            Assert.Contains("  3\nLENSLENGTH\n350\n", down);
            Assert.Contains("\n  1\n35.000000\n", down);
            Assert.Contains("  3\nACAD_2007HEADERVARS_RT\n350\n", down);

            string up = Saved(read, "AC1032");

            Assert.DoesNotContain("ACAD_2007HEADERVARS_RT", up);
            SameHeader(Read(up), Set.Select(s => s.Name));
        }

        [Fact]
        public void SavedDownAsADwg_TheVariablesComeBackUp()
        {
            var stream = new MemoryStream();
            DwgWriter.Write(Drawing(), stream, "AC1015");
            stream.Position = 0;
            DxfDatabase read = DwgReader.Open(stream);

            Assert.Equal(1, read.HideText);
            Assert.Equal(7.0, read.PsolWidth);
            SameHeader(Read(Saved(read, "AC1032")), Set.Select(s => s.Name));
        }

        // The DWG writer converts no drawing on its way to R2018.
        [Fact]
        public void ADrawingOfR2000WrittenAsADwgOfR2018_HasTheVariablesInItsHeader()
        {
            var stream = new MemoryStream();
            DwgWriter.Write(Read(Saved(Drawing(), "AC1015")), stream, "AC1032");
            stream.Position = 0;

            SameHeader(DwgReader.Open(stream), Set.Select(s => s.Name));
        }

        private static double Said(DxfDatabase db, string name) => Number(db.GetHeader(name)[0]);

        // A drawing of R2000 gone up through the DWG writer still has ACAD_2007HEADERVARS_RT: saved down once more, its
        // records are of the header's values, not those it was opened with.
        [Fact]
        public void SavedDownAgain_ARecordOfTheRoundTripLeftInTheDrawing_TakesTheNewValue()
        {
            var up = new MemoryStream();
            DwgWriter.Write(Read(Saved(Drawing(), "AC1015")), up, "AC1032");
            up.Position = 0;
            DxfDatabase db = DwgReader.Open(up);
            db.SetHeader("$DIMFXL", new DxfTypedValue(40, "3.0"));
            db.SetHeader("$DIMFXLON", new DxfTypedValue(70, "0"));

            DxfDatabase again = Read(Saved(Read(Saved(db, "AC1015")), "AC1032"));

            Assert.Equal(3.0, Said(again, "$DIMFXL"));
            Assert.True(again.GetHeader("$DIMFXLON") == null || Said(again, "$DIMFXLON") == 0.0);
        }

        // R2000 reads 0 and 1 where a drawing says nothing, R2004 on 1 and 2: AutoCAD 2021 writes what it read.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void SavedDownAndUp_HiddenTextsStayOff(string version)
        {
            var db = new DxfDatabase("AC1032");
            db.SetHeader("$HIDETEXT", new DxfTypedValue(280, "0"));

            DxfDatabase again = Read(Saved(Read(Saved(db, version)), "AC1032"));

            Assert.Equal(0, again.HideText);
            Assert.Equal(2, again.DimAssoc);
        }

        [Fact]
        public void SavedUp_ADrawingOfR2000ThatSaysNothing_ReadsAsItDid()
        {
            // A drawing of R2000 with no DICTIONARYVAR of either, as AutoCAD 2021 writes one whose texts are not hidden.
            string text = new DxfDatabase("AC1015").ToText().Replace("\r\n", "\n");
            DxfDatabase old = Read(
                System.Text.RegularExpressions.Regex.Replace(text, "  3\n(HIDETEXT|DIMASSOC)\n350\n[0-9A-F]+\n", "")
            );

            DxfDatabase up = Read(Saved(old, "AC1032"));

            Assert.Equal((0, 1), (old.HideText, old.DimAssoc));
            Assert.Equal((0, 1), (up.HideText, up.DimAssoc));
        }

        // AutoCAD 2021 reads none of the DICTIONARYVARs of a drawing of R2018, whose header says nothing of these: it saves
        // them as R2000 with what it did read.
        [Fact]
        public void SavedDown_ARecordTheHeaderHasPassed_IsNotWhatTheEarlierVersionReads()
        {
            var db = new DxfDatabase("AC1032");
            string text = db.ToText().Replace("\r\n", "\n");

            foreach (string name in new[] { "$PSOLWIDTH", "$HIDETEXT", "$DIMASSOC" })
            {
                int at = text.IndexOf("\n  9\n" + name + "\n", System.StringComparison.Ordinal);
                int end = text.IndexOf("\n  9\n", at + 1, System.StringComparison.Ordinal);
                text = text.Remove(at, end - at);
            }

            DxfDatabase passed = Read(text);
            passed.SetVariable("PSOLWIDTH", "3.000000");
            passed.SetVariable("HIDETEXT", "0");
            passed.SetVariable("HALOGAP", "9");

            foreach (string version in new[] { "AC1015", "AC1018" })
            {
                DxfDatabase down = Read(Saved(passed, version));

                Assert.Equal(0.25, down.PsolWidth);
                Assert.Equal(1, down.HideText);
                Assert.Equal(2, down.DimAssoc);
            }

            Assert.Equal(0, Read(Saved(passed, "AC1015")).Variable("HALOGAP") == null ? 0 : 9);
        }

        [Fact]
        public void SavedDown_AVariableAsItIsReadWithoutARecord_GetsNone()
        {
            var db = new DxfDatabase("AC1032");
            db.SetHeader("$HIDETEXT", new DxfTypedValue(280, "0"));
            db.SetHeader("$PSOLWIDTH", new DxfTypedValue(40, "0.25"));
            db.SetHeader("$DIMFXL", new DxfTypedValue(40, "1.0"));

            string down = Saved(db, "AC1015");

            Assert.DoesNotContain("  3\nHIDETEXT\n350\n", down);
            Assert.DoesNotContain("  3\nPSOLWIDTH\n350\n", down);
            Assert.DoesNotContain("ACAD_2007HEADERVARS_RT", down);
            Assert.Contains("  3\nDIMASSOC\n350\n", down);
        }
    }
}
