using System.Collections.Generic;
using System.Linq;
using GeometryHelper;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Solid.Core
{
    /// <summary>
    /// Closing a body of two shells, one of them wound inwards in the notch of the other, so that its floor lies in the plane
    /// of the notch's floor.
    /// </summary>
    public class ClosingConcaveNotchTests
    {
        private static readonly Tolerance Fine = ClosingTestBodies.Fine;

        /// <summary>
        /// A C-shaped prism 10 high: 10 across and 10 deep, with a notch from x = 2 to 8 and from y = 2 to 10, its volume
        /// 10 * (100 - 48) = 520, wound outwards.
        /// </summary>
        private static List<GeoFace3> CPrism()
        {
            GeoPoint3[] outline =
            {
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 0, 0),
                new GeoPoint3(10, 10, 0),
                new GeoPoint3(8, 10, 0),
                new GeoPoint3(8, 2, 0),
                new GeoPoint3(2, 2, 0),
                new GeoPoint3(2, 10, 0),
                new GeoPoint3(0, 10, 0),
            };

            var faces = new List<GeoFace3>
            {
                ClosingTestBodies.Face(outline.Reverse().ToArray()),
                ClosingTestBodies.Face(outline.Select(p => new GeoPoint3(p.X, p.Y, 10)).ToArray()),
            };

            for (int i = 0; i < outline.Length; i++)
            {
                GeoPoint3 from = outline[i];
                GeoPoint3 to = outline[(i + 1) % outline.Length];
                faces.Add(
                    ClosingTestBodies.Face(from, to, new GeoPoint3(to.X, to.Y, 10), new GeoPoint3(from.X, from.Y, 10))
                );
            }

            return faces;
        }

        [Fact]
        public void ABoxInTheNotchOfACPrism_WoundInwardsLikeTheBodyAroundIt_IsTurnedAndIsNoCavity()
        {
            // A block 10 on a side far off, wound inwards, makes the body read inside out, and the shells wound inwards are
            // turned; the box 3 by 3 by 5 on the floor of the notch is one of them: it stands outside the prism, its bottom in
            // the plane of the prism's, and is no cavity of it. The boxes come back 45 and 1 000 and the prism 520.
            List<GeoFace3> prism = CPrism();
            IEnumerable<GeoFace3> box = ClosingTestBodies
                .BoxFaces(ClosingTestBodies.Corners(3, 6, 0, 6, 9, 5))
                .Select(face => face.Flip());
            IEnumerable<GeoFace3> block = ClosingTestBodies
                .BoxFaces(ClosingTestBodies.Corners(100, 0, 0, 110, 10, 10))
                .Select(face => face.Flip());
            var body = new GeoSolid3(prism.Concat(box).Concat(block));
            Assert.Contains(body.Validate(Fine).Issues, issue => issue.Kind == SolidIssueKind.InsideOut);

            Assert.True(
                body.TryClose(out GeoSolid3 closed, new SolidClosingOptions(Fine, 0.005), out SolidClosing3 report)
            );

            Assert.Equal(520.0 + 45.0 + 1000.0, closed.GetVolume(Fine), 6);
            Assert.All(report.Repairs, repair => Assert.Equal(SolidRepairKind.Flip, repair.Kind));
            Assert.Equal(12, report.Repairs.Count);
        }
    }
}
