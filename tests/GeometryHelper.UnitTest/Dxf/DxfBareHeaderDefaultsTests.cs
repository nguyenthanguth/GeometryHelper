using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A DXF whose header gives no variable is read with the values AutoCAD 2021 gives on opening it, which are those of its
    /// imperial drawing whatever MEASUREINIT says; a drawing made in code stays metric.
    /// </summary>
    public class DxfBareHeaderDefaultsTests
    {
        private static DxfDatabase Bare(string version, string more = "")
        {
            string header =
                version == null
                    ? string.Empty
                    : "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\n" + version + "\n" + more + "0\nENDSEC\n";
            string text = header + "0\nSECTION\n2\nENTITIES\n0\nENDSEC\n0\nEOF\n";
            return DxfDatabase.Open(new MemoryStream(Encoding.ASCII.GetBytes(text)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("AC1009")]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        public void AVariableTheHeaderDoesNotGive_IsAsAutoCadGivesIt(string version)
        {
            DxfDatabase db = Bare(version);

            Assert.Equal(DxfMeasurementValue.English, db.Measurement);
            Assert.Equal('.', db.Dimdsep);
            Assert.Equal(0.18, db.Dimasz);
            Assert.Equal(0.18, db.Dimtxt);
            Assert.Equal(0.0625, db.Dimexo);
            Assert.Equal(0.38, db.Dimdli);
            Assert.Equal(0.18, db.Dimexe);
            Assert.Equal(0.09, db.Dimcen);
            Assert.Equal(0.09, db.Dimgap);
            Assert.Equal(25.4, db.Dimaltf);
            Assert.Equal(2, db.Dimaltd);
            Assert.Equal(4, db.Dimdec);
            Assert.Equal(4, db.Dimtdec);
            Assert.Equal(2, db.Dimalttd);
            Assert.Equal(1, db.Dimtolj);
            Assert.Equal(0, db.Dimtzin);
            Assert.Equal(0, db.Dimzin);
            Assert.Equal(0, (int)db.Dimtad);
            Assert.True(db.Dimtih);
            Assert.True(db.Dimtoh);
            Assert.False(db.Dimtofl);
            Assert.Equal(0.25, db.PsolWidth);
            Assert.Equal(4.0, db.PsolHeight);
        }

        // Measured with AutoCAD 2021, each file opened in a session of its own: an R12 or R2000 drawing that gives neither
        // reads DIMASSOC 1 and HIDETEXT 0, one from R2004 on 2 and 1, and DIMASSOC is what $DIMASO says where that is given.
        [Theory]
        [InlineData(null, null, 1, 0)]
        [InlineData("AC1009", null, 1, 0)]
        [InlineData("AC1009", "0", 0, 0)]
        [InlineData("AC1015", null, 1, 0)]
        [InlineData("AC1015", "0", 0, 0)]
        [InlineData("AC1018", null, 2, 1)]
        [InlineData("AC1018", "1", 1, 1)]
        [InlineData("AC1024", null, 2, 1)]
        [InlineData("AC1024", "0", 0, 1)]
        [InlineData("AC1032", null, 2, 1)]
        [InlineData("AC1032", "1", 1, 1)]
        public void DimAssocAndHideText_NotGiven_AreAsAutoCadReadsThem(
            string version,
            string dimaso,
            int assoc,
            int hide
        )
        {
            DxfDatabase db = Bare(version, dimaso == null ? string.Empty : "9\n$DIMASO\n70\n" + dimaso + "\n");

            Assert.Equal(assoc, db.DimAssoc);
            Assert.Equal(hide, db.HideText);
        }

        // AutoCAD keeps both, and the polysolid's size, in DICTIONARYVARs of an R2000 drawing, the header having no variable.
        [Fact]
        public void ADrawingOfR2000_ReadsItsVariablesOfTheDictionary()
        {
            var made = new DxfDatabase("AC1015");
            made.SetVariable("DIMASSOC", "0");
            made.SetVariable("PSOLWIDTH", "7.000000");
            var saved = new MemoryStream();
            made.Save(saved);

            DxfDatabase db = DxfDatabase.Open(new MemoryStream(saved.ToArray()));

            Assert.Equal(0, db.DimAssoc);
            Assert.Equal(1, db.HideText);
            Assert.Equal(7.0, db.PsolWidth);
            Assert.Equal(80.0, db.PsolHeight);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ADrawingMadeInCode_SavedAndReadAgain_IsTheDrawingMade(string version)
        {
            var made = new DxfDatabase(version);
            SortedDictionary<string, string> before = HeaderProperties(made);
            var saved = new MemoryStream();
            made.Save(saved);

            SortedDictionary<string, string> after = HeaderProperties(
                DxfDatabase.Open(new MemoryStream(saved.ToArray()))
            );

            Assert.Equal(before, after);
            Assert.Contains("$MEASUREMENT", Encoding.UTF8.GetString(saved.ToArray()));
            Assert.Equal(DxfMeasurementValue.Metric, made.Measurement);
            Assert.Equal(2, made.DimAssoc);
            Assert.Equal(1, made.HideText);
            Assert.Equal(5.0, made.PsolWidth);
            Assert.Equal(80.0, made.PsolHeight);
            Assert.Equal(2.5, made.Dimasz);
        }

        // AutoCAD 2021 opens a DXF that gives none of these as one of inches and saves its DWG so.
        [Theory]
        [InlineData(null, 1, 0)]
        [InlineData("AC1015", 1, 0)]
        [InlineData("AC1032", 2, 1)]
        public void ADrawingReadBare_SavedAsDwg_SaysWhatItReads(string version, int assoc, int hide)
        {
            var saved = new MemoryStream();
            DwgWriter.Write(Bare(version), saved, "AC1032");
            saved.Position = 0;

            DxfDatabase db = DwgReader.Open(saved);

            Assert.Equal(DxfMeasurementValue.English, db.Measurement);
            Assert.Equal(assoc, db.DimAssoc);
            Assert.Equal(hide, db.HideText);
        }

        // Every property of the drawing that is a value: what its header and its variables say.
        private static SortedDictionary<string, string> HeaderProperties(DxfDatabase db)
        {
            var all = new SortedDictionary<string, string>(StringComparer.Ordinal);

            foreach (PropertyInfo property in typeof(DxfDatabase).GetProperties())
            {
                Type type = property.PropertyType;

                if (property.GetGetMethod() == null || !(type.IsValueType || type == typeof(string)))
                {
                    continue;
                }

                object value = property.GetValue(db);
                all[property.Name] = value is double real
                    ? real.ToString("R", CultureInfo.InvariantCulture)
                    : value?.ToString();
            }

            return all;
        }
    }
}
