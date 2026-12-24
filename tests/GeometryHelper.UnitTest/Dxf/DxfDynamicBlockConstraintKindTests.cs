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

        /// <summary>
        /// A block of two entities that meet a constraint to within <paramref name="off"/>, and how far they stand off it now: a
        /// length for points and circles, across a line 100 long for lines.
        /// </summary>
        private static Func<double> Near(DxfBlockTableRecord block, DxfGeometricConstraintType type, double off)
        {
            DxfConstraintReference On(DxfEntity e) => DxfConstraintReference.Object(e);

            DxfLine a = Line(block, 0, 0, 100, type == DxfGeometricConstraintType.Horizontal ? off : 0);

            switch (type)
            {
                case DxfGeometricConstraintType.Horizontal:
                    Put(block, type, On(a));
                    return () => a.EndPoint.Y - a.StartPoint.Y;
                case DxfGeometricConstraintType.Vertical:
                    DxfLine v = Line(block, 100 + off, 40, 130, 70);
                    Put(block, type, DxfConstraintReference.EndOf(a), DxfConstraintReference.StartOf(v));
                    return () => a.EndPoint.X - v.StartPoint.X;
                case DxfGeometricConstraintType.Parallel:
                    DxfLine p = Line(block, 0, 50, 100, 50 + off);
                    Put(block, type, On(a), On(p));
                    return () => 100 * a.Delta.CrossProduct(p.Delta).Length / a.Length / p.Length;
                case DxfGeometricConstraintType.Perpendicular:
                    DxfLine q = Line(block, 0, 50, off, 150);
                    Put(block, type, On(a), On(q));
                    return () => 100 * a.Delta.DotProduct(q.Delta) / a.Length / q.Length;
                case DxfGeometricConstraintType.Collinear:
                    DxfLine c = Line(block, 150, off, 250, off);
                    Put(block, type, On(a), On(c));
                    return () => a.Delta.CrossProduct(c.StartPoint - a.StartPoint).Length / a.Length;
                case DxfGeometricConstraintType.Equal:
                    DxfLine e = Line(block, 0, 50, 100 + off, 50);
                    Put(block, type, On(a), On(e));
                    return () => a.Length - e.Length;
                case DxfGeometricConstraintType.Tangent:
                    DxfCircle t = Circle(block, 50, 20 + off, 20);
                    Put(block, type, On(a), On(t));
                    return () => a.Delta.CrossProduct(t.Center - a.StartPoint).Length / a.Length - t.Radius;
                case DxfGeometricConstraintType.Concentric:
                    DxfCircle i = Circle(block, 0, 0, 20);
                    DxfCircle o = Circle(block, off, 0, 40);
                    Put(block, type, On(i), On(o));
                    return () => i.Center.DistanceTo(o.Center);
                default:
                    DxfLine n = Line(block, 100, off, 100, 50);
                    Put(block, type, DxfConstraintReference.EndOf(a), DxfConstraintReference.StartOf(n));
                    return () => a.EndPoint.DistanceTo(n.StartPoint);
            }
        }

        /// <summary>AutoCAD 2021 took each of these out of the drawing where the geometry stood 1E-9 off it.</summary>
        [Theory]
        [InlineData(DxfGeometricConstraintType.Coincident)]
        [InlineData(DxfGeometricConstraintType.Horizontal)]
        [InlineData(DxfGeometricConstraintType.Vertical)]
        [InlineData(DxfGeometricConstraintType.Parallel)]
        [InlineData(DxfGeometricConstraintType.Perpendicular)]
        [InlineData(DxfGeometricConstraintType.Collinear)]
        [InlineData(DxfGeometricConstraintType.Equal)]
        [InlineData(DxfGeometricConstraintType.Tangent)]
        [InlineData(DxfGeometricConstraintType.Concentric)]
        public void Geometry_a_hair_off_a_constraint_is_taken_to_it(DxfGeometricConstraintType type)
        {
            foreach (double off in new[] { 1E-9, 1E-7, 5E-4 })
            {
                var db = new DxfDatabase("AC1032");
                DxfBlockTableRecord block = Block(db);
                Func<double> stands = Near(block, type, off);
                Assert.InRange(Math.Abs(stands()), 0.0, 5E-11);
                DxfBlockGeometricConstraint put = Assert.Single(block.GeometricConstraints);
                Assert.Equal(type, put.Type);
            }
        }

        [Fact]
        public void A_constraint_the_others_hold_a_hair_away_from_is_refused_and_moves_nothing()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine line = Line(block, 0, 0, 100, 1E-7);
            Fix(block, DxfConstraintReference.StartOf(line));
            Fix(block, DxfConstraintReference.EndOf(line));

            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                Put(block, DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(line))
            );

            Assert.Contains("Horizontal", refused.Message);
            Assert.Contains("the others", refused.Message);
            Assert.Equal("Fix/1 Fix/1", Kinds(block));
            Assert.Equal(1E-7, line.EndPoint.Y);
        }

        private static DxfCircle Circle(DxfBlockTableRecord block, double x, double y, double radius)
        {
            var circle = new DxfCircle(new GeoPoint3(x, y, 0), GeoVector3.ZAxis, radius);
            block.AppendEntity(circle);
            return circle;
        }

        /// <summary>A line from (0, 0) to (30, 40) on its fixed straight line, its length the parameter L.</summary>
        private static DxfLine Driver(DxfBlockTableRecord block)
        {
            DxfLine line = Line(block, 0, 0, 30, 40);
            Fix(block, DxfConstraintReference.StartOf(line));
            Fix(block, DxfConstraintReference.Object(line));
            block.AddAlignedConstraintParameter(
                "L",
                string.Empty,
                DxfConstraintReference.StartOf(line),
                DxfConstraintReference.EndOf(line),
                10
            );
            return line;
        }

        /// <summary>
        /// The end of the driver goes by (30, 40). What it takes across is carried by (30, 40) too, not moved by the 40 alone the
        /// constraint asks for, as AutoCAD 2021 drew each.
        /// </summary>
        [Theory]
        [InlineData("level", "L 0,0 60,80; C 150,80 r10")]
        [InlineData("point on a line", "L 0,0 60,80; L 40,80 120,80")]
        [InlineData("tangent and collinear", "L 0,0 60,80; L 60,80 120,80; C 90,100 r20; L 150,80 180,80")]
        public void What_a_point_or_a_line_takes_across_is_carried_whole(string on, string placed)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfConstraintReference end = DxfConstraintReference.EndOf(Driver(block));

            if (on == "level")
            {
                Put(
                    block,
                    DxfGeometricConstraintType.Horizontal,
                    end,
                    DxfConstraintReference.CentreOf(Circle(block, 120, 40, 10))
                );
            }
            else if (on == "point on a line")
            {
                DxfConstraintReference line = DxfConstraintReference.Object(Line(block, 10, 40, 90, 40));
                Put(block, DxfGeometricConstraintType.Coincident, end, line);
                Put(block, DxfGeometricConstraintType.Horizontal, line);
            }
            else
            {
                DxfLine rail = Line(block, 30, 40, 90, 40);
                DxfConstraintReference line = DxfConstraintReference.Object(rail);
                Put(block, DxfGeometricConstraintType.Coincident, end, DxfConstraintReference.StartOf(rail));
                Put(block, DxfGeometricConstraintType.Horizontal, line);
                block.AddAlignedConstraintParameter(
                    "K",
                    string.Empty,
                    DxfConstraintReference.StartOf(rail),
                    DxfConstraintReference.EndOf(rail),
                    10
                );
                Put(
                    block,
                    DxfGeometricConstraintType.Tangent,
                    line,
                    DxfConstraintReference.Object(Circle(block, 60, 60, 20))
                );
                Put(
                    block,
                    DxfGeometricConstraintType.Collinear,
                    line,
                    DxfConstraintReference.Object(Line(block, 120, 40, 150, 40))
                );
            }

            Assert.Equal(placed, Set(db, ("L", 100)));
        }

        [Fact]
        public void A_circle_a_distance_alone_ties_to_a_point_that_moves_is_refused_not_left_behind()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfConstraintReference end = DxfConstraintReference.EndOf(Driver(block));
            block.AddHorizontalConstraintParameter(
                "D",
                string.Empty,
                end,
                DxfConstraintReference.CentreOf(Circle(block, 120, 70, 10)),
                10
            );

            // AutoCAD 2021 drew C 150,110 r10; moved by what the distance asks for alone it would stand at (150, 70).
            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => Set(db, ("L", 100)));

            Assert.Contains("the circle about (120, 70)", refused.Message);
            Assert.Equal("L 0,0 30,40; C 80,70 r10", Set(db, ("D", 50)));
        }

        [Theory]
        [InlineData(35, "L 0,0 60,80; C 58,19 r35")]
        [InlineData(10, "L 0,0 60,80; C 38,34 r10")]
        public void A_circle_tangent_to_a_line_askew_keeps_its_place_along_it_at_a_new_radius(
            double radius,
            string placed
        )
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine line = Line(block, 0, 0, 60, 80);
            Fix(block, DxfConstraintReference.StartOf(line));
            Fix(block, DxfConstraintReference.Object(line));
            DxfConstraintReference circle = DxfConstraintReference.Object(Circle(block, 46, 28, 20));
            Put(block, DxfGeometricConstraintType.Tangent, DxfConstraintReference.Object(line), circle);
            block.AddRadialConstraintParameter("R", string.Empty, circle, 10);

            Assert.Equal(placed, Set(db, ("R", radius)));
        }

        [Fact]
        public void A_level_whose_two_points_a_value_brings_together_still_holds_them()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfPolyline p = Polyline(block, true, 0, 0, 0, 100, 0, 0, 100, 50, 0, 0, 50, 0);

            for (int side = 0; side < 4; side++)
            {
                Put(
                    block,
                    side % 2 == 0 ? DxfGeometricConstraintType.Horizontal : DxfGeometricConstraintType.Vertical,
                    DxfConstraintReference.Segment(p, side)
                );
            }

            Fix(block, DxfConstraintReference.Vertex(p, 0));
            DxfConstraintReference corner = DxfConstraintReference.Vertex(p, 2);
            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                DxfConstraintReference.Vertex(p, 0),
                DxfConstraintReference.Vertex(p, 1),
                -20
            );
            block.AddVerticalConstraintParameter(
                "Height",
                string.Empty,
                DxfConstraintReference.Vertex(p, 1),
                corner,
                -20
            );
            Put(
                block,
                DxfGeometricConstraintType.Horizontal,
                corner,
                DxfConstraintReference.CentreOf(Circle(block, 150, 50, 4))
            );

            Assert.Equal("P 0,0 150,0 150,80 0,80; C 150,80 r4", Set(db, ("Width", 150), ("Height", 80)));
        }

        [Fact]
        public void A_level_between_two_points_at_one_place_is_refused()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine first = Line(block, 0, 0, 10, 50);
            DxfLine second = Line(block, 10, 50, 90, 50);

            // AutoCAD 2021 took it out of the drawing as it read it.
            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                Put(
                    block,
                    DxfGeometricConstraintType.Horizontal,
                    DxfConstraintReference.EndOf(first),
                    DxfConstraintReference.StartOf(second)
                )
            );

            Assert.Contains("at one place", refused.Message);
            Assert.Empty(block.GeometricConstraints);
        }

        [Fact]
        public void Taking_a_parameter_out_leaves_an_insert_scaled_unlike_and_makes_those_after_it_anew()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine line = Line(block, 0, 0, 100, 0);
            DxfLine other = Line(block, 0, 50, 40, 50);

            foreach (DxfLine each in new[] { line, other })
            {
                Put(block, DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(each));
                block.AddAlignedConstraintParameter(
                    each == line ? "A" : "X",
                    string.Empty,
                    DxfConstraintReference.StartOf(each),
                    DxfConstraintReference.EndOf(each),
                    10
                );
            }

            Set(db, ("A", 130), ("X", 70));
            Set(db, ("A", 150), ("X", 70));
            DxfBlockReference[] placed = db.ModelSpace.Cast<DxfBlockReference>().ToArray();
            placed[0].ScaleFactors = new GeoVector3(2, 1, 1);

            block.RemoveConstraintParameter(block.ConstraintParameters.Single(p => p.Name == "X"));

            Assert.Equal(
                new[] { "L 0,0 130,0; L 0,50 70,50", "L 0,0 150,0; L 0,50 40,50" },
                placed.Select(i => string.Join("; ", i.BlockTableRecord.Select(Shown).Where(e => e != null)))
            );
        }

        /// <summary>Of the sides 100, 72 and 85 none can be given its value while the others keep theirs.</summary>
        [Fact]
        public void Values_that_only_go_together_are_all_given_again_when_a_parameter_is_taken_out()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine[] sides =
            {
                Line(block, 0, 0, 100, 0),
                Line(block, 100, 0, 60, 60),
                Line(block, 60, 60, 0, 0),
                Line(block, 0, -50, 40, -50),
            };

            for (int i = 0; i < 3; i++)
            {
                Put(
                    block,
                    DxfGeometricConstraintType.Coincident,
                    DxfConstraintReference.EndOf(sides[i]),
                    DxfConstraintReference.StartOf(sides[(i + 1) % 3])
                );
            }

            Fix(block, DxfConstraintReference.StartOf(sides[0]));
            Put(block, DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(sides[0]));
            Put(block, DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(sides[3]));

            for (int i = 0; i < 4; i++)
            {
                block.AddAlignedConstraintParameter(
                    "ABCX".Substring(i, 1),
                    string.Empty,
                    DxfConstraintReference.StartOf(sides[i]),
                    DxfConstraintReference.EndOf(sides[i]),
                    10
                );
            }

            const string triangle = "L 0,0 300,0; L 300,0 66.666667,188.561808; L 66.666667,188.561808 0,0";
            Assert.Equal(
                triangle + "; L 0,-50 70,-50",
                Set(db, ("A", 150), ("C", 200), ("B", 300), ("A", 300), ("X", 70))
            );

            block.RemoveConstraintParameter(block.ConstraintParameters.Single(p => p.Name == "X"));

            Assert.Equal(
                triangle + "; L 0,-50 40,-50",
                string.Join(
                    "; ",
                    ((DxfBlockReference)Assert.Single(db.ModelSpace))
                        .BlockTableRecord.Select(Shown)
                        .Where(e => e != null)
                )
            );
        }

        private static DxfArc Arc(DxfBlockTableRecord block, double x, double y, double from, double to)
        {
            var arc = new DxfArc(new GeoPoint3(x, y, 0), 1, from * Math.PI / 180, to * Math.PI / 180);
            block.AppendEntity(arc);
            return arc;
        }

        private static void Join(DxfBlockTableRecord block, DxfConstraintReference a, DxfConstraintReference b) =>
            Put(block, DxfGeometricConstraintType.Coincident, a, b);

        private static void Touch(DxfBlockTableRecord block, DxfEntity a, DxfEntity b) =>
            Put(
                block,
                DxfGeometricConstraintType.Tangent,
                DxfConstraintReference.Object(a),
                DxfConstraintReference.Object(b)
            );

        private static void Level(DxfBlockTableRecord block, DxfEntity line, bool upright = false) =>
            Put(
                block,
                upright ? DxfGeometricConstraintType.Vertical : DxfGeometricConstraintType.Horizontal,
                DxfConstraintReference.Object(line)
            );

        private static void Height(
            DxfBlockTableRecord block,
            string name,
            DxfConstraintReference from,
            DxfConstraintReference to,
            string expression = null
        ) => Say(block, block.AddVerticalConstraintParameter(name, string.Empty, from, to, -20), expression);

        private static void Width(
            DxfBlockTableRecord block,
            string name,
            DxfConstraintReference from,
            DxfConstraintReference to,
            string expression = null
        ) => Say(block, block.AddHorizontalConstraintParameter(name, string.Empty, from, to, -20), expression);

        private static void Say(DxfBlockTableRecord block, DxfBlockConstraintParameter parameter, string expression)
        {
            if (expression != null)
            {
                block.SetConstraintParameter(
                    parameter,
                    parameter.Name,
                    parameter.Description,
                    expression,
                    parameter.ValueSet,
                    parameter.Grips
                );
            }
        }

        /// <summary>
        /// The head of a bolt seen from its side: a side held upright between two fillets, its length said by nothing but the
        /// two edges, and two lines that start on it. AutoCAD 2021 drew the side grown at both ends about those points, as in
        /// its Hex Head Bolt.
        /// </summary>
        [Theory]
        [InlineData(20, 19, 20, 9)]
        [InlineData(5, 4, 5, 2.25)]
        public void A_side_that_grows_past_the_points_on_it_leaves_them_where_they_are_said(
            double value,
            double side,
            double edge,
            double on
        )
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine axis = Line(block, -5, 0, 15, 0);
            Fix(block, DxfConstraintReference.Object(axis));
            DxfLine upright = Line(block, 0, 9, 0, -9);
            Level(block, upright, true);
            DxfArc top = Arc(block, 1, 9, 90, 180);
            DxfLine over = Line(block, 1, 10, 6, 10);
            DxfArc bottom = Arc(block, 1, -9, 180, 270);
            DxfLine under = Line(block, 1, -10, 6, -10);
            Level(block, over);
            Level(block, under);
            Join(block, DxfConstraintReference.StartOf(upright), DxfConstraintReference.EndOf(top));
            Join(block, DxfConstraintReference.StartOf(top), DxfConstraintReference.StartOf(over));
            Join(block, DxfConstraintReference.EndOf(upright), DxfConstraintReference.StartOf(bottom));
            Join(block, DxfConstraintReference.EndOf(bottom), DxfConstraintReference.StartOf(under));
            Touch(block, upright, top);
            Touch(block, over, top);
            Touch(block, upright, bottom);
            Touch(block, under, bottom);
            Height(block, "T", DxfConstraintReference.StartOf(axis), DxfConstraintReference.StartOf(over));
            Height(block, "B", DxfConstraintReference.StartOf(axis), DxfConstraintReference.StartOf(under), "T");

            foreach (double y in new[] { 4.5, -4.5 })
            {
                DxfLine line = Line(block, 0, y, 6, y);
                Level(block, line);
                Join(block, DxfConstraintReference.StartOf(line), DxfConstraintReference.Object(upright));
                Height(
                    block,
                    y > 0 ? "C" : "D",
                    DxfConstraintReference.StartOf(axis),
                    DxfConstraintReference.StartOf(line),
                    "T*0.45"
                );
            }

            db = Reopen(db, false);

            Assert.Equal(
                FormattableString.Invariant(
                    $"L -5,0 15,0; L 0,{side} 0,-{side}; A 1,{side} r1 1,{edge} 0,{side}; L 1,{edge} 6,{edge}; A 1,-{side} r1 0,-{side} 1,-{edge}; L 1,-{edge} 6,-{edge}; L 0,{on} 6,{on}; L 0,-{on} 6,-{on}"
                ),
                Set(db, ("T", value))
            );
        }

        /// <summary>
        /// A web between two flanges, each half of the upper one in one line with the other: a new height and a thicker web at
        /// once, as AutoCAD 2021 sets a row of its WF Beam's table. The fillets keep their radius, their centres move, and the
        /// ends of the flange stay where they are said.
        /// </summary>
        [Theory]
        [InlineData(
            6,
            3,
            "L -5,0 5,0; L -1,1 -1,5; L 1,1 1,5; A 2,5 r1 2,6 1,5; A -2,5 r1 -1,5 -2,6; L 2,6 8,6; L -2,6 -8,6"
        )]
        [InlineData(
            4.5,
            3,
            "L -5,0 5,0; L -2.5,1 -2.5,3.5; L 2.5,1 2.5,3.5; A 3.5,3.5 r1 3.5,4.5 2.5,3.5; "
                + "A -3.5,3.5 r1 -2.5,3.5 -3.5,4.5; L 3.5,4.5 8,4.5; L -3.5,4.5 -8,4.5"
        )]
        [InlineData(
            5.5,
            4,
            "L -5,0 5,0; L -1.5,1 -1.5,4.5; L 1.5,1 1.5,4.5; A 2.5,4.5 r1 2.5,5.5 1.5,4.5; "
                + "A -2.5,4.5 r1 -1.5,4.5 -2.5,5.5; L 2.5,5.5 9,5.5; L -2.5,5.5 -9,5.5"
        )]
        public void Halves_of_a_flange_in_one_line_each_go_with_their_side_of_the_web(
            double height,
            double flange,
            string placed
        )
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine axis = Line(block, -5, 0, 5, 0);
            Fix(block, DxfConstraintReference.Object(axis));
            DxfLine left = Line(block, -2, 1, -2, 4);
            DxfLine right = Line(block, 2, 1, 2, 4);
            Level(block, left, true);
            Level(block, right, true);
            DxfArc inRight = Arc(block, 3, 4, 90, 180);
            DxfArc inLeft = Arc(block, -3, 4, 0, 90);
            DxfLine a = Line(block, 3, 5, 8, 5);
            DxfLine c = Line(block, -3, 5, -8, 5);
            Level(block, a);
            Put(
                block,
                DxfGeometricConstraintType.Collinear,
                DxfConstraintReference.Object(a),
                DxfConstraintReference.Object(c)
            );
            Join(block, DxfConstraintReference.EndOf(right), DxfConstraintReference.EndOf(inRight));
            Join(block, DxfConstraintReference.StartOf(a), DxfConstraintReference.StartOf(inRight));
            Join(block, DxfConstraintReference.EndOf(left), DxfConstraintReference.StartOf(inLeft));
            Join(block, DxfConstraintReference.StartOf(c), DxfConstraintReference.EndOf(inLeft));
            Touch(block, right, inRight);
            Touch(block, a, inRight);
            Touch(block, left, inLeft);
            Touch(block, c, inLeft);
            DxfConstraintReference from = DxfConstraintReference.StartOf(axis);
            DxfConstraintReference other = DxfConstraintReference.EndOf(axis);
            Height(block, "H", from, DxfConstraintReference.StartOf(a));
            Width(block, "W", from, DxfConstraintReference.StartOf(left), "H-2");
            Width(block, "V", other, DxfConstraintReference.StartOf(right), "H-2");
            Width(block, "F", from, DxfConstraintReference.EndOf(c));
            Width(block, "G", other, DxfConstraintReference.EndOf(a), "F");
            Height(block, "Y", from, DxfConstraintReference.StartOf(left));
            Height(block, "Z", other, DxfConstraintReference.StartOf(right));
            db = Reopen(db, false);

            Assert.Equal(placed, Set(db, ("H", height), ("F", flange)));
        }

        /// <summary>
        /// A rounded slot turned 0.7 rad, its four sides tangent to one another, one corner and the side from it fixed: its
        /// points and bulges after a new radius, about the point it is drawn at.
        /// </summary>
        private static double[] Slot(double u, double v, double scale, double radius)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            double c = Math.Cos(0.7),
                s = Math.Sin(0.7);
            double[] corners = { 0, 0, 100, 0, 100, 60, 0, 60 };
            var vertices = new List<double>();

            for (int i = 0; i < 4; i++)
            {
                double x = corners[2 * i] * scale,
                    y = corners[2 * i + 1] * scale;
                vertices.AddRange(new[] { u + x * c - y * s, v + x * s + y * c, i % 2 == 1 ? 1.0 : 0.0 });
            }

            DxfPolyline p = Polyline(block, true, vertices.ToArray());

            for (int i = 0; i < 4; i++)
            {
                Put(
                    block,
                    DxfGeometricConstraintType.Tangent,
                    DxfConstraintReference.Segment(p, i),
                    DxfConstraintReference.Segment(p, (i + 1) % 4)
                );
            }

            Put(
                block,
                DxfGeometricConstraintType.Equal,
                DxfConstraintReference.Segment(p, 1),
                DxfConstraintReference.Segment(p, 3)
            );
            Fix(block, DxfConstraintReference.Vertex(p, 0));
            Fix(block, DxfConstraintReference.Segment(p, 0));
            block.AddRadialConstraintParameter("R", string.Empty, DxfConstraintReference.Segment(p, 1), 5 * scale);
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(reference);
            reference.DynamicBlockReferencePropertyCollection.Single(q => q.PropertyName == "R").Value = radius * scale;
            DxfPolyline set = reference.BlockTableRecord.OfType<DxfPolyline>().Single(q => q.Visible);
            return Enumerable
                .Range(0, 4)
                .SelectMany(i => new[] { set.GetPoint2dAt(i).X - u, set.GetPoint2dAt(i).Y - v, set.GetBulgeAt(i) })
                .ToArray();
        }

        /// <summary>
        /// Features small against the coordinates, as in a folding door drawn at (18 867, 35 248) from its base point: solved
        /// about the block's own middle, not about its base point. AutoCAD 2021 drew each as at the base point; solved about the
        /// base point the corners were 2E-5 off and the half circles bulged 1.000000365.
        /// </summary>
        [Theory]
        [InlineData(35000, 17500, 1.0)]
        [InlineData(18867, 35248, 0.001)]
        [InlineData(-250000, 80000, 1.0)]
        public void A_block_drawn_far_from_its_base_point_is_solved_as_one_drawn_at_it(double u, double v, double scale)
        {
            double[] near = Slot(0, 0, scale, 24);
            double[] far = Slot(u, v, scale, 24);

            Assert.All(Enumerable.Range(0, near.Length), i => Assert.Equal(near[i], far[i], 8));
        }

        /// <summary>
        /// A web that goes in by one distance while the flange it holds goes up by another, tied to it by an expression: the
        /// other half of the flange, in one line with it, goes up alone, and so does the other web, where nothing says more.
        /// </summary>
        [Theory]
        [InlineData(60, "L -50,0 50,0; L -10,10 -10,60; L 20,10 20,60; L -10,60 -80,60; L 20,60 80,60")]
        [InlineData(40, "L -50,0 50,0; L -30,10 -30,40; L 20,10 20,40; L -30,40 -80,40; L 20,40 80,40")]
        public void Half_a_flange_is_not_carried_along_by_the_web_of_the_other(double height, string placed)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine axis = Line(block, -50, 0, 50, 0);
            Fix(block, DxfConstraintReference.Object(axis));
            DxfLine left = Line(block, -20, 10, -20, 50);
            DxfLine right = Line(block, 20, 10, 20, 50);
            Level(block, left, true);
            Level(block, right, true);
            DxfLine half = Line(block, -20, 50, -80, 50);
            DxfLine other = Line(block, 20, 50, 80, 50);
            Join(block, DxfConstraintReference.StartOf(half), DxfConstraintReference.EndOf(left));
            Join(block, DxfConstraintReference.StartOf(other), DxfConstraintReference.EndOf(right));
            Level(block, other);
            Put(
                block,
                DxfGeometricConstraintType.Collinear,
                DxfConstraintReference.Object(other),
                DxfConstraintReference.Object(half)
            );
            DxfConstraintReference from = DxfConstraintReference.StartOf(axis);
            Height(block, "H", from, DxfConstraintReference.StartOf(other));
            Width(block, "W", from, DxfConstraintReference.StartOf(half), "H-20");
            Width(block, "F", from, DxfConstraintReference.EndOf(half));
            Height(block, "Y", from, DxfConstraintReference.StartOf(left));
            Height(block, "Z", DxfConstraintReference.EndOf(axis), DxfConstraintReference.StartOf(right));
            db = Reopen(db, false);

            Assert.Equal(placed, Set(db, ("H", height)));
        }

        /// <summary>
        /// A circle on an upright line goes up by one distance while the line goes to the right by another, tied to it by an
        /// expression: AutoCAD 2021 kept the line's ends at their heights, not taken up with the circle. Refused, as nothing
        /// says where along itself the line stands.
        /// </summary>
        [Theory]
        [InlineData(80)]
        [InlineData(50)]
        public void A_line_is_not_carried_along_by_a_circle_on_it_that_goes_two_ways(double height)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine axis = Line(block, -50, 0, 50, 0);
            Fix(block, DxfConstraintReference.Object(axis));
            DxfLine upright = Line(block, 0, 60, 0, -60);
            Level(block, upright, true);
            DxfLine top = Line(block, 20, 60, 40, 60);
            Level(block, top);
            DxfConstraintReference from = DxfConstraintReference.StartOf(axis);
            Height(block, "T", from, DxfConstraintReference.StartOf(top));
            Width(block, "X", from, DxfConstraintReference.StartOf(upright), "T-10");
            var circle = new DxfCircle(new GeoPoint3(0, 20, 0), GeoVector3.ZAxis, 10);
            block.AppendEntity(circle);
            Join(block, DxfConstraintReference.CentreOf(circle), DxfConstraintReference.Object(upright));
            Height(block, "P", from, DxfConstraintReference.CentreOf(circle), "T-40");
            db = Reopen(db, false);

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => Set(db, ("T", height)));
            Assert.Contains("the line from (0, 60) to (0, -60)", refused.Message);
        }

        /// <summary>
        /// A block far from its base point along x and near it along y: what no value moves keeps its coordinates to the bit,
        /// where 0.1 taken about 30 and back is 0.1000000000000014.
        /// </summary>
        [Fact]
        public void What_stands_keeps_its_coordinates_to_the_bit_far_from_the_base_point()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine stands = Line(block, 35000.1, 0.1, 35100.3, 0.1);
            Fix(block, DxfConstraintReference.Object(stands));
            Fix(block, DxfConstraintReference.StartOf(stands));
            Fix(block, DxfConstraintReference.EndOf(stands));
            DxfLine other = Line(block, 35000.7, 10, 35000.7, 60.3);
            Level(block, other, true);
            Fix(block, DxfConstraintReference.StartOf(other));
            Height(block, "H", DxfConstraintReference.StartOf(other), DxfConstraintReference.EndOf(other));
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(reference);
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "H").Value = 80.0;
            DxfLine[] lines = reference.BlockTableRecord.OfType<DxfLine>().Where(l => l.Visible).ToArray();

            Assert.Equal(
                new[] { 35000.1, 0.1, 35100.3, 0.1 },
                new[] { lines[0].StartPoint.X, lines[0].StartPoint.Y, lines[0].EndPoint.X, lines[0].EndPoint.Y }
            );
            Assert.Equal(
                new[] { 35000.7, 10.0, 35000.7 },
                new[] { lines[1].StartPoint.X, lines[1].StartPoint.Y, lines[1].EndPoint.X }
            );
            Assert.Equal(90.0, lines[1].EndPoint.Y, 9);
        }

        /// <summary>
        /// A line moved by 0.02 after it was constrained is refused far from the base point as at it: a millionth of the
        /// coordinates, 0.035 at 35 000, took it for the constraints' own and moved it back with nothing said.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(35000)]
        public void A_line_moved_after_it_was_constrained_is_refused_wherever_the_block_stands(double x)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db);
            DxfLine line = Line(block, x, 5, x + 10, 5);
            Level(block, line);
            Width(block, "W", DxfConstraintReference.StartOf(line), DxfConstraintReference.EndOf(line));
            line.StartPoint = new GeoPoint3(x, 5.02, 0);
            line.EndPoint = new GeoPoint3(x + 10, 5.02, 0);

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => Set(db, ("W", 20)));
            Assert.Contains("was changed after it was constrained", refused.Message);
        }

        /// <summary>
        /// A line that starts on an upright side both of whose ends grow, its height free: AutoCAD 2021 took it 20 down with
        /// the side's lower end where nothing says where the side stands, and left it where a distance does.
        /// </summary>
        [Fact]
        public void A_line_free_on_a_side_that_grows_at_both_ends_stays_only_where_the_side_is_said()
        {
            string Grown(bool said)
            {
                var db = new DxfDatabase("AC1032");
                DxfBlockTableRecord block = Block(db);
                DxfLine axis = Line(block, -50, 0, 50, 0);
                Fix(block, DxfConstraintReference.Object(axis));
                DxfLine side = Line(block, 0, 60, 0, -60);
                Level(block, side, true);
                DxfConstraintReference from = DxfConstraintReference.StartOf(axis);
                Height(block, "T", from, DxfConstraintReference.StartOf(side));
                Height(block, "B", from, DxfConstraintReference.EndOf(side), "T");
                DxfLine on = Line(block, 0, 20, 40, 20);
                Level(block, on);
                Join(block, DxfConstraintReference.StartOf(on), DxfConstraintReference.Object(side));

                if (said)
                {
                    Width(block, "X", from, DxfConstraintReference.StartOf(side));
                }

                return Set(Reopen(db, false), ("T", 80));
            }

            Assert.Equal("L -50,0 50,0; L 0,80 0,-80; L 0,20 40,20", Grown(true));
            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => Grown(false));
            Assert.Contains("the line from (0, 20) to (40, 20)", refused.Message);
        }

        /// <summary>
        /// The side of a bolt's head between two fillets of one radius, held upright by nothing: AutoCAD 2021 kept the side
        /// and made the fillets smaller, where one held upright shrank between fillets of 1.
        /// </summary>
        [Fact]
        public void A_side_free_to_turn_is_not_taken_to_shrink_past_the_point_on_it()
        {
            string Shrunk(bool upright)
            {
                var db = new DxfDatabase("AC1032");
                DxfBlockTableRecord block = Block(db);
                DxfLine axis = Line(block, -5, 0, 5, 0);
                Fix(block, DxfConstraintReference.Object(axis));
                DxfLine side = Line(block, 0, 9, 0, -9);
                DxfArc top = Arc(block, 1, 9, 90, 180);
                DxfLine over = Line(block, 1, 10, 6, 10);
                DxfArc bottom = Arc(block, 1, -9, 180, 270);
                DxfLine under = Line(block, 1, -10, 6, -10);
                DxfLine on = Line(block, 0, 2, 6, 2);

                if (upright)
                {
                    Level(block, side, true);
                }

                Level(block, over);
                Level(block, under);
                Level(block, on);
                Join(block, DxfConstraintReference.StartOf(side), DxfConstraintReference.EndOf(top));
                Join(block, DxfConstraintReference.StartOf(top), DxfConstraintReference.StartOf(over));
                Join(block, DxfConstraintReference.EndOf(side), DxfConstraintReference.StartOf(bottom));
                Join(block, DxfConstraintReference.EndOf(bottom), DxfConstraintReference.StartOf(under));
                Join(block, DxfConstraintReference.StartOf(on), DxfConstraintReference.Object(side));
                Touch(block, side, top);
                Touch(block, over, top);
                Touch(block, side, bottom);
                Touch(block, under, bottom);
                Put(
                    block,
                    DxfGeometricConstraintType.Equal,
                    DxfConstraintReference.Object(top),
                    DxfConstraintReference.Object(bottom)
                );
                DxfConstraintReference from = DxfConstraintReference.StartOf(axis);
                Height(block, "T", from, DxfConstraintReference.StartOf(over));
                Height(block, "B", from, DxfConstraintReference.StartOf(under), "T");
                Height(block, "P", from, DxfConstraintReference.StartOf(on), "T-8");
                return Set(Reopen(db, false), ("T", 9.5));
            }

            Assert.Equal(
                "L -5,0 5,0; L 0,8.5 0,-8.5; A 1,8.5 r1 1,9.5 0,8.5; L 1,9.5 6,9.5; A 1,-8.5 r1 0,-8.5 1,-9.5; L 1,-9.5 6,-9.5; L 0,1.5 6,1.5",
                Shrunk(true)
            );
            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => Shrunk(false));
            Assert.Contains("the line from (0, 9) to (0, -9)", refused.Message);
        }
    }
}
