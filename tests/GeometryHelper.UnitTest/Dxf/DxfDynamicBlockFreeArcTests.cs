using System;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Values set where the constraints leave an arc free to slide or to change its radius. AutoCAD 2021 set the same values on
    /// blocks of these shapes: where it drew what the library draws, the value is set; where it drew another shape, it is refused.
    /// </summary>
    public class DxfDynamicBlockFreeArcTests
    {
        private static readonly GeoPoint2[] Slot =
        {
            new GeoPoint2(0, 0),
            new GeoPoint2(100, 0),
            new GeoPoint2(100, 50),
            new GeoPoint2(0, 50),
        };

        private static readonly GeoPoint2[] Corner =
        {
            new GeoPoint2(0, 0),
            new GeoPoint2(100, 0),
            new GeoPoint2(100, 30),
            new GeoPoint2(80, 50),
            new GeoPoint2(0, 50),
        };

        /// <summary>
        /// A closed outline, its straight sides level or upright, its arc from the point of index 1 (a half circle after the
        /// lower side) or 2 (a corner of radius 20), one polyline or lines and an arc joined at their ends.
        /// </summary>
        /// <param name="touched">The sides that touch the arc: 1 the one before it, 2 the one after, 12 both, 0 none.</param>
        private static DxfBlockReference Outline(
            GeoPoint2[] points,
            bool polyline,
            int touched,
            bool level,
            string from,
            string to,
            out DxfDatabase db
        )
        {
            db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "A" };
            db.BlockTable.Add(block);
            int arc = points.Length == 4 ? 1 : 2;
            int count = points.Length;
            double bulge = arc == 1 ? 1 : Math.Tan(Math.PI / 8);
            var sides = new DxfConstraintReference[count];
            var starts = new DxfConstraintReference[count];
            var ends = new DxfConstraintReference[count];
            DxfConstraintReference centre;
            DxfConstraintReference middle;

            if (polyline)
            {
                var outline = new DxfPolyline { Closed = true };

                for (int i = 0; i < count; i++)
                {
                    outline.AddVertexAt(i, points[i], i == arc ? bulge : 0, 0, 0);
                }

                block.AppendEntity(outline);

                for (int i = 0; i < count; i++)
                {
                    sides[i] = DxfConstraintReference.Segment(outline, i);
                    starts[i] = DxfConstraintReference.Vertex(outline, i);
                }

                centre = DxfConstraintReference.CentreOf(outline, arc);
                middle = DxfConstraintReference.MiddleOf(outline, arc);
            }
            else
            {
                DxfArc round =
                    arc == 1
                        ? new DxfArc(new GeoPoint3(100, 25, 0), 25, -Math.PI / 2, Math.PI / 2)
                        : new DxfArc(new GeoPoint3(80, 30, 0), 20, 0, Math.PI / 2);

                for (int i = 0; i < count; i++)
                {
                    GeoPoint2 a = points[i];
                    GeoPoint2 b = points[(i + 1) % count];
                    DxfEntity side =
                        i == arc
                            ? round
                            : (DxfEntity)new DxfLine(new GeoPoint3(a.X, a.Y, 0), new GeoPoint3(b.X, b.Y, 0));
                    block.AppendEntity(side);
                    sides[i] = DxfConstraintReference.Object(side);
                    starts[i] = DxfConstraintReference.StartOf(side);
                    ends[i] = DxfConstraintReference.EndOf(side);
                }

                for (int i = 0; i < count; i++)
                {
                    block.AddGeometricConstraint(
                        DxfGeometricConstraintType.Coincident,
                        ends[i],
                        starts[(i + 1) % count]
                    );
                }

                centre = DxfConstraintReference.CentreOf(round);
                middle = DxfConstraintReference.MiddleOf(round);
            }

            for (int i = 0; i < count; i++)
            {
                if (i != arc)
                {
                    bool flat = points[i].Y == points[(i + 1) % count].Y;
                    block.AddGeometricConstraint(
                        flat ? DxfGeometricConstraintType.Horizontal : DxfGeometricConstraintType.Vertical,
                        sides[i]
                    );
                }
            }

            foreach (int side in new[] { 1, 2 })
            {
                if (touched % 10 == side || touched / 10 == side)
                {
                    block.AddGeometricConstraint(
                        DxfGeometricConstraintType.Tangent,
                        sides[side == 1 ? arc - 1 : arc + 1],
                        sides[arc]
                    );
                }
            }

            DxfConstraintReference Named(string name) =>
                name == "centre" ? centre
                : name == "middle" ? middle
                : starts[int.Parse(name, CultureInfo.InvariantCulture)];

            if (level)
            {
                block.AddHorizontalConstraintParameter("W", string.Empty, Named(from), Named(to), -20);
            }
            else
            {
                block.AddVerticalConstraintParameter("W", string.Empty, Named(from), Named(to), -20);
            }

            db = DxfDatabase.Parse(db.ToText());
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable["A"]);
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        private static DxfDynamicBlockReferenceProperty W(DxfBlockReference insert) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "W");

        // AutoCAD 2021 drew, for instance, the first with a corner at (150, 80.901699) and a bulge of 1.793604 from (100, 0),
        // where the library drew the half circle carried to (150, 0).
        [Theory]
        [InlineData("slot", true, 0, true, "0", "centre", 150)]
        [InlineData("slot", true, 0, true, "0", "centre", 60)]
        [InlineData("slot", true, 2, true, "0", "centre", 150)]
        [InlineData("slot", true, 0, true, "0", "middle", 110)]
        [InlineData("slot", false, 0, true, "0", "2", 110)]
        [InlineData("slot", false, 1, true, "0", "2", 90)]
        [InlineData("corner", true, 12, true, "0", "middle", 150)]
        [InlineData("corner", true, 2, false, "centre", "1", 44)]
        [InlineData("corner", false, 12, false, "centre", "1", 34)]
        [InlineData("corner", false, 0, false, "0", "2", 42)]
        [InlineData("corner", false, 2, false, "0", "2", 22)]
        public void AnArcTheConstraintsLeaveFree_IsRefusedByName(
            string shape,
            bool polyline,
            int touched,
            bool level,
            string from,
            string to,
            double value
        )
        {
            GeoPoint2[] points = shape == "slot" ? Slot : Corner;
            DxfBlockReference insert = Outline(points, polyline, touched, level, from, to, out DxfDatabase db);
            string text = db.ToText();

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => W(insert).Value = value);

            Assert.Contains(
                shape == "slot" ? "the arc from (100, 0) to (100, 50)" : "the arc from (100, 30) to (80, 50)",
                refused.Message,
                StringComparison.Ordinal
            );
            Assert.Contains("of the block A leave", refused.Message, StringComparison.Ordinal);
            Assert.Contains("put a Tangent at each of its ends", refused.Message, StringComparison.Ordinal);
            Assert.Equal(text, db.ToText());
        }

        // The outline AutoCAD 2021 drew: its points, a bulge after b.
        [Theory]
        [InlineData("slot", 12, true, "0", "centre", 150, "0,0 150,0b1 150,50 0,50")]
        [InlineData("slot", 12, false, "0", "centre", 40, "0,0 100,0b1 100,80 0,80")]
        [InlineData("slot", 1, true, "0", "centre", 60, "0,0 60,0b1 60,50 0,50")]
        [InlineData("slot", 1, true, "0", "middle", 150, "0,0 125,0b1 125,50 0,50")]
        [InlineData("slot", 0, true, "0", "1", 150, "0,0 150,0b1 100,50 0,50")]
        [InlineData("slot", 0, false, "0", "3", 80, "0,0 100,0b1 100,80 0,80")]
        [InlineData("corner", 12, true, "0", "centre", 150, "0,0 170,0 170,30b0.414214 150,50 0,50")]
        public void AnArcTheConstraintsHold_IsDrawnAsAutoCadDrewIt(
            string shape,
            int touched,
            bool level,
            string from,
            string to,
            double value,
            string drawn
        )
        {
            DxfBlockReference insert = Outline(shape == "slot" ? Slot : Corner, true, touched, level, from, to, out _);

            W(insert).Value = value;

            DxfPolyline outline = insert.BlockTableRecord.OfType<DxfPolyline>().Single();
            string Written(double number) => (Math.Round(number, 6) + 0.0).ToString(CultureInfo.InvariantCulture);
            string shown = string.Join(
                " ",
                Enumerable
                    .Range(0, outline.NumberOfVertices)
                    .Select(i =>
                        Written(outline.GetPoint2dAt(i).X)
                        + ","
                        + Written(outline.GetPoint2dAt(i).Y)
                        + (outline.GetBulgeAt(i) == 0 ? string.Empty : "b" + Written(outline.GetBulgeAt(i)))
                    )
            );
            Assert.Equal(drawn, shown);
        }

        [Fact]
        public void AValueSetAHairFromTheOneBefore_MovesTheSideByIt()
        {
            // AutoCAD 2021 drew the side of 10 000 to 10000.0000009.
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "R" };
            db.BlockTable.Add(block);
            var side = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10000, 0, 0));
            block.AppendEntity(side);
            block.AddGeometricConstraint(DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(side));
            block.AddHorizontalConstraintParameter(
                "W",
                string.Empty,
                DxfConstraintReference.StartOf(side),
                DxfConstraintReference.EndOf(side),
                -20
            );
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);

            W(insert).Value = 10000.0000009;

            Assert.Equal(10000.0000009, insert.BlockTableRecord.OfType<DxfLine>().Single().EndPoint.X, 9);
        }

        [Fact]
        public void AReferenceToASegment_StaysOnItWhenAVertexIsAddedBefore()
        {
            Outline(Slot, true, 12, true, "0", "centre", out DxfDatabase db);
            DxfBlockTableRecord block = db.BlockTable["A"];
            DxfPolyline outline = block.OfType<DxfPolyline>().Single();

            DxfConstraintReference last = DxfConstraintReference.MiddleOf(outline, 3);
            Assert.Equal(outline.Handle, last.Entity.Handle);
            Assert.False(last.IsVertex);
            Assert.False(DxfConstraintReference.CentreOf(outline, 1).IsVertex);
            Assert.True(DxfConstraintReference.Vertex(outline, 3).IsVertex);
            Assert.Throws<ArgumentOutOfRangeException>(() => DxfConstraintReference.MiddleOf(outline, 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => DxfConstraintReference.CentreOf(outline, -1));
            Assert.Throws<ArgumentException>(() => DxfConstraintReference.CentreOf(outline, 3));

            DxfConstraintReference Centre() => block.ConstraintParameters.Single().References[1];
            Assert.Equal(1, Centre().SegmentIndex);
            outline.AddVertexAt(1, new GeoPoint2(50, 0), 0, 0, 0);
            Assert.Equal(2, Centre().SegmentIndex);
            Assert.Equal(outline.Handle, Centre().Entity.Handle);

            outline.Erase();
            Assert.Throws<ArgumentException>(() =>
                block.AddHorizontalConstraintParameter(
                    "V",
                    string.Empty,
                    DxfConstraintReference.Vertex(outline, 0),
                    DxfConstraintReference.CentreOf(outline, 2),
                    -20
                )
            );
        }
    }
}
