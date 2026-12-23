using System;
using System.Collections.Generic;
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
        public void AStateAnInsertShows_GoesOnBeingShownWhenRenamed_AndGivesWayToTheFirstWhenDeleted(bool delete)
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

            Assert.Equal(delete ? "Closed" : "Ajar", Swing().Value);
            int shown = insert.AnonymousBlockTableRecord.Count(e => e is DxfLine && e.Visible);
            Assert.Equal(delete ? 2 : 1, shown);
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
