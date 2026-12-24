using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What real dynamic blocks were refused for (check dyn2): a stretch of a leader, an old polyline, an ellipse, a hatch and
    /// a wipeout; a move that carries a parameter with an array, an action or a grip; a stretch that takes the base point of
    /// another parameter, or of the block; and flips beside arrays and beside moves along their lines. Each block is built by
    /// the library, its nodes edited where the library writes none such, as AutoCAD's Block Editor does.
    /// </summary>
    public partial class DxfDynamicBlockDf4bTests
    {
        private static GeoPoint2 Q(double x, double y) => new GeoPoint2(x, y);

        private static DxfLine Line(DxfBlockTableRecord block, double x1, double y1, double x2, double y2) =>
            Add(block, new DxfLine(P(x1, y1), P(x2, y2)));

        private static DxfBlockLinearParameter Linear(
            DxfBlockTableRecord block,
            string name,
            double x1,
            double y1,
            double x2,
            double y2
        ) => block.AddLinearParameter(name, null, P(x1, y1), P(x2, y2), -10, null);

        private static DxfPolyline Square(double x1, double y1, double x2, double y2)
        {
            var square = new DxfPolyline();
            square.AddVertexAt(0, Q(x1, y1), 0, 0, 0);
            square.AddVertexAt(1, Q(x2, y1), 0, 0, 0);
            square.AddVertexAt(2, Q(x2, y2), 0, 0, 0);
            square.AddVertexAt(3, Q(x1, y2), 0, 0, 0);
            square.Closed = true;
            return square;
        }

        /// <summary>A leader, an old polyline, an ellipse, a hatch and a wipeout, their right side in the stretch of W 100.</summary>
        internal static DxfDatabase Stretched(out string name)
        {
            name = "DYKINDS";
            DxfBlockTableRecord block = Block(out DxfDatabase db, name);
            DxfLine axis = Line(block, 0, 0, 100, 0);
            var leader = new DxfLeader();
            leader.AppendVertex(P(60, 60));
            leader.AppendVertex(P(100, 80));
            Add(block, leader);
            var old = new DxfPolyline2d(
                DxfPoly2dType.SimplePoly,
                new[] { P(60, 10), P(100, 10), P(100, 40), P(60, 40) },
                0,
                true,
                0,
                0,
                null
            );
            Add(block, old);
            DxfEllipse ellipse = Add(
                block,
                new DxfEllipse(P(100, 100), new GeoVector3(0, 0, 1), new GeoVector3(8, 0, 0), 0.5, 0, 2 * Math.PI)
            );
            DxfHatch hatch = Add(block, new DxfHatch());
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
            hatch.AppendLoop(
                DxfHatchLoopTypes.External,
                new[] { Q(95, 120), Q(105, 120), Q(105, 130), Q(95, 130) },
                null
            );
            var wipeout = new DxfWipeout();
            wipeout.SetFrom(
                new[] { Q(60, 140), Q(100, 140), Q(100, 160), Q(60, 160), Q(60, 140) },
                new GeoVector3(0, 0, 1)
            );
            Add(block, wipeout);
            DxfBlockLinearParameter w = Linear(block, "W", 0, 0, 100, 0);
            block.AddStretchAction(
                w,
                new GeoPoint2(85, -10),
                new GeoPoint2(115, 165),
                new DxfEntity[] { axis, leader, old, ellipse, hatch, wipeout }
            );
            return db;
        }

        [Fact]
        public void AStretchMovesTheHeldPointsOfALeaderAnOldPolylineAndAWipeout_AndAnEllipseAndAHatchWhole()
        {
            DxfDatabase db = Stretched(out string name);
            DxfBlockReference insert = Placed(db, name);

            SetValue(insert, "W", 130.0);

            DxfBlockTableRecord made = insert.BlockTableRecord;
            DxfLeader leader = made.OfType<DxfLeader>().Single();
            Assert.True(leader.VertexAt(0).IsEqualTo(P(60, 60), Exact), "leader " + leader.VertexAt(0));
            Assert.True(leader.VertexAt(1).IsEqualTo(P(130, 80), Exact), "leader " + leader.VertexAt(1));
            DxfPolyline2d old = made.OfType<DxfPolyline2d>().Single();
            Assert.Equal(
                new[] { "60 10", "130 10", "130 40", "60 40" },
                old.Select(v => Math.Round(v.Position.X, 9) + " " + Math.Round(v.Position.Y, 9))
            );
            Assert.True(made.OfType<DxfEllipse>().Single().Center.IsEqualTo(P(130, 100), Exact));
            GeoAabb3 hatch = made.OfType<DxfHatch>().Single().GeometricExtents;
            Assert.Equal(125.0, hatch.Min.X, 9);
            Assert.Equal(135.0, hatch.Max.X, 9);
            GeoAabb3 wipeout = made.OfType<DxfWipeout>().Single().GeometricExtents;
            Assert.Equal(60.0, wipeout.Min.X, 9);
            Assert.Equal(130.0, wipeout.Max.X, 9);
            Assert.Equal(160.0, wipeout.Max.Y, 9);
        }

        [Fact]
        public void AnEllipseWithSomeOfItsPointsOnly_IsNotGivenAStretch()
        {
            DxfBlockTableRecord block = Block(out _, "DYPART");
            DxfEllipse ellipse = Add(
                block,
                new DxfEllipse(P(100, 0), new GeoVector3(0, 0, 1), new GeoVector3(20, 0, 0), 0.5, 0, 2 * Math.PI)
            );
            DxfBlockLinearParameter w = Linear(block, "W", 0, 0, 100, 0);

            var refused = Assert.Throws<ArgumentException>(() =>
                block.AddStretchAction(w, new GeoPoint2(105, -20), new GeoPoint2(125, 20), new[] { ellipse })
            );

            Assert.Contains("whole", refused.Message);
        }

        /// <summary>A move of A that carries B, whose array copies a mark 20 apart, the mark left where it is.</summary>
        internal static DxfDatabase CarriedArray(out string name)
        {
            name = "DYCARRY";
            DxfBlockTableRecord block = Block(out DxfDatabase db, name);
            DxfLine side = Line(block, 100, 0, 100, 50);
            DxfLine mark = Line(block, 100, 10, 100, 20);
            DxfBlockLinearParameter a = Linear(block, "A", 0, 0, 100, 0);
            DxfBlockLinearParameter b = Linear(block, "B", 100, 0, 120, 0);
            block.AddArrayAction(b, new[] { mark }, 20);
            block.AddMoveAction(a, new[] { side });
            Carries(Node(block, "BLOCKMOVEACTION"), Nodes(block, "BLOCKLINEARPARAMETER")[1]);
            return db;
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AMoveCarriesAParameterWithAnArray(bool arrayFirst)
        {
            DxfDatabase db = CarriedArray(out string name);
            DxfBlockReference insert = Placed(db, name);

            if (arrayFirst)
            {
                SetValue(insert, "B", 60.0);
                SetValue(insert, "A", 130.0);
            }
            else
            {
                SetValue(insert, "A", 130.0);
                SetValue(insert, "B", 60.0);
            }

            List<DxfLine> lines = Lines(insert);
            Assert.Equal(4, lines.Count);
            AssertLine(lines[0], 130, 0, 130, 50);
            AssertLine(lines[1], 100, 10, 100, 20);
            AssertLine(lines[2], 120, 10, 120, 20);
            AssertLine(lines[3], 140, 10, 140, 20);
            Assert.Equal(60.0, (double)ValueOf(insert, "B"), 9);
        }

        /// <summary>A move of A that takes the stretch of B and the grip of a polar parameter along.</summary>
        internal static DxfDatabase CarriedAction(out string name)
        {
            name = "DYACTION";
            DxfBlockTableRecord block = Block(out DxfDatabase db, name);
            DxfLine side = Line(block, 100, 0, 100, 50);
            DxfLine arm = Line(block, 0, 80, 40, 80);
            DxfBlockLinearParameter a = Linear(block, "A", 0, 0, 100, 0);
            DxfBlockLinearParameter b = Linear(block, "B", 0, 80, 40, 80);
            block.AddStretchAction(b, new GeoPoint2(35, 75), new GeoPoint2(45, 85), new[] { arm });
            block.AddPolarParameter("R", null, "Angle", null, P(0, 100), P(50, 100), -10, null, null);
            block.AddMoveAction(a, new[] { side });
            DxfItem move = Node(block, "BLOCKMOVEACTION");
            Carries(move, Node(block, "BLOCKSTRETCHACTION"));
            Selects(move, Node(block, "BLOCKPOLARGRIP").Handle);
            return db;
        }

        [Fact]
        public void AMoveTakesAnActionAndAGripAlong_WithNothingToWorkOut()
        {
            DxfDatabase db = CarriedAction(out string name);
            DxfBlockReference insert = Placed(db, name);

            SetValue(insert, "A", 130.0);
            SetValue(insert, "B", 60.0);

            AssertLine(Lines(insert)[0], 130, 0, 130, 50);
            AssertLine(Lines(insert)[1], 0, 80, 60, 80);
        }

        /// <summary>
        /// A stretch of the top of a flight 100 high takes the base point of the second flight, B, which runs down from it,
        /// with it: B is 100 long from (50, 100), and 150 once A is 150.
        /// </summary>
        internal static DxfDatabase PushedBase(out string name)
        {
            name = "DYFLIGHT";
            DxfBlockTableRecord block = Block(out DxfDatabase db, name);
            DxfLine first = Line(block, 0, 0, 0, 100);
            DxfLine landing = Line(block, 0, 100, 50, 100);
            DxfLine second = Line(block, 50, 100, 50, 0);
            DxfBlockLinearParameter a = Linear(block, "A", 0, 0, 0, 100);
            DxfBlockLinearParameter b = Linear(block, "B", 50, 100, 50, 0);
            block.AddStretchAction(b, new GeoPoint2(45, -5), new GeoPoint2(55, 5), new[] { second });
            block.AddStretchAction(a, new GeoPoint2(-5, 90), new GeoPoint2(55, 110), new[] { first, landing, second });
            Holds(Node(block, "BLOCKSTRETCHACTION"), Nodes(block, "BLOCKLINEARPARAMETER")[1], 0);
            return db;
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStretchTakesTheBasePointOfAnotherParameter_WhoseDistanceTakesItUp(bool pushFirst)
        {
            DxfDatabase db = PushedBase(out string name);
            DxfBlockReference insert = Placed(db, name);

            if (pushFirst)
            {
                SetValue(insert, "A", 150.0);
                Assert.Equal(150.0, (double)ValueOf(insert, "B"), 9);
                SetValue(insert, "B", 120.0);
                AssertLine(Lines(insert)[2], 50, 150, 50, 30);
            }
            else
            {
                SetValue(insert, "B", 120.0);
                SetValue(insert, "A", 150.0);
                Assert.Equal(170.0, (double)ValueOf(insert, "B"), 9);
                AssertLine(Lines(insert)[2], 50, 150, 50, -20);
            }

            AssertLine(Lines(insert)[1], 0, 150, 50, 150);
            SetValue(insert, "A", 100.0);
            Assert.Equal(pushFirst ? 70.0 : 120.0, (double)ValueOf(insert, "B"), 9);
        }

        [Fact]
        public void AnInsertWhoseBasePointAStretchTookPastTheEndPoint_IsNotSet()
        {
            // AutoCAD 2021 set A 230 on a flight B from 100 to 220, its base point taken to 230: it kept the points as they stood,
            // read B 10, and 70 with A set back to 150, where the 10 as it reads gives 90.
            DxfDatabase db = PushedBase(out string name);
            DxfBlockReference insert = Placed(db, name);
            SetValue(insert, "A", 150.0);
            var representation = (DxfDBDictionary)insert.ExtensionDictionary.GetAt("AcDbBlockRepresentation");
            var data = (DxfDBDictionary)
                ((DxfDBDictionary)representation.GetAt("AppDataCache")).GetAt("ACAD_ENHANCEDBLOCKDATA");
            string id = Nodes(insert.DynamicBlockTableRecord, "BLOCKLINEARPARAMETER")[1]
                .Groups.First(g => g.TypeCode == 90)
                .Value;
            var record = (DxfXrecord)data.GetAt(id.Trim());
            List<DxfTypedValue> groups = record.Data.ToList();
            int end = groups.FindLastIndex(groups.FindLastIndex(g => g.TypeCode == 20) - 1, g => g.TypeCode == 20);
            Assert.Equal(0.0, double.Parse(groups[end].Value, System.Globalization.CultureInfo.InvariantCulture), 9);
            groups[end] = new DxfTypedValue(20, "160.0");
            record.SetKept(groups);

            Assert.Contains("behind its base point", Refuses(insert, "A", 200.0));
            Assert.Contains("behind its base point", Refuses(insert, "B", 60.0));
        }

        /// <summary>
        /// A width W of 100 measured by two stretches, one of the right side by the whole change and one of the mark and the base
        /// point by half of it, the base point tied to it by an edge of the graph.
        /// </summary>
        internal static DxfDatabase MovedBase(out string name)
        {
            name = "DYBASE";
            DxfBlockTableRecord block = Block(out DxfDatabase db, name);
            DxfLine side = Line(block, 100, 0, 100, 50);
            DxfLine mark = Line(block, 0, 10, 0, 20);
            block.AddBasePointParameter(P(0, 0));
            DxfBlockLinearParameter w = Linear(block, "W", 0, 0, 100, 0);
            block.AddStretchAction(w, new GeoPoint2(90, -5), new GeoPoint2(110, 60), new[] { side });
            block.AddStretchAction(w, new GeoPoint2(-5, -5), new GeoPoint2(5, 25), new[] { mark }, 0.5, 0);
            DxfItem half = Node(block, "BLOCKSTRETCHACTION");
            Holds(half, Node(block, "BLOCKBASEPOINTPARAMETER"), 0);
            Ties(block, half, Node(block, "BLOCKBASEPOINTPARAMETER"));
            return db;
        }

        [Fact]
        public void AStretchThatTakesTheBasePoint_TakesTheInsertAlong()
        {
            DxfDatabase db = MovedBase(out string name);
            DxfBlockReference insert = Placed(db, name, 1000, 500);

            SetValue(insert, "W", 160.0);

            Assert.True(insert.Position.IsEqualTo(P(1030, 500), Exact), "position " + insert.Position);
            AssertLine(Lines(insert)[0], 130, 0, 130, 50);
            AssertLine(Lines(insert)[1], 0, 10, 0, 20);

            SetValue(insert, "W", 100.0);

            Assert.True(insert.Position.IsEqualTo(P(1000, 500), Exact), "position " + insert.Position);
            AssertLine(Lines(insert)[0], 100, 0, 100, 50);
        }

        /// <summary>
        /// A flip about the y axis that holds the right tread and the height H of a stair: the stretch of H moves both treads and
        /// the width's array copies the right one. The array is given before the stretch, or after it.
        /// </summary>
        internal static DxfDatabase Mirrored(out string name) => Stair(out name, "DYSTAIR", arrayFirst: true);

        internal static DxfDatabase Later(out string name) => Stair(out name, "DYLATER", arrayFirst: false);

        private static DxfDatabase Stair(out string name, string block, bool arrayFirst)
        {
            name = block;
            DxfBlockTableRecord record = Block(out DxfDatabase db, name);
            DxfLine tread = Line(record, 10, 0, 10, -100);
            DxfLine other = Line(record, -200, 0, -200, -100);
            DxfLine spare = Line(record, 500, 0, 500, -100);
            DxfBlockLinearParameter h = Linear(record, "H", 0, 0, 0, -100);
            DxfBlockLinearParameter b = Linear(record, "B", 10, -100, 30, -100);

            // The second of the two is given the spare line, and then the tread in its place, past the writer, which puts no
            // second action on what an array copies.
            void Stretch(DxfLine right) =>
                record.AddStretchAction(h, new GeoPoint2(-250, -110), new GeoPoint2(550, -90), new[] { right, other });
            void Copy(DxfLine right) => record.AddArrayAction(b, new[] { right }, 20);

            if (arrayFirst)
            {
                Copy(tread);
                Stretch(spare);
            }
            else
            {
                Stretch(tread);
                Copy(spare);
            }

            Edit(Node(record, arrayFirst ? "BLOCKSTRETCHACTION" : "BLOCKARRAYACTION"), groups =>
            {
                for (int i = 0; i < groups.Count; i++)
                {
                    if (groups[i].Value == spare.Handle)
                    {
                        groups[i] = new KeyValuePair<int, string>(groups[i].Key, tread.Handle);
                    }
                }
            });
            spare.Erase();
            record.AddFlipAction(record.AddFlipParameter("Flip", null, P(0, -50), P(0, -20)), new[] { tread });

            // The flip holds the height and its stretch too, which the writer, that flips a whole action only, does not.
            DxfItem flip = Node(record, "BLOCKFLIPACTION");
            Carries(flip, Nodes(record, "BLOCKLINEARPARAMETER")[0]);
            Carries(flip, Node(record, "BLOCKSTRETCHACTION"));
            return db;
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlipBesideAStretchAlongItsLine_AndAnArrayOfAParameterItHolds(bool flipFirst)
        {
            DxfDatabase db = Mirrored(out string name);
            DxfBlockReference insert = Placed(db, name);

            if (flipFirst)
            {
                SetValue(insert, "Flip", (short)1);
            }

            SetValue(insert, "H", 150.0);
            SetValue(insert, "B", 60.0);

            if (!flipFirst)
            {
                SetValue(insert, "Flip", (short)1);
            }

            List<DxfLine> lines = Lines(insert);
            Assert.Equal(4, lines.Count);
            AssertLine(lines[0], -10, 0, -10, -150);
            AssertLine(lines[1], -200, 0, -200, -150);
            AssertLine(lines[2], -30, 0, -30, -150);
            AssertLine(lines[3], -50, 0, -50, -150);
        }

        [Fact]
        public void AFlipOfAStretchGivenBeforeTheArray_CopiesTheMirroredWay()
        {
            DxfDatabase db = Later(out string name);
            DxfBlockReference insert = Placed(db, name);

            SetValue(insert, "H", 150.0);
            SetValue(insert, "B", 60.0);
            SetValue(insert, "Flip", (short)1);

            List<DxfLine> lines = Lines(insert);
            Assert.Equal(4, lines.Count);
            AssertLine(lines[0], -10, 0, -10, -150);
            AssertLine(lines[2], -30, 0, -30, -150);
            AssertLine(lines[3], -50, 0, -50, -150);
        }

        /// <summary>
        /// A flip about the line x = -100 that holds the base point parameter and the stretch of W, whose end the flip's own line
        /// goes with: the width of a landing whose mirrored copy stands where the flip drew it.
        /// </summary>
        internal static DxfDatabase OwnLine(out string name)
        {
            name = "DYLANDING";
            DxfBlockTableRecord block = Block(out DxfDatabase db, name);
            DxfLine landing = Line(block, -100, 0, 0, 0);
            DxfLine edge = Line(block, -100, 0, -100, 50);
            block.AddBasePointParameter(P(0, 0));
            DxfBlockLinearParameter w = Linear(block, "W", 0, -10, -100, -10);
            block.AddStretchAction(w, new GeoPoint2(-110, -15), new GeoPoint2(-90, 60), new[] { landing, edge });
            DxfBlockFlipParameter line = block.AddFlipParameter("Flip", null, P(-100, 0), P(-100, 40));
            block.AddFlipAction(line, new[] { landing, edge });
            DxfItem stretch = Node(block, "BLOCKSTRETCHACTION");
            Holds(stretch, Node(block, "BLOCKFLIPPARAMETER"), 0, 1);
            DxfItem flip = Node(block, "BLOCKFLIPACTION");
            Carries(flip, stretch);
            Carries(flip, Nodes(block, "BLOCKLINEARPARAMETER")[0]);
            Carries(flip, Node(block, "BLOCKBASEPOINTPARAMETER"));
            Ties(block, flip, Node(block, "BLOCKBASEPOINTPARAMETER"));
            return db;
        }

        [Fact]
        public void AFlipThatHoldsTheBasePoint_HoldsTheStretchOfItsOwnLine()
        {
            DxfDatabase db = OwnLine(out string name);
            DxfBlockReference insert = Placed(db, name);

            SetValue(insert, "W", 150.0);
            SetValue(insert, "Flip", (short)1);

            Assert.True(insert.Position.IsEqualTo(P(-300, 0), Exact), "position " + insert.Position);
            AssertLine(Lines(insert)[0], 150, 0, 0, 0);
        }

        /// <summary>Sets a value the library does not work out: refused by name, nothing written.</summary>
        private static string Refuses(DxfBlockReference insert, string name, object value)
        {
            DxfDatabase db = insert.Item.File.Database;
            string before = db.ToText();
            string message = Assert.Throws<NotSupportedException>(() => SetValue(insert, name, value)).Message;
            Assert.Equal(before, db.ToText());
            Assert.Contains(insert.DynamicBlockTableRecord.Name, message);
            return message;
        }

        /// <summary>
        /// An arrow from (0, 0) to (50, 0) a polar stretch turns and the move of H, its line down from (0, -50), takes: AutoCAD
        /// 2021 turned what H had moved where H was set first, and moved what was turned where it was set last.
        /// </summary>
        private static DxfDatabase TurnedAndMoved(out string name, bool hidden)
        {
            name = "DYTURN";
            DxfBlockTableRecord block = Block(out DxfDatabase db, name);
            DxfLine arrow = Line(block, 0, 0, 50, 0);
            DxfLine rail = Line(block, 0, 300, 5, 300);
            DxfBlockLinearParameter h = Linear(block, "H", 0, -50, 0, -100);
            DxfBlockPolarParameter polar = block.AddPolarParameter(
                "R",
                null,
                "Angle",
                null,
                P(0, 0),
                P(50, 0),
                -10,
                null,
                null
            );
            block.AddPolarStretchAction(
                polar,
                new GeoPoint2(45, -5),
                new GeoPoint2(55, 5),
                new[] { arrow },
                new DxfEntity[0]
            );
            block.AddMoveAction(h, new[] { rail });

            // Past the writer, which puts no second action on what a polar stretch turns.
            Selects(Node(block, "BLOCKMOVEACTION"), arrow.Handle);

            if (hidden)
            {
                block.AddVisibilityParameter(
                    "View",
                    null,
                    P(0, 50),
                    new[]
                    {
                        new DxfBlockVisibilityState("Without", new DxfEntity[] { rail }),
                        new DxfBlockVisibilityState("With", new DxfEntity[] { rail, arrow }),
                    }
                );
            }

            return db;
        }

        [Fact]
        public void AMoveOfWhatAPolarStretchLengthens_IsWorkedOut_AndRefusedOnceItIsTurnedToo()
        {
            DxfDatabase db = TurnedAndMoved(out string name, false);
            DxfBlockReference insert = Placed(db, name);

            SetValue(insert, "H", 80.0);
            SetValue(insert, "R", 80.0);
            AssertLine(Lines(insert)[0], 0, -30, 80, -30);

            Assert.Contains("Angle", Refuses(insert, "Angle", 0.6));

            // With H at the block's own the arrow turns, and then takes no move.
            SetValue(insert, "H", 50.0);
            SetValue(insert, "Angle", Math.PI / 2);
            AssertLine(Lines(insert)[0], 0, 0, 0, 80);
            Refuses(insert, "H", 80.0);
        }

        [Fact]
        public void WhatIsTurnedAndMovedInAHiddenState_IsRefusedOnlyOnceItIsShown()
        {
            DxfDatabase db = TurnedAndMoved(out string name, true);
            DxfBlockReference insert = Placed(db, name);

            SetValue(insert, "H", 80.0);
            SetValue(insert, "Angle", 0.6);

            AssertLine(Lines(insert)[1], 0, 270, 5, 270);
            Refuses(insert, "View", "With");
        }

        /// <summary>
        /// <see cref="MovedBase"/> with a flip about x = 50 of both its lines that holds W and its stretches, or the base point,
        /// or both.
        /// </summary>
        private static DxfDatabase FlippedBase(out string name, bool width, bool point)
        {
            DxfDatabase db = MovedBase(out name);
            DxfBlockTableRecord block = db.BlockTable[name];
            List<DxfLine> lines = block.OfType<DxfLine>().ToList();
            DxfLine free = Line(block, 20, 60, 100, 70);
            block.AddFlipAction(block.AddFlipParameter("Flip", null, P(50, 0), P(50, 40)), new[] { free });
            DxfItem flip = Node(block, "BLOCKFLIPACTION");

            if (width)
            {
                lines.ForEach(l => Selects(flip, l.Handle));
                Carries(flip, Node(block, "BLOCKLINEARPARAMETER"));
                Nodes(block, "BLOCKSTRETCHACTION").ForEach(s => Carries(flip, s));
            }

            if (point)
            {
                Carries(flip, Node(block, "BLOCKBASEPOINTPARAMETER"));
                Ties(block, flip, Node(block, "BLOCKBASEPOINTPARAMETER"));
            }

            return db;
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void AFlipOfTheWidthOrOfTheBasePointAlone_IsNotSetBesideAStretchOfThePoint(bool width, bool point)
        {
            // AutoCAD 2021 moved the INSERT of Flip and then W 160 to (-30, 0) for the one and to (130, 0) for the other, and drew
            // the block otherwise with W set first: it goes by the sets before, which the values do not tell.
            DxfDatabase db = FlippedBase(out string name, width, point);
            DxfBlockReference insert = Placed(db, name);

            SetValue(insert, "Flip", (short)1);
            Assert.True(insert.Position.IsEqualTo(P(point ? 100 : 0, 0), Exact), "position " + insert.Position);
            Refuses(insert, "W", 160.0);

            SetValue(insert, "Flip", (short)0);
            SetValue(insert, "W", 160.0);
            Refuses(insert, "Flip", (short)1);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlipOfTheWidthAndTheBasePointBoth_OrOfNeither_IsSetBesideAStretchOfThePoint(bool both)
        {
            DxfDatabase db = FlippedBase(out string name, both, both);
            DxfBlockReference insert = Placed(db, name);

            SetValue(insert, "Flip", (short)1);
            SetValue(insert, "W", 160.0);

            Assert.True(insert.Position.IsEqualTo(P(both ? 70 : 30, 0), Exact), "position " + insert.Position);
        }

        [Fact]
        public void AWipeoutAStretchCloses_IsDrawnAsALine_AndOpensAgain()
        {
            // W 60 lays the right corners (100, 140) and (100, 160) on the left ones, as AutoCAD 2021 drew it too.
            DxfDatabase db = Stretched(out string name);
            DxfBlockReference insert = Placed(db, name);

            SetValue(insert, "W", 60.0);

            GeoAabb3 closed = insert.BlockTableRecord.OfType<DxfWipeout>().Single().GeometricExtents;
            Assert.Equal(60.0, closed.Min.X, 9);
            Assert.Equal(60.0, closed.Max.X, 9);
            Assert.Equal(140.0, closed.Min.Y, 9);
            Assert.Equal(160.0, closed.Max.Y, 9);

            SetValue(insert, "W", 130.0);

            Assert.Equal(130.0, insert.BlockTableRecord.OfType<DxfWipeout>().Single().GeometricExtents.Max.X, 9);
        }

        [Fact]
        public void AWipeoutTwoStretchesCloseToThePointOfTheOrigin_IsWrittenThere_AndOpensAgain()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "DYPOINT");
            var mask = new DxfWipeout();
            mask.SetFrom(new[] { Q(0, 0), Q(40, 0), Q(40, 40), Q(0, 40), Q(0, 0) }, new GeoVector3(0, 0, 1));
            Add(block, mask);
            block.AddStretchAction(Linear(block, "W", 0, 0, 100, 0), Q(30, -10), Q(110, 50), new DxfEntity[] { mask });
            block.AddStretchAction(Linear(block, "H", 0, 0, 0, 100), Q(-10, 30), Q(50, 110), new DxfEntity[] { mask });
            DxfBlockReference insert = Placed(db, "DYPOINT");

            SetValue(insert, "W", 60.0);
            SetValue(insert, "H", 60.0);

            GeoAabb3 closed = insert.BlockTableRecord.OfType<DxfWipeout>().Single().GeometricExtents;
            Assert.True(closed.Min.IsEqualTo(P(0, 0), Exact), "from " + closed.Min);
            Assert.True(closed.Max.IsEqualTo(P(0, 0), Exact), "to " + closed.Max);

            SetValue(insert, "W", 130.0);
            SetValue(insert, "H", 100.0);

            closed = insert.BlockTableRecord.OfType<DxfWipeout>().Single().GeometricExtents;
            Assert.True(closed.Max.IsEqualTo(P(70, 40), Exact), "to " + closed.Max);
        }

        /// <summary>
        /// A rectangle from (20, 20) to (100, 50) its associative HATCH follows, the seed point at (61, 35): W 100 stretches the
        /// rectangle's right side and lists the HATCH, no point of it named, as AutoCAD's Block Editor writes one whose
        /// boundary alone is in the frame; V 50 moves the HATCH, with or without the rectangle.
        /// </summary>
        private static DxfDatabase Listed(out string name, bool together)
        {
            name = "DYLISTED";
            DxfBlockTableRecord block = Block(out DxfDatabase db, name);
            DxfPolyline sides = Add(block, Square(20, 20, 100, 50));
            var fill = new DxfHatch();
            Add(block, fill);
            fill.SetHatchPattern(DxfHatchPatternType.PreDefined, "ANSI31");
            fill.AppendLoop(DxfHatchLoopTypes.External, new[] { Q(20, 20), Q(100, 20), Q(100, 50), Q(20, 50) }, null);
            fill.AppendSeedPoint(Q(61, 35));
            fill.SetAssociatedObjects(new[] { new List<DxfEntity> { sides } });
            DxfBlockLinearParameter w = Linear(block, "W", 0, 0, 100, 0);
            block.AddStretchAction(w, Q(85, -10), Q(115, 400), new DxfEntity[] { sides });
            Selects(Node(block, "BLOCKSTRETCHACTION"), fill.Handle);
            block.AddMoveAction(
                Linear(block, "V", 0, 0, 0, 50),
                together ? new DxfEntity[] { sides, fill } : new DxfEntity[] { fill }
            );
            return db;
        }

        [Fact]
        public void AHatchAStretchListsButHoldsNoPointOf_HasItsPatternMovedWithTheEdge()
        {
            DxfDatabase db = Listed(out string name, true);
            DxfBlockReference insert = Placed(db, name);

            SetValue(insert, "W", 130.0);
            SetValue(insert, "V", 80.0);

            DxfHatch fill = insert.BlockTableRecord.OfType<DxfHatch>().Single();
            Assert.True(fill.GetSeedPointAt(0).IsEqualTo(Q(91, 65), Exact), "seed " + fill.GetSeedPointAt(0));
            Assert.True(fill.GeometricExtents.Min.IsEqualTo(P(20, 50), Exact), "from " + fill.GeometricExtents.Min);
            Assert.True(fill.GeometricExtents.Max.IsEqualTo(P(130, 80), Exact), "to " + fill.GeometricExtents.Max);
        }

        [Fact]
        public void WhatAStretchListsButHoldsNoPointOf_MovesWhole_ButNotAnAttributeDefinitionThatIsNotLocked()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "DYWHOLE");
            DxfLine edge = Line(block, 100, 0, 100, 50);
            DxfLine line = Line(block, 20, 20, 60, 30);
            DxfHatch free = Add(block, new DxfHatch());
            free.SetHatchPattern(DxfHatchPatternType.PreDefined, "ANSI31");
            free.AppendLoop(DxfHatchLoopTypes.External, new[] { Q(20, 20), Q(40, 20), Q(40, 40), Q(20, 40) }, null);
            DxfAttributeDefinition loose = Add(block, new DxfAttributeDefinition(P(20, 60), "A", "LOOSE", "", null));
            var held = new DxfAttributeDefinition(P(20, 70), "A", "HELD", "", null) { LockPositionInBlock = true };
            Add(block, held);
            block.AddStretchAction(Linear(block, "W", 0, 0, 100, 0), Q(85, -10), Q(115, 400), new DxfEntity[] { edge });

            foreach (DxfEntity entity in new DxfEntity[] { line, free, loose, held })
            {
                Selects(Node(block, "BLOCKSTRETCHACTION"), entity.Handle);
            }

            DxfBlockReference insert = Placed(db, "DYWHOLE");
            SetValue(insert, "W", 130.0);

            DxfBlockTableRecord made = insert.BlockTableRecord;
            Assert.Contains(made.OfType<DxfLine>(), l =>
                l.StartPoint.IsEqualTo(P(50, 20), Exact) && l.EndPoint.IsEqualTo(P(90, 30), Exact)
            );
            Assert.Equal(50.0, made.OfType<DxfHatch>().Single().GeometricExtents.Min.X, 9);
            Assert.Equal(20.0, made.OfType<DxfAttributeDefinition>().Single(a => a.Tag == "LOOSE").Position.X, 9);
            Assert.Equal(50.0, made.OfType<DxfAttributeDefinition>().Single(a => a.Tag == "HELD").Position.X, 9);
        }

        [Fact]
        public void AHatchMovedWithoutWhatItFollows_IsNotWorkedOutBesideAStretchOfIt()
        {
            // AutoCAD 2021 left it 30 above the rectangle where V was set last, and on it where W was.
            DxfDatabase db = Listed(out string name, false);
            DxfBlockReference insert = Placed(db, name);

            SetValue(insert, "W", 130.0);

            Assert.Contains("HATCH", Refuses(insert, "V", 80.0));

            SetValue(insert, "W", 100.0);
            SetValue(insert, "V", 80.0);

            DxfHatch fill = insert.BlockTableRecord.OfType<DxfHatch>().Single();
            Assert.Equal(20.0, fill.GeometricExtents.Min.Y, 9);
            Assert.True(fill.GetSeedPointAt(0).IsEqualTo(Q(61, 65), Exact), "seed " + fill.GetSeedPointAt(0));
        }

        /// <summary>A leader from (60, 60) to a note at (102, 92), the leader, the note or both in the stretch or the move of W 100.</summary>
        private static DxfDatabase Noted(out string name, bool stretch, bool leader, bool note)
        {
            name = "DYNOTE";
            DxfBlockTableRecord block = Block(out DxfDatabase db, name);
            DxfLine side = Line(block, 100, 0, 100, 50);
            var arrow = new DxfLeader();
            arrow.AppendVertex(P(60, 60));
            arrow.AppendVertex(P(80, 90));
            arrow.AppendVertex(P(101.91, 92));
            Add(block, arrow);
            var words = new DxfMText
            {
                Contents = "NOTE",
                TextHeight = 5,
                Location = P(102, 92),
            };
            Add(block, words);
            arrow.Annotation = words;
            var held = new List<DxfEntity> { side };

            if (leader)
            {
                held.Add(arrow);
            }

            if (note)
            {
                held.Add(words);
            }

            DxfBlockLinearParameter w = Linear(block, "W", 0, 0, 100, 0);

            if (stretch)
            {
                block.AddStretchAction(w, new GeoPoint2(85, -5), new GeoPoint2(115, 100), held);
            }
            else
            {
                block.AddMoveAction(w, held);
            }

            return db;
        }

        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, false, true)]
        [InlineData(false, true, false)]
        [InlineData(false, false, true)]
        public void ANoteOfALeaderMovedWithoutIt_OrStretchedWithIt_IsNotWorkedOut(bool stretch, bool leader, bool note)
        {
            // AutoCAD 2021 lays the end of a leader by its note anew: at x 161.91 with W 130 where the stretch held both, at
            // 131.91 where the note alone went, and back at 101.91 where the leader alone was moved.
            DxfDatabase db = Noted(out string name, stretch, leader, note);

            Assert.Contains("leader", Refuses(Placed(db, name), "W", 130.0));
        }

        [Fact]
        public void ALeaderAloneInAStretch_AndOneMovedWithItsNote_AreWorkedOut()
        {
            DxfDatabase db = Noted(out string name, true, true, false);
            DxfBlockReference insert = Placed(db, name);
            SetValue(insert, "W", 130.0);
            DxfLeader leader = insert.BlockTableRecord.OfType<DxfLeader>().Single();
            Assert.True(leader.VertexAt(1).IsEqualTo(P(80, 90), Exact), "leader " + leader.VertexAt(1));
            Assert.True(leader.VertexAt(2).IsEqualTo(P(131.91, 92), Exact), "leader " + leader.VertexAt(2));

            db = Noted(out name, false, true, true);
            insert = Placed(db, name);
            SetValue(insert, "W", 130.0);
            leader = insert.BlockTableRecord.OfType<DxfLeader>().Single();
            Assert.True(leader.VertexAt(0).IsEqualTo(P(90, 60), Exact), "leader " + leader.VertexAt(0));
            Assert.True(leader.VertexAt(2).IsEqualTo(P(131.91, 92), Exact), "leader " + leader.VertexAt(2));
            Assert.Equal(132.0, insert.BlockTableRecord.OfType<DxfMText>().Single().Location.X, 9);
        }
    }
}
