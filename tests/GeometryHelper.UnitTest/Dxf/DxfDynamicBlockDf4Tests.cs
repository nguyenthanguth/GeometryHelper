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
    /// flips mirror (the Door). The library writes none of these, so each block is built by it and its nodes are edited.
    /// </summary>
    public class DxfDynamicBlockDf4Tests
    {
        private static readonly Tolerance Exact = new Tolerance(1E-9, 1E-9);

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

        private static DxfBlockReference Placed(DxfDatabase db, string name)
        {
            db.ModelSpace.AppendEntity(new DxfBlockReference(P(0, 0), db.BlockTable[name]));
            return DxfDatabase.Parse(db.ToText()).ModelSpace.OfType<DxfBlockReference>().Single();
        }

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
        /// by half that carries the flip's reflection line, and a base point parameter at (0, 0) the flip mirrors.
        /// </summary>
        private static DxfBlockReference Door(bool flipHoldsTheMove = false)
        {
            DxfBlockTableRecord block = Block(out DxfDatabase db, "DOOR");
            DxfLine jamb = Add(block, new DxfLine(P(750, 0), P(750, -100)));
            DxfLine leaf = Add(block, new DxfLine(P(0, 0), P(750, 300)));
            DxfLine mark = Add(block, new DxfLine(P(10, 10), P(20, 10)));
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
            block.AddBasePointParameter(P(0, 0));
            Carries(move, Node(block, "BLOCKFLIPPARAMETER"));
            DxfItem flip = Node(block, "BLOCKFLIPACTION");
            Carries(flip, Node(block, "BLOCKBASEPOINTPARAMETER"));
            // The writer had the flip hold the move for the mark the two shared.
            if (!flipHoldsTheMove)
            {
                LetsGo(flip, move);
            }

            return Placed(db, "DOOR");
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
    }
}
