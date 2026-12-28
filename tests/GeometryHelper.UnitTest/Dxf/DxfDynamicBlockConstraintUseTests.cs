using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Constrained blocks in use: values set where the shape is fixed nowhere, copies in other drawings and releases, geometry
    /// changed or erased since. Every geometry below is what AutoCAD 2021 gave for the same block and values, to 1E-6.
    /// </summary>
    public class DxfDynamicBlockConstraintUseTests
    {
        private static DxfBlockTableRecord Block(DxfDatabase db, string name)
        {
            var block = new DxfBlockTableRecord { Name = name };
            db.BlockTable.Add(block);
            return block;
        }

        private static DxfPolyline Outline(DxfBlockTableRecord block, params double[] points)
        {
            var outline = new DxfPolyline { Closed = true };

            for (int i = 0; i < points.Length; i += 2)
            {
                outline.AddVertexAt(i / 2, new GeoPoint2(points[i], points[i + 1]), 0, 0, 0);
            }

            block.AppendEntity(outline);
            return outline;
        }

        /// <summary>An outline of six or four sides by turns level and upright, each constrained so.</summary>
        private static DxfPolyline Square(DxfBlockTableRecord block, params double[] points)
        {
            DxfPolyline outline = Outline(block, points);

            for (int i = 0; i < outline.NumberOfVertices; i++)
            {
                block.AddGeometricConstraint(
                    i % 2 == 0 ? DxfGeometricConstraintType.Horizontal : DxfGeometricConstraintType.Vertical,
                    DxfConstraintReference.Segment(outline, i)
                );
            }

            return outline;
        }

        /// <summary>A plate 100 by 50 with its Width and Height.</summary>
        private static DxfBlockTableRecord Plate(DxfDatabase db, out DxfPolyline plate)
        {
            DxfBlockTableRecord block = Block(db, "Plate");
            plate = Square(block, 0, 0, 100, 0, 100, 50, 0, 50);
            block.AddHorizontalConstraintParameter("Width", string.Empty, At(plate, 0), At(plate, 1), -20);
            block.AddVerticalConstraintParameter("Height", string.Empty, At(plate, 1), At(plate, 2), -20);
            return block;
        }

        private static DxfConstraintReference At(DxfPolyline outline, int vertex) =>
            DxfConstraintReference.Vertex(outline, vertex);

        private static DxfLine Line(DxfBlockTableRecord block, double x1, double y1, double x2, double y2)
        {
            var line = new DxfLine(new GeoPoint3(x1, y1, 0), new GeoPoint3(x2, y2, 0));
            block.AppendEntity(line);
            return line;
        }

        private static DxfCircle Circle(DxfBlockTableRecord block, double x, double y, double radius)
        {
            var circle = new DxfCircle(new GeoPoint3(x, y, 0), GeoVector3.ZAxis, radius);
            block.AppendEntity(circle);
            return circle;
        }

        private static DxfBlockReference Insert(DxfDatabase db, string block)
        {
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable[block]);
            db.ModelSpace.AppendEntity(reference);
            return reference;
        }

        private static void Set(DxfBlockReference reference, string name, double value) =>
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;

        private static string Shown(DxfBlockReference reference) =>
            string.Join(
                "; ",
                reference
                    .BlockTableRecord.Select(e =>
                        e is DxfPolyline p
                            ? "P "
                                + string.Join(
                                    " ",
                                    Enumerable.Range(0, p.NumberOfVertices).Select(i => Text(p.GetPoint2dAt(i)))
                                )
                        : e is DxfLine l ? "L " + Text(l.StartPoint) + " " + Text(l.EndPoint)
                        : e is DxfCircle c ? "C " + Text(c.Center) + " r" + Number(c.Radius)
                        : null
                    )
                    .Where(s => s != null)
            );

        private static string Number(double value) =>
            (Math.Round(value, 6) + 0.0).ToString(CultureInfo.InvariantCulture);

        private static string Text(GeoPoint2 point) => Number(point.X) + "," + Number(point.Y);

        private static string Text(GeoPoint3 point) => Number(point.X) + "," + Number(point.Y);

        /// <summary>A value refused by name, the INSERT and the drawing left as they were.</summary>
        private static void Refused(DxfDatabase db, string block, string name, double value, string why)
        {
            DxfBlockReference reference = Insert(db, block);
            string was = db.ToText();

            NotSupportedException refusal = Assert.Throws<NotSupportedException>(() => Set(reference, name, value));

            Assert.Contains(why, refusal.Message);
            Assert.Equal(was, db.ToText());
        }

        [Fact]
        public void The_middle_of_a_line_is_held_on_the_line_as_well_as_halfway()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "Mid");
            DxfLine line = Line(block, 0, 10, 100, 10);
            DxfCircle circle = Circle(block, 0, 0, 4);
            block.AddGeometricConstraint(DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(line));
            block.AddHorizontalConstraintParameter(
                "Length",
                string.Empty,
                DxfConstraintReference.StartOf(line),
                DxfConstraintReference.EndOf(line),
                5
            );
            block.AddHorizontalConstraintParameter(
                "Reach",
                string.Empty,
                DxfConstraintReference.CentreOf(circle),
                DxfConstraintReference.MiddleOf(line),
                5
            );

            // AutoCAD 2021's AUDIT found an error for each middle without the first of the two.
            // The two ends of the line and its middle are held on it.
            string[] group = block
                .Item.File.ObjectItem(DxfConstraintSheet.Of(block).Group)
                .Groups.Where(g => g.TypeCode == 1)
                .Select(g => g.Value.Trim())
                .ToArray();
            Assert.Single(group, "AcMidPointConstraint");
            Assert.Equal(3, group.Count(kind => kind == "AcPointCurveConstraint"));

            DxfBlockReference reference = Insert(db, "Mid");
            Set(reference, "Reach", 70);
            Assert.Equal("L 20,10 120,10; C 0,0 r4", Shown(reference));
        }

        [Fact]
        public void A_middle_the_constraints_place_already_takes_no_other_distance()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "Mid");
            DxfLine line = Line(block, 0, 0, 100, 0);
            block.AddGeometricConstraint(DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(line));
            DxfConstraintReference start = DxfConstraintReference.StartOf(line);
            block.AddHorizontalConstraintParameter(
                "Length",
                string.Empty,
                start,
                DxfConstraintReference.EndOf(line),
                5
            );
            string was = db.ToText();

            Assert.Throws<InvalidOperationException>(() =>
                block.AddHorizontalConstraintParameter(
                    "Half",
                    string.Empty,
                    start,
                    DxfConstraintReference.MiddleOf(line),
                    5
                )
            );
            Assert.Equal(was, db.ToText());
        }

        [Fact]
        public void An_equilateral_triangle_grows_from_its_base_point()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "Triangle");
            double height = 50 * Math.Sqrt(3);
            DxfLine[] sides =
            {
                Line(block, 0, 0, 100, 0),
                Line(block, 100, 0, 50, height),
                Line(block, 50, height, 0, 0),
            };

            for (int i = 0; i < 3; i++)
            {
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Coincident,
                    DxfConstraintReference.EndOf(sides[i]),
                    DxfConstraintReference.StartOf(sides[(i + 1) % 3])
                );
            }

            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Horizontal,
                DxfConstraintReference.Object(sides[0])
            );

            for (int i = 1; i < 3; i++)
            {
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Equal,
                    DxfConstraintReference.Object(sides[0]),
                    DxfConstraintReference.Object(sides[i])
                );
            }

            block.AddHorizontalConstraintParameter(
                "Side",
                string.Empty,
                DxfConstraintReference.StartOf(sides[0]),
                DxfConstraintReference.EndOf(sides[0]),
                -5
            );
            DxfBlockReference reference = Insert(db, "Triangle");

            Set(reference, "Side", 150);

            Assert.Equal("L 0,0 150,0; L 150,0 75,129.903811; L 75,129.903811 0,0", Shown(reference));
        }

        [Fact]
        public void Values_that_move_each_others_base_points_are_worked_one_after_the_other()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "Holes");
            DxfPolyline plate = Square(block, 0, 0, 100, 0, 100, 50, 0, 50);
            DxfCircle left = Circle(block, 20, 25, 5);
            DxfCircle right = Circle(block, 80, 25, 5);
            DxfConstraintReference near = DxfConstraintReference.CentreOf(left);
            DxfConstraintReference far = DxfConstraintReference.CentreOf(right);
            block.AddHorizontalConstraintParameter("Length", string.Empty, At(plate, 0), At(plate, 1), -20);
            block.AddVerticalConstraintParameter("Height", string.Empty, At(plate, 1), At(plate, 2), -20);
            block.AddHorizontalConstraintParameter("Left", string.Empty, At(plate, 0), near, 5);
            block.AddHorizontalConstraintParameter("Right", string.Empty, far, At(plate, 1), 5);
            block.AddVerticalConstraintParameter("LeftUp", string.Empty, At(plate, 0), near, 5);
            block.AddVerticalConstraintParameter("RightUp", string.Empty, At(plate, 1), far, 5);
            DxfBlockReference reference = Insert(db, "Holes");

            // Right is measured from the second hole, which stays: the plate goes with its right side.
            Set(reference, "Length", 140);
            Set(reference, "Right", 30);

            Assert.Equal("P 10,0 150,0 150,50 10,50; C 30,25 r5; C 120,25 r5", Shown(reference));
        }

        [Fact]
        public void A_line_the_constraints_leave_free_goes_with_the_side_it_stands_on()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "Loose");
            DxfPolyline plate = Outline(block, 0, 0, 100, 0, 100, 50, 0, 50);
            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Horizontal,
                DxfConstraintReference.Segment(plate, 0)
            );
            block.AddHorizontalConstraintParameter("Width", string.Empty, At(plate, 0), At(plate, 1), -20);

            // AutoCAD 2021 carries the right side to 150 whole, though the constraints alone would let it lean.
            DxfBlockReference reference = Insert(db, "Loose");
            Set(reference, "Width", 150);

            Assert.Equal("P 0,0 150,0 150,50 0,50", Shown(reference));
        }

        [Fact]
        public void A_place_that_hangs_on_the_order_of_the_values_is_worked_from_where_they_left_the_insert()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "Leaning");
            DxfPolyline leaning = Outline(block, 0, 0, 161, 5, 80, 169);
            block.AddVerticalConstraintParameter("Top", string.Empty, At(leaning, 2), At(leaning, 0), 5);
            block.AddVerticalConstraintParameter("Rise", string.Empty, At(leaning, 1), At(leaning, 0), 5);
            block.AddAlignedConstraintParameter("Slope", string.Empty, At(leaning, 1), At(leaning, 2), 5);
            block.AddHorizontalConstraintParameter("Reach", string.Empty, At(leaning, 1), At(leaning, 0), 5);
            DxfBlockReference reference = Insert(db, "Leaning");
            Set(reference, "Slope", 185.91254741);
            Set(reference, "Top", 176);

            Set(reference, "Rise", 13);

            // AutoCAD 2021 left the corner at x = -14.608825 for this order; from the block's own geometry another order gives
            // -16.069268. The network of the INSERT's own block tells where the values before left it.
            Assert.Contains("-14.608825", Shown(reference));
        }

        /// <summary>Vertex 0 has the arc ahead of it and no segment behind: it is the start of the arc, and no other vertex.</summary>
        [Fact]
        public void The_first_vertex_of_an_open_polyline_that_starts_with_an_arc_is_the_start_of_the_arc()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "Open");
            var path = new DxfPolyline();
            path.AddVertexAt(0, new GeoPoint2(0, 0), 1, 0, 0);
            path.AddVertexAt(1, new GeoPoint2(20, 0), 0, 0, 0);
            path.AddVertexAt(2, new GeoPoint2(80, 0), 0, 0, 0);
            block.AppendEntity(path);

            DxfBlockConstraintParameter reach = block.AddHorizontalConstraintParameter(
                "Reach",
                string.Empty,
                At(path, 0),
                At(path, 1),
                5
            );

            Assert.Equal(new GeoPoint3(0, 0, 0), reach.BasePoint);
            Assert.Equal(new GeoPoint3(20, 0, 0), reach.EndPoint);
            Assert.Equal(20.0, reach.Distance, 9);

            // AutoCAD 2021 carried the line whole, to (30, 0) and (90, 0).
            DxfBlockReference free = Insert(db, "Open");
            Set(free, "Reach", 30);
            Assert.Equal("P 0,0 30,0 90,0", Shown(free));

            // Its length constrained too, it goes as AutoCAD drew it.
            block.AddAlignedConstraintParameter("Run", string.Empty, At(path, 1), At(path, 2), 5);
            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Horizontal,
                DxfConstraintReference.Segment(path, 1)
            );
            DxfBlockReference placed = Insert(db, "Open");
            Set(placed, "Reach", 30);
            Assert.Equal("P 0,0 30,0 90,0", Shown(placed));
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1024")]
        public void A_constrained_block_copied_into_another_drawing_keeps_its_constraints(string version)
        {
            var from = new DxfDatabase("AC1032");
            Plate(from, out _);
            Set(Insert(from, "Plate"), "Height", 60);
            var cloned = new DxfDatabase(version);
            from.WblockCloneObjects(from.ModelSpace.ToList(), cloned.ModelSpace);
            var inserted = new DxfDatabase(version);
            inserted.Insert("Whole", from, true);

            foreach (DxfDatabase db in new[] { cloned, inserted })
            {
                DxfDatabase read = DxfDatabase.Parse(db.ToText());
                DxfBlockReference placed = Insert(read, "Plate");
                Set(placed, "Width", 150);
                Assert.Equal("P 0,0 150,0 150,50 0,50", Shown(placed));

                // The layout of the release, without which AutoCAD 2021 crashed on opening the drawing.
                DxfTypedValue layout = read.BlockTable["Plate"]
                    .Item.File.ObjectItem(DxfConstraintSheet.Of(read.BlockTable["Plate"]).Group)
                    .Groups.SkipWhile(g => g.Value != "AcDbAssocAction")
                    .ElementAt(1);
                Assert.Equal(version == "AC1024" ? "1" : "2", layout.Value.Trim());
            }

            DxfBlockReference set = Assert.IsType<DxfBlockReference>(cloned.ModelSpace.First());
            Assert.Equal("P 0,0 100,0 100,60 0,60", Shown(set));
            Set(set, "Width", 150);
            Assert.Equal("P 0,0 150,0 150,60 0,60", Shown(set));
        }

        [Theory]
        [InlineData("AC1021", false)]
        [InlineData("AC1021", true)]
        [InlineData("AC1018", false)]
        [InlineData("AC1018", true)]
        [InlineData("AC1015", false)]
        [InlineData("AC1015", true)]
        public void A_constrained_polyline_of_an_older_release_is_found_by_its_vertices(string version, bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            Plate(db, out _);
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (dwg ? ".dwg" : ".dxf"));

            try
            {
                if (dwg)
                {
                    DwgWriter.Write(db, path, version);
                }
                else
                {
                    db.Save(path, version);
                }

                DxfBlockReference placed = Insert(dwg ? DwgReader.Open(path) : DxfDatabase.Open(path), "Plate");
                Set(placed, "Width", 150);
                Assert.Equal("P 0,0 150,0 150,50 0,50", Shown(placed));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        public void Constraints_of_lines_alone_are_kept_in_a_drawing_of_an_older_release(string version)
        {
            // No polyline stands in the block, so the drawing needs no record of the numbers of its vertices.
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "Pair");
            DxfLine below = Line(block, 0, 0, 100, 0);
            DxfLine above = Line(block, 0, 40, 100, 40);
            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Parallel,
                DxfConstraintReference.Object(below),
                DxfConstraintReference.Object(above)
            );
            block.AddAlignedConstraintParameter(
                "Length",
                string.Empty,
                DxfConstraintReference.StartOf(below),
                DxfConstraintReference.EndOf(below),
                -20
            );

            byte[] dwg = DwgWriter.ToDwg(db, version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            DxfDatabase read = DwgReader.Open(new MemoryStream(dwg));
            Assert.Single(read.BlockTable["Pair"].GeometricConstraints);
            DxfBlockReference placed = Insert(read, "Pair");
            Set(placed, "Length", 150);
            Assert.Contains("150,0", Shown(placed));
        }

        [Fact]
        public void An_action_that_takes_one_of_two_entities_a_constraint_ties_is_refused()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "Tag");
            DxfLine line = Line(block, 0, 0, 100, 0);
            DxfCircle circle = Circle(block, 130, 20, 3);
            DxfBlockLinearParameter length = block.AddLinearParameter(
                "Length",
                string.Empty,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null
            );
            block.AddStretchAction(length, new GeoPoint2(90, -5), new GeoPoint2(110, 5), new DxfEntity[] { line });
            block.AddHorizontalConstraintParameter(
                "Gap",
                string.Empty,
                DxfConstraintReference.EndOf(line),
                DxfConstraintReference.CentreOf(circle),
                5
            );

            Refused(db, "Tag", "Length", 120, "moves some of what a constraint ties");
        }

        [Theory]
        [InlineData("moved")]
        [InlineData("bulged")]
        [InlineData("given a vertex")]
        [InlineData("reversed")]
        public void Geometry_changed_after_it_was_constrained_is_refused(string how)
        {
            var db = new DxfDatabase("AC1032");
            Plate(db, out DxfPolyline plate);

            switch (how)
            {
                case "moved":
                    plate.SetPointAt(1, new GeoPoint2(120, 0));
                    break;
                case "bulged":
                    plate.SetBulgeAt(0, 0.5);
                    break;
                case "given a vertex":
                    plate.AddVertexAt(1, new GeoPoint2(50, 0), 0, 0, 0);
                    break;
                default:
                    plate.ReverseCurve();
                    break;
            }

            Refused(db, "Plate", "Width", 150, "was changed after it was constrained");
        }

        [Fact]
        public void An_entity_erased_takes_its_constraints_with_it()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Plate(db, out DxfPolyline plate);
            DxfCircle hole = Circle(block, 30, 20, 5);
            DxfConstraintReference centre = DxfConstraintReference.CentreOf(hole);
            block.AddHorizontalConstraintParameter("Across", string.Empty, At(plate, 0), centre, 5);
            block.AddVerticalConstraintParameter("Up", string.Empty, At(plate, 0), centre, 5);
            hole.Erase();

            DxfBlockReference reference = Insert(db, "Plate");
            Set(reference, "Width", 150);
            Assert.Equal("P 0,0 150,0 150,50 0,50", Shown(reference));

            Refused(db, "Plate", "Across", 45, "drives no dimensional constraint");
        }

        [Fact]
        public void A_distance_below_nought_leaves_the_parameter_whatever_the_value_set_lists()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "Listed");
            DxfLine line = Line(block, 0, 0, 100, 0);
            block.AddGeometricConstraint(DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(line));
            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                DxfConstraintReference.StartOf(line),
                DxfConstraintReference.EndOf(line),
                5,
                DxfBlockParameterValueSet.List(new[] { 50.0, 100.0, 125.0 })
            );
            DxfBlockReference reference = Insert(db, "Listed");

            // AutoCAD 2021 took a value below nought without a word and left the parameter as it was (check C47).
            Set(reference, "Width", -50);
            Assert.Equal("L 0,0 100,0", Shown(reference));
            Set(reference, "Width", 0);
            Assert.Equal("L 0,0 50,0", Shown(reference));
        }

        /// <summary>A line from the origin along x, its start fixed, Width over it with the value set given.</summary>
        private static DxfBlockReference Ruler(DxfDatabase db, double own, DxfBlockParameterValueSet set)
        {
            DxfBlockTableRecord block = Block(db, "Ruler");
            DxfLine line = Line(block, 0, 0, own, 0);
            block.AddGeometricConstraint(DxfGeometricConstraintType.Fix, DxfConstraintReference.StartOf(line));
            block.AddGeometricConstraint(DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(line));
            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                DxfConstraintReference.StartOf(line),
                DxfConstraintReference.EndOf(line),
                5,
                set
            );
            return Insert(db, "Ruler");
        }

        /// <summary>
        /// AutoCAD 2021 counts the steps of a constraint parameter from the block's own distance and takes a value above the
        /// maximum to the greatest step within it, as it does a linear one's: 1 800 values of 300 blocks at random (check C47).
        /// </summary>
        [Theory]
        [InlineData(115, 100, 198.61, 15, 198.611, 190)]
        [InlineData(115, 100, 198.61, 15, 300, 190)]
        [InlineData(115, 100, 198.61, 15, 198.6, 205)]
        [InlineData(25, 5, 92.2, 10, 92.201, 85)]
        [InlineData(10, 0, 60, 10, 0.577, 0)]
        [InlineData(33.64, 0, 269.12, 33.64, 0, 0)]
        [InlineData(132.01, 102.01, 192.01, 15, 0, 102.01)]
        public void ADistanceOfSteps_IsTakenAsAutoCadTakesIt(
            double own,
            double minimum,
            double maximum,
            double step,
            double asked,
            double taken
        )
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference reference = Ruler(db, own, DxfBlockParameterValueSet.Increments(minimum, maximum, step));

            Set(reference, "Width", asked);

            DxfDynamicBlockReferenceProperty width = reference.DynamicBlockReferencePropertyCollection.Single(p =>
                p.PropertyName == "Width"
            );
            Assert.Equal(taken, (double)width.Value, 9);
        }

        [Theory]
        [InlineData(100)]
        [InlineData(153.26)]
        [InlineData(-100)]
        public void ADistanceOfNoughtIsTaken_AndTheBlockIsSetAgainFromIt(double own)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockReference reference = Ruler(db, own, null);

            Set(reference, "Width", 0);
            Assert.Equal("L 0,0 0,0", Shown(reference));
            Set(reference, "Width", -10);
            Assert.Equal("L 0,0 0,0", Shown(reference));
            Set(reference, "Width", 40);
            Assert.Equal(own < 0 ? "L 0,0 -40,0" : "L 0,0 40,0", Shown(reference));
        }

        // A rectangle whose sides are no round numbers: with the solver's noise of 1E-13 a side of no length lay no one way, and
        // the second distance of nought was refused (C47 review: 4 of 300 rectangles at random, and every one of this size).
        [Theory]
        [InlineData("Width", "Height")]
        [InlineData("Height", "Width")]
        public void BothDistancesOfARectangleAtNought_AreTaken_AndTheBlockComesBack(string first, string second)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "Odd");
            DxfPolyline outline = Square(block, -15.96, 22.36, 110.25, 22.36, 110.25, 84.14, -15.96, 84.14);
            block.AddHorizontalConstraintParameter("Width", string.Empty, At(outline, 0), At(outline, 1), -20);
            block.AddVerticalConstraintParameter("Height", string.Empty, At(outline, 1), At(outline, 2), -20);
            DxfBlockReference reference = Insert(db, "Odd");
            string own = Shown(reference);

            Set(reference, first, 0);
            Set(reference, second, 0);
            Assert.Equal("P -15.96,22.36 -15.96,22.36 -15.96,22.36 -15.96,22.36", Shown(reference));
            Set(reference, "Width", 126.21);
            Set(reference, "Height", 61.78);

            Assert.Equal(own, Shown(reference));
        }

        [Fact]
        public void ARadiusOfNought_IsStillRefused()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "Round");
            var circle = new DxfCircle(new GeoPoint3(0, 0, 0), GeoVector3.ZAxis, 10);
            block.AppendEntity(circle);
            block.AddRadialConstraintParameter("R1", string.Empty, DxfConstraintReference.Object(circle), 5);
            DxfBlockReference reference = Insert(db, "Round");
            string before = db.ToText();

            Assert.Throws<ArgumentOutOfRangeException>(() => Set(reference, "R1", 0));
            Assert.Equal(before, db.ToText());
        }
    }
}
