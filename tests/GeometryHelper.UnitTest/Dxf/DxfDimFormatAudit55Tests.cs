using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Dimension text formatting verified against AutoCAD 2021 (audit55 rows M1 and M5):
    /// leading-only zero suppression on zero values (<c>DIMZIN=4</c>, <c>DIMALTZ=4</c>, <c>DIMTZIN=4</c>,
    /// <c>DIMALTTZ=4</c>, <c>DIMAZIN=1</c>) and vertical-alignment prefix (<c>\A1;</c>, <c>\A2;</c>, or none for
    /// <c>DIMTOLJ=0</c>) across dimension kinds and user overrides even when <c>DIMTOL=0</c> and <c>DIMLIM=0</c>.
    /// </summary>
    public class DxfDimFormatAudit55Tests
    {
        private static DxfRotatedDimension Linear(out DxfDatabase db)
        {
            db = DxfDatabase.Parse(DxfDimensionDrawings.R2018);
            DxfRotatedDimension dim = ByHandle<DxfRotatedDimension>(db, "61");
            Plain(dim);
            return dim;
        }

        private static DxfPoint3AngularDimension Angular(out DxfDatabase db)
        {
            db = DxfDatabase.Parse(DxfDimensionDrawings.R2018);
            DxfPoint3AngularDimension dim = ByHandle<DxfPoint3AngularDimension>(db, "99");
            Plain(dim);
            return dim;
        }

        private static void Plain(DxfDimension dim)
        {
            dim.Dimlunit = 2;
            dim.Dimdec = 4;
            dim.Dimzin = 0;
            dim.Dimrnd = 0.0;
            dim.Dimlfac = 1.0;
            dim.Dimpost = string.Empty;
            dim.Dimalt = false;
            dim.Dimaltf = 25.4;
            dim.Dimaltd = 3;
            dim.Dimaltu = 2;
            dim.Dimaltz = 0;
            dim.Dimaltrnd = 0.0;
            dim.Dimalttd = 3;
            dim.Dimalttz = 0;
            dim.Dimapost = string.Empty;
            dim.Dimdsep = '.';
            dim.Dimfrac = 0;
            dim.Dimaunit = 0;
            dim.Dimadec = 4;
            dim.Dimazin = 0;
            dim.Dimtol = false;
            dim.Dimlim = false;
            dim.Dimtp = 0.0;
            dim.Dimtm = 0.0;
            dim.Dimtolj = 1;
            dim.Dimtdec = 3;
            dim.Dimtzin = 0;
            dim.Dimtfac = 1.0;
            dim.Dimtxt = 0.18;
            dim.Dimscale = 1.0;
        }

        #region Audit55 M1: Leading-only zero suppression on zero value

        [Theory]
        [InlineData(4, 0, '.', "0.0000")]
        [InlineData(4, 4, '.', ".0000")]
        [InlineData(4, 8, '.', "0")]
        [InlineData(4, 12, '.', "0")]
        [InlineData(0, 0, '.', "0")]
        [InlineData(0, 4, '.', "0")]
        [InlineData(0, 8, '.', "0")]
        [InlineData(0, 12, '.', "0")]
        [InlineData(4, 4, ',', ",0000")]
        public void DimzinLeadingSuppressionOnZero_MatchesAutoCad2021(int dec, int zin, char sep, string expected)
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimtolj = 0;
            dim.Dimdec = dec;
            dim.Dimzin = zin;
            dim.Dimdsep = sep;

            Assert.Equal(expected, dim.FormatMeasurement(0.0, string.Empty));
        }

        [Fact]
        public void EngineeringLeadingSuppressionOnZero_MatchesAutoCad2021()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimtolj = 0;
            dim.Dimlunit = 3;
            dim.Dimdec = 2;

            dim.Dimzin = 0;
            Assert.Equal("0.00\"", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 1;
            Assert.Equal("0'-0.00\"", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 4;
            Assert.Equal(".00\"", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 5;
            Assert.Equal("0'-.00\"", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 6;
            Assert.Equal("0'", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 7;
            Assert.Equal(".00\"", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 8;
            Assert.Equal("0\"", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimzin = 12;
            Assert.Equal("0\"", dim.FormatMeasurement(0.0, string.Empty));
        }

        [Fact]
        public void DimaltzDimtzinAndDimalttzLeadingSuppressionOnZero_MatchAutoCad2021()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimtolj = 1;

            // DIMALTZ on zero alternate measurement.
            dim.Dimalt = true;
            dim.Dimaltd = 3;
            dim.Dimaltz = 0;
            Assert.Equal("\\A1;0.0000 [0.000]", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimaltz = 4;
            Assert.Equal("\\A1;0.0000 [.000]", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimaltz = 8;
            Assert.Equal("\\A1;0.0000 [0]", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimaltz = 12;
            Assert.Equal("\\A1;0.0000 [0]", dim.FormatMeasurement(0.0, string.Empty));

            // DIMTZIN on symmetric tolerance 0.0 and deviation tolerance +0.0 / -0.1.
            dim.Dimalt = false;
            dim.Dimtol = true;
            dim.Dimtdec = 3;
            dim.Dimtp = 0.0;
            dim.Dimtm = 0.0;
            dim.Dimtzin = 4;
            Assert.Equal("\\A1;10.0000\u00B1.000", dim.FormatMeasurement(10.0, string.Empty));
            dim.Dimtzin = 8;
            Assert.Equal("\\A1;10.0000\u00B10", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtm = 0.1;
            dim.Dimtzin = 4;
            Assert.Equal("\\A1;10.0000\\S+.000^-.100;", dim.FormatMeasurement(10.0, string.Empty));
            dim.Dimtzin = 8;
            Assert.Equal("\\A1;10.0000\\S+0^-0.1;", dim.FormatMeasurement(10.0, string.Empty));
            dim.Dimtzin = 12;
            Assert.Equal("\\A1;10.0000\\S+0^-.1;", dim.FormatMeasurement(10.0, string.Empty));

            // DIMTZIN on limits 0.0 / 0.0.
            dim.Dimtol = false;
            dim.Dimlim = true;
            dim.Dimtp = 0.0;
            dim.Dimtm = 0.0;
            dim.Dimtzin = 4;
            Assert.Equal("\\A1;\\S.000^.000;", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimtzin = 8;
            Assert.Equal("\\A1;\\S0^0;", dim.FormatMeasurement(0.0, string.Empty));
            dim.Dimtzin = 12;
            Assert.Equal("\\A1;\\S0^0;", dim.FormatMeasurement(0.0, string.Empty));

            // DIMALTTZ on alternate tolerance 0.0 / -0.1.
            dim.Dimlim = false;
            dim.Dimtol = true;
            dim.Dimalt = true;
            dim.Dimaltd = 0;
            dim.Dimaltz = 0;
            dim.Dimtzin = 0;
            dim.Dimtp = 0.0;
            dim.Dimtm = 0.1;
            dim.Dimalttd = 3;
            dim.Dimalttz = 4;
            Assert.Equal(
                "\\A1;10.0000\\S+0.000^-0.100; {\\o\\l\\H0.432;[}254\\S+.000^-2.540;{\\o\\l\\H0.432;]}",
                dim.FormatMeasurement(10.0, string.Empty)
            );
            dim.Dimalttz = 8;
            Assert.Equal(
                "\\A1;10.0000\\S+0.000^-0.100; {\\o\\l\\H0.432;[}254\\S+0^-2.54;{\\o\\l\\H0.432;]}",
                dim.FormatMeasurement(10.0, string.Empty)
            );
            dim.Dimalttz = 12;
            Assert.Equal(
                "\\A1;10.0000\\S+0.000^-0.100; {\\o\\l\\H0.432;[}254\\S+0^-2.54;{\\o\\l\\H0.432;]}",
                dim.FormatMeasurement(10.0, string.Empty)
            );
        }

        [Theory]
        [InlineData(0, 4, 0, "0.0000\u00B0")]
        [InlineData(0, 4, 1, ".0000\u00B0")]
        [InlineData(0, 4, 2, "0\u00B0")]
        [InlineData(0, 4, 3, "0\u00B0")]
        [InlineData(2, 4, 0, "0.0000g")]
        [InlineData(2, 4, 1, ".0000g")]
        [InlineData(2, 4, 2, "0g")]
        [InlineData(2, 4, 3, "0g")]
        [InlineData(3, 4, 0, "0.0000r")]
        [InlineData(3, 4, 1, ".0000r")]
        [InlineData(3, 4, 2, "0r")]
        [InlineData(3, 4, 3, "0r")]
        [InlineData(0, 0, 1, "0\u00B0")]
        public void DimazinLeadingSuppressionOnZero_MatchesAutoCad2021(int aunit, int adec, int azin, string expected)
        {
            DxfPoint3AngularDimension ang = Angular(out _);
            ang.Dimtolj = 0;
            ang.Dimaunit = aunit;
            ang.Dimadec = adec;
            ang.Dimazin = azin;

            Assert.Equal(expected, ang.FormatMeasurement(0.0, string.Empty));
        }

        #endregion

        #region Audit55 M5: Vertical alignment prefix (\A1; / \A2;) without tolerances or limits

        [Fact]
        public void PlainDimensionText_AppliesDimtoljAlignmentPrefixAcrossAllDimensionKindsAndVersions()
        {
            foreach (string drawing in new[] { DxfDimensionDrawings.R2000, DxfDimensionDrawings.R2018 })
            {
                DxfDatabase db = DxfDatabase.Parse(drawing);
                var aligned = new DxfAlignedDimension(
                    GeoPoint3.Origin,
                    new GeoPoint3(10.0, 0.0, 0.0),
                    new GeoPoint3(5.0, 5.0, 0.0),
                    string.Empty,
                    db.DimStyleTable["Standard"]
                );
                var block = new DxfBlockTableRecord { Name = "*D" };
                db.BlockTable.Add(block);
                aligned.DimBlock = block;
                db.ModelSpace.AppendEntity(aligned);

                // Linear (rotated), aligned, radial, diametric, ordinate, plus arc length and jogged where the version carries them.
                DxfDimension[] linearKinds =
                {
                    db.ModelSpace.OfType<DxfRotatedDimension>().First(),
                    aligned,
                    db.ModelSpace.OfType<DxfRadialDimension>().First(),
                    db.ModelSpace.OfType<DxfDiametricDimension>().First(),
                    db.ModelSpace.OfType<DxfOrdinateDimension>().First(),
                    db.ModelSpace.OfType<DxfArcDimension>().FirstOrDefault(),
                    db.ModelSpace.OfType<DxfRadialDimensionLarge>().FirstOrDefault(),
                };

                foreach (DxfDimension dim in linearKinds.Where(d => d != null))
                {
                    Plain(dim);
                    dim.Dimtolj = 0;
                    Assert.Equal("10.0000", dim.FormatMeasurement(10.0, string.Empty));
                    dim.Dimtolj = 1;
                    Assert.Equal("\\A1;10.0000", dim.FormatMeasurement(10.0, string.Empty));
                    dim.Dimtolj = 2;
                    Assert.Equal("\\A2;10.0000", dim.FormatMeasurement(10.0, string.Empty));
                }

                // Angular (2-line and 3-point).
                DxfDimension[] angularKinds =
                {
                    db.ModelSpace.OfType<DxfLineAngularDimension2>().First(),
                    db.ModelSpace.OfType<DxfPoint3AngularDimension>().First(),
                };

                foreach (DxfDimension ang in angularKinds)
                {
                    Plain(ang);
                    ang.Dimadec = 0;
                    ang.Dimtolj = 0;
                    Assert.Equal("45\u00B0", ang.FormatMeasurement(Math.PI / 4.0, string.Empty));
                    ang.Dimtolj = 1;
                    Assert.Equal("\\A1;45\u00B0", ang.FormatMeasurement(Math.PI / 4.0, string.Empty));
                    ang.Dimtolj = 2;
                    Assert.Equal("\\A2;45\u00B0", ang.FormatMeasurement(Math.PI / 4.0, string.Empty));
                }
            }

            // Internal prefix overload (R for radius/jogged, ∅ for diameter) places prefix after \A1; / \A2;.
            DxfRotatedDimension linear = Linear(out _);
            linear.Dimtolj = 1;
            Assert.Equal("\\A1;R8.0000", linear.FormatMeasurement(8.0, string.Empty, "R"));
            Assert.Equal("\\A1;\u220516.0000", linear.FormatMeasurement(16.0, string.Empty, "\u2205"));
            linear.Dimtolj = 0;
            Assert.Equal("R8.0000", linear.FormatMeasurement(8.0, string.Empty, "R"));
            Assert.Equal("\u220516.0000", linear.FormatMeasurement(16.0, string.Empty, "\u2205"));
        }

        [Fact]
        public void UserOverridesWithoutToleranceOrLimits_ReceiveDimtoljPrefixAsAutoCad2021Writes()
        {
            DxfRotatedDimension dim = Linear(out _);

            dim.Dimtolj = 1;
            Assert.Equal("\\A1;CUSTOM", dim.FormatMeasurement(10.0, "CUSTOM"));
            Assert.Equal("\\A1;TYP 10.0000 mm", dim.FormatMeasurement(10.0, "TYP <> mm"));
            Assert.Equal("\\A1;10.0000 TYP", dim.FormatMeasurement(10.0, "<> TYP"));
            Assert.Equal("\\A1;10.0000", dim.FormatMeasurement(10.0, "<>"));
            Assert.Equal(string.Empty, dim.FormatMeasurement(10.0, " "));
            Assert.Equal("\\A1;\\A0;10.0000 mm", dim.FormatMeasurement(10.0, "\\A0;<> mm"));
            Assert.Equal("\\A1;\\A2;CUSTOM", dim.FormatMeasurement(10.0, "\\A2;CUSTOM"));
            Assert.Equal("\\A1;RAD R8.0000", dim.FormatMeasurement(8.0, "RAD <>", "R"));
            Assert.Equal("\\A1;DIA \u220516.0000", dim.FormatMeasurement(16.0, "DIA <>", "\u2205"));

            dim.Dimpost = "L=<> mm";
            Assert.Equal("\\A1;L=10.0000 mm", dim.FormatMeasurement(10.0, string.Empty));
            dim.Dimpost = "mm";
            Assert.Equal("\\A1;10.0000mm", dim.FormatMeasurement(10.0, string.Empty));
            dim.Dimpost = string.Empty;

            dim.Dimtolj = 0;
            Assert.Equal("CUSTOM", dim.FormatMeasurement(10.0, "CUSTOM"));
            Assert.Equal("TYP 10.0000", dim.FormatMeasurement(10.0, "TYP <>"));

            dim.Dimtolj = 2;
            Assert.Equal("\\A2;CUSTOM", dim.FormatMeasurement(10.0, "CUSTOM"));
            Assert.Equal("\\A2;TYP 10.0000", dim.FormatMeasurement(10.0, "TYP <>"));
        }

        #endregion
    }
}
