using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <c>IntersectWith</c> with an entity run on past its ends, as AutoCAD 2021 answers it: a ray back past its base point,
    /// an open polyline by its end segments.
    /// </summary>
    public class DxfIntersectExtendedTests
    {
        private static DxfLine Upright() => new DxfLine(new GeoPoint3(-5, -5, 0), new GeoPoint3(-5, 5, 0));

        [Theory]
        [InlineData(DxfIntersect.OnBothOperands, 0)]
        [InlineData(DxfIntersect.ExtendThis, 0)]
        [InlineData(DxfIntersect.ExtendArgument, 1)]
        public void ARayExtended_GoesBackPastItsBase(DxfIntersect type, int count)
        {
            var ray = new DxfRay { BasePoint = GeoPoint3.Origin, UnitDir = new GeoVector3(1, 0, 0) };
            Added(Upright(), ray, out DxfEntity line, out DxfEntity other);

            var points = line.IntersectWith(other, type);

            Assert.Equal(count, points.Count);
            Assert.All(points, p => Assert.Equal(new GeoPoint3(-5, 0, 0), p));
        }

        [Fact]
        public void AnOpenPolylineExtended_CarriesItsFirstSegmentBack()
        {
            Added(Polyline(false), Upright(), out DxfEntity polyline, out DxfEntity line);

            Assert.Empty(polyline.IntersectWith(line, DxfIntersect.ExtendArgument));
            Assert.Equal(new GeoPoint3(-5, 0, 0), Assert.Single(polyline.IntersectWith(line, DxfIntersect.ExtendThis)));
        }

        [Fact]
        public void AnOpenPolylineExtended_CarriesItsLastSegmentOn()
        {
            var above = new DxfLine(new GeoPoint3(5, 20, 0), new GeoPoint3(15, 20, 0));
            Added(Polyline(false), above, out DxfEntity polyline, out DxfEntity line);

            Assert.Equal(
                new GeoPoint3(10, 20, 0),
                Assert.Single(line.IntersectWith(polyline, DxfIntersect.ExtendBoth))
            );
        }

        [Fact]
        public void AClosedPolyline_IsTakenAsItIs()
        {
            Added(Polyline(true), Upright(), out DxfEntity polyline, out DxfEntity line);

            Assert.Empty(polyline.IntersectWith(line, DxfIntersect.ExtendThis));
        }

        // A vertex given twice at an end leaves a segment of no length there, which AutoCAD 2021 does not carry on, nor the
        // segment before it.
        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        public void AnEndVertexGivenTwice_IsNotCarriedPast(int twice)
        {
            DxfPolyline doubled = Polyline(false);
            doubled.AddVertexAt(twice, doubled.GetPoint2dAt(twice == 0 ? 0 : 2), 0, 0, 0);
            DxfLine across = twice == 0 ? Upright() : new DxfLine(new GeoPoint3(5, 20, 0), new GeoPoint3(15, 20, 0));
            Added(doubled, across, out DxfEntity polyline, out DxfEntity line);

            Assert.Empty(polyline.IntersectWith(line, DxfIntersect.ExtendThis));
        }

        private static DxfPolyline Polyline(bool closed)
        {
            var polyline = new DxfPolyline();
            polyline.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            polyline.AddVertexAt(1, new GeoPoint2(10, 0), 0, 0, 0);
            polyline.AddVertexAt(2, new GeoPoint2(10, 10), 0, 0, 0);
            polyline.Closed = closed;
            return polyline;
        }

        private static void Added(DxfEntity a, DxfEntity b, out DxfEntity first, out DxfEntity second)
        {
            var drawing = new DxfDatabase("AC1032");
            drawing.ModelSpace.AppendEntity(a);
            drawing.ModelSpace.AppendEntity(b);
            first = a;
            second = b;
        }
    }
}
