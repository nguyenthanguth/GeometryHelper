using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Fix on a line, an arc, a circle or a polyline segment, Horizontal and Vertical between two points, arc segments of a
    /// polyline and the middle of an arc. Every expected geometry is what AutoCAD 2021 drew for the same block and values.
    /// </summary>
    public class DxfDynamicBlockConstraintKindTests
    {
        private static DxfBlockTableRecord Block(DxfDatabase db)
        {
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            return block;
        }

        private static DxfLine Line(DxfBlockTableRecord block, double x, double y, double u, double v)
        {
            var line = new DxfLine(new GeoPoint3(x, y, 0), new GeoPoint3(u, v, 0));
            block.AppendEntity(line);
            return line;
        }

        private static DxfPolyline Polyline(DxfBlockTableRecord block, bool closed, params double[] vertices)
        {
            var polyline = new DxfPolyline { Closed = closed };

            for (int i = 0; i < vertices.Length; i += 3)
            {
                polyline.AddVertexAt(i / 3, new GeoPoint2(vertices[i], vertices[i + 1]), vertices[i + 2], 0, 0);
            }

            block.AppendEntity(polyline);
            return polyline;
        }

        private static void Put(
            DxfBlockTableRecord block,
            DxfGeometricConstraintType type,
            params DxfConstraintReference[] on
        ) => block.AddGeometricConstraint(type, on);

        private static void Fix(DxfBlockTableRecord block, DxfConstraintReference on) =>
            Put(block, DxfGeometricConstraintType.Fix, on);

        private static string Number(double value) =>
            (Math.Round(value, 6) + 0.0).ToString(CultureInfo.InvariantCulture);

        private static string At(GeoPoint3 point) => Number(point.X) + "," + Number(point.Y);

        private static string Shown(DxfEntity entity)
        {
            switch (entity)
            {
                case DxfLine line:
                    return "L " + At(line.StartPoint) + " " + At(line.EndPoint);
                case DxfArc arc:
                    return "A "
                        + At(arc.Center)
                        + " r"
                        + Number(arc.Radius)
                        + " "
                        + At(arc.StartPoint)
                        + " "
                        + At(arc.EndPoint);
                case DxfCircle circle:
                    return "C " + At(circle.Center) + " r" + Number(circle.Radius);
                case DxfPolyline polyline:
                    return "P "
                        + string.Join(
                            " ",
                            Enumerable
                                .Range(0, polyline.NumberOfVertices)
                                .Select(i =>
                                    Number(polyline.GetPoint2dAt(i).X)
                                    + ","
                                    + Number(polyline.GetPoint2dAt(i).Y)
                                    + (
                                        polyline.GetBulgeAt(i) != 0
                                            ? "b" + Number(polyline.GetBulgeAt(i))
                                            : string.Empty
                                    )
                                )
                        );
                default:
                    return null;
            }
        }

        private static DxfDatabase Reopen(DxfDatabase db, bool dwg)
        {
            if (!dwg)
            {
                return DxfDatabase.Parse(db.ToText());
            }

            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dwg");

            try
            {
                DwgWriter.Write(db, path, "AC1032");
                return DwgReader.Open(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>A new INSERT of the block, the values given to it one after another; the geometry it then places.</summary>
        private static string Set(DxfDatabase db, params (string Name, double Value)[] values)
        {
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable["B"]);
            db.ModelSpace.AppendEntity(reference);

            foreach ((string name, double value) in values)
            {
                reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;
            }

            return string.Join(
                "; ",
                reference.BlockTableRecord.Where(e => e.Visible).Select(Shown).Where(s => s != null)
            );
        }

        private static string Kinds(DxfBlockTableRecord block) =>
            string.Join(" ", block.GeometricConstraints.Select(c => c.Type + "/" + c.On.Count));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_fixed_line_holds_its_straight_line_and_lets_its_end_slide(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine line = Line(block, 0, 0, 100, 0);
            Fix(block, DxfConstraintReference.Object(line));
            block.AddAlignedConstraintParameter(
                "D1",
                string.Empty,
                DxfConstraintReference.StartOf(line),
                DxfConstraintReference.EndOf(line),
                10
            );
            db = Reopen(db, dwg);

            Assert.Equal("Fix/1", Kinds(db.BlockTable["B"]));
            Assert.Equal("L 0,0 120,0", Set(db, ("D1", 120)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_fixed_arc_holds_its_centre_and_radius_and_lets_its_end_round(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            var arc = new DxfArc(new GeoPoint3(0, 0, 0), 50, 0, Math.PI / 2);
            block.AppendEntity(arc);
            Fix(block, DxfConstraintReference.Object(arc));
            block.AddAlignedConstraintParameter(
                "D1",
                string.Empty,
                DxfConstraintReference.StartOf(arc),
                DxfConstraintReference.EndOf(arc),
                10
            );
            db = Reopen(db, dwg);

            Assert.Equal("A 0,0 r50 50,0 -14,48", Set(db, ("D1", 80)));
        }

        [Fact]
        public void The_radius_of_a_fixed_circle_is_fixed_already()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            var circle = new DxfCircle(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), 20);
            block.AppendEntity(circle);
            Fix(block, DxfConstraintReference.Object(circle));

            Assert.Throws<InvalidOperationException>(() =>
                block.AddRadialConstraintParameter("R1", string.Empty, DxfConstraintReference.Object(circle), 10)
            );
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_fixed_segment_of_a_polyline_stretches_along_itself(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfPolyline p = Polyline(block, false, 0, 0, 0, 100, 0, 0, 100, 50, 0);
            Fix(block, DxfConstraintReference.Segment(p, 0));
            Put(
                block,
                DxfGeometricConstraintType.Perpendicular,
                DxfConstraintReference.Segment(p, 0),
                DxfConstraintReference.Segment(p, 1)
            );
            Put(block, DxfGeometricConstraintType.Vertical, DxfConstraintReference.Segment(p, 1));
            block.AddVerticalConstraintParameter(
                "H",
                string.Empty,
                DxfConstraintReference.Vertex(p, 1),
                DxfConstraintReference.Vertex(p, 2),
                -10
            );
            block.AddHorizontalConstraintParameter(
                "D1",
                string.Empty,
                DxfConstraintReference.Vertex(p, 0),
                DxfConstraintReference.Vertex(p, 1),
                -10
            );
            db = Reopen(db, dwg);

            Assert.Equal("P 0,0 120,0 120,50", Set(db, ("D1", 120)));
            Assert.Equal("P 0,0 100,0 100,70", Set(db, ("H", 70)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Horizontal_between_the_ends_of_two_lines_keeps_them_level(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine first = Line(block, 0, 0, 0, 50);
            DxfLine second = Line(block, 80, 0, 80, 50);
            Put(
                block,
                DxfGeometricConstraintType.Horizontal,
                DxfConstraintReference.EndOf(first),
                DxfConstraintReference.EndOf(second)
            );

            foreach (DxfLine line in new[] { first, second })
            {
                Put(block, DxfGeometricConstraintType.Vertical, DxfConstraintReference.Object(line));
                Fix(block, DxfConstraintReference.StartOf(line));
            }

            block.AddVerticalConstraintParameter(
                "H",
                string.Empty,
                DxfConstraintReference.StartOf(first),
                DxfConstraintReference.EndOf(first),
                10
            );
            db = Reopen(db, dwg);

            Assert.Equal("Horizontal/2 Vertical/1 Fix/1 Vertical/1 Fix/1", Kinds(db.BlockTable["B"]));
            Assert.Equal("L 0,0 0,60; L 80,0 80,60", Set(db, ("H", 60)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Vertical_between_points_keeps_one_above_the_other(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine low = Line(block, 0, 0, 100, 0);
            DxfLine high = Line(block, 0, 60, 30, 60);
            Put(
                block,
                DxfGeometricConstraintType.Horizontal,
                DxfConstraintReference.StartOf(low),
                DxfConstraintReference.EndOf(low)
            );
            Put(
                block,
                DxfGeometricConstraintType.Vertical,
                DxfConstraintReference.StartOf(low),
                DxfConstraintReference.StartOf(high)
            );
            Put(block, DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(high));
            Fix(block, DxfConstraintReference.StartOf(low));
            block.AddHorizontalConstraintParameter(
                "D1",
                string.Empty,
                DxfConstraintReference.StartOf(low),
                DxfConstraintReference.EndOf(low),
                10
            );
            block.AddVerticalConstraintParameter(
                "D2",
                string.Empty,
                DxfConstraintReference.StartOf(low),
                DxfConstraintReference.StartOf(high),
                10
            );
            block.AddHorizontalConstraintParameter(
                "D3",
                string.Empty,
                DxfConstraintReference.StartOf(high),
                DxfConstraintReference.EndOf(high),
                -10
            );
            db = Reopen(db, dwg);

            Assert.Equal("L 0,0 150,0; L 0,70 45,70", Set(db, ("D1", 150), ("D2", 70), ("D3", 45)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void The_arc_segments_of_a_slot_follow_its_length_and_radius(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfPolyline slot = Polyline(block, true, 0, 0, 0, 100, 0, 1, 100, 50, 0, 0, 50, 1);
            Put(block, DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Segment(slot, 0));
            Put(block, DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Segment(slot, 2));

            for (int side = 0; side < 4; side++)
            {
                Put(
                    block,
                    DxfGeometricConstraintType.Tangent,
                    DxfConstraintReference.Segment(slot, side),
                    DxfConstraintReference.Segment(slot, (side + 1) % 4)
                );
            }

            Fix(block, DxfConstraintReference.Vertex(slot, 0));
            block.AddHorizontalConstraintParameter(
                "D1",
                string.Empty,
                DxfConstraintReference.Vertex(slot, 0),
                DxfConstraintReference.Vertex(slot, 1),
                -10
            );
            block.AddRadialConstraintParameter("R1", string.Empty, DxfConstraintReference.Segment(slot, 1), 10);
            db = Reopen(db, dwg);

            Assert.Equal("P 0,0 140,0b1 140,50 0,50b1", Set(db, ("D1", 140)));
            Assert.Equal("P 0,0 100,0b1 100,60 0,60b1", Set(db, ("R1", 30)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_clockwise_arc_segment_stays_clockwise(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            double bulge = -Math.Tan(Math.PI / 8);
            DxfPolyline p = Polyline(block, false, 0, 0, 0, 50, 0, bulge, 100, -50, 0);
            Put(block, DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Segment(p, 0));
            Fix(block, DxfConstraintReference.Vertex(p, 0));
            Put(
                block,
                DxfGeometricConstraintType.Tangent,
                DxfConstraintReference.Segment(p, 0),
                DxfConstraintReference.Segment(p, 1)
            );
            block.AddHorizontalConstraintParameter(
                "D1",
                string.Empty,
                DxfConstraintReference.Vertex(p, 0),
                DxfConstraintReference.Vertex(p, 1),
                -10
            );
            block.AddRadialConstraintParameter("R1", string.Empty, DxfConstraintReference.Segment(p, 1), 10);
            db = Reopen(db, dwg);

            Assert.Equal("P 0,0 70,0b-0.414214 120,-50", Set(db, ("D1", 70)));
            Assert.Equal("P 0,0 50,0b-0.414214 130,-80", Set(db, ("R1", 80)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_line_from_the_middle_of_an_arc_stays_there(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            var arc = new DxfArc(new GeoPoint3(0, 0, 0), 50, 0, Math.PI / 2);
            block.AppendEntity(arc);
            double middle = Math.Sqrt(0.5) * 50;
            DxfLine line = Line(block, middle, middle, middle + 40, middle);
            Put(
                block,
                DxfGeometricConstraintType.Coincident,
                DxfConstraintReference.MiddleOf(arc),
                DxfConstraintReference.StartOf(line)
            );
            Put(block, DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(line));
            Fix(block, DxfConstraintReference.CentreOf(arc));
            Put(
                block,
                DxfGeometricConstraintType.Vertical,
                DxfConstraintReference.CentreOf(arc),
                DxfConstraintReference.EndOf(arc)
            );
            Put(
                block,
                DxfGeometricConstraintType.Horizontal,
                DxfConstraintReference.CentreOf(arc),
                DxfConstraintReference.StartOf(arc)
            );
            block.AddHorizontalConstraintParameter(
                "D1",
                string.Empty,
                DxfConstraintReference.StartOf(line),
                DxfConstraintReference.EndOf(line),
                10
            );
            block.AddRadialConstraintParameter("R1", string.Empty, DxfConstraintReference.Object(arc), 10);
            db = Reopen(db, dwg);

            Assert.Equal("A 0,0 r90 90,0 0,90; L 63.63961,63.63961 83.63961,63.63961", Set(db, ("R1", 90), ("D1", 20)));
        }

        [Fact]
        public void A_level_between_two_points_is_taken_out_with_the_line_it_stood_on()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine first = Line(block, 0, 0, 10, 50);
            DxfLine second = Line(block, 80, 0, 90, 50);
            Put(
                block,
                DxfGeometricConstraintType.Horizontal,
                DxfConstraintReference.EndOf(first),
                DxfConstraintReference.EndOf(second)
            );
            Assert.Contains("AcConstrained2PointsConstructionLine", db.ToText());

            block.RemoveGeometricConstraint(Assert.Single(block.GeometricConstraints));

            Assert.Empty(block.GeometricConstraints);
            Assert.DoesNotContain("AcConstrained2PointsConstructionLine", db.ToText());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void An_insert_placed_before_is_made_anew_when_a_parameter_is_taken_out(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfPolyline r = Polyline(block, true, 0, 0, 0, 100, 0, 0, 100, 50, 0, 0, 50, 0);

            for (int side = 0; side < 4; side++)
            {
                Put(
                    block,
                    side % 2 == 0 ? DxfGeometricConstraintType.Horizontal : DxfGeometricConstraintType.Vertical,
                    DxfConstraintReference.Segment(r, side)
                );
            }

            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                DxfConstraintReference.Vertex(r, 0),
                DxfConstraintReference.Vertex(r, 1),
                -20
            );
            block.AddVerticalConstraintParameter(
                "Height",
                string.Empty,
                DxfConstraintReference.Vertex(r, 1),
                DxfConstraintReference.Vertex(r, 2),
                -20
            );
            Set(db, ("Width", 130));
            Set(db, ("Height", 70));

            block.RemoveConstraintParameter(block.ConstraintParameters.Single(p => p.Name == "Height"));
            db = Reopen(db, dwg);

            // As AutoCAD 2021 updates them: Width kept, the height the block's own.
            Assert.Equal(
                new[] { "P 0,0 130,0 130,50 0,50", "P 0,0 100,0 100,50 0,50" },
                db.ModelSpace.Cast<DxfBlockReference>()
                    .Select(i => Shown(i.BlockTableRecord.OfType<DxfPolyline>().Single()))
            );

            // The block's copy of its constraints and the one of the INSERT of Width 130, none of the Height's.
            if (!dwg)
            {
                Assert.Equal(2, Regex.Matches(db.ToText(), @"\n\s*0\r?\nACDBASSOCVALUEDEPENDENCY\r?\n").Count);
            }
        }

        [Fact]
        public void A_level_takes_one_line_or_two_points()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine first = Line(block, 0, 0, 100, 0);
            DxfLine second = Line(block, 0, 10, 100, 10);

            Assert.Throws<ArgumentException>(() =>
                Put(
                    block,
                    DxfGeometricConstraintType.Horizontal,
                    DxfConstraintReference.Object(first),
                    DxfConstraintReference.Object(second)
                )
            );
            Assert.Throws<ArgumentException>(() =>
                Put(
                    block,
                    DxfGeometricConstraintType.Horizontal,
                    DxfConstraintReference.StartOf(first),
                    DxfConstraintReference.StartOf(second)
                )
            );
        }
    }
}
