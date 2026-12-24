using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Angle constraint parameters of a dynamic block as AutoCAD 2021 writes and draws them: the numbers expected here are
    /// its own, of the same blocks set in accoreconsole.
    /// </summary>
    public class DxfDynamicBlockAngleConstraintTests
    {
        private const double Degree = Math.PI / 180.0;

        private static GeoPoint3 At(double x, double y) => new GeoPoint3(x, y, 0);

        private static DxfDatabase Drawing(out DxfBlockTableRecord block, string version = "AC1032")
        {
            var db = new DxfDatabase(version);
            block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            return db;
        }

        private static DxfLine Line(DxfBlockTableRecord block, double x, double y, double toX, double toY)
        {
            var line = new DxfLine(At(x, y), At(toX, toY));
            block.AppendEntity(line);
            return line;
        }

        private static DxfConstraintReference Start(DxfEntity entity) => DxfConstraintReference.StartOf(entity);

        private static DxfConstraintReference End(DxfEntity entity) => DxfConstraintReference.EndOf(entity);

        private static void Hold(
            DxfBlockTableRecord block,
            DxfGeometricConstraintType type,
            params DxfConstraintReference[] on
        ) => block.AddGeometricConstraint(type, on);

        private static void Angle(
            DxfBlockTableRecord block,
            string name,
            DxfConstraintReference vertex,
            DxfConstraintReference from,
            DxfConstraintReference to
        ) => block.AddAngularConstraintParameter(name, string.Empty, vertex, from, to, 40);

        private static void Length(DxfBlockTableRecord block, DxfConstraintReference from, DxfConstraintReference to) =>
            block.AddAlignedConstraintParameter("L", string.Empty, from, to, -20);

        /// <summary>Lines from (0, 0) to (100, 0) and to the point given, their starts together, A the angle between them.</summary>
        private static DxfLine[] Wedge(DxfBlockTableRecord block, double x = 70, double y = 70)
        {
            DxfLine[] lines = { Line(block, 0, 0, 100, 0), Line(block, 0, 0, x, y) };
            Hold(block, DxfGeometricConstraintType.Coincident, Start(lines[0]), Start(lines[1]));
            Angle(block, "A", Start(lines[0]), End(lines[0]), End(lines[1]));
            return lines;
        }

        private static DxfBlockReference Insert(DxfDatabase db)
        {
            var reference = new DxfBlockReference(At(0, 0), db.BlockTable["B"]);
            db.ModelSpace.AppendEntity(reference);
            return reference;
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference reference, string name) =>
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name);

        private static void Set(DxfBlockReference reference, string name, double value) =>
            Property(reference, name).Value = value;

        private static double Shown(DxfBlockReference reference, string name) =>
            (double)Property(reference, name).Value;

        /// <summary>The lines of the block as the INSERT draws it, each its start and its end.</summary>
        private static void Drawn(DxfBlockReference reference, params double[][] expected)
        {
            DxfLine[] lines = reference.BlockTableRecord.OfType<DxfLine>().ToArray();
            Assert.Equal(expected.Length, lines.Length);

            for (int i = 0; i < lines.Length; i++)
            {
                double[] actual =
                {
                    lines[i].StartPoint.X,
                    lines[i].StartPoint.Y,
                    lines[i].EndPoint.X,
                    lines[i].EndPoint.Y,
                };
                Assert.True(
                    actual.Zip(expected[i], (a, e) => Math.Abs(a - e)).Max() <= 1E-6,
                    "line " + i + " runs " + string.Join(", ", actual)
                );
            }
        }

        private static double[] Of(params double[] numbers) => numbers;

        private static List<KeyValuePair<string, string>> Groups(DxfDatabase db)
        {
            string[] lines = db.ToText().Replace("\r", string.Empty).Split('\n');
            return Enumerable
                .Range(0, lines.Length / 2)
                .Select(i => new KeyValuePair<string, string>(lines[2 * i].Trim(), lines[2 * i + 1]))
                .ToList();
        }

        private static DxfDatabase Of(List<KeyValuePair<string, string>> groups) =>
            DxfDatabase.Parse(string.Join("\n", groups.Select(g => g.Key + "\n" + g.Value)) + "\n");

        /// <summary>The places of the sectors of the angle constraints among the groups: the 280 after two pointers of 340.</summary>
        private static List<int> Sectors(List<KeyValuePair<string, string>> groups) =>
            Enumerable
                .Range(2, groups.Count - 2)
                .Where(i => groups[i].Key == "280" && groups[i - 1].Key == "340" && groups[i - 2].Key == "340")
                .ToList();

        private static int Count(DxfDatabase db, string kind) => Groups(db).Count(g => g.Key == "1" && g.Value == kind);

        /// <summary>
        /// The vertex is a point of the first line, the second arm a construction line from it: 3 where the first line ends at
        /// the vertex. AutoCAD 2021 took a value of one written 0 there and moved nothing.
        /// </summary>
        [Theory]
        [InlineData(false, false, "0")]
        [InlineData(false, true, "0")]
        [InlineData(true, false, "3")]
        [InlineData(true, true, "3")]
        public void An_angle_is_written_of_the_sector_the_line_at_its_vertex_runs_in(
            bool firstIn,
            bool secondIn,
            string sector
        )
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfLine first = firstIn ? Line(block, 100, 0, 0, 0) : Line(block, 0, 0, 100, 0);
            DxfLine second = secondIn ? Line(block, 70, 70, 0, 0) : Line(block, 0, 0, 70, 70);
            DxfConstraintReference vertex = firstIn ? End(first) : Start(first);
            Hold(block, DxfGeometricConstraintType.Coincident, vertex, secondIn ? End(second) : Start(second));

            Angle(block, "A", vertex, firstIn ? Start(first) : End(first), secondIn ? Start(second) : End(second));

            List<KeyValuePair<string, string>> groups = Groups(db);
            Assert.Equal(sector, groups[Assert.Single(Sectors(groups))].Value.Trim());
            DxfBlockReference reference = Insert(db);
            Set(reference, "A", 90 * Degree);
            double length = 70 * Math.Sqrt(2);
            Drawn(
                reference,
                firstIn ? Of(100, 0, 0, 0) : Of(0, 0, 100, 0),
                secondIn ? Of(0, length, 0, 0) : Of(0, 0, 0, length)
            );
        }

        [Fact]
        public void An_angle_at_the_centre_of_an_arc_between_its_ends_has_a_construction_line_to_each()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            var arc = new DxfArc(At(0, 0), 50, 0, Math.PI / 2);
            block.AppendEntity(arc);
            DxfConstraintReference centre = DxfConstraintReference.CentreOf(arc);
            Hold(block, DxfGeometricConstraintType.Fix, centre);
            Hold(block, DxfGeometricConstraintType.Fix, Start(arc));

            Angle(block, "A", centre, Start(arc), End(arc));

            // One of the two in the list of the nodes; AutoCAD 2021 moved nothing without them.
            Assert.Equal(2, Count(db, "AcConstrained2PointsConstructionLine"));
            DxfBlockReference reference = Insert(db);
            Set(reference, "A", 60 * Degree);
            DxfArc drawn = reference.BlockTableRecord.OfType<DxfArc>().Single();
            Assert.Equal(50.0, drawn.Radius, 9);
            Assert.True(drawn.EndPoint.DistanceTo(At(25, 43.301270189)) <= 1E-6);
        }

        [Fact]
        public void Two_angles_share_the_construction_line_of_an_arm_and_leave_it_to_the_other()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            var circle = new DxfCircle(At(0, 0), GeoVector3.ZAxis, 10);
            block.AppendEntity(circle);
            DxfLine[] lines = { Line(block, 60, 0, 90, 0), Line(block, 40, 40, 70, 70), Line(block, -10, 60, -20, 90) };
            DxfConstraintReference centre = DxfConstraintReference.CentreOf(circle);
            Angle(block, "A", centre, Start(lines[0]), Start(lines[1]));
            Angle(block, "B", Start(lines[1]), centre, Start(lines[2]));

            // The centre to each of the first two, and the second to the third.
            Assert.Equal(3, Count(db, "AcConstrained2PointsConstructionLine"));
            block.RemoveConstraintParameter(block.ConstraintParameters.Single(p => p.Name == "A"));
            Assert.Equal(2, Count(db, "AcConstrained2PointsConstructionLine"));
            block.RemoveConstraintParameter(block.ConstraintParameters.Single());
            Assert.Equal(0, Count(db, "AcConstrained2PointsConstructionLine"));
        }

        [Fact]
        public void A_radius_parameter_of_an_arc_points_at_the_middle_of_the_arc()
        {
            Drawing(out DxfBlockTableRecord block);
            var arc = new DxfArc(At(10, 20), 30, 0, Math.PI / 2);
            block.AppendEntity(arc);

            block.AddRadialConstraintParameter("R", string.Empty, DxfConstraintReference.Object(arc), 45);

            GeoPoint3 end = block.ConstraintParameters.Single().EndPoint;
            double leg = 30 * Math.Sqrt(0.5);
            Assert.True(end.DistanceTo(At(10 + leg, 20 + leg)) <= 1E-9, "at " + end);
        }

        [Theory]
        [InlineData(0, -100, 350, 98.480775301, -17.364817767)]
        [InlineData(0, -100, 190, -98.480775301, -17.364817767)]
        [InlineData(70, 70, 180, -98.994949366, 0)]
        [InlineData(70, 70, 0, 98.994949366, 0)]
        [InlineData(70, 70, 225, -70, -70)]
        public void An_angle_goes_the_way_round_it_is_measured(
            double x,
            double y,
            double degrees,
            double toX,
            double toY
        )
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            Wedge(block, x, y);
            DxfBlockReference reference = Insert(db);

            Set(reference, "A", degrees * Degree);

            Drawn(reference, Of(0, 0, 100, 0), Of(0, 0, toX, toY));
            Assert.Equal(degrees * Degree, Shown(reference, "A"), 9);
        }

        [Fact]
        public void The_first_line_turns_where_a_length_is_based_at_the_far_end_of_the_second()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfLine[] lines = { Line(block, 0, 0, 100, 0), Line(block, 0, 0, 70, 70) };
            Hold(block, DxfGeometricConstraintType.Coincident, Start(lines[0]), Start(lines[1]));
            Length(block, End(lines[1]), Start(lines[1]));
            Angle(block, "A", Start(lines[0]), End(lines[0]), End(lines[1]));
            DxfBlockReference reference = Insert(db);

            Set(reference, "A", 90 * Degree);

            Drawn(reference, Of(0, 0, 70.710678119, -70.710678119), Of(0, 0, 70, 70));
        }

        [Fact]
        public void The_first_line_turns_while_a_length_elsewhere_is_not_the_blocks_own()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            Wedge(block);
            DxfLine apart = Line(block, 0, -50, 100, -50);
            Length(block, Start(apart), End(apart));
            DxfBlockReference reference = Insert(db);

            Set(reference, "L", 150);
            Set(reference, "A", 60 * Degree);
            Drawn(reference, Of(0, 0, 96.592582629, -25.88190451), Of(0, 0, 70, 70), Of(0, -50, 150, -50));

            reference = Insert(db);
            Set(reference, "A", 60 * Degree);
            Drawn(reference, Of(0, 0, 100, 0), Of(0, 0, 49.497474683, 85.732140997), Of(0, -50, 100, -50));
        }

        [Fact]
        public void A_line_at_the_end_of_another_is_carried_whole_where_the_angle_between_them_is_not_set()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfLine[] lines = { Line(block, 0, 0, 100, 0), Line(block, 100, 0, 130, 60) };
            Hold(block, DxfGeometricConstraintType.Coincident, End(lines[0]), Start(lines[1]));
            Hold(block, DxfGeometricConstraintType.Fix, Start(lines[0]));
            Hold(block, DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(lines[0]));
            Length(block, Start(lines[0]), End(lines[0]));
            Angle(block, "A", End(lines[0]), End(lines[1]), Start(lines[0]));
            DxfBlockReference reference = Insert(db);

            Set(reference, "L", 150);

            Drawn(reference, Of(0, 0, 150, 0), Of(150, 0, 180, 60));
            Assert.Equal(2.034443936, Shown(reference, "A"), 9); // about the vertex where it is now
        }

        [Fact]
        public void An_angle_whose_turning_arm_is_not_known_is_refused_and_draws_nothing_new()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfLine[] lines = Wedge(block);
            Length(block, Start(lines[0]), End(lines[0]));
            DxfBlockReference reference = Insert(db);
            Set(reference, "L", 150);

            var refused = Assert.Throws<NotSupportedException>(() => Set(reference, "A", 90 * Degree));

            Assert.Contains("which arm of an angle turns", refused.Message);
            Drawn(reference, Of(0, 0, 150, 0), Of(0, 0, 70, 70));
            Assert.Equal(45 * Degree, Shown(reference, "A"), 9);
        }

        /// <summary>Four lines of fixed lengths in a loop, and an angle of two: AutoCAD 2021's answers of 11 turns, and a turn the loop can meet in two ways, of which it took now the one and now the other.</summary>
        [Fact]
        public void A_loop_of_lines_follows_its_angle_and_is_refused_where_it_may_fold_either_way()
        {
            DxfBlockReference reference = Loop(At(100, 0), At(90, 70), At(10, 60), true);
            Set(reference, "A", 110 * Degree);
            Set(reference, "A", 45 * Degree);
            DxfLine[] lines = reference.BlockTableRecord.OfType<DxfLine>().ToArray();
            double[] lengths = { 100, Math.Sqrt(5000), Math.Sqrt(6500), Math.Sqrt(3700) };
            Assert.All(Enumerable.Range(0, 4), i => Assert.Equal(lengths[i], lines[i].Length, 6));
            Assert.True(
                lines[1].EndPoint.DistanceTo(At(119.692170671, 67.913315442)) <= 1E-6,
                "at " + lines[1].EndPoint
            );

            DxfBlockReference other = Loop(At(125, 0), At(167, 103), At(15, 79), false);
            var refused = Assert.Throws<NotSupportedException>(() => Set(other, "A", 268 * Degree));
            Assert.Contains("in two ways", refused.Message);

            DxfBlockReference Loop(GeoPoint3 b, GeoPoint3 c, GeoPoint3 d, bool atFirst)
            {
                DxfDatabase db = Drawing(out DxfBlockTableRecord block);
                GeoPoint3[] corners = { At(0, 0), b, c, d };
                DxfLine[] sides = Enumerable
                    .Range(0, 4)
                    .Select(i => (From: corners[i], To: corners[(i + 1) % 4]))
                    .Select(side => Line(block, side.From.X, side.From.Y, side.To.X, side.To.Y))
                    .ToArray();

                for (int i = 0; i < 4; i++)
                {
                    Hold(block, DxfGeometricConstraintType.Coincident, End(sides[i]), Start(sides[(i + 1) % 4]));
                }

                Hold(block, DxfGeometricConstraintType.Fix, Start(sides[0]));
                Hold(block, DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(sides[0]));

                for (int i = 0; i < 4; i++)
                {
                    block.AddAlignedConstraintParameter("L" + i, string.Empty, Start(sides[i]), End(sides[i]), -20);
                }

                Angle(
                    block,
                    "A",
                    atFirst ? Start(sides[0]) : End(sides[0]),
                    atFirst ? End(sides[0]) : End(sides[1]),
                    atFirst ? Start(sides[3]) : Start(sides[0])
                );
                return Insert(db);
            }
        }

        [Fact]
        public void A_length_worked_out_from_an_angle_is_kept_to_the_last_digit()
        {
            // At twelve digits, 3e-10 off, AutoCAD 2021 dropped the expression and left the length as it was.
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            Wedge(block);
            DxfLine apart = Line(block, 0, -50, 100, -50);
            Length(block, Start(apart), End(apart));
            DxfBlockConstraintParameter length = block.ConstraintParameters.Single(p => p.Name == "L");

            block.SetConstraintParameter(length, "L", string.Empty, "200*cos(A)", null, 1);

            double expected = 200 * Math.Cos(45 * Degree);
            Assert.True(Math.Abs(block.ConstraintParameters.Single(p => p.Name == "L").Distance - expected) <= 1E-12);
            DxfBlockReference reference = Insert(db);
            Set(reference, "A", 60 * Degree);
            Assert.Equal(100.0, Shown(reference, "L"), 9);
            Drawn(reference, Of(0, 0, 96.592582629, -25.88190451), Of(0, 0, 70, 70), Of(0, -50, 100, -50));
        }

        /// <summary>The block's angle of 45 degrees as AutoCAD keeps one measured the long way round: its arc on the other side, clockwise, 315 its value.</summary>
        [Fact]
        public void An_angle_whose_arc_goes_the_long_way_round_is_read_and_set_clockwise()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            Wedge(block);
            List<KeyValuePair<string, string>> groups = Groups(db);
            Sectors(groups).ForEach(i => groups[i] = new KeyValuePair<string, string>("280", "2"));

            for (int i = 0; i < groups.Count; i++)
            {
                if (
                    (groups[i].Key == "1" || groups[i].Key == "90" || groups[i].Key == "40")
                    && groups[i].Value.Trim() == "45"
                )
                {
                    groups[i] = new KeyValuePair<string, string>(groups[i].Key, "315");
                }
            }

            int own = groups.FindLastIndex(g => g.Key == "100" && g.Value == "AcDbBlockAngularConstraintParameter");

            foreach (string code in new[] { "1012", "1022" })
            {
                int at = groups.FindIndex(own, g => g.Key == code);
                groups[at] = new KeyValuePair<string, string>(code, "-" + groups[at].Value.Trim());
            }

            db = Of(groups);

            Assert.Equal(315 * Degree, db.BlockTable["B"].ConstraintParameters.Single().Distance, 9);
            DxfBlockReference reference = Insert(db);
            Assert.Equal(315 * Degree, Shown(reference, "A"), 9);
            Set(reference, "A", 90 * Degree);
            Drawn(reference, Of(0, 0, 100, 0), Of(0, 0, 0, -98.994949366));
            Assert.Equal(90 * Degree, Shown(reference, "A"), 9);
        }

        [Theory]
        [InlineData(8, 0, 0, 0, "45,90,180", "40:45,100:90,338:45,200:180,-20:45")]
        [InlineData(8, 0, 0, 0, "0,90,180,270", "338:0,7:0,75:90,250:270")]
        [InlineData(7, 0, 360, 15, "", "40:45,100:105,338:345,200:195,130:135")]
        [InlineData(3, 30, 120, 0, "", "40:40,338:30,200:120,250:120")]
        [InlineData(7, 30, 120, 20, "", "40:45,100:105,200:105,25:45")]
        public void An_angle_is_taken_to_its_value_set_the_steps_from_its_own(
            int flags,
            double least,
            double most,
            double step,
            string list,
            string askedAndTaken
        )
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            Wedge(block);
            List<KeyValuePair<string, string>> groups = Groups(db);
            int at = groups.FindLastIndex(g => g.Key == "100" && g.Value == "AcDbBlockAngularConstraintParameter");
            at = groups.FindIndex(at, g => g.Key == "307") + 1;
            Assert.Equal("96", groups[at].Key);
            Assert.Equal("175", groups[at + 4].Key);
            groups.RemoveRange(at, 5);
            double[] listed = list.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(v => Radians(v))
                .ToArray();
            string[] values = new[] { flags.ToString() }
                .Concat(new[] { least, most, step }.Select(v => Text(v * Degree)))
                .Concat(new[] { listed.Length.ToString() })
                .Concat(listed.Select(Text))
                .ToArray();
            string[] codes = { "96", "141", "142", "143", "175" };
            groups.InsertRange(
                at,
                values.Select((v, i) => new KeyValuePair<string, string>(i < codes.Length ? codes[i] : "144", v))
            );
            db = Of(groups);
            DxfBlockReference reference = Insert(db);

            foreach (string pair in askedAndTaken.Split(','))
            {
                Set(reference, "A", Radians(pair.Split(':')[0]));
                Assert.Equal(Radians(pair.Split(':')[1]), Shown(reference, "A"), 9);
            }

            double Radians(string degrees) => int.Parse(degrees) * Degree;
            string Text(double value) =>
                value.ToString("0.################", System.Globalization.CultureInfo.InvariantCulture);
        }

        [Fact]
        public void A_table_and_a_lookup_set_an_angle()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            Wedge(block);
            DxfBlockPropertiesTableColumn column = DxfBlockPropertiesTableColumn.Distance(
                block.ConstraintParameters.Single()
            );
            Assert.Equal(DxfBlockPropertiesTableColumnKind.Angle, column.Kind);
            block.AddBlockPropertiesTable(
                At(0, -40),
                new[] { column },
                new[]
                {
                    new DxfBlockPropertiesTableRow(45 * Degree),
                    new DxfBlockPropertiesTableRow(60 * Degree),
                    new DxfBlockPropertiesTableRow(120 * Degree),
                }
            );
            DxfBlockReference reference = Insert(db);
            Property(reference, "Block Table1").Value = (short)1;
            Drawn(reference, Of(0, 0, 100, 0), Of(0, 0, 49.497474683, 85.732140997));
            Set(reference, "A", 120 * Degree);
            Assert.Equal(2, Convert.ToInt32(Property(reference, "Block Table1").Value));

            db = Drawing(out block);
            Wedge(block);
            block.AddLookupParameter(
                "Model",
                string.Empty,
                At(50, -40),
                new[] { DxfBlockLookupInput.Distance(block.ConstraintParameters.Single()) },
                new[] { new DxfBlockLookupRow("a", 45 * Degree), new DxfBlockLookupRow("b", 60 * Degree) }
            );
            // AutoCAD 2021 set the angle by a lookup's column of this connection, and did nothing by UpdatedDistance.
            Assert.Contains(Groups(db), g => g.Key == "304" && g.Value == "UpdatedAngle");
            reference = Insert(db);
            Assert.Equal("a", Property(reference, "Model").Value);
            Property(reference, "Model").Value = "b";
            Drawn(reference, Of(0, 0, 100, 0), Of(0, 0, 49.497474683, 85.732140997));
            Set(reference, "A", 45 * Degree);
            Assert.Equal("a", Property(reference, "Model").Value);
        }

        [Fact]
        public void The_vertex_of_an_angle_is_given_and_none_of_a_length()
        {
            Drawing(out DxfBlockTableRecord block);
            DxfLine[] lines = Wedge(block);
            Length(block, Start(lines[0]), End(lines[0]));

            Assert.Equal(At(0, 0), block.ConstraintParameters.Single(p => p.Name == "A").Vertex);
            Assert.Null(block.ConstraintParameters.Single(p => p.Name == "L").Vertex);
        }

        [Fact]
        public void A_line_held_horizontal_or_vertical_is_left_exactly_so_by_a_value()
        {
            // AutoCAD 2021 keeps no Horizontal whose line runs 1.4E-12 off its way: its audit takes the constraint out.
            foreach (bool vertical in new[] { false, true })
            {
                GeoPoint3 P(double x, double y) => vertical ? At(-y, x) : At(x, y);
                DxfDatabase db = Drawing(out DxfBlockTableRecord block);
                DxfLine L(double x, double y, double toX, double toY)
                {
                    var line = new DxfLine(P(x, y), P(toX, toY));
                    block.AppendEntity(line);
                    return line;
                }

                DxfLine bottom = L(0, 0, 142, 0);
                DxfLine right = L(142, 0, 191, 73);
                DxfLine top = L(-39, 86, 191, 73);
                DxfLine left = L(0, 0, -39, 86);
                Hold(block, DxfGeometricConstraintType.Coincident, End(bottom), Start(right));
                Hold(block, DxfGeometricConstraintType.Coincident, End(right), End(top));
                Hold(block, DxfGeometricConstraintType.Coincident, Start(top), End(left));
                Hold(block, DxfGeometricConstraintType.Coincident, Start(left), Start(bottom));
                Hold(block, DxfGeometricConstraintType.Fix, Start(bottom));
                Hold(
                    block,
                    vertical ? DxfGeometricConstraintType.Vertical : DxfGeometricConstraintType.Horizontal,
                    DxfConstraintReference.Object(bottom)
                );
                block.AddAlignedConstraintParameter("L0", string.Empty, End(bottom), Start(bottom), -20);
                block.AddAlignedConstraintParameter("L2", string.Empty, End(top), Start(top), -20);
                Angle(block, "A2", Start(top), End(top), Start(left));
                Angle(block, "A3", Start(left), End(left), End(bottom));
                DxfBlockReference reference = Insert(db);

                Set(reference, "A2", 4.5204027626653129);

                DxfLine drawn = reference.BlockTableRecord.OfType<DxfLine>().First();
                double off = vertical ? drawn.EndPoint.X - drawn.StartPoint.X : drawn.EndPoint.Y - drawn.StartPoint.Y;
                Assert.Equal(0.0, off);
            }
        }

        [Fact]
        public void A_point_a_broken_group_puts_on_itself_is_refused_and_not_followed_for_ever()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block, "AC1024");
            Wedge(block);
            List<KeyValuePair<string, string>> groups = Groups(db);
            int edited = 0;

            // R2010 writes each point as its class, its group, its id, its flags, the count of what it is tied to and each,
            // then its dependency, a number, which point it is, a number, and the line it is of: here itself.
            for (int i = 0; i + 1 < groups.Count; i++)
            {
                if (
                    groups[i].Key == "1"
                    && groups[i].Value == "AcConstrainedImplicitPoint"
                    && groups[i + 1].Key == "330"
                )
                {
                    int count = int.Parse(groups[i + 4].Value);
                    int of = i + 5 + count + 4;
                    Assert.Equal("280", groups[of - 2].Key);
                    groups[of] = new KeyValuePair<string, string>("90", groups[i + 2].Value);
                    edited++;
                }
            }

            Assert.True(edited > 0);
            Exception ended = null;
            bool done = false;
            var thread = new Thread(() =>
            {
                try
                {
                    DxfDatabase broken = Of(groups);
                    Set(Insert(broken), "A", 1.0);
                }
                catch (Exception e)
                {
                    ended = e;
                }

                done = true;
            })
            {
                IsBackground = true,
            };

            thread.Start();
            thread.Join(20000);

            Assert.True(done, "still running after 20 s");
            Assert.IsType<NotSupportedException>(ended);
        }

        [Fact]
        public void An_edge_of_a_broken_graph_paired_with_none_is_no_index_out_of_range()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfLine[] lines = Wedge(block);
            Length(block, Start(lines[0]), End(lines[0]));
            List<KeyValuePair<string, string>> groups = Groups(db);
            int graph = groups.FindLastIndex(g => g.Key == "100" && g.Value == "AcDbEvalGraph");
            int edges = 0;

            // An edge is ten groups, the last the place of the edge it is a pair with.
            for (int i = graph; groups[i].Key != "0"; i++)
            {
                if (groups[i].Key == "92" && groups[i + 1].Key == "93")
                {
                    groups[i + 9] = new KeyValuePair<string, string>("92", "99");
                    edges++;
                }
            }

            Assert.True(edges > 1);
            db = Of(groups);
            block = db.BlockTable["B"];

            block.RemoveConstraintParameter(block.ConstraintParameters.Single(p => p.Name == "A"));

            Assert.Equal("L", block.ConstraintParameters.Single().Name);
        }
    }
}
