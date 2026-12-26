using System.IO;
using System.Text;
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
        private static DxfDatabase Bare(string version)
        {
            string header =
                version == null ? string.Empty : "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\n" + version + "\n0\nENDSEC\n";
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

        [Fact]
        public void ADrawingMadeInCode_IsMetric_AndIsSavedAsBefore()
        {
            var made = new DxfDatabase("AC1032");
            var saved = new MemoryStream();
            made.Save(saved);

            Assert.DoesNotContain("$MEASUREMENT", Encoding.UTF8.GetString(saved.ToArray()));
            Assert.Equal(DxfMeasurementValue.Metric, made.Measurement);
            Assert.Equal(5.0, made.PsolWidth);
            Assert.Equal(80.0, made.PsolHeight);
            Assert.Equal(2.5, made.Dimasz);

            // Read again, the file says nothing of its units, and AutoCAD opens it as one of inches.
            Assert.Equal(DxfMeasurementValue.English, DxfDatabase.Open(new MemoryStream(saved.ToArray())).Measurement);

            // Set, though it reads so already, it is said.
            made.Measurement = DxfMeasurementValue.Metric;
            made.PsolWidth = 5.0;
            var again = new MemoryStream();
            made.Save(again);
            DxfDatabase read = DxfDatabase.Open(new MemoryStream(again.ToArray()));
            Assert.Equal(DxfMeasurementValue.Metric, read.Measurement);
            Assert.Equal(5.0, read.PsolWidth);
        }
    }
}
