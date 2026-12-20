using System.IO;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The limits of paper space (<c>$PLIMMIN</c>, <c>$PLIMMAX</c>) of a drawing whose header gives none. AutoCAD 2021
    /// reads them as (0, 0) and (12, 9), whatever limits its layouts carry; measured in accoreconsole by saving such a DXF
    /// with DXFOUT (ghpl1). The DXF reader and the DWG writer must give the same corner.
    /// </summary>
    public class DwgPaperSpaceLimitsTests
    {
        private const string EmptyHeader =
            "0\nSECTION\n2\nHEADER\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n0\nENDSEC\n0\nEOF\n";

        private static DxfDatabase ThroughDwg(DxfDatabase database, string version)
        {
            var stream = new MemoryStream();
            DwgWriter.Write(database, stream, version);
            stream.Position = 0;
            return DwgReader.Open(stream);
        }

        [Fact]
        public void ADrawingWithNoHeader_HasTheLimitsOfPaperSpaceAutoCadReads()
        {
            DxfDatabase db = DxfDatabase.Parse(EmptyHeader);

            Assert.Equal(new GeoPoint2(0.0, 0.0), db.Plimmin);
            Assert.Equal(new GeoPoint2(12.0, 9.0), db.Plimmax);
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1027")]
        [InlineData("AC1018")]
        public void ADrawingWithNoHeader_KeepsItsPaperSpaceLimitsThroughDwg(string version)
        {
            DxfDatabase db = DxfDatabase.Parse(EmptyHeader);
            DxfDatabase again = ThroughDwg(db, version);

            Assert.Equal(db.Plimmin, again.Plimmin);
            Assert.Equal(db.Plimmax, again.Plimmax);
        }

        [Fact]
        public void PaperSpaceLimitsTheHeaderGives_AreKeptThroughDwg()
        {
            DxfDatabase db = DxfDatabase.Parse(EmptyHeader);
            db.Plimmin = new GeoPoint2(5.0, 6.0);
            db.Plimmax = new GeoPoint2(420.0, 297.0);

            DxfDatabase again = ThroughDwg(db, "AC1032");

            Assert.Equal(new GeoPoint2(5.0, 6.0), again.Plimmin);
            Assert.Equal(new GeoPoint2(420.0, 297.0), again.Plimmax);
        }
    }
}
