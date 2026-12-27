using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// More of what the dynamic blocks AutoCAD ships need (check df4b): a stretch that holds points of other parameters, a
    /// move that carries the base point parameter, a linear parameter measured from its middle, and a parameter with no
    /// action, which is read only. The library writes none of the first three, so each block is built by it and its nodes
    /// edited, and AutoCAD 2021 set the same block to the values asserted.
    /// </summary>
    public partial class DxfDynamicBlockDf4bTests
    {
        private static readonly Tolerance Exact = new Tolerance(1E-9, 1E-9);

        /// <summary>For the values AutoCAD printed, of nine decimals.</summary>
        private static readonly Tolerance Printed = new Tolerance(1E-6, 1E-6);

        private static T Add<T>(DxfBlockTableRecord block, T entity)
            where T : DxfEntity
        {
            block.AppendEntity(entity);
            return entity;
        }

        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        private static DxfBlockTableRecord Block(out DxfDatabase db, string name)
        {
            db = new DxfDatabase("AC1027");
            var block = new DxfBlockTableRecord { Name = name, Origin = P(0, 0) };
            db.BlockTable.Add(block);
            return block;
        }

        /// <summary>The last object of a type among the nodes of the block's graph.</summary>
        private static DxfItem Node(DxfBlockTableRecord block, string type)
        {
            DxfDBObject graph = block.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK");
            return graph
                .Item.Groups.Where(g => g.TypeCode == 360)
                .Select(g => graph.Item.File.ObjectItem(g.Value))
                .Last(n => n.Type == type);
        }

        private static void Edit(DxfItem node, Action<List<KeyValuePair<int, string>>> edit)
        {
            DxfFile file = node.File;
            var groups = file.TailOf(node, 0).Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value)).ToList();
            edit(groups);
            file.ReplaceTail(node, 0, groups);
        }

        private static void Set(List<KeyValuePair<int, string>> groups, int code, string value) =>
            groups[groups.FindIndex(g => g.Key == code)] = new KeyValuePair<int, string>(code, value);

        /// <summary>Adds a handle to the objects an action works on (71 and its 330s).</summary>
        private static void Selects(DxfItem action, string handle) => Edit(action, groups =>
            {
                int at = groups.FindIndex(g => g.Key == 71);
                int count = int.Parse(groups[at].Value.Trim(), CultureInfo.InvariantCulture);
                groups[at] = new KeyValuePair<int, string>(71, (count + 1).ToString(CultureInfo.InvariantCulture));
                groups.Insert(at + 1, new KeyValuePair<int, string>(330, handle));
            });

        /// <summary>Has an action carry a node (70 and its 91s), its object selected with the rest.</summary>
        private static void Carries(DxfItem action, DxfItem node)
        {
            Selects(action, node.Handle);
            Edit(action, groups =>
            {
                int at = groups.FindIndex(g => g.Key == 70);
                int count = int.Parse(groups[at].Value.Trim(), CultureInfo.InvariantCulture);
                groups[at] = new KeyValuePair<int, string>(70, (count + 1).ToString(CultureInfo.InvariantCulture));
                groups.Insert(
                    at + 1,
                    new KeyValuePair<int, string>(91, node.Groups.First(g => g.TypeCode == 90).Value.Trim())
                );
            });
        }

        /// <summary>Has an action no longer carry a node (70 and its 91s), nor select it.</summary>
        private static void LetsGo(DxfItem action, DxfItem node) => Edit(action, groups =>
            {
                string id = node.Groups.First(g => g.TypeCode == 90).Value.Trim();
                groups.RemoveAt(groups.FindIndex(g => g.Key == 91 && g.Value.Trim() == id));
                Lower(groups, 70);
                groups.RemoveAt(groups.FindIndex(g => g.Key == 330 && g.Value == node.Handle));
                Lower(groups, 71);
            });

        private static void Lower(List<KeyValuePair<int, string>> groups, int code)
        {
            int count = int.Parse(groups.Find(g => g.Key == code).Value.Trim(), CultureInfo.InvariantCulture);
            Set(groups, code, (count - 1).ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Ties a node to another by an edge of the block's graph, after its other edges: a node is its index (91), its flags,
        /// its id, its object and its first and last edges in and out (92); an edge its index (92), its flags, its kind, its two
        /// nodes, the edges before and after it into the one and out of the other, and its pair.
        /// </summary>
        private static void Ties(DxfBlockTableRecord block, DxfItem from, DxfItem to) =>
            Edit(block.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK").Item, groups =>
            {
                int start = groups.FindIndex(g => g.Key == 91);
                int nodes = groups.Count(g => g.Key == 360);
                int edges = start + 8 * nodes;
                int added = (groups.Count - edges) / 10;
                int NodeOf(DxfItem node) => (groups.FindIndex(g => g.Key == 360 && g.Value == node.Handle) - start) / 8;
                int a = NodeOf(from);
                int b = NodeOf(to);
                void Put(int at, int value) =>
                    groups[at] = new KeyValuePair<int, string>(
                        groups[at].Key,
                        value.ToString(CultureInfo.InvariantCulture)
                    );

                // The last edge out of the one and into the other, -1 where there is none, now followed by the new one.
                int lastOut = int.Parse(groups[start + 8 * a + 7].Value, CultureInfo.InvariantCulture);
                int lastIn = int.Parse(groups[start + 8 * b + 5].Value, CultureInfo.InvariantCulture);
                Put(lastOut < 0 ? start + 8 * a + 6 : edges + 10 * lastOut + 8, added);
                Put(start + 8 * a + 7, added);
                Put(lastIn < 0 ? start + 8 * b + 4 : edges + 10 * lastIn + 6, added);
                Put(start + 8 * b + 5, added);
                int[] codes = { 92, 93, 94, 91, 91, 92, 92, 92, 92, 92 };
                int[] values = { added, 0, 1, a, b, lastIn, -1, lastOut, -1, -1 };
                groups.AddRange(
                    codes.Select(
                        (code, i) =>
                            new KeyValuePair<int, string>(code, values[i].ToString(CultureInfo.InvariantCulture))
                    )
                );
            });

        private static DxfBlockReference Placed(DxfDatabase db, string name, double x = 0, double y = 0)
        {
            var insert = new DxfBlockReference(P(x, y), db.BlockTable[name]);
            db.ModelSpace.AppendEntity(insert);

            foreach (DxfAttributeDefinition definition in db.BlockTable[name].OfType<DxfAttributeDefinition>())
            {
                var attribute = new DxfAttributeReference();
                attribute.SetAttributeFromBlock(definition, insert.BlockTransform);
                insert.AttributeCollection.AppendAttribute(attribute);
            }

            DxfDatabase again = DxfDatabase.Parse(db.ToText());
            again.FontSearchPath = db.FontSearchPath;
            return again.ModelSpace.OfType<DxfBlockReference>().Single();
        }

        private static object ValueOf(DxfBlockReference insert, string name) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value;

        private static void SetValue(DxfBlockReference insert, string name, object value) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;

        private static List<DxfLine> Lines(DxfBlockReference insert) =>
            insert.BlockTableRecord.OfType<DxfLine>().ToList();

        private static void AssertLine(DxfLine line, double x1, double y1, double x2, double y2)
        {
            Assert.True(line.StartPoint.IsEqualTo(P(x1, y1), Exact), "start " + line.StartPoint);
            Assert.True(line.EndPoint.IsEqualTo(P(x2, y2), Exact), "end " + line.EndPoint);
        }

        private static List<DxfItem> Nodes(DxfBlockTableRecord block, string type)
        {
            DxfDBObject graph = block.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK");
            return graph
                .Item.Groups.Where(g => g.TypeCode == 360)
                .Select(g => graph.Item.File.ObjectItem(g.Value))
                .Where(n => n.Type == type)
                .ToList();
        }

        /// <summary>Has a stretch hold points of another parameter (75, then its 95, 76 and 94s), carried by its head.</summary>
        private static void Holds(DxfItem stretch, DxfItem node, params int[] points)
        {
            Carries(stretch, node);
            Edit(stretch, groups =>
            {
                int at = groups.FindIndex(g => g.Key == 75);
                int count = int.Parse(groups[at].Value.Trim(), CultureInfo.InvariantCulture);
                groups[at] = new KeyValuePair<int, string>(75, (count + 1).ToString(CultureInfo.InvariantCulture));
                at++;

                while (at < groups.Count && (groups[at].Key == 95 || groups[at].Key == 76 || groups[at].Key == 94))
                {
                    at++;
                }

                var added = new List<KeyValuePair<int, string>>
                {
                    new KeyValuePair<int, string>(95, node.Groups.First(g => g.TypeCode == 90).Value.Trim()),
                    new KeyValuePair<int, string>(76, points.Length.ToString(CultureInfo.InvariantCulture)),
                };
                added.AddRange(
                    points.Select(p => new KeyValuePair<int, string>(94, p.ToString(CultureInfo.InvariantCulture)))
                );
                groups.InsertRange(at, added);
            });
        }

        /// <summary>Has an action take its deltas from its parameter's base point.</summary>
        private static void ByBase(DxfItem action) => Edit(action, groups =>
            {
                Set(groups, 301, "BaseXDelta");
                Set(groups, 302, "BaseYDelta");
            });

        private static void FromTheMiddle(DxfBlockTableRecord block) =>
            Edit(Node(block, "BLOCKLINEARPARAMETER"), groups => Set(groups, 177, "1"));

        private static void AssertCircle(DxfCircle circle, double x, double y, double radius)
        {
            Assert.True(circle.Center.IsEqualTo(P(x, y), Exact), "centre " + circle.Center);
            Assert.Equal(radius, circle.Radius, 9);
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference insert, string name) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name);

        [Fact]
        public void AStretchHoldingThePointsOfTiedLinears_SetsThemAll_AsAutoCadDid()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "TIE");
            DxfLine top = Add(block, new DxfLine(P(0, 10), P(100, 10)));
            DxfCircle dot = Add(block, new DxfCircle(P(110, 30), GeoVector3.ZAxis, 3));
            DxfBlockLinearParameter a = block.AddLinearParameter("A", null, P(0, 0), P(100, 0), -10, null);
            DxfBlockLinearParameter b = block.AddLinearParameter("B", null, P(0, 0), P(100, 0), -15, null);
            DxfBlockPointParameter point = block.AddPointParameter("Point", null, P(100, 30));
            block.AddStretchAction(a, new GeoPoint2(90, 0), new GeoPoint2(105, 20), new[] { top });
            DxfItem first = Node(block, "BLOCKSTRETCHACTION");
            block.AddStretchAction(b, new GeoPoint2(90, 0), new GeoPoint2(105, 20), new[] { top });
            DxfItem second = Node(block, "BLOCKSTRETCHACTION");
            block.AddMoveAction(point, new DxfEntity[] { dot });
            List<DxfItem> linears = Nodes(block, "BLOCKLINEARPARAMETER");
            DxfItem pushed = Node(block, "BLOCKPOINTPARAMETER");
            Holds(first, linears[1], 1);
            Holds(first, pushed, 0);
            Holds(second, linears[0], 1);
            Holds(second, pushed, 0);
            Edit(pushed, groups => Set(groups, 281, "1"));
            Ties(block, first, pushed);
            Ties(block, second, pushed);
            DxfBlockReference insert = Placed(db, "TIE");

            SetValue(insert, "B", 130.0);

            Assert.Equal(130.0, (double)ValueOf(insert, "A"), 9);
            Assert.Equal(130.0, (double)ValueOf(insert, "B"), 9);
            Assert.Equal(130.0, (double)ValueOf(insert, "Point X"), 9);
            AssertLine(Lines(insert).Single(), 0, 10, 130, 10);
            AssertCircle(insert.BlockTableRecord.OfType<DxfCircle>().Single(), 140, 30, 3);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AMoveCarryingTheBasePointParameter_MovesTheInsert_OrIsRefusedWhereItLeavesSomething(bool all)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "MOVEBASE");
            DxfLine one = Add(block, new DxfLine(P(0, 0), P(10, 0)));
            DxfLine two = Add(block, new DxfLine(P(0, 5), P(10, 5)));
            DxfBlockPointParameter grip = block.AddPointParameter("One", null, P(-2, 0));
            block.AddMoveAction(grip, all ? new DxfEntity[] { one, two } : new DxfEntity[] { one });
            DxfItem move = Node(block, "BLOCKMOVEACTION");
            block.AddBasePointParameter(P(0, 0));
            DxfItem basis = Node(block, "BLOCKBASEPOINTPARAMETER");
            Carries(move, basis);
            Ties(block, move, basis);
            DxfBlockReference insert = Placed(db, "MOVEBASE", 30, 40);

            if (!all)
            {
                var refused = Assert.Throws<NotSupportedException>(() => SetValue(insert, "One X", -5.0));
                Assert.Contains("base point parameter", refused.Message);
                Assert.True(insert.Position.IsEqualTo(P(30, 40), Exact), "position " + insert.Position);
                return;
            }

            SetValue(insert, "One X", -5.0);

            // AutoCAD 2021 moves the INSERT by the change, the value reading as it did and the block drawn as before.
            Assert.True(insert.Position.IsEqualTo(P(27, 40), Exact), "position " + insert.Position);
            Assert.Equal(-2.0, (double)ValueOf(insert, "One X"), 9);
            AssertLine(Lines(insert)[0], 0, 0, 10, 0);
            AssertLine(Lines(insert)[1], 0, 5, 10, 5);
        }

        /// <summary>
        /// A block of two lines from x 0 to 10 whose point One moves its base point, carrying all of it, and whose flip about
        /// x 7.5 mirrors all but <paramref name="left"/> of them, the base point and One with them.
        /// </summary>
        private static DxfDatabase MovedAndFlipped(int left)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "MOVEFLIP");
            var lines = new DxfEntity[]
            {
                Add(block, new DxfLine(P(0, 0), P(10, 0))),
                Add(block, new DxfLine(P(0, 5), P(10, 5))),
            };
            DxfBlockPointParameter grip = block.AddPointParameter("One", null, P(-2, 0));
            block.AddMoveAction(grip, lines);
            DxfItem move = Node(block, "BLOCKMOVEACTION");
            DxfItem point = Node(block, "BLOCKPOINTPARAMETER");
            DxfBlockFlipParameter side = block.AddFlipParameter("Side", null, P(7.5, -5), P(7.5, 10));
            block.AddFlipAction(side, lines);
            DxfItem flip = Node(block, "BLOCKFLIPACTION");
            Carries(move, Node(block, "BLOCKFLIPPARAMETER"));

            // The library's own flip mirrors all the move moves; another writer's may leave a line.
            foreach (DxfEntity line in lines.Skip(2 - left))
            {
                Edit(flip, groups =>
                {
                    groups.RemoveAt(groups.FindIndex(g => g.Key == 330 && g.Value == line.Handle));
                    Lower(groups, 71);
                });
            }

            block.AddBasePointParameter(P(0, 0));
            DxfItem basis = Node(block, "BLOCKBASEPOINTPARAMETER");
            Carries(move, basis);
            Ties(block, move, basis);
            Carries(flip, basis);
            Ties(block, flip, basis);
            return db;
        }

        // Lines 0..100 with a width that stretches the top one's end, and a flip about x 20 that mirrors the top one without
        // holding the stretch: either alone is one result, both depend on their order.
        private static DxfDatabase StretchedAndFlipped()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "CLASH");
            DxfLine top = Add(block, new DxfLine(P(0, 10), P(100, 10)));
            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -10, null);
            block.AddStretchAction(width, new GeoPoint2(90, 0), new GeoPoint2(105, 20), new[] { top });
            DxfBlockFlipParameter side = block.AddFlipParameter("Side", null, P(20, -5), P(20, 20));
            block.AddFlipAction(side, new DxfEntity[] { top });
            DxfItem flip = Node(block, "BLOCKFLIPACTION");
            LetsGo(flip, Node(block, "BLOCKLINEARPARAMETER"));
            LetsGo(flip, Node(block, "BLOCKSTRETCHACTION"));
            return db;
        }

        [Fact]
        public void AClashingBlockDrawnWithMoreThanItsStateShows_IsSetOnlyWithItsState()
        {
            DxfDatabase db = StretchedAndFlipped();
            DxfBlockTableRecord block = db.BlockTable["CLASH"];
            DxfLine dot = Add(block, new DxfLine(P(0, 30), P(10, 30)));
            block.AddVisibilityParameter(
                "Show",
                null,
                P(50, -20),
                new[]
                {
                    new DxfBlockVisibilityState("Bare", new DxfEntity[0]),
                    new DxfBlockVisibilityState("Dotted", new DxfEntity[] { dot }),
                }
            );
            // The definition shows what the first state hides, as one left drawn in another state in the Block Editor.
            dot.Visible = true;
            DxfBlockReference insert = Placed(db, "CLASH");

            Assert.Throws<NotSupportedException>(() => SetValue(insert, "Width", 130.0));
            SetValue(insert, "Show", "Dotted");
            SetValue(insert, "Width", 130.0);
            Assert.Equal(130.0, (double)ValueOf(insert, "Width"), 9);
        }

        [Fact]
        public void AFlipAndAStretchOfOneEntity_AreSetAlone_AndRefusedTogether()
        {
            DxfBlockReference insert = Placed(StretchedAndFlipped(), "CLASH");

            SetValue(insert, "Width", 130.0);
            AssertLine(Lines(insert).Single(), 0, 10, 130, 10);
            SetValue(insert, "Width", 100.0);
            SetValue(insert, "Side", (short)1);
            AssertLine(Lines(insert).Single(), 40, 10, -60, 10);

            string flipped = insert.Item.File.Database.ToText();
            Assert.Throws<NotSupportedException>(() => SetValue(insert, "Width", 130.0));
            Assert.Equal(flipped, insert.Item.File.Database.ToText());

            SetValue(insert, "Side", (short)0);
            SetValue(insert, "Width", 130.0);
            Assert.Throws<NotSupportedException>(() => SetValue(insert, "Side", (short)1));
        }

        [Fact]
        public void AStretchHoldingTheBasePointOfAFlipLineAlone_IsRefusedOnlyWhereItWouldMoveIt()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "TURNED");
            DxfLine top = Add(block, new DxfLine(P(0, 10), P(100, 10)));
            DxfLine dot = Add(block, new DxfLine(P(0, 30), P(10, 30)));
            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -10, null);
            DxfBlockLinearParameter other = block.AddLinearParameter("Other", null, P(0, 30), P(10, 30), 10, null);
            block.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(105, 20), new[] { top });
            DxfItem stretch = Node(block, "BLOCKSTRETCHACTION");
            block.AddStretchAction(other, new GeoPoint2(8, 25), new GeoPoint2(12, 35), new[] { dot });
            DxfBlockFlipParameter side = block.AddFlipParameter("Side", null, P(100, -5), P(100, 20));
            block.AddFlipAction(side, new DxfEntity[] { top });
            Holds(stretch, Node(block, "BLOCKFLIPPARAMETER"), 0);
            DxfBlockReference insert = Placed(db, "TURNED");

            SetValue(insert, "Other", 20.0);
            Assert.Equal(20.0, (double)ValueOf(insert, "Other"), 9);
            Assert.Throws<NotSupportedException>(() => SetValue(insert, "Width", 130.0));
        }

        // AutoCAD 2021 takes no MINSERT as a dynamic block's: of a dynamic block, or of the anonymous block an INSERT set to
        // 130 places, IsDynamicBlock was false, there was no property, DynamicBlockTableRecord was the block placed and
        // ResetBlock changed nothing.
        [Fact]
        public void AMInsert_IsNoDynamicBlocks()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "CELLS");
            DxfLine line = Add(block, new DxfLine(P(0, 10), P(100, 10)));
            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -10, null);
            block.AddStretchAction(width, new GeoPoint2(90, 0), new GeoPoint2(105, 20), new[] { line });
            var insert = new DxfBlockReference(P(0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            SetValue(insert, "Width", 130.0);
            DxfBlockTableRecord copy = insert.BlockTableRecord;

            foreach (DxfBlockTableRecord placed in new[] { block, copy })
            {
                var cells = new DxfMInsertBlock(P(0, 100), placed, 2, 2, 400, 300);
                db.ModelSpace.AppendEntity(cells);

                Assert.False(cells.IsDynamicBlock);
                Assert.Empty(cells.DynamicBlockReferencePropertyCollection);
                Assert.Empty(cells.GetDynamicGrips());
                Assert.Same(placed, cells.DynamicBlockTableRecord);
                Assert.Null(cells.AnonymousBlockTableRecord);
                cells.ResetBlock();
                Assert.Same(placed, cells.BlockTableRecord);
            }

            Assert.Equal(130.0, (double)ValueOf(insert, "Width"), 9);
        }

        // AutoCAD 2021 sets a dynamic property of an INSERT scaled unlike along its axes, though it does not take it as a dynamic
        // block's: a distance by the largest factor, so a width set to 260 at (2, 1, 1), (1, 3, 1) or (-2, 1, 1) draws the line
        // to 130, 86.667 or 130.
        [Theory]
        [InlineData(2, 1, 1)]
        [InlineData(1, 3, 1)]
        [InlineData(-2, 1, 1)]
        public void AnInsertScaledUnlike_TakesADistanceByItsLargestFactor(double x, double y, double z)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "WIDE");
            DxfLine line = Add(block, new DxfLine(P(0, 10), P(100, 10)));
            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -10, null);
            block.AddStretchAction(width, new GeoPoint2(90, 0), new GeoPoint2(105, 20), new[] { line });
            DxfBlockReference insert = Placed(db, "WIDE");
            insert.ScaleFactors = new GeoVector3(x, y, z);
            double most = Math.Max(Math.Abs(x), Math.Abs(y));
            Assert.False(insert.IsDynamicBlock);
            Assert.Equal(100.0 * most, (double)ValueOf(insert, "Width"), 9);

            SetValue(insert, "Width", 260.0);

            Assert.Equal(260.0, (double)ValueOf(insert, "Width"), 9);
            AssertLine(Lines(insert).Single(), 0, 10, 260 / most, 10);
            Assert.Equal(new GeoVector3(x, y, z), insert.ScaleFactors);
        }

        // A real drawing's door, moved by 50 and flipped about x 7.5 in either order, stood at x 65 in AutoCAD 2021,
        // and read its point where its base point is.
        [Theory]
        [InlineData(true, 0)]
        [InlineData(false, 0)]
        [InlineData(true, 1)]
        [InlineData(false, 1)]
        public void AMoveOfAllTheBlockAndAFlip_SetInEitherOrder_PutTheInsertAtTheSamePlace(bool moveFirst, int left)
        {
            DxfBlockReference insert = Placed(MovedAndFlipped(left), "MOVEFLIP", 30, 40);

            if (moveFirst)
            {
                SetValue(insert, "One X", 48.0);
                SetValue(insert, "Side", (short)1);
            }
            else
            {
                // Flipped, the point reads mirrored about its base point: 2, and 52 is 50 further.
                SetValue(insert, "Side", (short)1);
                Assert.Equal(2.0, (double)ValueOf(insert, "One X"), 9);
                SetValue(insert, "One X", 52.0);
            }

            // Moved by 50 and by the 15 the flip takes the base point.
            Assert.True(insert.Position.IsEqualTo(P(95, 40), Exact), "position " + insert.Position);
            Assert.Equal(2.0, (double)ValueOf(insert, "One X"), 9);

            SetValue(insert, "Side", (short)0);
            Assert.True(insert.Position.IsEqualTo(P(80, 40), Exact), "position " + insert.Position);
            AssertLine(Lines(insert)[0], 0, 0, 10, 0);
        }

        [Fact]
        public void AMoveOfTheBasePointAlone_TakesTheInsert_TheBlockDrawnAboutThePoint()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "BASEALONE");
            DxfLine one = Add(block, new DxfLine(P(0, 0), P(10, 0)));
            DxfBlockLinearParameter run = block.AddLinearParameter("Run", null, P(0, 0), P(0, 4), -10, null);
            block.AddMoveAction(run, new DxfEntity[] { one });
            DxfItem move = Node(block, "BLOCKMOVEACTION");
            block.AddBasePointParameter(P(0, 0));
            DxfItem basis = Node(block, "BLOCKBASEPOINTPARAMETER");
            Carries(move, basis);
            Ties(block, move, basis);
            Edit(move, groups =>
            {
                groups.RemoveAt(groups.FindIndex(g => g.Key == 330 && g.Value == one.Handle));
                Lower(groups, 71);
            });
            DxfBlockReference insert = Placed(db, "BASEALONE", 30, 40);

            SetValue(insert, "Run", 7.0);

            // Up 3 with the end of Run.
            Assert.True(insert.Position.IsEqualTo(P(30, 43), Exact), "position " + insert.Position);
            AssertLine(Lines(insert)[0], 0, -3, 10, -3);
            Assert.Equal(7.0, (double)ValueOf(insert, "Run"), 9);
        }

        [Fact]
        public void ALinearMeasuredFromItsMiddle_MovesBothItsEnds_AsAutoCadDid()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "MID");
            DxfLine top = Add(block, new DxfLine(P(0, 10), P(20, 10)));
            DxfLine low = Add(block, new DxfLine(P(0, -10), P(20, -10)));
            DxfCircle dot = Add(block, new DxfCircle(P(30, -10), GeoVector3.ZAxis, 1));
            DxfBlockLinearParameter size = block.AddLinearParameter("Size", null, P(0, 10), P(0, -10), -10, null);
            FromTheMiddle(block);
            block.AddStretchAction(size, new GeoPoint2(-5, -15), new GeoPoint2(25, -5), new[] { low });
            block.AddStretchAction(size, new GeoPoint2(-5, 5), new GeoPoint2(25, 15), new[] { top });
            ByBase(Node(block, "BLOCKSTRETCHACTION"));
            block.AddMoveAction(size, new DxfEntity[] { dot }, 0.5, 0);
            DxfBlockReference insert = Placed(db, "MID");

            SetValue(insert, "Size", 30.0);

            AssertLine(Lines(insert)[0], 0, 15, 20, 15);
            AssertLine(Lines(insert)[1], 0, -15, 20, -15);
            AssertCircle(insert.BlockTableRecord.OfType<DxfCircle>().Single(), 30, -12.5, 1);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AMoveCarryingTheScaleOfAnIndependentBasePoint_TakesThatPointWithIt_AsAutoCadDid(bool moveFirst)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "ROLL");
            DxfCircle upper = Add(block, new DxfCircle(P(0, 5), GeoVector3.ZAxis, 2));
            DxfCircle lower = Add(block, new DxfCircle(P(0, -5), GeoVector3.ZAxis, 2));

            // The writer takes no scale and move of one entity, so each move is added on a line of its own and then given
            // the circle.
            DxfLine first = Add(block, new DxfLine(P(20, 5), P(22, 5)));
            DxfLine second = Add(block, new DxfLine(P(20, -5), P(22, -5)));
            DxfBlockLinearParameter size = block.AddLinearParameter("Size", null, P(0, 5), P(0, -5), -10, null);
            FromTheMiddle(block);

            void Moves()
            {
                block.AddMoveAction(size, new DxfEntity[] { first }, 1, 0);
                ByBase(Node(block, "BLOCKMOVEACTION"));
                block.AddMoveAction(size, new DxfEntity[] { second }, 1, 0);
            }

            void Scales()
            {
                foreach (DxfCircle circle in new[] { upper, lower })
                {
                    block.AddScaleAction(size, new DxfEntity[] { circle });
                    Edit(Node(block, "BLOCKSCALEACTION"), groups =>
                    {
                        string y = circle.Center.Y > 0 ? "5" : "-5";
                        Set(groups, 280, "0");
                        Set(groups, 1021, y);
                        Set(groups, 1022, "0");
                        Set(groups, 1011, "0");
                        Set(groups, 1012, "0");
                    });
                }
            }

            if (moveFirst)
            {
                Moves();
                Scales();
            }
            else
            {
                Scales();
                Moves();
            }

            List<DxfItem> moves = Nodes(block, "BLOCKMOVEACTION");
            List<DxfItem> scales = Nodes(block, "BLOCKSCALEACTION");
            Selects(moves[0], upper.Handle);
            Selects(moves[1], lower.Handle);

            for (int i = 0; i < 2; i++)
            {
                Carries(moves[i], scales[i]);
                Ties(block, moves[i], scales[i]);
            }

            DxfBlockReference insert = Placed(db, "ROLL");

            SetValue(insert, "Size", 20.0);

            List<DxfCircle> circles = insert.BlockTableRecord.OfType<DxfCircle>().ToList();
            AssertCircle(circles[0], 0, 10, 4);
            AssertCircle(circles[1], 0, -10, 4);
        }

        [Fact]
        public void AStretchHoldingAPointParameterAndTheBasePoint_WithThePointsMoveCarryingAll_AsAutoCadDid()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "ROAD");
            DxfLine top = Add(block, new DxfLine(P(0, 5), P(10, 5)));
            DxfLine low = Add(block, new DxfLine(P(0, -5), P(10, -5)));
            DxfDBPoint mark = Add(block, new DxfDBPoint(P(10, 0)));

            // The writer stretches no POINT, so a circle stands for it and the stretch is then given the point.
            DxfCircle stand = Add(block, new DxfCircle(P(10, 0), GeoVector3.ZAxis, 0.5));
            DxfBlockLinearParameter length = block.AddLinearParameter("Len", null, P(0, 0), P(10, 0), -10, null);
            DxfBlockPointParameter corner = block.AddPointParameter("P", null, P(10, 5));
            block.AddBasePointParameter(P(0, 0));
            DxfItem basis = Node(block, "BLOCKBASEPOINTPARAMETER");
            DxfItem point = Node(block, "BLOCKPOINTPARAMETER");
            DxfItem linear = Node(block, "BLOCKLINEARPARAMETER");
            block.AddStretchAction(
                length,
                new GeoPoint2(8, -8),
                new GeoPoint2(12, 8),
                new DxfEntity[] { top, low, stand }
            );
            DxfItem end = Node(block, "BLOCKSTRETCHACTION");
            Edit(end, groups =>
            {
                for (int i = 0; i < groups.Count; i++)
                {
                    if ((groups[i].Key == 330 || groups[i].Key == 331) && groups[i].Value == stand.Handle)
                    {
                        groups[i] = new KeyValuePair<int, string>(groups[i].Key, mark.Handle);
                    }
                }
            });
            Holds(end, point, 0);
            block.AddStretchAction(length, new GeoPoint2(-2, -8), new GeoPoint2(2, 8), new DxfEntity[] { top, low });
            DxfItem start = Node(block, "BLOCKSTRETCHACTION");
            ByBase(start);
            Holds(start, basis, 0);
            Ties(block, start, basis);
            block.AddMoveAction(corner, new DxfEntity[] { top, low, mark, stand });
            DxfItem move = Node(block, "BLOCKMOVEACTION");
            Carries(move, linear);
            Carries(move, basis);
            Ties(block, move, basis);
            DxfBlockReference insert = Placed(db, "ROAD", 40, 100);

            SetValue(insert, "Len", 15.0);

            // The point goes with the stretch and its move is left alone, as AutoCAD 2021 left the INSERT where it was.
            Assert.True(insert.Position.IsEqualTo(P(40, 100), Exact), "position " + insert.Position);
            Assert.Equal(15.0, (double)ValueOf(insert, "P X"), 9);
            AssertLine(Lines(insert)[0], 0, 5, 15, 5);
            Assert.True(insert.BlockTableRecord.OfType<DxfDBPoint>().Single().Position.IsEqualTo(P(15, 0), Exact));

            SetValue(insert, "P X", 19.0);

            Assert.True(insert.Position.IsEqualTo(P(44, 100), Exact), "position " + insert.Position);
            Assert.Equal(15.0, (double)ValueOf(insert, "P X"), 9);
            AssertLine(Lines(insert)[0], 0, 5, 15, 5);
            AssertLine(Lines(insert)[1], 0, -5, 15, -5);
        }

        /// <summary>
        /// AutoCAD 2021 reads the properties of a parameter no action follows as read only (its Properties palette and
        /// setpropertyvalue refuse them) and its .NET setter sets them, the block drawn as it was.
        /// </summary>
        [Fact]
        public void AParameterWithNoAction_ReadsReadOnly_AndIsSetAllTheSame_AsInAutoCad()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "NOACT");
            Add(block, new DxfLine(P(0, 0), P(10, 0)));
            block.AddLinearParameter("Free", null, P(0, 0), P(10, 0), -5, null);
            block.AddPointParameter("Pt", null, P(10, 5));
            block.AddFlipParameter("Flip", null, P(0, 5), P(10, 5));
            DxfBlockReference insert = Placed(db, "NOACT");

            Assert.True(Property(insert, "Free").ReadOnly);
            Assert.True(Property(insert, "Pt X").ReadOnly);
            Assert.True(Property(insert, "Flip").ReadOnly);

            SetValue(insert, "Free", 20.0);
            SetValue(insert, "Pt X", 33.0);
            SetValue(insert, "Flip", (short)1);

            Assert.Equal(20.0, (double)ValueOf(insert, "Free"), 9);
            Assert.Equal(33.0, (double)ValueOf(insert, "Pt X"), 9);
            Assert.Equal((short)1, ValueOf(insert, "Flip"));
            Assert.True(Property(insert, "Free").ReadOnly);
            AssertLine(Lines(insert).Single(), 0, 0, 10, 0);
        }

        /// <summary>A rotate names a parameter it carries by an edge from it too, as AutoCAD's samples hold: it follows it no more for that.</summary>
        [Fact]
        public void AParameterARotateOnlyCarries_ReadsReadOnly_AsInAutoCad()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "ROTATED");
            DxfLine line = Add(block, new DxfLine(P(0, 0), P(100, 0)));
            block.AddRotateAction(block.AddRotationParameter("Turn", null, P(0, 0), 50, 0), new[] { line });
            block.AddLinearParameter("Q", null, P(0, 0), P(100, 0), -10, null);
            DxfItem rotate = Node(block, "BLOCKROTATEACTION");
            DxfItem carried = Node(block, "BLOCKLINEARPARAMETER");
            Carries(rotate, carried);
            Ties(block, rotate, carried);
            Ties(block, carried, rotate);
            DxfBlockReference insert = Placed(db, "ROTATED");

            Assert.True(Property(insert, "Q").ReadOnly);
            Assert.False(Property(insert, "Turn").ReadOnly);
        }

        /// <summary>
        /// A stretch pushes a point parameter, whose move pushes the next: the whole chain goes with it wherever the actions
        /// stand in the block's graph, as AutoCAD 2021 moved both circles by 30.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AChainOfPushedPoints_GoesWithTheStretch_InAnyOrderOfTheGraph(bool reversed)
        {
            DxfBlockTableRecord block = Chained(out DxfDatabase db, reversed, false);
            DxfBlockReference insert = Placed(db, block.Name);

            SetValue(insert, "A", 130.0);

            Assert.Equal(130.0, (double)ValueOf(insert, "Pt X"), 9);
            Assert.Equal(130.0, (double)ValueOf(insert, "Pu X"), 9);
            List<DxfCircle> circles = insert.BlockTableRecord.OfType<DxfCircle>().ToList();
            AssertCircle(circles[0], 140, 30, 3);
            AssertCircle(circles[1], 140, 60, 4);

            SetValue(insert, "Pt X", 120.0);
            SetValue(insert, "A", 100.0);

            Assert.Equal(90.0, (double)ValueOf(insert, "Pt X"), 9);
            Assert.Equal(90.0, (double)ValueOf(insert, "Pu X"), 9);
        }

        /// <summary>Two points that push each other have no first: AutoCAD 2021 moves each once, which the library does not work out.</summary>
        [Fact]
        public void PointsThatPushEachOther_AreRefused()
        {
            DxfBlockTableRecord block = Chained(out DxfDatabase db, false, true);
            DxfBlockReference insert = Placed(db, block.Name);

            var refused = Assert.Throws<NotSupportedException>(() => SetValue(insert, "Pt X", 120.0));

            Assert.Contains("push each other", refused.Message);
            Assert.Equal(100.0, (double)ValueOf(insert, "Pt X"), 9);
        }

        private static DxfBlockTableRecord Chained(out DxfDatabase db, bool reversed, bool round)
        {
            DxfBlockTableRecord block = Block(out db, "CHAIN");
            DxfLine top = Add(block, new DxfLine(P(0, 10), P(100, 10)));
            DxfCircle dot = Add(block, new DxfCircle(P(110, 30), GeoVector3.ZAxis, 3));
            DxfCircle next = Add(block, new DxfCircle(P(110, 60), GeoVector3.ZAxis, 4));
            DxfBlockLinearParameter a = block.AddLinearParameter("A", null, P(0, 0), P(100, 0), -10, null);
            DxfBlockPointParameter pt = block.AddPointParameter("Pt", null, P(100, 30));
            DxfBlockPointParameter pu = block.AddPointParameter("Pu", null, P(100, 60));
            var acts = new List<Action>
            {
                () => block.AddStretchAction(a, new GeoPoint2(90, -5), new GeoPoint2(105, 20), new[] { top }),
                () => block.AddMoveAction(pt, new DxfEntity[] { dot }),
                () => block.AddMoveAction(pu, new DxfEntity[] { next }),
            };

            if (reversed)
            {
                acts.Reverse();
            }

            acts.ForEach(act => act());
            DxfItem stretch = Node(block, "BLOCKSTRETCHACTION");
            List<DxfItem> points = Nodes(block, "BLOCKPOINTPARAMETER");
            List<DxfItem> moves = Nodes(block, "BLOCKMOVEACTION");
            points.ForEach(point => Edit(point, groups => Set(groups, 281, "1")));
            Holds(stretch, points[0], 0);
            Ties(block, stretch, points[0]);
            DxfItem first = moves[reversed ? 1 : 0];
            Carries(first, points[1]);
            Ties(block, first, points[1]);

            if (round)
            {
                Carries(moves[1], points[0]);
                Ties(block, moves[1], points[0]);
            }

            return block;
        }

        /// <summary>
        /// A third stretch that holds the ends of two tied parameters is none of the tie: AutoCAD 2021 read them 130 with it set
        /// to 130, their own stretches left alone, and then drew them out of what the values hold.
        /// </summary>
        [Fact]
        public void AStretchOutsideATieThatHoldsItsEnds_IsRefused()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "OUTSIDE");
            DxfLine top = Add(block, new DxfLine(P(0, 10), P(100, 10)));
            DxfLine over = Add(block, new DxfLine(P(0, 12), P(100, 12)));

            foreach (string name in new[] { "A", "B", "C" })
            {
                bool outside = name == "C";
                block.AddStretchAction(
                    block.AddLinearParameter(name, null, P(0, 0), P(100, 0), -10, null),
                    new GeoPoint2(90, outside ? 11 : -5),
                    new GeoPoint2(105, outside ? 20 : 11),
                    new[] { outside ? over : top }
                );
            }

            List<DxfItem> linears = Nodes(block, "BLOCKLINEARPARAMETER");
            List<DxfItem> stretches = Nodes(block, "BLOCKSTRETCHACTION");
            Holds(stretches[0], linears[1], 1);
            Holds(stretches[1], linears[0], 1);
            Holds(stretches[2], linears[0], 1);
            Holds(stretches[2], linears[1], 1);
            DxfBlockReference insert = Placed(db, "OUTSIDE");

            var refused = Assert.Throws<NotSupportedException>(() => SetValue(insert, "C", 130.0));

            Assert.Contains("holds a parameter point", refused.Message);
            Assert.Equal(100.0, (double)ValueOf(insert, "C"), 9);
        }

        /// <summary>
        /// What a move of the whole block does not settle by the values alone is refused: AutoCAD 2021 read Len 15 with its base
        /// point left at -5, moved the line of a second move again from its last place, and left an attribute definition not
        /// locked in the block where it was in the drawing.
        /// </summary>
        [Theory]
        [InlineData("a linear parameter")]
        [InlineData("a second action")]
        [InlineData("an unlocked attribute")]
        public void AMoveOfTheWholeBlock_IsRefusedWhereAutoCadGoesByWhatWasSetBefore(string with)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "WHOLE");
            DxfLine one = Add(block, new DxfLine(P(0, 0), P(10, 0)));
            DxfLine two = Add(block, new DxfLine(P(0, 5), P(10, 5)));
            string property = "Pt X";

            if (with == "a linear parameter")
            {
                property = "Len";
                block.AddMoveAction(
                    block.AddLinearParameter("Len", null, P(0, 0), P(10, 0), -5, null),
                    new[] { one, two }
                );
            }
            else
            {
                DxfBlockPointParameter point = block.AddPointParameter("Pt", null, P(-2, 0));
                block.AddMoveAction(point, new[] { one, two });

                if (with == "a second action")
                {
                    block.AddMoveAction(point, new[] { one }, 2, 0);
                }
            }

            DxfItem move = Nodes(block, "BLOCKMOVEACTION")[0];

            if (with == "an unlocked attribute")
            {
                var tag = new DxfAttributeDefinition(P(4, 2), "U", "FREE", "Free", null) { Height = 1 };
                tag.LockPositionInBlock = false;
                Selects(move, Add(block, tag).Handle);
            }

            block.AddBasePointParameter(P(0, 0));
            DxfItem basis = Node(block, "BLOCKBASEPOINTPARAMETER");
            Carries(move, basis);
            Ties(block, move, basis);
            DxfBlockReference insert = Placed(db, "WHOLE", 30, 40);

            var refused = Assert.Throws<NotSupportedException>(() => SetValue(insert, property, 15.0));

            Assert.Contains("base point parameter", refused.Message);
            Assert.True(insert.Position.IsEqualTo(P(30, 40), Exact), "position " + insert.Position);
        }

        /// <summary>A move that lists the base point parameter with no edge of the graph to it moves the block, not the INSERT, as AutoCAD 2021 did.</summary>
        [Fact]
        public void AMoveListingTheBasePointWithNoEdgeToIt_MovesTheBlockAndNotTheInsert()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "NOEDGE");
            DxfLine one = Add(block, new DxfLine(P(0, 0), P(10, 0)));
            DxfLine two = Add(block, new DxfLine(P(0, 5), P(10, 5)));
            block.AddMoveAction(block.AddPointParameter("Pt", null, P(-2, 0)), new[] { one, two });
            block.AddBasePointParameter(P(0, 0));
            Carries(Node(block, "BLOCKMOVEACTION"), Node(block, "BLOCKBASEPOINTPARAMETER"));
            DxfBlockReference insert = Placed(db, "NOEDGE", 30, 40);

            SetValue(insert, "Pt X", -5.0);

            Assert.True(insert.Position.IsEqualTo(P(30, 40), Exact), "position " + insert.Position);
            Assert.Equal(-5.0, (double)ValueOf(insert, "Pt X"), 9);
            AssertLine(Lines(insert)[0], -3, 0, 7, 0);
            AssertLine(Lines(insert)[1], -3, 5, 7, 5);
        }

        /// <summary>
        /// A stretch by a parameter's base point that holds the block's base point moves the INSERT once that base point moves,
        /// as AutoCAD 2021 put an INSERT at (40, 0) to (37.5, 0) with Len 15 measured from its middle, and one whose Origin was
        /// set 3 along to 3 further: refused, while a Len from its start is set.
        /// </summary>
        [Fact]
        public void AStretchThatHoldsTheBasePoint_IsRefusedWhereItsOwnBasePointMoves()
        {
            foreach (bool middle in new[] { false, true })
            {
                DxfBlockTableRecord block = Block(out DxfDatabase db, "HOLDBASE");
                DxfLine top = Add(block, new DxfLine(P(0, 5), P(10, 5)));
                DxfBlockLinearParameter length = block.AddLinearParameter("Len", null, P(0, 0), P(10, 0), -10, null);
                block.AddBasePointParameter(P(0, 0));
                DxfItem basis = Node(block, "BLOCKBASEPOINTPARAMETER");
                block.AddStretchAction(length, new GeoPoint2(8, -8), new GeoPoint2(12, 8), new[] { top });
                block.AddStretchAction(length, new GeoPoint2(-2, -8), new GeoPoint2(2, 8), new[] { top });
                DxfItem start = Node(block, "BLOCKSTRETCHACTION");
                ByBase(start);
                Holds(start, basis, 0);
                Ties(block, start, basis);

                if (middle)
                {
                    FromTheMiddle(block);
                }

                DxfBlockReference insert = Placed(db, "HOLDBASE", 40, 0);

                if (middle)
                {
                    var refused = Assert.Throws<NotSupportedException>(() => SetValue(insert, "Len", 15.0));
                    Assert.Contains("holds the base point parameter", refused.Message);
                    continue;
                }

                SetValue(insert, "Len", 15.0);
                AssertLine(Lines(insert).Single(), 0, 5, 15, 5);
                Assert.Contains(
                    "base point",
                    Assert.Throws<NotSupportedException>(() => SetValue(insert, "Origin", P(43, 0))).Message
                );
                Assert.Contains(
                    "base point",
                    Assert
                        .Throws<NotSupportedException>(() =>
                            Property(insert, "Len").MoveBasePoint(new GeoVector3(3, 0, 0))
                        )
                        .Message
                );
                AssertLine(Lines(insert).Single(), 0, 5, 15, 5);
            }
        }

        /// <summary>
        /// A scale about the base point of a linear parameter measured from its middle works about a point that moves with the
        /// value: AutoCAD 2021 left a circle at (30, -11.67) with Size 20 again after 30, where the block has it at (30, -10).
        /// </summary>
        [Fact]
        public void AScaleAboutTheBasePointOfALinearMeasuredFromItsMiddle_ScalesAboutWhereThePointGoes()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "MIDSCALE");
            DxfCircle dot = Add(block, new DxfCircle(P(30, -10), GeoVector3.ZAxis, 1));
            block.AddScaleAction(
                block.AddLinearParameter("Size", null, P(0, 10), P(0, -10), -10, null),
                new DxfEntity[] { dot }
            );
            FromTheMiddle(block);
            DxfBlockReference insert = Placed(db, "MIDSCALE");

            SetValue(insert, "Size", 30.0);
            SetValue(insert, "Size", 20.0);

            GeoPoint3 center = insert.AnonymousBlockTableRecord.OfType<DxfCircle>().Single().Center;
            Assert.Equal(30.0, center.X, 3);
            Assert.Equal(-11.667, center.Y, 3);
        }

        /// <summary>
        /// A bar stretched by A, and a mark flipped about a line at x 100 the stretch, or a move, takes along, with a base point
        /// parameter the flip holds where asked, tied to it or not.
        /// </summary>
        private static DxfBlockReference Hinged(bool byMove, bool basis, bool edge)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "HINGED");
            DxfLine top = Add(block, new DxfLine(P(0, 10), P(100, 10)));
            DxfLine mark = Add(block, new DxfLine(P(90, 50), P(110, 60)));
            DxfBlockLinearParameter a = block.AddLinearParameter("A", null, P(0, 0), P(100, 0), -10, null);

            if (byMove)
            {
                block.AddMoveAction(a, new[] { top });
            }
            else
            {
                block.AddStretchAction(a, new GeoPoint2(90, -5), new GeoPoint2(105, 20), new[] { top });
            }

            block.AddFlipAction(block.AddFlipParameter("Flip", null, P(100, 0), P(100, 55)), new[] { mark });
            DxfItem line = Node(block, "BLOCKFLIPPARAMETER");

            if (byMove)
            {
                Carries(Node(block, "BLOCKMOVEACTION"), line);
            }
            else
            {
                Holds(Node(block, "BLOCKSTRETCHACTION"), line, 0, 1);
            }

            if (basis)
            {
                block.AddBasePointParameter(P(0, 0));
                DxfItem point = Node(block, "BLOCKBASEPOINTPARAMETER");
                DxfItem flip = Node(block, "BLOCKFLIPACTION");
                Carries(flip, point);

                if (edge)
                {
                    Ties(block, flip, point);
                }
            }

            return Placed(db, "HINGED", 30, 40);
        }

        /// <summary>
        /// The line of a flip goes with the stretch or the move that takes it, and the flip set next mirrors about it there;
        /// set while flipped, AutoCAD 2021 left the mark where its last flip had put it, at x 110 to 90, and flipped it back to
        /// 150 to 170: refused.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALineOfAFlipTakenAlong_MirrorsWhereItStands_AndIsNotMovedWhileFlipped(bool byMove)
        {
            DxfBlockReference insert = Hinged(byMove, false, false);

            SetValue(insert, "A", 130.0);
            AssertLine(Lines(insert)[1], 90, 50, 110, 60);
            SetValue(insert, "Flip", (short)1);
            AssertLine(Lines(insert)[1], 170, 50, 150, 60);

            var refused = Assert.Throws<NotSupportedException>(() => SetValue(insert, "A", 80.0));

            Assert.Contains("reflection line", refused.Message);
            AssertLine(Lines(insert)[1], 170, 50, 150, 60);
            SetValue(insert, "Flip", (short)0);
            SetValue(insert, "A", 80.0);
            SetValue(insert, "Flip", (short)1);
            AssertLine(Lines(insert)[1], 70, 50, 50, 60);
        }

        /// <summary>
        /// The grip of a lookup an action takes along goes with it, as AutoCAD 2021 showed the lookup of its Road Intersection
        /// sample at x -600 once the road was 240 wider, and the visibility of its Door sample at x 35 with the hinge flipped.
        /// </summary>
        [Theory]
        [InlineData("stretch", 130.0)]
        [InlineData("move", 130.0)]
        [InlineData("scale", 130.0)]
        [InlineData("flip", 0.0)]
        public void TheGripOfALookupTakenAlong_GoesWithTheAction(string kind, double x)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "GRIPALONG");
            DxfLine top = Add(block, new DxfLine(P(0, 10), P(100, 10)));
            DxfBlockLinearParameter a = block.AddLinearParameter("A", null, P(0, 0), P(100, 0), -10, null);
            block.AddLookupParameter(
                "Size",
                null,
                P(100, 0),
                new[] { DxfBlockLookupInput.Distance(a) },
                new[] { new DxfBlockLookupRow("Own", 100.0), new DxfBlockLookupRow("Long", 130.0) }
            );
            string type =
                kind == "stretch" ? "BLOCKSTRETCHACTION"
                : kind == "move" ? "BLOCKMOVEACTION"
                : kind == "scale" ? "BLOCKSCALEACTION"
                : "BLOCKFLIPACTION";

            switch (kind)
            {
                case "stretch":
                    block.AddStretchAction(a, new GeoPoint2(90, -5), new GeoPoint2(105, 20), new[] { top });
                    break;
                case "move":
                    block.AddMoveAction(a, new[] { top });
                    break;
                case "scale":
                    block.AddScaleAction(a, new[] { top });
                    break;
                default:
                    block.AddStretchAction(a, new GeoPoint2(90, -5), new GeoPoint2(105, 20), new[] { top });
                    block.AddFlipAction(block.AddFlipParameter("Flip", null, P(50, 0), P(50, 50)), new[] { top });
                    break;
            }

            DxfItem lookup = Node(block, "BLOCKLOOKUPPARAMETER");

            if (kind == "stretch")
            {
                Holds(Node(block, type), lookup, 0);
            }
            else
            {
                Carries(Node(block, type), lookup);
            }

            DxfBlockReference insert = Placed(db, "GRIPALONG");
            GeoPoint3 Grip() =>
                insert.GetDynamicGrips().Single(g => g.GripType == DxfDynamicBlockGripType.Lookup).Position;
            GeoPoint3 own = Grip();
            Assert.True(own.IsEqualTo(P(100, 0), Exact), "own " + own);

            SetValue(insert, kind == "flip" ? "Flip" : "A", kind == "flip" ? (object)(short)1 : 130.0);

            GeoPoint3 now = Grip();
            Assert.True(now.IsEqualTo(P(x, 0), Exact), "now " + now);
        }

        /// <summary>
        /// The Origin of a parameter reads read only where no grip stands at its base point, as AutoCAD 2021 read the 153 of
        /// its sample blocks, and is set all the same, as the library set it before.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnOrigin_ReadsReadOnlyWhereTheParameterHasNoGripAtItsBasePoint(bool grip)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "ORIGIN");
            DxfLine top = Add(block, new DxfLine(P(0, 10), P(100, 10)));
            block.AddStretchAction(
                block.AddLinearParameter("A", null, P(0, 0), P(100, 0), -10, null),
                new GeoPoint2(90, -5),
                new GeoPoint2(105, 20),
                new[] { top }
            );
            Edit(Node(block, "BLOCKLINEARPARAMETER"), groups =>
            {
                int first = groups.FindIndex(groups.FindIndex(g => g.Key == 170), g => g.Key == 91);
                Assert.NotEqual("0", groups[first].Value.Trim());
                groups[first] = grip ? groups[first] : new KeyValuePair<int, string>(91, "0");
            });
            DxfBlockReference insert = Placed(db, "ORIGIN");

            Assert.Equal(!grip, Property(insert, "Origin").ReadOnly);
            Assert.False(Property(insert, "A").ReadOnly);
            SetValue(insert, "Origin", P(10, 0));
            Assert.True(((GeoPoint3)ValueOf(insert, "Origin")).IsEqualTo(P(10, 0), Exact));
        }

        /// <summary>Gives an INSERT the history AutoCAD 2021 keeps of A and Flip set in the order given.</summary>
        private static void Remembers(DxfBlockReference insert, string[][] sets)
        {
            string IdOf(string type) =>
                Node(insert.DynamicBlockTableRecord, type).Groups.First(g => g.TypeCode == 90).Value;

            var representation = (DxfDBDictionary)insert.ExtensionDictionary.GetAt("AcDbBlockRepresentation");
            ((DxfDBDictionary)representation.GetAt("AppDataCache")).Add("ACAD_ENHANCEDBLOCKHISTORY", "XRECORD", b =>
            {
                b.Group(100, "AcDbXrecord");
                b.Group(280, "1");
                b.Group(1070, "3");

                foreach (string[] one in sets)
                {
                    b.Group(1071, IdOf(one[0] == "A" ? "BLOCKLINEARPARAMETER" : "BLOCKFLIPPARAMETER"));
                    b.Group(300, one[0]);
                    b.Group(one[0] == "A" ? 40 : 70, one[1]);
                }
            });
        }

        /// <summary>
        /// The same of a flip that takes the base point along and leaves an entity, which the library does not flip: AutoCAD
        /// 2021 left a line at x 1740 that its values put at 2000, flipped, moved and flipped back.
        /// </summary>
        [Fact]
        public void AnInsertFlippedAndMovedAboutItsBasePoint_IsRefusedAfterItIsFlippedBack()
        {
            DxfBlockReference insert = Hinged(false, true, true);
            SetValue(insert, "A", 130.0);
            Remembers(insert, new[] { new[] { "Flip", "1" }, new[] { "A", "130" }, new[] { "Flip", "0" } });

            var refused = Assert.Throws<NotSupportedException>(() => SetValue(insert, "A", 90.0));

            Assert.Contains("reflection line", refused.Message);
        }

        /// <summary>
        /// The history an INSERT of AutoCAD's keeps tells a line moved while its flip was on: AutoCAD 2021 drew the mark of
        /// A 130, Flip 1 and A 80 at x 170 to 150, where the values alone put it at 70 to 50, and one flipped back after the
        /// move stays off too. Such an INSERT is refused whatever is set, and set again once it is reset.
        /// </summary>
        [Theory]
        [InlineData("A=130 Flip=1", false)]
        [InlineData("A=130 Flip=1 A=80", true)]
        [InlineData("Flip=1 A=130 Flip=0", true)]
        [InlineData("Flip=1 A=130 A=100", false)]
        [InlineData("Flip=1 Flip=0 A=130", false)]
        public void AnInsertWhoseHistoryMovedTheLineOfAFlipThatWasOn_IsRefused(string history, bool refuses)
        {
            DxfBlockReference insert = Hinged(false, false, false);
            string[][] sets = history.Split(' ').Select(one => one.Split('=')).ToArray();

            // The values it ends at, set in the order the library takes, and the history of the order given.
            SetValue(insert, "A", double.Parse(sets.LastOrDefault(w => w[0] == "A")[1], CultureInfo.InvariantCulture));
            SetValue(insert, "Flip", short.Parse(sets.Last(w => w[0] == "Flip")[1], CultureInfo.InvariantCulture));
            Remembers(insert, sets);
            string block = insert.BlockTableRecord.Name;

            if (!refuses)
            {
                SetValue(insert, "Flip", (short)0);
                AssertLine(Lines(insert)[0], 0, 10, 130 - (history.EndsWith("A=100") ? 30 : 0), 10);
                return;
            }

            foreach (string name in new[] { "A", "Flip" })
            {
                object value = name == "A" ? (object)90.0 : (short)0;

                Assert.Contains(
                    "reflection line",
                    Assert.Throws<NotSupportedException>(() => SetValue(insert, name, value)).Message
                );
                Assert.Equal(block, insert.BlockTableRecord.Name);
            }

            insert.ResetBlock();
            SetValue(insert, "A", 90.0);
            AssertLine(Lines(insert)[0], 0, 10, 90, 10);
        }

        /// <summary>
        /// An INSERT AutoCAD 2021 saved at a value the library refuses to set, here A 130 with the end of the flip's line, or the
        /// block's base point, taken along by the stretch, is refused another property too: the values alone would draw the
        /// flip about the line the block has. Values the stretch was given after the INSERT was set stand for AutoCAD's here.
        /// </summary>
        [Theory]
        [InlineData(true, "off its line")]
        [InlineData(false, "holds the base point parameter")]
        public void AnInsertSavedWhereASetIsRefused_IsRefusedAnotherPropertyToo(bool line, string reason)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "SAVEDOFF");
            DxfLine top = Add(block, new DxfLine(P(0, 10), P(100, 10)));
            DxfLine mark = Add(block, new DxfLine(P(90, 50), P(110, 60)));
            DxfBlockLinearParameter a = block.AddLinearParameter("A", null, P(0, 0), P(100, 0), -10, null);
            block.AddStretchAction(a, new GeoPoint2(90, -5), new GeoPoint2(105, 20), new[] { top });
            block.AddFlipAction(block.AddFlipParameter("Flip", null, P(100, 0), P(100, 55)), new[] { mark });

            if (!line)
            {
                block.AddBasePointParameter(P(0, 0));
                block.AddStretchAction(a, new GeoPoint2(-5, -5), new GeoPoint2(5, 20), new[] { top });
                ByBase(Node(block, "BLOCKSTRETCHACTION"));
                Holds(Node(block, "BLOCKSTRETCHACTION"), Node(block, "BLOCKBASEPOINTPARAMETER"), 0);
                FromTheMiddle(block);
            }

            DxfBlockReference insert = Placed(db, "SAVEDOFF");
            SetValue(insert, "A", 130.0);
            block = insert.DynamicBlockTableRecord;
            DxfItem stretch = Node(block, "BLOCKSTRETCHACTION");

            if (line)
            {
                Holds(stretch, Node(block, "BLOCKFLIPPARAMETER"), 1);
            }
            else
            {
                Ties(block, stretch, Node(block, "BLOCKBASEPOINTPARAMETER"));
            }

            var refused = Assert.Throws<NotSupportedException>(() => SetValue(insert, "Flip", (short)1));

            Assert.Contains(reason, refused.Message);
            AssertLine(Lines(insert)[1], 90, 50, 110, 60);
        }

        /// <summary>
        /// A flip that holds the base point parameter moves the INSERT where an edge of the graph leads from it to the
        /// parameter, and leaves it where none does, as AutoCAD 2021 did; about a line a stretch takes along, with an entity of
        /// the block left, it is refused as it is about one a move does.
        /// </summary>
        [Fact]
        public void AFlipHoldingTheBasePoint_GoesByTheEdgeToIt()
        {
            DxfBlockReference insert = Hinged(false, true, false);

            SetValue(insert, "Flip", (short)1);

            Assert.True(insert.Position.IsEqualTo(P(30, 40), Exact), "position " + insert.Position);
            AssertLine(Lines(insert)[1], 110, 50, 90, 60);

            DxfBlockReference tied = Hinged(false, true, true);

            var refused = Assert.Throws<NotSupportedException>(() => SetValue(tied, "Flip", (short)1));

            Assert.Contains("base point", refused.Message);
        }

        /// <summary>
        /// A block whose flip carries the base point, read back, is drawn as its values say: the flip set back draws it as it
        /// was first, and is not taken for one drawn elsewhere.
        /// </summary>
        [Fact]
        public void AFlipOfABlockWithItsBasePointSetBackAfterReading_DrawsTheBlockAsItWas()
        {
            DxfBlockReference insert = Hinged(false, true, false);
            SetValue(insert, "Flip", (short)1);
            insert = DxfDatabase
                .Parse(insert.Item.File.Database.ToText())
                .ModelSpace.OfType<DxfBlockReference>()
                .Single();

            SetValue(insert, "Flip", (short)0);

            AssertLine(Lines(insert)[0], 0, 10, 100, 10);
            AssertLine(Lines(insert)[1], 90, 50, 110, 60);
        }

        /// <summary>
        /// A block whose flip carries the base point, drawn (1, 2) off what its values say: the flip set back keeps it off,
        /// the flipped line mirrored with it, as AutoCAD 2021 draws it.
        /// </summary>
        [Fact]
        public void ABlockDrawnOffWithAFlippedBasePoint_KeepsWhatIsOff_AsTheFlipIsSetBack()
        {
            DxfBlockReference insert = Hinged(false, true, false);
            SetValue(insert, "Flip", (short)1);

            foreach (DxfEntity entity in insert.BlockTableRecord)
            {
                entity.TransformBy(GeoTransform3.Translation(new GeoVector3(1, 2, 0)));
            }

            insert = DxfDatabase
                .Parse(insert.Item.File.Database.ToText())
                .ModelSpace.OfType<DxfBlockReference>()
                .Single();

            SetValue(insert, "Flip", (short)0);

            AssertLine(Lines(insert)[0], 1, 12, 101, 12);
            AssertLine(Lines(insert)[1], 89, 52, 109, 62);
        }

        /// <summary>A block whose base point its grip moved, read back, is drawn as its values say at the next set.</summary>
        [Fact]
        public void AValueSetAfterTheBasePointOfAParameterMoved_IsDrawnFromTheValues()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "SHIFTED");
            DxfLine top = Add(block, new DxfLine(P(0, 10), P(100, 10)));
            block.AddStretchAction(
                block.AddLinearParameter("A", null, P(0, 0), P(100, 0), -10, null),
                new GeoPoint2(90, -5),
                new GeoPoint2(105, 20),
                new[] { top }
            );
            DxfBlockReference insert = Placed(db, "SHIFTED");
            Property(insert, "A").MoveBasePoint(new GeoVector3(7, 0, 0));
            string moved = insert.Item.File.Database.ToText();
            Property(insert, "A").MoveEndPoint(P(120, 0));
            GeoPoint3 start = Lines(insert)[0].StartPoint;
            GeoPoint3 end = Lines(insert)[0].EndPoint;

            insert = DxfDatabase.Parse(moved).ModelSpace.OfType<DxfBlockReference>().Single();
            Property(insert, "A").MoveEndPoint(P(120, 0));

            AssertLine(Lines(insert)[0], start.X, start.Y, end.X, end.Y);
        }

        /// <summary>
        /// The base point of a parameter tied to another, moved by its Origin or its base grip, moves the others' end by what the
        /// values do not tell (AutoCAD 2021 read B 107 with the Origin of A 7 along): refused.
        /// </summary>
        [Fact]
        public void TheBasePointOfATiedParameter_IsNotMoved()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "TIEBASE");
            DxfLine top = Add(block, new DxfLine(P(0, 10), P(100, 10)));

            foreach (string name in new[] { "A", "B" })
            {
                block.AddStretchAction(
                    block.AddLinearParameter(name, null, P(0, 0), P(100, 0), -10, null),
                    new GeoPoint2(90, -5),
                    new GeoPoint2(105, 20),
                    new[] { top }
                );
            }

            List<DxfItem> linears = Nodes(block, "BLOCKLINEARPARAMETER");
            List<DxfItem> stretches = Nodes(block, "BLOCKSTRETCHACTION");
            Holds(stretches[0], linears[1], 1);
            Holds(stretches[1], linears[0], 1);
            DxfBlockReference insert = Placed(db, "TIEBASE");

            foreach (string name in new[] { "A", "B" })
            {
                Assert.Contains(
                    "tied",
                    Assert
                        .Throws<NotSupportedException>(() =>
                            Property(insert, name).MoveBasePoint(new GeoVector3(7, 0, 0))
                        )
                        .Message
                );
                Assert.Contains(
                    "tied",
                    Assert
                        .Throws<NotSupportedException>(() =>
                            insert
                                .DynamicBlockReferencePropertyCollection.Where(p => p.PropertyName == "Origin")
                                .ElementAt(name == "A" ? 0 : 1)
                                .Value = P(7, 0)
                        )
                        .Message
                );
            }

            Property(insert, "B").MoveEndPoint(P(120, 0));
            Assert.Equal(120.0, (double)ValueOf(insert, "A"), 9);
            AssertLine(Lines(insert).Single(), 0, 10, 120, 10);
        }
    }
}
