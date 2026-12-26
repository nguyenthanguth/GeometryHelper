using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The spline an extruded surface keeps as its profile, fitted by square roots or even knots, given the layout of R2010,
    /// which has no choice of knots: the control points and knots AutoCAD 2021 writes, saving the same surface to R2010. The
    /// data is AutoCAD's own of R2018, of an open spline through (0, 0), (20, 15), (50, 25), (65, 22) and (100, 0).
    /// </summary>
    public class DwgEmbeddedSplineKnotsTests
    {
        private const string BySquareRoots =
            "40509405032EEF75F677DF36CF4E02F1B5387210C400C050915018E025023525F6AB6C9946100E7F7EBC9B77D10C0905A800000000000034403F"
            + "FFFFFFFFFFCB502000000000000125000000000000003940800000000004050400000000000000D9020000000000001650000000071A578E"
            + "53C8CC";

        private const string EvenKnots =
            "40509409032EEF75F677DF36CF49424499224C92F400000000000200BD0232AD9B76EDB3511000000000000403AC09058000000000000594080000"
            + "0000000034400080000000301710200400000000012500FEFFFFFFFF3F5F40801000000004050403FFFFFFFFFDFD790200000000000016500000"
            + "00000000059408CC";

        // The knots and control points of the data of R2010: the scenario 1, the degree, three flags, two tolerances, two
        // counts, the flag of weights, the knots and the points.
        private static (List<double> Knots, List<double[]> Points) Retargeted(string hex, string bits)
        {
            var groups = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(90, "36"),
                new KeyValuePair<int, string>(90, bits),
                new KeyValuePair<int, string>(310, hex),
            };

            Assert.True(DwgEmbeddedCurve.Retarget(groups, from2013: true, to2013: false));

            var from = new DwgBitReader(DwgEmbeddedCurve.Bytes(groups, 2, groups.Count));
            Assert.Equal(1, from.BitLong());
            Assert.Equal(3, from.BitLong());
            Assert.False(from.Bit());
            Assert.False(from.Bit());
            Assert.False(from.Bit());
            from.BitDouble();
            from.BitDouble();
            int knotCount = from.BitLong();
            int count = from.BitLong();
            Assert.False(from.Bit());
            List<double> knots = Enumerable.Range(0, knotCount).Select(_ => from.BitDouble()).ToList();
            List<double[]> points = Enumerable.Range(0, count).Select(_ => from.Point3()).ToList();
            return (knots, points);
        }

        private static void Same(double[] expected, List<double> actual)
        {
            Assert.Equal(expected.Length, actual.Count);

            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i], actual[i], 3);
            }
        }

        [Fact]
        public void A_spline_fitted_by_square_roots_goes_to_R2010_as_its_control_points()
        {
            var curve = Retargeted(BySquareRoots, "928");

            Same(new[] { 0, 0, 0, 0, 5.0, 10.6234, 14.5346, 20.9642, 20.9642, 20.9642, 20.9642 }, curve.Knots);
            Same(new[] { 0, 5.86062, 18.3126, 50.284, 65.904, 86.9279, 100 }, curve.Points.Select(p => p[0]).ToList());
            Same(new[] { 0, 5.25393, 16.4169, 26.9846, 23.0468, 8.83596, 0 }, curve.Points.Select(p => p[1]).ToList());
        }

        [Fact]
        public void A_spline_fitted_by_even_knots_goes_to_R2010_as_its_control_points()
        {
            var curve = Retargeted(EvenKnots, "992");

            Same(new double[] { 0, 0, 0, 0, 1, 2, 3, 4, 4, 4, 4 }, curve.Knots);
            Same(new[] { 0, 5.29762, 15.8929, 56.4286, 58.3929, 86.131, 100 }, curve.Points.Select(p => p[0]).ToList());
            Same(new[] { 100, 105.25, 115.75, 127, 126.25, 108.75, 100.0 }, curve.Points.Select(p => p[1]).ToList());
        }
    }
}
