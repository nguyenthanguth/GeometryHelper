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
    /// What the dynamic blocks AutoCAD ships needed besides what the library writes, each worked out as AutoCAD 2021 set the
    /// samples (check df4): a scale and a rotate of an independent base point carrying a visibility parameter (the Hex Nut),
    /// an array of what a stretch holds (the Stud), and moves that carry flip parameters with a base point parameter the
    /// flips mirror (the Door). The library writes none of these, so each block is built by it, its nodes edited and tied by
    /// the edges AutoCAD's own blocks have, and AutoCAD 2021 set the same block to the values asserted.
    /// </summary>
    public class DxfDynamicBlockDf4Tests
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

        [Theory]
        [InlineData(true, 31.0, -4.0, 51.0, 16.0)]
        [InlineData(false, 13.0, 15.0, 3.0, 25.0)]
        public void AScaleOrARotateOfAnIndependentBasePoint_CarryingAVisibility_WorksAboutThatPoint_AsAutoCadDid(
            bool scale,
            double x1,
            double y1,
            double x2,
            double y2
        )
        {
            // The line (20, 0) to (30, 10) about (9, 4), 1011 (7, 3) and 1012 (2, 1): Size 16 set to 32 and Turn 90 degrees.
            DxfBlockTableRecord block = Block(out DxfDatabase db, "IND");
            DxfLine line = Add(block, new DxfLine(P(20, 0), P(30, 10)));
            DxfCircle dot = Add(block, new DxfCircle(P(50, 50), GeoVector3.ZAxis, 3));

            if (scale)
            {
                block.AddScaleAction(
                    block.AddLinearParameter("Size", "", P(10, -8), P(10, 8), -5, null),
                    new[] { line }
                );
            }
            else
            {
                block.AddRotateAction(block.AddRotationParameter("Turn", null, P(10, -8), 20, 0), new[] { line });
            }

            block.AddVisibilityParameter(
                "Look",
                null,
                P(0, 60),
                new[]
                {
                    new DxfBlockVisibilityState("A", new DxfEntity[] { dot }),
                    new DxfBlockVisibilityState("B", new DxfEntity[0]),
                }
            );
            DxfItem action = Node(block, scale ? "BLOCKSCALEACTION" : "BLOCKROTATEACTION");
            Edit(action, groups =>
            {
                Set(groups, 280, "0");
                Set(groups, 1011, "7");
                Set(groups, 1021, "3");
                Set(groups, 1012, "2");
                Set(groups, 1022, "1");
            });
            Carries(action, Node(block, "BLOCKVISIBILITYPARAMETER"));
            DxfBlockReference insert = Placed(db, "IND");

            SetValue(insert, scale ? "Size" : "Turn", scale ? 32.0 : Math.PI / 2);

            AssertLine(Lines(insert).Single(), x1, y1, x2, y2);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnArrayOfWhatAStretchHolds_CopiesWhatTheStretchMade_AsAutoCadSetItsStud(bool heightFirst)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "STUD");
            DxfLine web = Add(block, new DxfLine(P(0, 0), P(0, 89)));
            DxfLine other = Add(block, new DxfLine(P(5, 0), P(5, 10)));
            DxfBlockLinearParameter height = block.AddLinearParameter("Height", null, P(0, 0), P(0, 89), -10, null);
            DxfBlockLinearParameter run = block.AddLinearParameter("Run", null, P(0, 0), P(38, 0), -10, null);
            block.AddStretchAction(height, new GeoPoint2(-2, 80), new GeoPoint2(2, 100), new[] { web });
            block.AddArrayAction(run, new[] { other }, 38);
            Selects(Node(block, "BLOCKARRAYACTION"), web.Handle);
            DxfBlockReference insert = Placed(db, "STUD");

            SetValue(insert, heightFirst ? "Height" : "Run", heightFirst ? 140.0 : 114.0);
            SetValue(insert, heightFirst ? "Run" : "Height", heightFirst ? 114.0 : 140.0);

            List<DxfLine> webs = Lines(insert)
                .Where(l => Math.Abs(l.EndPoint.Y - 140) < 1E-6)
                .OrderBy(l => l.StartPoint.X)
                .ToList();
            Assert.Equal(3, webs.Count);
            AssertLine(webs[0], 0, 0, 0, 140);
            AssertLine(webs[1], 38, 0, 38, 140);
            AssertLine(webs[2], 76, 0, 76, 140);
        }

        /// <summary>
        /// A door of a Width of 750: its right jamb and its leaf stretched, a flip Hinge of both about x 375, a move of Width
        /// by half that carries the flip's reflection line, and a base point parameter the flip mirrors, tied to the flip by an
        /// edge as in AutoCAD's Door: without it AutoCAD left the INSERT where it stood.
        /// </summary>
        private static DxfDatabase DoorOf(
            bool flipHoldsTheMove = false,
            double baseX = 0,
            double baseY = 0,
            bool holdsTheTag = false,
            Action<DxfBlockTableRecord> more = null
        )
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "DOOR");
            DxfLine jamb = Add(block, new DxfLine(P(750, 0), P(750, -100)));
            DxfLine leaf = Add(block, new DxfLine(P(0, 0), P(750, 300)));
            DxfLine mark = Add(block, new DxfLine(P(10, 10), P(20, 10)));
            more?.Invoke(block);
            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(750, 0), -10, null);
            block.AddStretchAction(width, new GeoPoint2(700, -150), new GeoPoint2(800, 350), new[] { jamb, leaf });
            block.AddMoveAction(width, new[] { mark }, 0.5, 0.0);
            DxfItem move = Node(block, "BLOCKMOVEACTION");
            // The writer takes a flip beside a move only where it flips what the move moves too; the move then lets the mark go,
            // and is left carrying the flip's line alone, as the move of AutoCAD's sample door.
            block.AddFlipAction(
                block.AddFlipParameter("Hinge", null, P(375, -312.5), P(375, 0)),
                new[] { jamb, leaf, mark }
            );
            Edit(move, groups =>
            {
                groups.RemoveAt(groups.FindIndex(g => g.Key == 330 && g.Value == mark.Handle));
                Lower(groups, 71);
            });
            block.AddBasePointParameter(P(baseX, baseY));
            Carries(move, Node(block, "BLOCKFLIPPARAMETER"));
            DxfItem flip = Node(block, "BLOCKFLIPACTION");
            Carries(flip, Node(block, "BLOCKBASEPOINTPARAMETER"));
            Ties(block, flip, Node(block, "BLOCKBASEPOINTPARAMETER"));
            // The writer had the flip hold the move for the mark the two shared.
            if (!flipHoldsTheMove)
            {
                LetsGo(flip, move);
            }

            if (holdsTheTag)
            {
                Selects(flip, block.OfType<DxfAttributeDefinition>().Single(d => d.Tag == "HELD").Handle);
            }

            return db;
        }

        private static DxfBlockReference Door(bool flipHoldsTheMove = false) =>
            Placed(DoorOf(flipHoldsTheMove), "DOOR");

        /// <summary>The door's tags: FREE at (30, 40), and HELD at (740, 60), locked in the block.</summary>
        private static void Tags(DxfBlockTableRecord block)
        {
            Add(block, new DxfAttributeDefinition(P(30, 40), "F0", "FREE", "Free", null) { Height = 5 });
            Add(
                block,
                new DxfAttributeDefinition(P(740, 60), "H0", "HELD", "Held", null)
                {
                    Height = 5,
                    LockPositionInBlock = true,
                }
            );
        }

        private static void AssertTag(DxfBlockReference insert, string tag, double x, double y)
        {
            GeoPoint3 at = insert.AttributeCollection.Cast<DxfAttributeReference>().Single(a => a.Tag == tag).Position;
            Assert.True(at.IsEqualTo(P(x, y), Printed), tag + " at " + at);
        }

        /// <summary>Where the INSERT stands and the right jamb in the drawing.</summary>
        private static string Jamb(DxfBlockReference insert)
        {
            DxfLine jamb = Lines(insert)[0];
            return string.Format(
                CultureInfo.InvariantCulture,
                "at {0:0.######}, jamb {1:0.######} {2:0.######}",
                insert.Position.X,
                jamb.StartPoint.X + insert.Position.X,
                jamb.EndPoint.Y + insert.Position.Y
            );
        }

        [Fact]
        public void AFlipSetAfterTheWidth_MirrorsAboutTheMovedLine_AndMovesTheInsertToTheMirroredBasePoint()
        {
            // The line moves to 450 with Width 900, the jamb at 900 goes to 0 and the base point to (900, 0).
            DxfBlockReference insert = Door();

            SetValue(insert, "Width", 900.0);
            Assert.Equal("at 0, jamb 900 -100", Jamb(insert));
            SetValue(insert, "Hinge", (short)1);
            Assert.Equal("at 900, jamb 0 -100", Jamb(insert));
        }

        [Fact]
        public void AWidthSetAfterTheFlip_GrowsAboutTheInsert_AsAutoCadGrewItsDoor_AndTheFlipBackReturnsIt()
        {
            // AutoCAD 2021 kept the mirrored base point at the INSERT: flipped at Width 750 the INSERT stands at x 750, and Width
            // 900 moves the jamb from 0 to -150 about it (check df4, its Door sample).
            DxfBlockReference insert = Door();

            SetValue(insert, "Hinge", (short)1);
            Assert.Equal("at 750, jamb 0 -100", Jamb(insert));
            SetValue(insert, "Width", 900.0);
            Assert.Equal("at 750, jamb -150 -100", Jamb(insert));
            SetValue(insert, "Hinge", (short)0);
            Assert.Equal("at -150, jamb 750 -100", Jamb(insert));
        }

        [Fact]
        public void AFlipThatHoldsTheMoveOfItsOwnLine_IsRefused()
        {
            DxfBlockReference insert = Door(flipHoldsTheMove: true);

            Assert.Throws<NotSupportedException>(() => SetValue(insert, "Width", 900.0));
        }

        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(100.0, 50.0)]
        public void TheInsertKeepsTheBlocksOrigin_WhereverTheBasePointParameterStands_AndTheTagsStayInTheDrawing(
            double baseX,
            double baseY
        )
        {
            // AutoCAD 2021 moved the INSERT from 1 000.125 to 1 750.125 for a base point parameter at (100, 50) too, and left
            // FREE and HELD where they were at Hinge, at Width 900 and at the flip back (check df4).
            DxfBlockReference insert = Placed(DoorOf(baseX: baseX, baseY: baseY, more: Tags), "DOOR", 1000.125, 2000.7);

            foreach (
                (string name, object value, double at) in new (string, object, double)[]
                {
                    ("Hinge", (short)1, 1750.125),
                    ("Width", 900.0, 1750.125),
                    ("Hinge", (short)0, 850.125),
                    ("Width", 640.0, 850.125),
                }
            )
            {
                SetValue(insert, name, value);

                Assert.True(insert.Position.IsEqualTo(P(at, 2000.7), Exact), name + " " + insert.Position);
                AssertTag(insert, "FREE", 1030.125, 2040.7);
                AssertTag(insert, "HELD", 1740.125, 2060.7);
            }
        }

        [Fact]
        public void ATagTheFlipHolds_IsMirrored_AndGoesWithTheMovedLineOnTheFlipBack_AsAutoCadDid()
        {
            // AutoCAD 2021 kept the mirrored HELD where it was at Width 900 and 640, and flipped back at Width 640 left it at
            // 1 850.125, 110 off its place, the INSERT standing at 1 110.125 for 1 000.125 (check df4).
            DxfDatabase db = DoorOf(holdsTheTag: true, more: Tags);
            db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            db.TextStyleTable["Standard"].FileName = "arial.ttf";
            DxfBlockReference insert = Placed(db, "DOOR", 1000.125, 2000.7);

            SetValue(insert, "Hinge", (short)1);
            AssertTag(insert, "HELD", 1000.970839018, 2060.7);
            SetValue(insert, "Width", 900.0);
            AssertTag(insert, "HELD", 1000.970839018, 2060.7);
            SetValue(insert, "Width", 640.0);
            AssertTag(insert, "HELD", 1000.970839018, 2060.7);
            SetValue(insert, "Hinge", (short)0);
            AssertTag(insert, "HELD", 1850.125, 2060.7);
            Assert.True(insert.Position.IsEqualTo(P(1110.125, 2000.7), Exact), "at " + insert.Position);
        }

        [Fact]
        public void ATagTurnedOnAnInsertAFlipMoved_TurnsAboutItsOwnPoint_AsAutoCadTurnedIt()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "PANEL");
            DxfLine leaf = Add(block, new DxfLine(P(0, 0), P(750, 300)));
            Tags(block);
            block.AddRotateAction(
                block.AddRotationParameter("Spin", null, P(700, 50), 20, 0),
                new DxfEntity[] { block.OfType<DxfAttributeDefinition>().Single(d => d.Tag == "HELD") }
            );
            block.AddFlipAction(block.AddFlipParameter("Hinge", null, P(375, -312.5), P(375, 0)), new[] { leaf });
            block.AddBasePointParameter(P(0, 0));
            Carries(Node(block, "BLOCKFLIPACTION"), Node(block, "BLOCKBASEPOINTPARAMETER"));
            Ties(block, Node(block, "BLOCKFLIPACTION"), Node(block, "BLOCKBASEPOINTPARAMETER"));
            DxfBlockReference insert = Placed(db, "PANEL", 1000.125, 2000.7);

            SetValue(insert, "Hinge", (short)1);
            AssertTag(insert, "HELD", 1740.125, 2060.7);
            SetValue(insert, "Spin", 1.2);

            Assert.True(insert.Position.IsEqualTo(P(1750.125, 2000.7), Exact), "at " + insert.Position);
            AssertTag(insert, "HELD", 1705.298919319, 2091.605140983);
        }

        [Fact]
        public void AFlipThatMovesTheBasePoint_AboutAMovedLine_AndLeavesAnEntity_IsRefused_TheWidthAloneIsNot()
        {
            // AutoCAD 2021 drew what the flip leaves where the sets before had put it: two INSERTs of the same values differ.
            DxfBlockReference insert = Placed(
                DoorOf(more: block => Add(block, new DxfLine(P(300, 5), P(310, 5)))),
                "DOOR"
            );

            SetValue(insert, "Width", 900.0);
            Assert.Equal("at 0, jamb 900 -100", Jamb(insert));
            var refused = Assert.Throws<NotSupportedException>(() => SetValue(insert, "Hinge", (short)1));

            Assert.Contains("leaves an entity of the block", refused.Message);
            Assert.Equal("at 0, jamb 900 -100", Jamb(insert));
            Assert.Equal((short)0, ValueOf(insert, "Hinge"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlipThatMovesTheBasePoint_OfABlockOfAnotherOriginOrOfItsOwnPoint_IsRefused(bool origin)
        {
            DxfDatabase db = DoorOf();

            if (origin)
            {
                db.BlockTable["DOOR"].Origin = P(30, 20);
            }
            else
            {
                Edit(Node(db.BlockTable["DOOR"], "BLOCKBASEPOINTPARAMETER"), groups => Set(groups, 1012, "100"));
            }

            DxfBlockReference insert = Placed(db, "DOOR");
            var refused = Assert.Throws<NotSupportedException>(() => SetValue(insert, "Hinge", (short)1));

            Assert.Contains("is not nought", refused.Message);
            Assert.True(insert.Position.IsEqualTo(P(0, 0), Exact), "at " + insert.Position);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ALookupTiedToTheScaleThatCarriesIt_KeepsTheLabelLastSet_AndOneOnlyListedReadsItsRows(bool tied)
        {
            // AutoCAD 2021 read Size of its Hex Nut (mm) empty until a row was set, and Size of Hex Socket Bolt (Side), whose
            // scale lists the lookup with no edge to it, by its rows; this block the same (check df4).
            DxfBlockTableRecord block = Block(out DxfDatabase db, "NUT");
            DxfLine line = Add(block, new DxfLine(P(10, 0), P(20, 0)));
            DxfBlockLinearParameter size = block.AddLinearParameter("Size", null, P(0, 0), P(10, 0), -10, null);
            block.AddScaleAction(size, new[] { line });
            block.AddLookupParameter(
                "Name",
                null,
                P(20, 10),
                new[] { DxfBlockLookupInput.Distance(size) },
                new[] { new DxfBlockLookupRow("one", 10.0), new DxfBlockLookupRow("two", 20.0) }
            );
            DxfItem scale = Node(block, "BLOCKSCALEACTION");
            DxfItem lookup = Node(block, "BLOCKLOOKUPPARAMETER");
            Carries(scale, lookup);

            if (tied)
            {
                Ties(block, scale, lookup);
            }

            DxfBlockReference insert = Placed(db, "NUT");

            Assert.Equal(tied ? "" : "one", ValueOf(insert, "Name"));
            SetValue(insert, "Size", 20.0);
            Assert.Equal(tied ? "" : "two", ValueOf(insert, "Name"));
            SetValue(insert, "Name", "two");
            Assert.Equal("two", ValueOf(insert, "Name"));
            Assert.Equal(20.0, (double)ValueOf(insert, "Size"), 9);
            SetValue(insert, "Size", 10.0);
            Assert.Equal(tied ? "two" : "one", ValueOf(insert, "Name"));
            AssertLine(Lines(insert).Single(), 10, 0, 20, 0);
        }

        /// <summary>
        /// A block of a Width of 100, an XY parameter DX, DY of (10, 20), a polar one Reach, Swing of 100 and 0 and a point
        /// Q at (600, 0), its table to match of the columns and rows given.
        /// </summary>
        private static DxfBlockReference Matched(string columns, params double[][] rows)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "MATCHED");
            DxfLine wide = Add(block, new DxfLine(P(0, 0), P(100, 0)));
            DxfLine peg = Add(block, new DxfLine(P(200, 0), P(210, 0)));
            DxfLine arm = Add(block, new DxfLine(P(400, 0), P(500, 0)));
            DxfLine dot = Add(block, new DxfLine(P(600, 0), P(605, 0)));
            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -10, null);
            block.AddStretchAction(width, new GeoPoint2(90, -5), new GeoPoint2(110, 5), new[] { wide });
            DxfBlockXYParameter xy = block.AddXYParameter("DX", null, "DY", null, P(200, 0), P(210, 20), null, null);
            block.AddMoveAction(xy, new[] { peg });
            DxfBlockPolarParameter polar = block.AddPolarParameter(
                "Reach",
                null,
                "Swing",
                null,
                P(400, 0),
                P(500, 0),
                10,
                null,
                null
            );
            block.AddMoveAction(polar, new[] { arm });
            DxfBlockPointParameter point = block.AddPointParameter("Q", null, P(600, 0));
            block.AddMoveAction(point, new[] { dot });
            var all = new Dictionary<string, DxfBlockPropertiesTableColumn>
            {
                { "Width", DxfBlockPropertiesTableColumn.Distance(width) },
                { "DX", DxfBlockPropertiesTableColumn.X(xy) },
                { "DY", DxfBlockPropertiesTableColumn.Y(xy) },
                { "Reach", DxfBlockPropertiesTableColumn.Distance(polar) },
                { "Swing", DxfBlockPropertiesTableColumn.Angle(polar) },
                { "QX", DxfBlockPropertiesTableColumn.X(point) },
            };
            block.AddBlockPropertiesTable(
                P(0, -20),
                columns.Split(' ').Select(c => all[c]),
                rows.Select(r => new DxfBlockPropertiesTableRow(r.Cast<object>().ToArray()))
            );
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            block.SetBlockPropertiesTable(table.Name, table.Description, true, table.Columns, table.Rows);
            return Placed(db, "MATCHED");
        }

        /// <summary>Sets a property and reads those named and the row, as "160 10 20 row -1".</summary>
        private static string Sets(DxfBlockReference insert, string name, double value, params string[] read)
        {
            SetValue(insert, name, value);
            return string.Join(
                    " ",
                    read.Select(r => ((double)ValueOf(insert, r)).ToString("0.######", CultureInfo.InvariantCulture))
                )
                + " row "
                + ValueOf(insert, "Block Table1");
        }

        [Fact]
        public void AValueSetBesideOthers_StandsBesideTheRowOfTheBlocksOwnValues_NotTheFirst_AsAutoCadDid()
        {
            DxfBlockReference insert = Matched(
                "Width DX DY",
                new[] { 150.0, 12, 25 },
                new[] { 150.0, 14, 25 },
                new[] { 170.0, 14, 30 },
                new[] { 100.0, 10, 20 }
            );
            var read = new[] { "Width", "DX", "DY" };

            Assert.Equal("160 10 20 row -1", Sets(insert, "Width", 160, read));
            Assert.Equal("150 10 20 row -1", Sets(insert, "Width", 150, read));
            Assert.Equal("100 10 20 row 3", Sets(insert, "DX", 9, read));
            Assert.Equal("100 12 25 row -1", Sets(insert, "DY", 26, read));
            Assert.Equal("100 10 20 row 3", Sets(insert, "Width", 100, read));
        }

        [Fact]
        public void AnXYParameterOfBothColumns_IsTakenToTheNearestPointOfTheRows_AsAutoCadTookIt()
        {
            DxfBlockReference insert = Matched(
                "Width DX DY",
                new[] { 100.0, 10, 20 },
                new[] { 150.0, 10, 45 },
                new[] { 200.0, 12, 45 }
            );
            var read = new[] { "Width", "DX", "DY" };

            Assert.Equal("100 10 20 row 0", Sets(insert, "DX", 40, read));
            Assert.Equal("100 10 45 row -1", Sets(insert, "DY", 45, read));
            Assert.Equal("100 12 45 row -1", Sets(insert, "DX", 12, read));
            Assert.Equal("100 10 20 row 0", Sets(insert, "DY", 20, read));
            Assert.Equal("100 10 45 row -1", Sets(insert, "DY", 33, read));
            Assert.Equal("200 12 45 row 2", Sets(insert, "Width", 200, read));
        }

        [Fact]
        public void APointParameterOfOneColumn_IsTakenToItsNearestValue_TheFirstRowOfTwoAsNear_AsAutoCadTookIt()
        {
            DxfBlockReference insert = Matched(
                "Width QX",
                new[] { 200.0, 640 },
                new[] { 150.0, 640 },
                new[] { 100.0, 600 }
            );
            var read = new[] { "Width", "Q X" };

            Assert.Equal("100 640 row -1", Sets(insert, "Q X", 620, read));
            Assert.Equal("100 600 row 2", Sets(insert, "Q X", 619.99, read));
        }

        [Theory]
        [InlineData(-1.0, "100 0 row 0")]
        [InlineData(7.0, "200 5.5 row 2")]
        [InlineData(6.28, "200 5.5 row 2")]
        [InlineData(2.9, "150 1 row 1")]
        [InlineData(3.3, "200 5.5 row 2")]
        [InlineData(-7.0, "100 0 row 0")]
        public void AnAngleOfAPolarParameter_TakesTheNearestRowAsANumber_NotRoundTheCircle_AsAutoCadDid(
            double angle,
            string expected
        )
        {
            // Of the rows 0, 1 and 5.5 AutoCAD 2021 took a rotation of -1 to 5.5, and a polar parameter's to 0 (check df4).
            DxfBlockReference insert = Matched(
                "Width Swing",
                new[] { 100.0, 0 },
                new[] { 150.0, 1 },
                new[] { 200.0, 5.5 }
            );

            Assert.Equal(expected, Sets(insert, "Swing", angle, "Width", "Swing"));
        }
    }
}
