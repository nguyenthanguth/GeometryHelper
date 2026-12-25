using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The limits of a layout whose sheet has four different margins, turned: which margin of the sheet comes to the left and
    /// which to the bottom, as AutoCAD 2021's -PLOT set the limits at each turn (accoreconsole).
    /// </summary>
    public class DxfLayoutTurnedMarginsTests
    {
        [Theory]
        // Margins left 1, bottom 2, right 3, top 4 of a sheet 420 by 594: the corner of the plotted area from the sheet's.
        [InlineData(0, 1, 2, 420, 594)]
        [InlineData(1, 4, 1, 594, 420)]
        [InlineData(2, 3, 4, 420, 594)]
        [InlineData(3, 2, 3, 594, 420)]
        public void TheLimitsStandTheMarginsBroughtToTheLeftAndBottomInFromTheSheetsCorner(
            int turn,
            double left,
            double bottom,
            double width,
            double height
        )
        {
            var db = new DxfDatabase("AC1032");
            var plan = new DxfLayout { LayoutName = "Plan" };
            plan.AddToLayoutDictionary(db, null);
            plan.CanonicalMediaName = "ISO_A2_(420.00_x_594.00_MM)";
            plan.PlotPaperMargins = new DxfExtents2d(new GeoPoint2(1, 2), new GeoPoint2(3, 4));

            plan.PlotRotation = (DxfPlotRotation)turn;

            var limits = new DxfExtents2d(new GeoPoint2(-left, -bottom), new GeoPoint2(width - left, height - bottom));
            Assert.Equal(limits, plan.Limits);
            Assert.Equal(limits, DxfDatabase.Parse(db.ToText()).Layouts[plan.TabOrder].Limits);
        }
    }
}
