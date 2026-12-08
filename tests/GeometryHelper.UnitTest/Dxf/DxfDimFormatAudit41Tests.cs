using System;
using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Dimension text formatting and database dimension-variable checks verified against AutoCAD 2021 (audit41):
    /// tolerances, limits, alternate units, DIMRND midpoint rounding, space before alternate brackets, real-variable
    /// bounds and DIMADEC = -1 resolution.
    /// </summary>
    public class DxfDimFormatAudit41Tests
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
            dim.Dimaltd = 2;
            dim.Dimaltu = 2;
            dim.Dimaltz = 0;
            dim.Dimaltrnd = 0.0;
            dim.Dimalttd = 2;
            dim.Dimalttz = 0;
            dim.Dimapost = string.Empty;
            dim.Dimdsep = '.';
            dim.Dimfrac = 0;
            dim.Dimaunit = 0;
            dim.Dimadec = 2;
            dim.Dimazin = 0;
            dim.Dimtol = false;
            dim.Dimlim = false;
            dim.Dimtp = 0.0;
            dim.Dimtm = 0.0;
            dim.Dimtolj = 1;
            dim.Dimtdec = 4;
            dim.Dimtzin = 0;
            dim.Dimtfac = 1.0;
            dim.Dimtxt = 0.18;
            dim.Dimscale = 1.0;
        }

        #region Row 4: Tolerances, limits and alternate units

        [Fact]
        public void SymmetricTolerance_IsWrittenWithPlusMinus_IncludingZeroAndNegativePair()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimtol = true;

            dim.Dimtp = 0.1;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;10.0000\u00B10.1000", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtp = 0.0;
            dim.Dimtm = 0.0;
            Assert.Equal("\\A1;10.0000\u00B10.0000", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtp = -0.1;
            dim.Dimtm = -0.1;
            Assert.Equal("\\A1;10.0000\u00B10.1000", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtzin = 8;
            dim.Dimtp = 0.0;
            dim.Dimtm = 0.0;
            Assert.Equal("\\A1;10.0000\u00B10", dim.FormatMeasurement(10.0, string.Empty));
        }

        [Fact]
        public void DeviationTolerance_StacksUpperAndLowerWithAutoCadSigns()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimtol = true;

            dim.Dimtp = 0.2;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;10.0000\\S+0.2000^-0.1000;", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtp = 0.0;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;10.0000\\S+0.0000^-0.1000;", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtp = 0.2;
            dim.Dimtm = -0.1;
            Assert.Equal("\\A1;10.0000\\S+0.2000^+0.1000;", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtp = -0.2;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;10.0000\\S-0.2000^-0.1000;", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtp = 0.1;
            dim.Dimtm = 0.0;
            Assert.Equal("\\A1;10.0000\\S+0.1000^-0.0000;", dim.FormatMeasurement(10.0, string.Empty));

            // Raw DIMTP != DIMTM stays deviation even when rounded to equal strings.
            dim.Dimtdec = 2;
            dim.Dimtp = 0.104;
            dim.Dimtm = 0.101;
            Assert.Equal("\\A1;10.0000\\S+0.10^-0.10;", dim.FormatMeasurement(10.0, string.Empty));

            // DIMTDEC and DIMTZIN govern tolerances independently of DIMDEC and DIMZIN.
            dim.Dimtdec = 2;
            dim.Dimtzin = 8;
            dim.Dimtp = 0.2;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;10.0000\\S+0.2^-0.1;", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtdec = 4;
            dim.Dimtp = -0.00001;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;10.0000\\S-0^-0.1;", dim.FormatMeasurement(10.0, string.Empty));
        }

        [Fact]
        public void ToleranceJustificationAndTextHeightFactor_WriteAlignmentAndAbsoluteHeight()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimtol = true;
            dim.Dimtp = 0.2;
            dim.Dimtm = 0.1;
            dim.Dimtfac = 0.5;

            dim.Dimtolj = 0;
            Assert.Equal("10.0000{\\H0.09;\\S+0.2000^-0.1000;}", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtolj = 1;
            Assert.Equal("\\A1;10.0000{\\H0.09;\\S+0.2000^-0.1000;}", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtolj = 2;
            Assert.Equal("\\A2;10.0000{\\H0.09;\\S+0.2000^-0.1000;}", dim.FormatMeasurement(10.0, string.Empty));

            // Absolute height scales by DIMTXT * DIMSCALE * DIMTFAC (DIMSCALE=0 acts as 1).
            dim.Dimtolj = 1;
            dim.Dimtxt = 2.5;
            dim.Dimscale = 2.0;
            Assert.Equal("\\A1;10.0000{\\H2.5;\\S+0.2000^-0.1000;}", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtp = 0.1;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;10.0000{\\H2.5;\u00B10.1000}", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimscale = 0.0;
            dim.Dimtol = false;
            dim.Dimlim = true;
            dim.Dimtp = 0.2;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;{\\H1.25;\\S10.2000^9.9000;}", dim.FormatMeasurement(10.0, string.Empty));
        }

        [Fact]
        public void LimitsDimension_StacksUpperOverLower_UsingDimtdecDimtzinAndRoundedBase()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimlim = true;
            dim.Dimtp = 0.2;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;\\S10.2000^9.9000;", dim.FormatMeasurement(10.0, string.Empty));

            // Uses DIMTDEC and DIMTZIN rather than DIMDEC and DIMZIN.
            dim.Dimdec = 2;
            dim.Dimtdec = 4;
            dim.Dimzin = 8;
            dim.Dimtzin = 0;
            dim.Dimtp = 0.25;
            dim.Dimtm = 0.15;
            Assert.Equal("\\A1;\\S10.2500^9.8500;", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimdec = 4;
            dim.Dimtdec = 2;
            dim.Dimzin = 0;
            dim.Dimtzin = 8;
            Assert.Equal("\\A1;\\S10.25^9.85;", dim.FormatMeasurement(10.0, string.Empty));

            // DIMRND rounds the base measurement before adding DIMTP and subtracting DIMTM.
            dim.Dimrnd = 0.5;
            dim.Dimtp = 0.1;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;\\S10.1^9.9;", dim.FormatMeasurement(10.2, string.Empty));

            // DIMLFAC scales the measurement, not DIMTP/DIMTM.
            dim.Dimrnd = 0.0;
            dim.Dimtdec = 4;
            dim.Dimtzin = 0;
            dim.Dimlfac = 2.0;
            dim.Dimtp = 0.2;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;\\S20.2000^19.9000;", dim.FormatMeasurement(10.0, string.Empty));

            // When both DIMTOL and DIMLIM are true, DIMTOL wins.
            dim.Dimlfac = 1.0;
            dim.Dimtol = true;
            Assert.Equal("\\A1;10.0000\\S+0.2000^-0.1000;", dim.FormatMeasurement(10.0, string.Empty));
        }

        [Fact]
        public void AlternateUnitsWithToleranceOrLimits_UseDimalttdDimalttzAndTallBrackets()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimalt = true;
            dim.Dimaltf = 10.0;
            dim.Dimaltd = 3;
            dim.Dimalttd = 2;
            dim.Dimalttz = 0;
            dim.Dimtol = true;
            dim.Dimtp = 0.1;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;10.0000\u00B10.1000 [100.000\u00B11.00]", dim.FormatMeasurement(10.0, string.Empty));

            // Stacked alternate tolerance wraps brackets at 2.4 * tolHeight when > textHeight.
            dim.Dimtp = 0.2;
            dim.Dimtm = 0.1;
            dim.Dimalttd = 1;
            dim.Dimalttz = 8;
            Assert.Equal(
                "\\A1;10.0000\\S+0.2000^-0.1000; {\\o\\l\\H0.432;[}100.000\\S+2^-1;{\\o\\l\\H0.432;]}",
                dim.FormatMeasurement(10.0, string.Empty)
            );

            // Below threshold (2.4 * 0.4 <= 1.0): plain brackets.
            dim.Dimtxt = 1.0;
            dim.Dimtfac = 0.4;
            dim.Dimaltd = 2;
            dim.Dimalttd = 2;
            dim.Dimalttz = 0;
            Assert.Equal(
                "\\A1;10.0000{\\H0.4;\\S+0.2000^-0.1000;} [100.00{\\H0.4;\\S+2.00^-1.00;}]",
                dim.FormatMeasurement(10.0, string.Empty)
            );

            // Alternate limits use DIMALTTD/DIMALTTZ and tall brackets.
            dim.Dimtxt = 0.18;
            dim.Dimtfac = 1.0;
            dim.Dimtol = false;
            dim.Dimlim = true;
            dim.Dimaltd = 3;
            dim.Dimalttd = 1;
            dim.Dimalttz = 8;
            Assert.Equal(
                "\\A1;\\S10.2000^9.9000; {\\o\\l\\H0.432;[}\\S102^99;{\\o\\l\\H0.432;]}",
                dim.FormatMeasurement(10.0, string.Empty)
            );
        }

        [Fact]
        public void DimpostAndDimapostWithToleranceOrLimits_WrapMarkedPostAndRepeatPureSuffix()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimtol = true;
            dim.Dimtp = 0.2;
            dim.Dimtm = 0.1;

            dim.Dimpost = "L=<> mm";
            Assert.Equal("\\A1;L=10.0000\\S+0.2000^-0.1000; mm", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimpost = "mm";
            Assert.Equal("\\A1;10.0000mm\\S+0.2000mm^-0.1000mm;", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtp = 0.1;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;10.0000mm\u00B10.1000mm", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimtol = false;
            dim.Dimlim = true;
            dim.Dimtp = 0.2;
            dim.Dimtm = 0.1;
            Assert.Equal("\\A1;\\S10.2000mm^9.9000mm;", dim.FormatMeasurement(10.0, string.Empty));

            dim.Dimpost = string.Empty;
            dim.Dimalt = true;
            dim.Dimaltf = 10.0;
            dim.Dimaltd = 2;
            dim.Dimalttd = 2;
            dim.Dimapost = "~[] mm";
            Assert.Equal(
                "\\A1;\\S10.2000^9.9000; {\\o\\l\\H0.432;[}~\\S102.00^99.00; mm{\\o\\l\\H0.432;]}",
                dim.FormatMeasurement(10.0, string.Empty)
            );
        }

        [Fact]
        public void AngularAndArchitecturalTolerancesAndLimits_FollowAutoCad2021Rules()
        {
            DxfPoint3AngularDimension ang = Angular(out _);
            ang.Dimtol = true;
            ang.Dimadec = 2;
            ang.Dimtdec = 3;
            ang.Dimazin = 0;
            ang.Dimtzin = 8;
            ang.Dimtp = 0.5;
            ang.Dimtm = 0.5;
            Assert.Equal("\\A1;45.00\u00B0\u00B10.50\u00B0", ang.FormatMeasurement(Math.PI / 4.0, string.Empty));

            ang.Dimtp = 0.5;
            ang.Dimtm = 0.25;
            Assert.Equal(
                "\\A1;45.00\u00B0\\S+0.50\u00B0^-0.25\u00B0;",
                ang.FormatMeasurement(Math.PI / 4.0, string.Empty)
            );

            ang.Dimtol = false;
            ang.Dimlim = true;
            Assert.Equal("\\A1;\\S45.50\u00B0^44.75\u00B0;", ang.FormatMeasurement(Math.PI / 4.0, string.Empty));

            // DMS, grads and radians interpret DIMTP/DIMTM in the display unit.
            ang.Dimadec = 4;
            ang.Dimaunit = 1;
            Assert.Equal("\\A1;\\S45\u00B030'0\"^44\u00B045'0\";", ang.FormatMeasurement(Math.PI / 4.0, string.Empty));
            ang.Dimaunit = 2;
            Assert.Equal("\\A1;\\S50.5000g^49.7500g;", ang.FormatMeasurement(Math.PI / 4.0, string.Empty));
            ang.Dimaunit = 3;
            Assert.Equal("\\A1;\\S1.2854r^0.5354r;", ang.FormatMeasurement(Math.PI / 4.0, string.Empty));

            // Architectural stacked fractions escape '/' inside tolerance/limit stacks.
            DxfRotatedDimension arch = Linear(out _);
            arch.Dimlunit = 4;
            arch.Dimdec = 2;
            arch.Dimtdec = 2;
            arch.Dimfrac = 0;
            arch.Dimtxt = 1.0;
            arch.Dimtfac = 0.5;
            arch.Dimtol = true;
            arch.Dimtp = 0.5;
            arch.Dimtm = 0.25;
            Assert.Equal(
                "\\A1;1'-3{\\H0.5x;\\S1/2;}\"{\\H0.5;\\S+1\\/2\"^-1\\/4\";}",
                arch.FormatMeasurement(15.5, string.Empty)
            );
            arch.Dimtol = false;
            arch.Dimlim = true;
            Assert.Equal("\\A1;{\\H0.5;\\S1'-4\"^1'-3 1\\/4\";}", arch.FormatMeasurement(15.5, string.Empty));
        }

        #endregion

        #region Row 9: DIMRND midpoint rounding (ToEven) while DIMDEC stays AwayFromZero

        [Theory]
        [InlineData(5.0, 2.5, "\\A1;0.0000")]
        [InlineData(5.0, 7.5, "\\A1;10.0000")]
        [InlineData(5.0, 12.5, "\\A1;10.0000")]
        [InlineData(5.0, 17.5, "\\A1;20.0000")]
        [InlineData(5.0, 22.5, "\\A1;20.0000")]
        [InlineData(5.0, 27.5, "\\A1;30.0000")]
        [InlineData(1.0, 0.5, "\\A1;0.0000")]
        [InlineData(1.0, 1.5, "\\A1;2.0000")]
        [InlineData(1.0, 2.5, "\\A1;2.0000")]
        [InlineData(0.5, 0.25, "\\A1;0.0000")]
        [InlineData(0.5, 0.75, "\\A1;1.0000")]
        [InlineData(0.5, 1.25, "\\A1;1.0000")]
        [InlineData(0.1, 0.05, "\\A1;0.0000")]
        [InlineData(0.1, 0.15, "\\A1;0.2000")]
        [InlineData(0.1, 0.25, "\\A1;0.2000")]
        public void Dimrnd_RoundsHalfwayTiesToEven(double step, double value, string expected)
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimrnd = step;
            dim.Dimdec = 4;
            Assert.Equal(expected, dim.FormatMeasurement(value, string.Empty));
        }

        [Fact]
        public void Dimaltrnd_RoundsHalfwayTiesToEven_AndDimdecStaysAwayFromZero()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimalt = true;
            dim.Dimaltf = 1.0;
            dim.Dimaltrnd = 5.0;
            dim.Dimaltd = 4;
            Assert.Equal("\\A1;2.5000 [0.0000]", dim.FormatMeasurement(2.5, string.Empty));
            Assert.Equal("\\A1;7.5000 [10.0000]", dim.FormatMeasurement(7.5, string.Empty));
            Assert.Equal("\\A1;12.5000 [10.0000]", dim.FormatMeasurement(12.5, string.Empty));
            Assert.Equal("\\A1;17.5000 [20.0000]", dim.FormatMeasurement(17.5, string.Empty));

            dim.Dimalt = false;
            dim.Dimdec = 2;
            Assert.Equal("\\A1;10.01", dim.FormatMeasurement(10.005, string.Empty));
            Assert.Equal("\\A1;10.02", dim.FormatMeasurement(10.015, string.Empty));
            Assert.Equal("\\A1;10.03", dim.FormatMeasurement(10.025, string.Empty));
            Assert.Equal("\\A1;10.04", dim.FormatMeasurement(10.035, string.Empty));
        }

        #endregion

        #region Row 14: Space before alternate units bracket

        [Fact]
        public void AlternateUnits_HaveASpaceBeforeTheOpeningBracket()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimalt = true;
            Assert.Equal("\\A1;10.0000 [254.00]", dim.FormatMeasurement(10.0, string.Empty));
            Assert.Equal("\\A1;10.0000 [254.00] TYP", dim.FormatMeasurement(10.0, "<> TYP"));
        }

        [Fact]
        public void AlternatePlaceholderInOverride_ReplacesFirstBracketsOnlyWhenPrimaryPlaceholderPresent()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimalt = true;

            // audit39 3(b) / rv.out: six AutoCAD 2021 override rows (Plain sets Dimtolj = 1 -> \A1;).
            Assert.Equal("\\A1;10.0000 (alt:  [254.00])", dim.FormatMeasurement(10.0, "<> (alt: [])"));
            Assert.Equal("\\A1;x [] y", dim.FormatMeasurement(10.0, "x [] y"));
            Assert.Equal("\\A1; [254.00] then 10.0000", dim.FormatMeasurement(10.0, "[] then <>"));

            dim.Dimlunit = 4;
            dim.Dimdec = 4;
            dim.Dimapost = "mm";
            Assert.Equal("\\A1;10\" ( [254.00mm])", dim.FormatMeasurement(10.0, "<> ([])"));
            Assert.Equal("\\A1;[] []", dim.FormatMeasurement(10.0, "[] []"));

            // Stacked limits with DIMTFAC 0.5, DIMTXT 2.5, DIMSCALE 2: [] gets the tall-bracket form.
            Plain(dim);
            dim.Dimalt = true;
            dim.Dimaltf = 10.0;
            dim.Dimaltd = 3;
            dim.Dimalttd = 2;
            dim.Dimalttz = 8;
            dim.Dimlim = true;
            dim.Dimtp = 0.2;
            dim.Dimtm = 0.1;
            dim.Dimtxt = 2.5;
            dim.Dimscale = 2.0;
            dim.Dimtfac = 0.5;
            Assert.Equal(
                "\\A1;{\\H2.5;\\S10.2000^9.9000;} ( {\\o\\l\\H6;[}{\\H2.5;\\S102^99;}{\\o\\l\\H6;]})",
                dim.FormatMeasurement(10.0, "<> ([])")
            );
        }

        [Fact]
        public void FixedHeightTextStyle_GovernsDimtfacToleranceHeightAndTallBracketThreshold()
        {
            DxfRotatedDimension dim = Linear(out DxfDatabase db);
            var fix5 = new DxfTextStyleTableRecord { Name = "FIX5", TextSize = 5.0 };
            db.TextStyleTable.Add(fix5);
            dim.TextStyle = fix5;
            dim.Dimtxt = 2.5;
            dim.Dimscale = 1.0;
            dim.Dimtfac = 0.5;
            dim.Dimtol = true;
            dim.Dimtp = 0.2;
            dim.Dimtm = 0.1;
            dim.Dimalt = true;
            dim.Dimaltf = 10.0;
            dim.Dimaltd = 2;
            dim.Dimalttd = 2;

            Assert.Equal(
                "\\A1;10.0000{\\H2.5;\\S+0.2000^-0.1000;} {\\o\\l\\H6;[}100.00{\\H2.5;\\S+2.00^-1.00;}{\\o\\l\\H6;]}",
                dim.FormatMeasurement(10.0, string.Empty)
            );

            // DIMSCALE does not scale a fixed-height text style.
            dim.Dimscale = 2.0;
            Assert.Equal(
                "\\A1;10.0000{\\H2.5;\\S+0.2000^-0.1000;} {\\o\\l\\H6;[}100.00{\\H2.5;\\S+2.00^-1.00;}{\\o\\l\\H6;]}",
                dim.FormatMeasurement(10.0, string.Empty)
            );

            // Below threshold (2.4 * 2 = 4.8 <= 5.0): plain brackets.
            dim.Dimscale = 1.0;
            dim.Dimtfac = 0.4;
            Assert.Equal(
                "\\A1;10.0000{\\H2;\\S+0.2000^-0.1000;} [100.00{\\H2;\\S+2.00^-1.00;}]",
                dim.FormatMeasurement(10.0, string.Empty)
            );
        }

        [Fact]
        public void InternalPrefixOverload_PlacesPrefixAfterVerticalAlignmentCodeAndHonoursDimpost()
        {
            DxfRotatedDimension dim = Linear(out _);
            dim.Dimtol = true;
            dim.Dimtp = 0.2;
            dim.Dimtm = 0.1;

            Assert.Equal("\\A1;R10.0000\\S+0.2000^-0.1000;", dim.FormatMeasurement(10.0, string.Empty, "R"));
            Assert.Equal("\\A1;\u220520.0000\\S+0.2000^-0.1000;", dim.FormatMeasurement(20.0, string.Empty, "\u2205"));
            Assert.Equal("\\A1;Typ R10.0000\\S+0.2000^-0.1000;", dim.FormatMeasurement(10.0, "Typ <>", "R"));
            Assert.Equal("\\A1;ABC", dim.FormatMeasurement(10.0, "ABC", "R"));

            // DIMPOST with <> suppresses the default R/∅ prefix; pure suffix keeps it.
            dim.Dimpost = "mm";
            Assert.Equal("\\A1;R10.0000mm\\S+0.2000mm^-0.1000mm;", dim.FormatMeasurement(10.0, string.Empty, "R"));
            dim.Dimpost = "L=<> mm";
            Assert.Equal("\\A1;L=10.0000\\S+0.2000^-0.1000; mm", dim.FormatMeasurement(10.0, string.Empty, "R"));

            // Limits and alternate units with R prefix.
            dim.Dimpost = string.Empty;
            dim.Dimtol = false;
            dim.Dimlim = true;
            Assert.Equal("\\A1;R\\S10.2000^9.9000;", dim.FormatMeasurement(10.0, string.Empty, "R"));

            dim.Dimlim = false;
            dim.Dimalt = true;
            dim.Dimaltf = 10.0;
            Assert.Equal("\\A1;R10.0000 [R100.00]", dim.FormatMeasurement(10.0, string.Empty, "R"));
            Assert.Equal("\\A1;R10.0000 ( [R100.00])", dim.FormatMeasurement(10.0, "<> ([])", "R"));
        }

        #endregion

        #region Row 8: Real dimension variable limits on DxfDatabase

        [Fact]
        public void DatabaseRealDimensionBounds_RejectValuesAutoCad2021Rejects()
        {
            string text = DxfDimensionDrawings.R2018;
            DxfDatabase db = DxfDatabase.Parse(text);

            ArgumentOutOfRangeException txtEx = Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimtxt = 0.0);
            Assert.Equal("value", txtEx.ParamName);
            Assert.Contains("DIMTXT", txtEx.Message, StringComparison.Ordinal);
            Assert.Contains("above nought", txtEx.Message, StringComparison.Ordinal);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimtxt = -1.0);
            ArgumentOutOfRangeException lfacEx = Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimlfac = 0.0);
            Assert.Equal("value", lfacEx.ParamName);
            Assert.Contains("DIMLFAC", lfacEx.Message, StringComparison.Ordinal);
            Assert.Contains("other than nought", lfacEx.Message, StringComparison.Ordinal);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimtfac = 0.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimtfac = -1.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimaltf = 0.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimaltf = -1.0);
            ArgumentOutOfRangeException rndEx = Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimrnd = -1.0);
            Assert.Equal("value", rndEx.ParamName);
            Assert.Contains("DIMRND", rndEx.Message, StringComparison.Ordinal);
            Assert.Contains("nought or more", rndEx.Message, StringComparison.Ordinal);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimaltrnd = -1.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimdle = -1.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimdli = -1.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimexe = -1.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimexo = -1.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimtsz = -1.0);
            Assert.Equal(text, db.ToText());

            // Negative DIMLFAC and zero DIMRND/DIMALTRND are accepted.
            db.Dimlfac = -2.0;
            db.Dimrnd = 0.0;
            db.Dimaltrnd = 0.0;
            Assert.Equal(-2.0, db.Dimlfac);

            // SetDimstyleData on a dimension takes the stored record's values as AutoCAD 2021's .NET Dimension.SetDimstyleData does.
            DxfRotatedDimension dim = ByHandle<DxfRotatedDimension>(db, "61");
            DxfDimStyleTableRecord bad = dim.GetDimstyleData();
            bad.Dimtxt = 0.0;
            bad.Dimscale = -1.0;
            bad.Dimasz = -2.0;
            bad.Dimlfac = 0.0;
            bad.Dimtfac = 0.0;
            bad.Dimaltf = -1.0;
            bad.Dimrnd = -0.5;
            bad.Dimaltrnd = -1.0;
            bad.Dimexe = 3.5;
            bad.Dimdec = 12;
            bad.Dimtad = 9;
            bad.Dimzin = 99;
            dim.SetDimstyleData(bad);

            Assert.Equal(0.0, dim.Dimtxt);
            Assert.Equal(-1.0, dim.Dimscale);
            Assert.Equal(-2.0, dim.Dimasz);
            Assert.Equal(0.0, dim.Dimlfac);
            Assert.Equal(0.0, dim.Dimtfac);
            Assert.Equal(-1.0, dim.Dimaltf);
            Assert.Equal(-0.5, dim.Dimrnd);
            Assert.Equal(-1.0, dim.Dimaltrnd);
            Assert.Equal(3.5, dim.Dimexe);
            Assert.Equal(12, dim.Dimdec);
            Assert.Equal(9, dim.Dimtad);
            Assert.Equal(99, dim.Dimzin);

            // Direct setters on a dimension enforce AutoCAD 2021 bounds.
            ArgumentOutOfRangeException dimTxtEx = Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimtxt = 0.0);
            Assert.Equal("value", dimTxtEx.ParamName);
            Assert.Contains("DIMTXT", dimTxtEx.Message, StringComparison.Ordinal);
            Assert.Contains("above nought", dimTxtEx.Message, StringComparison.Ordinal);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimtxt = -1.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimscale = -1.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimasz = -2.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimlfac = 0.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimtfac = 0.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimaltf = -1.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimrnd = -0.5);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimaltrnd = -1.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimdec = 12);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimtad = 9);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimzin = 99);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimadec = -1);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimadec = 9);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimdle = -0.5);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimdli = -0.5);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimexe = -0.5);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimexo = -0.5);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimtsz = -0.5);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimaunit = -1);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimaunit = 5);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimazin = -1);
            Assert.Throws<ArgumentOutOfRangeException>(() => dim.Dimazin = 16);

            // Valid direct values (including DIMSCALE = 0, negative DIMLFAC, zero DIMRND/DIMDLE/DIMDLI/DIMEXE/DIMEXO/DIMTSZ,
            // DIMAUNIT 4, DIMAZIN 15, and unbounded DIMATFIT/DIMTMOVE as AutoCAD 2021's .NET Dimension accepts) are accepted.
            dim.Dimscale = 0.0;
            dim.Dimlfac = -2.0;
            dim.Dimrnd = 0.0;
            dim.Dimdle = 0.0;
            dim.Dimdli = 0.0;
            dim.Dimexe = 0.0;
            dim.Dimexo = 0.0;
            dim.Dimtsz = 0.0;
            dim.Dimaunit = 4;
            dim.Dimazin = 15;
            dim.Dimatfit = 99;
            dim.Dimtmove = -2;
            Assert.Equal(0.0, dim.Dimscale);
            Assert.Equal(-2.0, dim.Dimlfac);
            Assert.Equal(0.0, dim.Dimrnd);
            Assert.Equal(4, dim.Dimaunit);
            Assert.Equal(15, dim.Dimazin);
            Assert.Equal(99, dim.Dimatfit);
            Assert.Equal(-2, dim.Dimtmove);
        }

        #endregion

        #region Row 13: DIMADEC = -1 resolves immediately to current DIMDEC

        [Fact]
        public void DatabaseDimadecSetToMinusOne_ResolvesToCurrentDimdec_AndStaysFixedWhenDimdecChanges()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfDimensionDrawings.R2018);
            db.Dimdec = 3;
            db.Dimadec = -1;

            Assert.Equal(3, db.Dimadec);
            Assert.Equal("3", db.GetHeader("$DIMADEC")[0].Value);

            db.Dimdec = 1;
            Assert.Equal(3, db.Dimadec);

            DxfDatabase reread = DxfDatabase.Parse(db.ToText());
            Assert.Equal(3, reread.Dimadec);
            Assert.Equal(1, reread.Dimdec);

            // Out-of-range values remain rejected, and R12 still refuses setting Dimadec.
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimadec = -2);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Dimadec = 9);
            DxfDatabase r12 = DxfDatabase.Parse(DxfDimensionDrawings.R12);
            Assert.Throws<InvalidOperationException>(() => r12.Dimadec = -1);

            // SetDimstyleData with a style holding Dimadec = -1 keeps the header's current Dimadec.
            var styleWithNeg1 = new DxfDimStyleTableRecord { Dimdec = 4, Dimadec = -1 };
            db.SetDimstyleData(styleWithNeg1);
            Assert.Equal(3, db.Dimadec);
            Assert.Equal(4, db.Dimdec);
        }

        #endregion
    }
}
