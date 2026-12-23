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
    /// A dynamic block edited where it is: an action given other entities or another frame in its record
    /// (<c>DxfDynamicBlockWriter.Reselect</c>), a visibility state renamed or deleted that INSERTs show, a block whose
    /// parameters are all gone, and a tag that names another handle. The block is a door 900 by 50 of two sides and an
    /// attribute definition.
    /// </summary>
    public class DxfDynamicBlockEditTests
    {
        private const string App = "AcDbBlockRepETag";

        private static DxfDatabase Door(out DxfBlockTableRecord block, out DxfBlockReference insert)
        {
            var db = new DxfDatabase("AC1032");
            block = new DxfBlockTableRecord { Name = "DOOR", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(900, 0, 0), new GeoPoint3(900, 50, 0)));
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(900, 0, 0)));
            block.AppendEntity(
                new DxfAttributeDefinition(new GeoPoint3(900, 10, 0), "D1", "MARK", "Mark", null)
                {
                    LockPositionInBlock = true,
                }
            );
            insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            return db;
        }

        private static List<DxfEntity> Of(DxfBlockTableRecord block) => block.ToList();

        private static DxfBlockElement Action(DxfBlockTableRecord block) =>
            DxfBlockAuthoring.Elements(block).Single(e => !e.IsParameter);

        private static string Record(DxfBlockTableRecord block, string type) =>
            string.Join(
                " ",
                DxfDynamicBlockWriter.NodeOf(block, type).Groups.Select(g => g.TypeCode + "=" + g.Value?.Trim())
            );

        private static DxfBlockTableRecord Stretching(out DxfBlockReference insert)
        {
            Door(out DxfBlockTableRecord block, out insert);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(900, 0, 0),
                -90,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(850, -10), new GeoPoint2(950, 60), Of(block));
            return block;
        }

        [Fact]
        public void TheSameEntities_LeaveTheRecordAsItWas()
        {
            DxfBlockTableRecord block = Stretching(out _);
            string before = Record(block, "BLOCKSTRETCHACTION");
            List<DxfEntity> entities = Of(block);

            DxfDynamicBlockWriter.Reselect(
                block,
                Action(block).Node,
                new[] { entities[0].Handle, entities[1].Handle },
                null,
                false
            );

            Assert.Equal(before, Record(block, "BLOCKSTRETCHACTION"));
        }

        [Fact]
        public void AnEntityTakenOut_GoesWithItsPoints_AndTheAttributeDefinitionStays()
        {
            DxfBlockTableRecord block = Stretching(out _);
            List<DxfEntity> entities = Of(block);

            DxfDynamicBlockWriter.Reselect(block, Action(block).Node, new[] { entities[0].Handle }, null, false);

            Assert.Equal(new[] { entities[0].Handle, entities[2].Handle }, Action(block).Entities);
            string record = Record(block, "BLOCKSTRETCHACTION");
            Assert.DoesNotContain("331=" + entities[1].Handle + " ", record);
            Assert.Contains("331=" + entities[2].Handle + " 74=1 94=0", record);
            Assert.Contains(" 73=2 ", record);
        }

        [Fact]
        public void AFrameOfAStretchThatHoldsAnAttributeDefinition_IsRefused()
        {
            DxfBlockTableRecord block = Stretching(out _);
            string before = Record(block, "BLOCKSTRETCHACTION");
            List<DxfEntity> entities = Of(block);
            DxfItem written = DxfDynamicBlockWriter.NodeOf(block, "BLOCKSTRETCHACTION");

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() =>
                DxfDynamicBlockWriter.Reselect(
                    block,
                    Action(block).Node,
                    new[] { entities[0].Handle, entities[1].Handle },
                    written,
                    true
                )
            );

            Assert.Contains("attribute definition", refused.Message);
            Assert.Equal(before, Record(block, "BLOCKSTRETCHACTION"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStateAnInsertShows_GivesWayToTheFirstWhenRenamedOrDeleted(bool delete)
        {
            Door(out DxfBlockTableRecord block, out DxfBlockReference insert);
            List<DxfEntity> entities = Of(block);
            block.AddVisibilityParameter(
                "Swing",
                "",
                new GeoPoint3(0, 100, 0),
                new[]
                {
                    new DxfBlockVisibilityState("Closed", new[] { entities[0], entities[1] }),
                    new DxfBlockVisibilityState("Open", new[] { entities[0] }),
                }
            );
            DxfDynamicBlockReferenceProperty Swing() =>
                insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Swing");
            Swing().Value = "Open";

            if (delete)
            {
                DxfBlockVisibility.Delete(block, "Open");
            }
            else
            {
                DxfBlockVisibility.Rename(block, "Open", "Ajar");
            }

            DxfDynamicBlockRepresentation.UpdateAnonymous(block);

            Assert.Equal("Closed", Swing().Value);
            int shown = insert.AnonymousBlockTableRecord.Count(e => e is DxfLine && e.Visible);
            Assert.Equal(2, shown);
        }

        [Fact]
        public void ABlockDynamicNoMore_IsPlacedItselfAgain_WithTheAttributesKept()
        {
            DxfBlockTableRecord block = Stretching(out DxfBlockReference insert);
            insert.AppendAttribute(new DxfAttributeReference(new GeoPoint3(900, 10, 0), "M7", "MARK", null));
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Width").Value = 1000.0;
            Assert.NotEqual(block.Name, insert.Name);

            DxfDynamicBlockWriter.Erase(block, DxfBlockAuthoring.Elements(block).Single(e => e.IsParameter).Node);
            Assert.False(block.IsDynamicBlock);
            DxfDynamicBlockRepresentation.Release(block);

            Assert.Equal(block.Name, insert.Name);
            Assert.False(insert.ExtensionDictionary?.Contains("AcDbBlockRepresentation") ?? false);
            Assert.Equal("M7", insert.AttributeCollection.Single().TextString);
        }

        [Fact]
        public void ATagThatNamesNothing_StaysAsItIs()
        {
            DxfBlockTableRecord block = Stretching(out _);
            var mark = (DxfAttributeDefinition)Of(block)[2];
            DxfTypedValue[] tag = mark.GetXDataForApplication(App)
                .Select(g => g.TypeCode == 1005 ? new DxfTypedValue(1005, "0") : g)
                .ToArray();
            mark.XData = tag;

            DxfDynamicBlockWriter.Tag(block);

            Assert.Equal("0", mark.GetXDataForApplication(App).Single(g => g.TypeCode == 1005).Value);
        }

        /// <summary>Gives the groups of the node of a type as the change makes them, for what the writer does not write.</summary>
        private static void Patch(DxfBlockTableRecord block, string type, Func<string, string> change)
        {
            DxfItem node = DxfDynamicBlockWriter.NodeOf(block, type);
            string groups = change(
                string.Join("\n", block.File.TailOf(node, 0).Select(g => g.TypeCode + "=" + g.Value?.Trim()))
            );
            block.File.ReplaceTail(
                node,
                0,
                groups
                    .Split('\n')
                    .Select(line => line.Split(new[] { '=' }, 2))
                    .Select(p => new KeyValuePair<int, string>(int.Parse(p[0], CultureInfo.InvariantCulture), p[1]))
                    .ToList()
            );
        }

        private static string Swapped(string record, string was, string now)
        {
            int at = record.IndexOf(was, StringComparison.Ordinal);
            Assert.True(at >= 0, was + " is not in " + record);
            return record.Substring(0, at) + now + record.Substring(at + was.Length);
        }

        private static void Change(DxfBlockTableRecord block, string type, params DxfEntity[] entities)
        {
            DxfItem node = DxfDynamicBlockWriter.NodeOf(block, type);
            DxfBlockElement action = DxfBlockAuthoring.Elements(block).Single(e => !e.IsParameter);
            DxfDynamicBlockWriter.Reselect(block, action.Node, entities.Select(e => e.Handle).ToList(), null, false);
        }

        private static DxfBlockLinearParameter Width(DxfBlockTableRecord block) =>
            block.AddLinearParameter("Width", "", new GeoPoint3(0, 0, 0), new GeoPoint3(900, 0, 0), -90, null);

        // Each test below: one thing an action holds that adding it anew over other entities would lose. The record is
        // compared whole, with only the count and the entity taken out changed.

        [Fact]
        public void AStretchKeepsTheParameterItCarries()
        {
            DxfBlockTableRecord block = Stretching(out _);
            List<DxfEntity> e = Of(block);
            string id = DxfBlockAuthoring
                .Elements(block)
                .Single(x => x.IsParameter)
                .Node.ToString(CultureInfo.InvariantCulture);
            Patch(block, "BLOCKSTRETCHACTION", g =>
                Swapped(
                    Swapped(g, "70=0\n71=", "70=1\n91=" + id + "\n71="),
                    "\n75=0\n",
                    "\n75=1\n95=" + id + "\n76=1\n94=0\n"
                )
            );
            string before = Record(block, "BLOCKSTRETCHACTION");

            Change(block, "BLOCKSTRETCHACTION", e[0]);

            string expected = Swapped(before, "71=3", "71=2");
            expected = Swapped(expected, " 330=" + e[1].Handle, "");
            expected = Swapped(expected, "73=3", "73=2");
            expected = Swapped(expected, " 331=" + e[1].Handle + " 74=1 94=1", "");
            string after = Record(block, "BLOCKSTRETCHACTION");
            Assert.Contains(" 91=" + id + " ", after);
            Assert.Contains(" 95=" + id + " 76=1 94=0 ", after);
            Assert.Equal(expected, after);
        }

        [Fact]
        public void AMoveKeepsTheAttributeDefinitionItHolds()
        {
            Door(out DxfBlockTableRecord block, out _);
            List<DxfEntity> e = Of(block);
            block.AddMoveAction(Width(block), e);
            string before = Record(block, "BLOCKMOVEACTION");

            Change(block, "BLOCKMOVEACTION", e[0]);

            string expected = Swapped(Swapped(before, "71=3", "71=2"), " 330=" + e[1].Handle, "");
            string after = Record(block, "BLOCKMOVEACTION");
            Assert.Contains("330=" + e[2].Handle + " ", after);
            Assert.Equal(expected, after);
        }

        [Theory]
        [InlineData("BLOCKSCALEACTION")]
        [InlineData("BLOCKROTATEACTION")]
        public void AScaleAndARotateKeepTheirIndependentBase(string type)
        {
            Door(out DxfBlockTableRecord block, out _);
            List<DxfEntity> e = Of(block);

            if (type == "BLOCKSCALEACTION")
            {
                block.AddScaleAction(Width(block), e.Take(2));
            }
            else
            {
                block.AddRotateAction(
                    block.AddRotationParameter("Turn", "", new GeoPoint3(0, 0, 0), 100, 0, null),
                    e.Take(2)
                );
            }

            Patch(block, type, g => Swapped(g, "280=1\n1012=0\n1022=0", "280=0\n1012=5\n1022=7"));
            string before = Record(block, type);

            Change(block, type, e[0]);

            string expected = Swapped(Swapped(before, "71=2", "71=1"), " 330=" + e[1].Handle, "");
            string after = Record(block, type);
            Assert.Contains("280=0 1012=5 1022=7 ", after);
            Assert.Equal(expected, after);
        }

        [Fact]
        public void AMoveOfAnXyParameterKeepsItsDistanceType()
        {
            Door(out DxfBlockTableRecord block, out _);
            List<DxfEntity> e = Of(block);
            DxfBlockXYParameter panel = block.AddXYParameter(
                "Panel",
                "",
                "Rise",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(200, 50, 0)
            );
            block.AddMoveAction(panel, e.Take(2));

            // 280 of the action is its distance type, 1 for the X distance alone.
            Patch(block, "BLOCKMOVEACTION", g => Swapped(g, "\n280=0", "\n280=1"));
            string before = Record(block, "BLOCKMOVEACTION");

            Change(block, "BLOCKMOVEACTION", e[0]);

            string expected = Swapped(Swapped(before, "71=2", "71=1"), " 330=" + e[1].Handle, "");
            string after = Record(block, "BLOCKMOVEACTION");
            Assert.EndsWith("280=1", after);
            Assert.Equal(expected, after);
        }

        [Fact]
        public void APolarStretchKeepsItsMultiplierAndOffset()
        {
            Door(out DxfBlockTableRecord block, out _);
            List<DxfEntity> e = Of(block);
            DxfBlockPolarParameter reach = block.AddPolarParameter(
                "Reach",
                "",
                "Turn",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(900, 0, 0),
                -90,
                null,
                null
            );
            block.AddPolarStretchAction(
                reach,
                new GeoPoint2(850, -10),
                new GeoPoint2(950, 60),
                e.Take(2),
                new DxfEntity[0]
            );

            // 141 is the multiplier and 140 the angle offset in radians.
            Patch(block, "BLOCKPOLARSTRETCHACTION", g => Swapped(g, "141=1.0\n140=0.0", "141=2.0\n140=0.5"));
            string before = Record(block, "BLOCKPOLARSTRETCHACTION");

            Change(block, "BLOCKPOLARSTRETCHACTION", e[0]);

            string after = Record(block, "BLOCKPOLARSTRETCHACTION");
            Assert.Contains("141=2.0 140=0.5 ", after);
            string entry = System
                .Text.RegularExpressions.Regex.Match(before, " 332=" + e[1].Handle + " 75=\\d+( 76=\\d+)*")
                .Value;
            string expected = Swapped(Swapped(before, "71=2", "71=1"), " 330=" + e[1].Handle, "");
            expected = Swapped(Swapped(expected, "74=2", "74=1"), entry, "");
            Assert.Equal(expected, after);
        }

        [Fact]
        public void ACopyWhoseSourceIsGone_KeepsTheTagAndIsGivenItsOwnHandle()
        {
            DxfBlockTableRecord block = Stretching(out _);
            var side = (DxfLine)Of(block)[0];
            DxfTypedValue[] tag = side.GetXDataForApplication(App).ToArray();
            var copy = new DxfLine(new GeoPoint3(500, 0, 0), new GeoPoint3(500, 50, 0));
            block.AppendEntity(copy);
            copy.XData = tag;
            side.Erase();

            DxfDynamicBlockWriter.Tag(block);

            IReadOnlyList<DxfTypedValue> now = copy.GetXDataForApplication(App);
            Assert.Equal(tag.Single(g => g.TypeCode == 1071).Value, now.Single(g => g.TypeCode == 1071).Value);
            Assert.Equal(copy.Handle, now.Single(g => g.TypeCode == 1005).Value);
        }
    }
}
