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
    public class DxfDynamicBlockDf4bTests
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

        [Fact]
        public void AParameterWithNoAction_IsReadOnly_AsInAutoCad()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "NOACT");
            Add(block, new DxfLine(P(0, 0), P(10, 0)));
            block.AddLinearParameter("Free", null, P(0, 0), P(10, 0), -5, null);
            block.AddPointParameter("Pt", null, P(10, 5));
            DxfBlockReference insert = Placed(db, "NOACT");

            Assert.True(Property(insert, "Free").ReadOnly);
            Assert.True(Property(insert, "Pt X").ReadOnly);
            Assert.Throws<InvalidOperationException>(() => SetValue(insert, "Free", 20.0));
        }
    }
}
