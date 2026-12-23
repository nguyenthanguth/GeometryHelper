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
    /// A flip beside other parameters and actions (df1). The block is a panel of four lines, (0, 0)-(100, 0)-(100, 30)-(0, 20),
    /// with a circle of the radius 5 at (80, 10), and a flip about x = 20. Every number is what AutoCAD 2021 gave the same
    /// block written by the library, setting the values itself.
    /// </summary>
    public class DxfDynamicBlockFlipBesideTests
    {
        // AutoCAD printed its points to six decimals.
        private static readonly Tolerance Printed = new Tolerance(2E-6, 1E-9);

        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        private sealed class Panel
        {
            public DxfDatabase Db { get; } = new DxfDatabase("AC1032");

            public DxfBlockTableRecord Block { get; } = new DxfBlockTableRecord { Name = "GH_FLIP" };

            public List<DxfEntity> All { get; } = new List<DxfEntity>();

            /// <summary>The right edge, the bottom, the top and the circle: what the stretch of the right end holds.</summary>
            public List<DxfEntity> Right => All.Where((e, i) => i != 3).ToList();

            public DxfEntity Circle => All[4];

            public Panel()
            {
                Db.BlockTable.Add(Block);
                DxfEntity[] made =
                {
                    new DxfLine(P(0, 0), P(100, 0)),
                    new DxfLine(P(100, 0), P(100, 30)),
                    new DxfLine(P(100, 30), P(0, 20)),
                    new DxfLine(P(0, 20), P(0, 0)),
                    new DxfCircle(P(80, 10), GeoVector3.ZAxis, 5),
                };

                foreach (DxfEntity entity in made)
                {
                    Block.AppendEntity(entity);
                    All.Add(entity);
                }
            }

            public DxfBlockLinearParameter Width() =>
                Block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -15, null);

            public void Stretch(DxfBlockLinearParameter width) =>
                Block.AddStretchAction(width, new GeoPoint2(70, -10), new GeoPoint2(130, 40), Right);

            public void Flip(string name, GeoPoint3 from, GeoPoint3 to, IEnumerable<DxfEntity> entities = null) =>
                Block.AddFlipAction(Block.AddFlipParameter(name, null, from, to), entities ?? All);

            public void Hand() => Flip("Hand", P(20, -10), P(20, 40));

            public DxfBlockReference Insert()
            {
                var insert = new DxfBlockReference(P(0, 0), Block);
                Db.ModelSpace.AppendEntity(insert);
                return insert;
            }
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference insert, string name) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name);

        private static double Value(DxfBlockReference insert, string name) =>
            Assert.IsType<double>(Property(insert, name).Value);

        private static void CircleAt(DxfBlockReference insert, double x, double y) =>
            Assert.True(
                insert.BlockTableRecord.OfType<DxfCircle>().First().Center.IsEqualTo(P(x, y), Printed),
                string.Join(" ", insert.BlockTableRecord.OfType<DxfCircle>().Select(c => c.Center.ToString()))
            );

        private static void HasLine(DxfBlockReference insert, double x1, double y1, double x2, double y2) =>
            Assert.Contains(insert.BlockTableRecord.OfType<DxfLine>(), l =>
                l.StartPoint.IsEqualTo(P(x1, y1), Printed) && l.EndPoint.IsEqualTo(P(x2, y2), Printed)
            );

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlipBesideAStretch_GivesOneShapeWhicheverIsSetFirst(bool flipFirst)
        {
            var panel = new Panel();
            panel.Stretch(panel.Width());
            panel.Hand();
            DxfBlockReference insert = panel.Insert();

            if (flipFirst)
            {
                Property(insert, "Hand").Value = (short)1;
                Property(insert, "Width").Value = 150.0;
            }
            else
            {
                Property(insert, "Width").Value = 150.0;
                Property(insert, "Hand").Value = (short)1;
            }

            CircleAt(insert, -90, 10);
            HasLine(insert, -110, 0, -110, 30);
            HasLine(insert, 40, 0, -110, 0);
            Assert.Equal(150.0, Value(insert, "Width"), 9);

            Property(insert, "Hand").Value = (short)0;
            CircleAt(insert, 130, 10);
        }

        [Fact]
        public void TwoFlipsBesideAStretch_GivenBeforeIt_MirrorWhatItMakes()
        {
            var panel = new Panel();
            panel.Hand();
            panel.Flip("Swing", P(-10, 12), P(130, 12));
            panel.Stretch(panel.Width());
            DxfBlockReference insert = panel.Insert();

            Property(insert, "Hand").Value = (short)1;
            Property(insert, "Width").Value = 150.0;
            Property(insert, "Swing").Value = (short)1;

            CircleAt(insert, -90, 14);
            HasLine(insert, -110, -6, 40, 4);

            Property(insert, "Hand").Value = (short)0;
            Property(insert, "Width").Value = 120.0;
            CircleAt(insert, 100, 14);
        }

        [Fact]
        public void TheHistoryOfAFlippedInsert_HoldsThePointsMirrored_AndTheFlipNamesItsGrip()
        {
            var panel = new Panel();
            panel.Stretch(panel.Width());
            panel.Hand();
            DxfBlockReference insert = panel.Insert();
            Property(insert, "Width").Value = 150.0;
            Property(insert, "Hand").Value = (short)1;

            DxfDBObject graph = panel.Block.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK");
            List<DxfItem> nodes = graph
                .Item.Groups.Where(g => g.TypeCode == 360)
                .Select(g => graph.Item.File.ObjectItem(g.Value))
                .ToList();
            DxfItem flip = nodes.Single(n => n.Type == "BLOCKFLIPPARAMETER");
            DxfItem grip = nodes.Single(n => n.Type == "BLOCKFLIPGRIP");
            Assert.Equal(
                grip.Groups.First(g => g.TypeCode == 90).Value.Trim(),
                flip.Groups.Last(g => g.TypeCode == 96).Value.Trim()
            );

            // The record of Width, the parameter's node 1: from (40, 0) to (-110, 0), its direction turned up.
            var records = (DxfDBDictionary)
                (
                    (DxfDBDictionary)
                        ((DxfDBDictionary)insert.ExtensionDictionary.GetAt("AcDbBlockRepresentation")).GetAt(
                            "AppDataCache"
                        )
                ).GetAt("ACAD_ENHANCEDBLOCKDATA");
            double[] numbers = ((DxfXrecord)records.GetAt("1"))
                .Data.Where(v => v.TypeCode == 10 || v.TypeCode == 20 || v.TypeCode == 30)
                .Select(v => double.Parse(v.Value, CultureInfo.InvariantCulture))
                .ToArray();
            Assert.Equal(new double[] { 40, 0, 0, -110, 0, 0, 0, 0, 1 }, numbers);
        }

        [Fact]
        public void TheFlipOfAStretch_CountsItsEntities_NotTheGripsAndActionsItCarries()
        {
            var panel = new Panel();
            panel.Stretch(panel.Width());
            panel.Hand();

            DxfBlockElement flip = DxfBlockAuthoring
                .Elements(panel.Block)
                .Single(e => e.Kind == DxfBlockElementKind.FlipAction);

            Assert.Equal(panel.All.Select(e => e.Handle), flip.Entities);
        }

        [Theory]
        [InlineData(1, "0.4")]
        [InlineData(2, "-0.4")]
        public void TheHistoryOfAMoveAndAStretch_NegatesTheirAngleOffset_WhileAnOddNumberOfFlipsMirrorsThem(
            int flips,
            string written
        )
        {
            var panel = new Panel();
            DxfBlockLinearParameter width = panel.Width();
            panel.Block.AddMoveAction(width, new[] { panel.Circle }, 1, -0.4);
            panel.Block.AddStretchAction(
                width,
                new GeoPoint2(70, -10),
                new GeoPoint2(130, 40),
                panel.All.Take(3),
                1,
                -0.4
            );
            panel.Hand();

            if (flips == 2)
            {
                panel.Flip("Swing", P(-10, 12), P(130, 12));
            }

            DxfBlockReference insert = panel.Insert();
            Property(insert, "Hand").Value = (short)1;

            if (flips == 2)
            {
                Property(insert, "Swing").Value = (short)1;
            }

            Property(insert, "Width").Value = 150.0;

            DxfDBObject graph = panel.Block.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK");
            var records = (DxfDBDictionary)
                (
                    (DxfDBDictionary)
                        ((DxfDBDictionary)insert.ExtensionDictionary.GetAt("AcDbBlockRepresentation")).GetAt(
                            "AppDataCache"
                        )
                ).GetAt("ACAD_ENHANCEDBLOCKDATA");

            foreach (
                DxfItem action in graph
                    .Item.Groups.Where(g => g.TypeCode == 360)
                    .Select(g => graph.Item.File.ObjectItem(g.Value))
                    .Where(n => n.Type == "BLOCKMOVEACTION" || n.Type == "BLOCKSTRETCHACTION")
            )
            {
                string id = action.Groups.First(g => g.TypeCode == 90).Value.Trim();
                Assert.Equal(written, ((DxfXrecord)records.GetAt(id)).Data.Single(v => v.TypeCode == 40).Value.Trim());
            }
        }

        [Fact]
        public void APointParameterAFlipHolds_IsReadAndSetWhereTheFlipShowsIt()
        {
            var panel = new Panel();
            panel.Block.AddMoveAction(panel.Block.AddPointParameter("Hole", null, P(80, 10)), new[] { panel.Circle });
            panel.Hand();
            DxfBlockReference insert = panel.Insert();

            Property(insert, "Hand").Value = (short)1;
            Assert.Equal(-40.0, Value(insert, "Hole X"), 9);
            Property(insert, "Hole X").Value = 60.0;
            CircleAt(insert, 60, 10);

            Property(insert, "Hand").Value = (short)0;
            Assert.Equal(-20.0, Value(insert, "Hole X"), 9);
            CircleAt(insert, -20, 10);
        }

        [Fact]
        public void AFlipBesideARotate_AndBesideAPolarParameter_KeepsTheirAngles()
        {
            var turned = new Panel();
            turned.Block.AddRotateAction(turned.Block.AddRotationParameter("Turn", null, P(0, 0), 40, 0), turned.All);
            turned.Hand();
            DxfBlockReference insert = turned.Insert();
            Property(insert, "Hand").Value = (short)1;
            Property(insert, "Turn").Value = Math.PI / 3;
            CircleAt(insert, 8.660254, 74.282032);
            Assert.Equal(Math.PI / 3, Value(insert, "Turn"), 9);

            var reaching = new Panel();
            DxfBlockPolarParameter polar = reaching.Block.AddPolarParameter(
                "Reach",
                null,
                "Aim",
                null,
                P(0, 0),
                P(100, 0),
                -15,
                null,
                null
            );
            reaching.Block.AddStretchAction(polar, new GeoPoint2(70, -10), new GeoPoint2(130, 40), reaching.Right);
            reaching.Hand();
            insert = reaching.Insert();
            Property(insert, "Hand").Value = (short)1;
            Property(insert, "Reach").Value = 150.0;
            Property(insert, "Aim").Value = 0.2;
            CircleAt(insert, -87.009987, 39.8004);
            Assert.Equal(0.2, Value(insert, "Aim"), 9);
            Assert.Equal(150.0, Value(insert, "Reach"), 9);
        }

        [Fact]
        public void AFlipBesideAnArray_CopiesTheMirroredWay()
        {
            var panel = new Panel();
            panel.Block.AddArrayAction(panel.Width(), new[] { panel.Circle }, 40);
            panel.Hand();
            DxfBlockReference insert = panel.Insert();
            Property(insert, "Hand").Value = (short)1;
            Property(insert, "Width").Value = 150.0;

            double[] at = insert
                .BlockTableRecord.OfType<DxfCircle>()
                .Select(c => Math.Round(c.Center.X, 6))
                .OrderBy(x => x)
                .ToArray();
            Assert.Equal(new double[] { -120, -80, -40 }, at);
        }

        [Fact]
        public void AnErasedStretch_LeavesTheFlip()
        {
            var panel = new Panel();
            panel.Stretch(panel.Width());
            panel.Hand();
            DxfDBObject graph = panel.Block.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK");
            DxfItem Node(string type) =>
                graph
                    .Item.Groups.Where(g => g.TypeCode == 360)
                    .Select(g => graph.Item.File.ObjectItem(g.Value))
                    .SingleOrDefault(n => n.Type == type);
            DxfItem action = Node("BLOCKFLIPACTION");
            string held = action.Groups.First(g => g.TypeCode == 70).Value.Trim();
            int stretch = int.Parse(Node("BLOCKSTRETCHACTION").Groups.First(g => g.TypeCode == 90).Value);

            DxfDynamicBlockWriter.Erase(panel.Block, stretch);

            Assert.Equal("2", held);
            Assert.Equal("1", Node("BLOCKFLIPACTION").Groups.First(g => g.TypeCode == 70).Value.Trim());
            DxfBlockReference insert = panel.Insert();
            Property(insert, "Hand").Value = (short)1;
            CircleAt(insert, -40, 10);
        }

        /// <summary>
        /// The ordinary door: a frame of four lines 100 by 10, the leaf (0, 0)-(0, 100) and its swing, a quarter arc of the
        /// radius 100. Width stretches the frame's right end and scales the leaf and the swing about the hinge (0, 0); Swing
        /// flips the leaf and the swing alone about y = 0, through the hinge.
        /// </summary>
        private static DxfBlockReference Door(bool flipFirst, out DxfDatabase db, out DxfBlockTableRecord block)
        {
            db = new DxfDatabase("AC1032");
            block = new DxfBlockTableRecord { Name = "GH_DOOR" };
            db.BlockTable.Add(block);
            DxfEntity[] all =
            {
                new DxfLine(P(0, -5), P(100, -5)),
                new DxfLine(P(100, -5), P(100, 5)),
                new DxfLine(P(100, 5), P(0, 5)),
                new DxfLine(P(0, 5), P(0, -5)),
                new DxfLine(P(0, 0), P(0, 100)),
                new DxfArc(P(0, 0), 100, 0, Math.PI / 2),
            };

            foreach (DxfEntity entity in all)
            {
                block.AppendEntity(entity);
            }

            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -15, null);
            DxfBlockTableRecord owner = block;
            void Swing() =>
                owner.AddFlipAction(
                    owner.AddFlipParameter("Swing", null, P(-10, 0), P(110, 0)),
                    new[] { all[4], all[5] }
                );

            if (flipFirst)
            {
                Swing();
            }

            block.AddScaleAction(width, new[] { all[4], all[5] });
            block.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 10), all.Take(3));

            if (!flipFirst)
            {
                Swing();
            }

            var insert = new DxfBlockReference(P(0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void TheOrdinaryDoor_FlipsItsLeafAndTakesItsWidth_InEitherOrder(
            bool flipAuthoredFirst,
            bool flipSetFirst
        )
        {
            DxfBlockReference insert = Door(flipAuthoredFirst, out _, out _);

            if (flipSetFirst)
            {
                Property(insert, "Swing").Value = (short)1;
                Property(insert, "Width").Value = 150.0;
            }
            else
            {
                Property(insert, "Width").Value = 150.0;
                Property(insert, "Swing").Value = (short)1;
            }

            HasLine(insert, 0, 0, 0, -150);
            HasLine(insert, 150, -5, 150, 5);
            DxfArc swing = insert.BlockTableRecord.OfType<DxfArc>().Single();
            Assert.Equal(150.0, swing.Radius, 9);

            Property(insert, "Width").Value = 80.0;
            HasLine(insert, 0, 0, 0, -80);
            HasLine(insert, 0, -5, 80, -5);
        }

        /// <summary>The record of the block's flip action: how many of the graph's nodes it carries (70) and what it works on (330).</summary>
        private static DxfItem FlipAction(DxfBlockTableRecord block)
        {
            DxfDBObject graph = block.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK");
            return graph
                .Item.Groups.Where(g => g.TypeCode == 360)
                .Select(g => graph.Item.File.ObjectItem(g.Value))
                .Single(n => n.Type == "BLOCKFLIPACTION");
        }

        private static string Carried(DxfBlockTableRecord block) =>
            FlipAction(block).Groups.First(g => g.TypeCode == 70).Value.Trim();

        [Fact]
        public void TheFlipOfAPartOfWhatAParameterMoves_CarriesNeither_HoweverTheBlockWasAuthored()
        {
            Door(true, out _, out DxfBlockTableRecord first);
            Door(false, out _, out DxfBlockTableRecord last);

            Assert.Equal("0", Carried(first));
            Assert.Equal("0", Carried(last));
        }

        [Fact]
        public void AFlipAutoCadWroteWithoutWhatItCouldCarry_IsLeftAsItIs_WhereTheBlockIsEditedElsewhere()
        {
            var panel = new Panel();
            panel.Stretch(panel.Width());
            panel.Hand();
            Assert.Equal("2", Carried(panel.Block));

            // The flip as one that lists its entities only.
            DxfItem action = FlipAction(panel.Block);
            List<DxfTypedValue> groups = action.File.TailOf(action, 0);
            int count = groups.FindIndex(g => g.TypeCode == 70);
            int end = groups.FindIndex(g => g.TypeCode == 1010);
            var written = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(70, "0"),
                new KeyValuePair<int, string>(71, panel.All.Count.ToString(CultureInfo.InvariantCulture)),
            };
            written.AddRange(panel.All.Select(e => new KeyValuePair<int, string>(330, e.Handle)));

            for (int i = end; i < groups.Count; i++)
            {
                written.Add(new KeyValuePair<int, string>(groups[i].TypeCode, groups[i].Value));
            }

            action.File.ReplaceTail(action, count, written);

            panel.Block.AddAlignmentParameter(P(0, 0), P(10, 0));

            Assert.Equal("0", Carried(panel.Block));
        }

        [Fact]
        public void AMoveAlongTheReflectionLine_WithAnAngleOffset_IsFlippedWithoutItsParameter()
        {
            var panel = new Panel();
            DxfBlockLinearParameter width = panel.Width();
            panel.Block.AddStretchAction(width, new GeoPoint2(70, -10), new GeoPoint2(130, 40), panel.All.Take(3));
            panel.Block.AddMoveAction(width, new[] { panel.Circle }, 1, Math.PI / 2);
            panel.Flip("Hand", P(20, -10), P(20, 40), new[] { panel.Circle });
            DxfBlockReference insert = panel.Insert();

            Property(insert, "Hand").Value = (short)1;
            Property(insert, "Width").Value = 150.0;
            CircleAt(insert, -40, 60);
            Property(insert, "Width").Value = 80.0;
            CircleAt(insert, -40, -10);
        }

        [Fact]
        public void TwoFlipsOfOneLine_AreGiven_AndUndoEachOther()
        {
            var panel = new Panel();
            panel.Hand();
            panel.Flip("Again", P(20, -10), P(20, 40));
            DxfBlockReference insert = panel.Insert();

            Property(insert, "Hand").Value = (short)1;
            CircleAt(insert, -40, 10);
            Property(insert, "Again").Value = (short)1;
            CircleAt(insert, 80, 10);
        }

        [Theory]
        [InlineData(0.0, true)]
        [InlineData(12.0, false)]
        public void AFlipOfAPartOfAScale_IsGiven_OnlyWithItsLineThroughTheBasePoint(double y, bool given)
        {
            var panel = new Panel();
            panel.Block.AddScaleAction(panel.Width(), new[] { panel.Circle, panel.All[1] });
            DxfBlockFlipParameter hand = panel.Block.AddFlipParameter("Hand", null, P(-10, y), P(130, y));

            if (!given)
            {
                var refused = Assert.Throws<NotSupportedException>(() =>
                    panel.Block.AddFlipAction(hand, new[] { panel.Circle })
                );
                Assert.Contains("base point of the scale", refused.Message);
                return;
            }

            panel.Block.AddFlipAction(hand, new[] { panel.Circle });
            DxfBlockReference insert = panel.Insert();
            Property(insert, "Hand").Value = (short)1;
            Property(insert, "Width").Value = 150.0;
            CircleAt(insert, 120, -15);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlipOfAnArcAStretchHoldsByOneEnd_IsRefused_EitherWayRound(bool flipFirst)
        {
            var panel = new Panel();
            var arc = new DxfArc(P(80, 10), 10, 0, Math.PI / 2);
            panel.Block.AppendEntity(arc);
            DxfBlockLinearParameter width = panel.Width();
            DxfBlockFlipParameter hand = panel.Block.AddFlipParameter("Hand", null, P(-10, 12), P(130, 12));
            void Stretch() =>
                panel.Block.AddStretchAction(width, new GeoPoint2(85, -10), new GeoPoint2(130, 15), new[] { arc });
            void Flip() => panel.Block.AddFlipAction(hand, new DxfEntity[] { arc });

            if (flipFirst)
            {
                Flip();
            }
            else
            {
                Stretch();
            }

            var refused = Assert.Throws<NotSupportedException>(() =>
            {
                if (flipFirst)
                {
                    Stretch();
                }
                else
                {
                    Flip();
                }
            });
            Assert.Contains("by one end", refused.Message);
        }

        private static DxfAttributeDefinition Tag(DxfBlockTableRecord block, GeoPoint3 at)
        {
            var tag = new DxfAttributeDefinition(at, "A1", "TAG", "p", null) { Height = 4, LockPositionInBlock = true };
            block.AppendEntity(tag);
            return tag;
        }

        private static void TagAt(DxfBlockReference insert, double x, double y)
        {
            GeoPoint3 at = insert.BlockTableRecord.OfType<DxfAttributeDefinition>().Single().Position;
            Assert.True(at.IsEqualTo(P(x, y), Printed), at.ToString());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnAttributeDefinitionTheFlipDoesNotMirror_IsScaledByTheOtherAction_AsAutoCadScalesIt(bool flipFirst)
        {
            // The ordinary door with a tag at (40, 40) that Width scales and Swing does not flip.
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "GH_DOOR" };
            db.BlockTable.Add(block);
            var leaf = new DxfLine(P(0, 0), P(0, 100));
            var swing = new DxfArc(P(0, 0), 100, 0, Math.PI / 2);
            var end = new DxfLine(P(100, -5), P(100, 5));
            block.AppendEntity(end);
            block.AppendEntity(leaf);
            block.AppendEntity(swing);
            DxfAttributeDefinition tag = Tag(block, P(40, 40));
            DxfBlockLinearParameter width = block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -15, null);
            block.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 10), new[] { end });
            block.AddScaleAction(width, new DxfEntity[] { leaf, swing, tag });
            block.AddFlipAction(
                block.AddFlipParameter("Swing", null, P(-10, 0), P(110, 0)),
                new DxfEntity[] { leaf, swing }
            );
            var insert = new DxfBlockReference(P(0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            var attribute = new DxfAttributeReference();
            attribute.SetAttributeFromBlock(tag, insert.BlockTransform);
            insert.AttributeCollection.AppendAttribute(attribute);

            if (flipFirst)
            {
                Property(insert, "Swing").Value = (short)1;
                Property(insert, "Width").Value = 150.0;
            }
            else
            {
                Property(insert, "Width").Value = 150.0;
                Property(insert, "Swing").Value = (short)1;
            }

            TagAt(insert, 60, 60);
            Assert.True(attribute.Position.IsEqualTo(P(60, 60), Printed), attribute.Position.ToString());
            Property(insert, "Width").Value = 80.0;
            TagAt(insert, 32, 32);
            HasLine(insert, 0, 0, 0, -80);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnAttributeDefinitionTheFlipDoesNotMirror_IsStretchedByTheOtherAction_AsAutoCadStretchesIt(
            bool flipFirst
        )
        {
            var panel = new Panel();
            DxfAttributeDefinition tag = Tag(panel.Block, P(40, 18));
            DxfBlockLinearParameter height = panel.Block.AddLinearParameter(
                "Height",
                null,
                P(0, 0),
                P(0, 20),
                -15,
                null
            );
            panel.Block.AddStretchAction(
                height,
                new GeoPoint2(-10, 15),
                new GeoPoint2(130, 40),
                new DxfEntity[] { panel.All[1], panel.All[2], panel.All[3], tag }
            );
            panel.Flip("Hand", P(20, -10), P(20, 40), new[] { panel.Circle, panel.All[2] });
            DxfBlockReference insert = panel.Insert();

            if (flipFirst)
            {
                Property(insert, "Hand").Value = (short)1;
                Property(insert, "Height").Value = 50.0;
            }
            else
            {
                Property(insert, "Height").Value = 50.0;
                Property(insert, "Hand").Value = (short)1;
            }

            TagAt(insert, 40, 48);
            HasLine(insert, -60, 60, 40, 50);
            Property(insert, "Height").Value = 30.0;
            TagAt(insert, 40, 28);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(Math.PI)]
        public void AnAngleOffsetSetAfterwards_AlongTheReflectionLine_IsTaken(double offset)
        {
            var panel = PanelWithAMoveFlipped(out DxfBlockElement move);

            DxfBlockAuthoring.SetAngleOffset(move, offset);

            DxfBlockReference insert = panel.Insert();
            Property(insert, "Hand").Value = (short)1;
            Property(insert, "Width").Value = 150.0;
            Assert.Equal(150.0, Value(insert, "Width"), 9);
        }

        [Fact]
        public void AnAngleOffsetSetAfterwards_ThatWouldMakeTheOrderTell_IsRefused_NothingChanged()
        {
            var panel = PanelWithAMoveFlipped(out DxfBlockElement move);
            string before = panel.Db.ToText();

            var refused = Assert.Throws<NotSupportedException>(() =>
                DxfBlockAuthoring.SetAngleOffset(move, Math.PI / 2)
            );

            Assert.Contains("put the reflection line along the move", refused.Message);
            Assert.Equal(before, panel.Db.ToText());
        }

        /// <summary>Width stretches three lines and moves the circle, which Hand alone flips, about a line along the move.</summary>
        private static Panel PanelWithAMoveFlipped(out DxfBlockElement move)
        {
            var panel = new Panel();
            DxfBlockLinearParameter width = panel.Width();
            panel.Block.AddStretchAction(width, new GeoPoint2(70, -10), new GeoPoint2(130, 40), panel.All.Take(3));
            panel.Block.AddMoveAction(width, new[] { panel.Circle });
            panel.Flip("Hand", P(-10, 12), P(130, 12), new[] { panel.Circle });
            move = DxfBlockAuthoring.Elements(panel.Block).Single(e => e.Kind == DxfBlockElementKind.Move);
            return panel;
        }

        /// <summary>
        /// The panel of h4 to h7 without its flips: a stretch by Width (h4, h5), a move of the circle by a point (h6) or a turn of
        /// everything (h7).
        /// </summary>
        private static Panel Unflipped(string kind)
        {
            var panel = new Panel();

            if (kind == "h6")
            {
                panel.Block.AddMoveAction(
                    panel.Block.AddPointParameter("Hole", null, P(80, 10)),
                    new[] { panel.Circle }
                );
            }
            else if (kind == "h7")
            {
                panel.Block.AddRotateAction(panel.Block.AddRotationParameter("Turn", null, P(10, 5), 40, 0), panel.All);
            }
            else
            {
                panel.Stretch(panel.Width());
            }

            return panel;
        }

        /// <summary>The same with a flip of everything about x = 20 and, for h5, a second one about y = 12: each holds the parameter.</summary>
        private static Panel Flipped(string kind)
        {
            Panel panel = Unflipped(kind);
            panel.Hand();

            if (kind == "h5")
            {
                panel.Flip("Swing", P(-10, 12), P(130, 12));
            }

            return panel;
        }

        private static DxfBlockElement Parameter(Panel panel) =>
            DxfBlockAuthoring.Elements(panel.Block).First(e => e.IsParameter && e.Kind != DxfBlockElementKind.Flip);

        private static void Chain(Panel panel) => DxfBlockAuthoring.SetChainActions(Parameter(panel), true);

        private static void RefusedForItsChain(Action call)
        {
            var refused = Assert.Throws<NotSupportedException>(call);
            Assert.Contains("Chain actions", refused.Message);
        }

        [Theory]
        [InlineData("h4")]
        [InlineData("h5")]
        [InlineData("h6")]
        [InlineData("h7")]
        public void AFlipOfAParameterThatChainsItsActions_IsRefusedAsItIsWritten(string kind)
        {
            // The parameter chains first, then the flip is given.
            Panel panel = Unflipped(kind);
            Chain(panel);
            DxfBlockFlipParameter hand = panel.Block.AddFlipParameter("Hand", null, P(20, -10), P(20, 40));
            string before = panel.Db.ToText();

            RefusedForItsChain(() => panel.Block.AddFlipAction(hand, panel.All));

            Assert.Equal(before, panel.Db.ToText());
        }

        [Fact]
        public void AnActionOfAChainingParameter_GivenAfterTheFlipOfAllItMoves_IsRefused()
        {
            var panel = new Panel();
            DxfBlockLinearParameter width = panel.Width();
            DxfBlockAuthoring.SetChainActions(Parameter(panel), true);
            panel.Hand();
            string before = panel.Db.ToText();

            RefusedForItsChain(() => panel.Stretch(width));

            Assert.Equal(before, panel.Db.ToText());
        }

        [Theory]
        [InlineData("h4")]
        [InlineData("h5")]
        [InlineData("h6")]
        [InlineData("h7")]
        public void ChainActionsSetOnAParameterAFlipHolds_IsRefused_NothingChanged(string kind)
        {
            Panel panel = Flipped(kind);
            string before = panel.Db.ToText();

            RefusedForItsChain(() => Chain(panel));

            Assert.Equal(before, panel.Db.ToText());
        }

        [Theory]
        [InlineData("h4", "Width", 150.0)]
        [InlineData("h5", "Width", 150.0)]
        [InlineData("h6", "Hole X", 60.0)]
        [InlineData("h7", "Turn", 0.5)]
        public void AChainingParameterAFlipHolds_FromAnotherWriter_IsRead_AndRefusedAtSet(
            string kind,
            string name,
            double value
        )
        {
            Panel panel = Flipped(kind);

            // Chain actions written past the library's own setter, which refuses it.
            DxfItem node = Parameter(panel).Item;
            List<DxfTypedValue> groups = node.File.TailOf(node, 0);
            int from = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockParameter");
            int at = groups.FindIndex(from, g => g.TypeCode == 281);
            List<KeyValuePair<int, string>> written = groups
                .Skip(at)
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                .ToList();
            written[0] = new KeyValuePair<int, string>(281, "1");
            node.File.ReplaceTail(node, at, written);

            DxfBlockReference insert = panel.Insert();
            Assert.NotNull(Property(insert, name).Value);
            RefusedForItsChain(() => Property(insert, name).Value = value);
        }

        [Fact]
        public void AChainingParameterTheFlipDoesNotHold_IsTaken_AsAutoCadSetsIt()
        {
            // h8: the flip of the circle alone, which Width does not stretch.
            var part = new Panel();
            part.Stretch(part.Width());
            part.Flip("Hand", P(-10, 12), P(130, 12), new[] { part.Circle });
            Chain(part);
            DxfBlockReference insert = part.Insert();
            Property(insert, "Hand").Value = (short)1;
            Property(insert, "Width").Value = 150.0;
            CircleAt(insert, 130, 14);
            Property(insert, "Width").Value = 70.0;
            CircleAt(insert, 50, 14);

            // hc: a flip of what no action holds.
            var apart = new Panel();
            apart.Block.AddStretchAction(
                apart.Width(),
                new GeoPoint2(90, -10),
                new GeoPoint2(130, 40),
                apart.All.Take(3)
            );
            apart.Flip("Hand", P(80, 0), P(90, 20), new[] { apart.Circle });
            Chain(apart);
            insert = apart.Insert();
            Property(insert, "Hand").Value = (short)1;
            Property(insert, "Width").Value = 150.0;
            CircleAt(insert, 88, 6);
            HasLine(insert, 0, 0, 150, 0);
        }

        [Fact]
        public void ChainActionsOnFlipParameters_AreTaken_AsAutoCadSetsThem()
        {
            // hf: two flips of everything, each holding the other's parameter.
            var panel = new Panel();
            panel.Stretch(panel.Width());
            panel.Hand();
            panel.Flip("Swing", P(-10, 12), P(130, 12));

            foreach (
                DxfBlockElement flip in DxfBlockAuthoring
                    .Elements(panel.Block)
                    .Where(e => e.Kind == DxfBlockElementKind.Flip)
                    .ToList()
            )
            {
                DxfBlockAuthoring.SetChainActions(flip, true);
            }

            DxfBlockReference insert = panel.Insert();
            Property(insert, "Hand").Value = (short)1;
            Property(insert, "Width").Value = 150.0;
            Property(insert, "Swing").Value = (short)1;
            CircleAt(insert, -90, 14);
            HasLine(insert, -110, -6, 40, 4);
        }

        private static readonly string[] Kinds =
        {
            "stretch",
            "stretchAll",
            "scale",
            "move",
            "turn",
            "polar",
            "polarStretch",
            "array",
            "point",
            "xy",
        };

        /// <summary>
        /// Every block of a flip and one action the writer takes, Chain actions on or off, out of a line, a top line, a circle, an attribute definition and
        /// an arc, with the flip line upright, through the base points and above them, and every angle offset it then takes, has
        /// each of its values set to and fro: what is written is what can be set.
        /// </summary>
        [Fact]
        public void EveryBlockWithAFlipTheWriterTakes_CanBeSet()
        {
            int[] masks = { 1, 3, 4, 8, 12, 16, 31 };
            var failed = new List<string>();
            int taken = 0;

            foreach (string kind in Kinds)
            {
                foreach (int acted in masks)
                {
                    foreach (int flipped in masks)
                    {
                        for (int line = 0; line < 9; line++)
                        {
                            // Chain actions off, turned on before the flip, turned on after it.
                            string result = SetToAndFro(kind, acted, flipped, line % 3, line / 3);

                            if (result == null)
                            {
                                continue;
                            }

                            taken++;

                            if (result.Length > 0)
                            {
                                failed.Add(
                                    kind + " acted=" + acted + " flipped=" + flipped + " case=" + line + " " + result
                                );
                            }
                        }
                    }
                }
            }

            Assert.Empty(failed);
            Assert.True(taken > 500, taken.ToString(CultureInfo.InvariantCulture));
        }

        private static void ChainAll(DxfBlockTableRecord block)
        {
            foreach (DxfBlockElement element in DxfBlockAuthoring.Elements(block))
            {
                if (element.IsParameter && element.Kind != DxfBlockElementKind.Flip)
                {
                    DxfBlockAuthoring.SetChainActions(element, true);
                }
            }
        }

        /// <summary>Null where the writer refuses the block, empty where every value is set, else what refused a value.</summary>
        private static string SetToAndFro(string kind, int acted, int flipped, int line, int chain)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "GH_SWEEP" };
            db.BlockTable.Add(block);
            DxfEntity[] all =
            {
                new DxfLine(P(100, 0), P(100, 30)),
                new DxfLine(P(100, 30), P(0, 20)),
                new DxfCircle(P(80, 10), GeoVector3.ZAxis, 5),
                new DxfAttributeDefinition(P(80, 18), "A", "TAG", "p", null) { Height = 4, LockPositionInBlock = true },
                new DxfArc(P(80, 10), 10, 0, Math.PI / 2),
            };

            foreach (DxfEntity entity in all)
            {
                block.AppendEntity(entity);
            }

            List<DxfEntity> Of(int mask) => all.Where((e, i) => (mask & (1 << i)) != 0).ToList();
            var low = new GeoPoint2(75, -10);
            var high = new GeoPoint2(130, 45);
            DxfBlockLinearParameter Width() => block.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -15, null);
            DxfBlockPolarParameter Reach() =>
                block.AddPolarParameter("Reach", null, "Aim", null, P(0, 0), P(100, 0), -15, null, null);

            try
            {
                switch (kind)
                {
                    case "stretch":
                        block.AddStretchAction(Width(), low, high, Of(acted));
                        break;
                    case "stretchAll":
                        block.AddStretchAction(Width(), new GeoPoint2(-20, -20), new GeoPoint2(140, 60), Of(acted));
                        break;
                    case "scale":
                        block.AddScaleAction(Width(), Of(acted));
                        break;
                    case "move":
                        block.AddMoveAction(Width(), Of(acted));
                        break;
                    case "turn":
                        block.AddRotateAction(block.AddRotationParameter("Turn", null, P(0, 0), 40, 0), Of(acted));
                        break;
                    case "polar":
                        block.AddStretchAction(Reach(), low, high, Of(acted));
                        break;
                    case "polarStretch":
                        block.AddPolarStretchAction(Reach(), low, high, Of(acted), new DxfEntity[0]);
                        break;
                    case "array":
                        block.AddArrayAction(Width(), Of(acted), 40);
                        break;
                    case "point":
                        block.AddMoveAction(block.AddPointParameter("Hole", null, P(80, 10)), Of(acted));
                        break;
                    default:
                        block.AddMoveAction(
                            block.AddXYParameter("Box", null, "BoxY", null, P(0, 0), P(100, 30), null, null),
                            Of(acted)
                        );
                        break;
                }

                if (chain == 1)
                {
                    ChainAll(block);
                }

                double y = line == 1 ? 0 : 12;
                block.AddFlipAction(
                    block.AddFlipParameter(
                        "Hand",
                        null,
                        line == 0 ? P(20, -10) : P(-10, y),
                        line == 0 ? P(20, 40) : P(130, y)
                    ),
                    Of(flipped)
                );
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is ArgumentException)
            {
                return null;
            }

            if (chain == 2)
            {
                try
                {
                    ChainAll(block);
                }
                catch (NotSupportedException) { }
            }

            foreach (DxfBlockElement element in DxfBlockAuthoring.Elements(block))
            {
                if (element.Kind == DxfBlockElementKind.Move || element.Kind == DxfBlockElementKind.Stretch)
                {
                    try
                    {
                        DxfBlockAuthoring.SetAngleOffset(element, Math.PI / 2);
                    }
                    catch (NotSupportedException) { }
                }
            }

            var insert = new DxfBlockReference(P(0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            DxfDynamicBlockReferenceProperty Get(string name) => Property(insert, name);

            try
            {
                var names = insert
                    .DynamicBlockReferencePropertyCollection.Where(p =>
                        !p.ReadOnly && (p.Value is double || p.Value is short)
                    )
                    .Select(p => p.PropertyName)
                    .ToList();
                Dictionary<string, object> was = names.ToDictionary(n => n, n => Get(n).Value);

                for (int round = 0; round < 3; round++)
                {
                    foreach (string name in names)
                    {
                        object value = Get(name).Value;
                        Get(name).Value =
                            value is short state ? (object)(short)(1 - state)
                            : round == 1 ? was[name]
                            : (double)value * 1.2 + 0.3;
                    }
                }

                return names.Count > 1 ? "" : "has " + names.Count + " values";
            }
            catch (NotSupportedException ex)
            {
                return ex.Message;
            }
        }

        [Fact]
        public void AStretchPolygonThatCrossesItself_IsRefused_NothingWritten()
        {
            var panel = new Panel();
            DxfBlockLinearParameter width = panel.Width();
            string before = panel.Db.ToText();

            Assert.Throws<ArgumentException>(() =>
                panel.Block.AddStretchWithin(
                    width,
                    // The side from (60, 60) to (60, 30) crosses the one from (130, 40) to (40, 40).
                    new[]
                    {
                        new GeoPoint2(70, -10),
                        new GeoPoint2(130, -10),
                        new GeoPoint2(130, 40),
                        new GeoPoint2(40, 40),
                        new GeoPoint2(60, 60),
                        new GeoPoint2(60, 30),
                        new GeoPoint2(70, 30),
                    },
                    panel.Right,
                    1,
                    0
                )
            );
            Assert.Equal(before, panel.Db.ToText());
        }

        [Fact]
        public void AFlipOfAPartOfAStretch_AndTwoFlipsAtASlant_AreRefused()
        {
            var panel = new Panel();
            panel.Stretch(panel.Width());
            string before;
            DxfBlockFlipParameter hand = panel.Block.AddFlipParameter("Hand", null, P(20, -10), P(20, 40));
            before = panel.Db.ToText();
            Assert.Throws<NotSupportedException>(() => panel.Block.AddFlipAction(hand, new[] { panel.Circle }));
            Assert.Equal(before, panel.Db.ToText());

            var slant = new Panel();
            slant.Hand();
            DxfBlockFlipParameter other = slant.Block.AddFlipParameter("Swing", null, P(0, -10), P(30, 40));
            before = slant.Db.ToText();
            Assert.Throws<NotSupportedException>(() => slant.Block.AddFlipAction(other, slant.All));
            Assert.Equal(before, slant.Db.ToText());
        }
    }
}
