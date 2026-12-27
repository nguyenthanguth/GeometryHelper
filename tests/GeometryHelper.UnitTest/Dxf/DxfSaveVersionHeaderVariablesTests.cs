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
