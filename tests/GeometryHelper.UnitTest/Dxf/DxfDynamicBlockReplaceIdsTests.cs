using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A dynamic block whose parameters and actions are all erased and others put in their place, as the presenter's Block Editor
    /// does when a block is made dynamic anew: the graph made anew goes on above the nodes the INSERTs of the block still hold
    /// values of, so an INSERT's saved values of the old parameters match none of the new ones, whether the drawing was kept in
    /// memory, written as text and read again, or saved to a file and opened.
    /// </summary>
    public class DxfDynamicBlockReplaceIdsTests : IDisposable
    {
        private static readonly Tolerance Tol = new Tolerance(1E-6, 1E-6);
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "ghreplace" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        /// <summary>A door whose Width was set to 1 000 on its INSERT and whose parameters and actions are all erased.</summary>
        private static DxfDatabase ErasedDoor(out int highestOld)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "DOOR", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            DxfLine[] lines =
            {
                new DxfLine(new GeoPoint3(900, 0, 0), new GeoPoint3(900, 50, 0)),
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(900, 0, 0)),
                new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(900, 50, 0)),
                new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(0, 0, 0)),
            };

            foreach (DxfLine line in lines)
            {
                block.AppendEntity(line);
            }

            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(900, 0, 0),
                -90,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(850, -10), new GeoPoint2(950, 60), lines.Take(3));
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Width").Value = 1000.0;
            highestOld = DxfBlockAuthoring.Elements(block).Max(e => e.Node);

            while (DxfBlockAuthoring.Elements(block).Count > 0)
            {
                DxfDynamicBlockWriter.Erase(block, DxfBlockAuthoring.Elements(block)[0].Node);
            }

            Assert.False(block.IsDynamicBlock);
            return db;
        }

        private static void ReplaceWithHeight(DxfDatabase db)
        {
            DxfBlockTableRecord block = db.BlockTable["DOOR"];
            DxfLine top = block.OfType<DxfLine>().Single(l => l.StartPoint.Y > 49 && l.EndPoint.Y > 49);
            DxfBlockLinearParameter height = block.AddLinearParameter(
                "Height",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(0, 50, 0),
                -5,
                null
            );
            block.AddStretchAction(height, new GeoPoint2(-10, 40), new GeoPoint2(910, 60), new[] { top });
            DxfDynamicBlockRepresentation.UpdateAnonymous(block);
        }

        private static void AssertOwnValue(DxfDatabase db, int highestSaved)
        {
            DxfBlockTableRecord block = db.BlockTable["DOOR"];
            Assert.All(DxfBlockAuthoring.Elements(block), e => Assert.True(e.Node > 0));
            DxfBlockReference placed = db.ModelSpace.OfType<DxfBlockReference>().Single();
            Assert.Equal(
                50.0,
                (double)placed.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Height").Value,
                6
            );
            Assert.Contains(placed.BlockTableRecord.OfType<DxfLine>(), l =>
                !l.IsErased
                && l.StartPoint.IsEqualTo(new GeoPoint3(0, 50, 0), Tol)
                && l.EndPoint.IsEqualTo(new GeoPoint3(900, 50, 0), Tol)
            );
            Assert.DoesNotContain(placed.BlockTableRecord.OfType<DxfLine>(), l =>
                !l.IsErased && Math.Abs(l.StartPoint.Y - 1000) < 1
            );
        }

        [Fact]
        public void ReplacingEveryParameter_DoesNotGiveTheValuesOfTheOldOnesToTheNew()
        {
            DxfDatabase db = ErasedDoor(out int highest);

            ReplaceWithHeight(db);

            AssertOwnValue(db, highest);
            Assert.All(DxfBlockAuthoring.Elements(db.BlockTable["DOOR"]), e => Assert.True(e.Node > 1));
        }

        [Fact]
        public void ReplacingAfterTheDrawingIsWrittenAsTextAndReadAgain_DoesNotGiveTheValuesOfTheOldOnesToTheNew()
        {
            DxfDatabase db = DxfDatabase.Parse(ErasedDoor(out int highest).ToText());

            Assert.False(db.BlockTable["DOOR"].IsDynamicBlock);
            ReplaceWithHeight(db);

            AssertOwnValue(db, highest);
        }

        [Fact]
        public void ReplacingAfterTheDrawingIsSavedAndOpened_DoesNotGiveTheValuesOfTheOldOnesToTheNew()
        {
            Directory.CreateDirectory(_folder);
            string path = Path.Combine(_folder, "door.dxf");
            ErasedDoor(out int highest).Save(path);
            DxfDatabase db = DxfDatabase.Open(path);

            ReplaceWithHeight(db);

            AssertOwnValue(db, highest);
        }

        [Fact]
        public void TheNodesOfTheNewGraph_AreAboveTheNodesTheInsertSavedValuesOf()
        {
            DxfDatabase db = DxfDatabase.Parse(ErasedDoor(out _).ToText());
            int saved = DxfDynamicProperties.HighestSavedNode(db.BlockTable["DOOR"]);

            ReplaceWithHeight(db);

            Assert.True(saved > 0);
            Assert.All(DxfBlockAuthoring.Elements(db.BlockTable["DOOR"]), e => Assert.True(e.Node > saved));
        }
    }
}
