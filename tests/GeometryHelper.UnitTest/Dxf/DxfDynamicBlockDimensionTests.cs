using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The dimensions a dynamic block's anonymous block holds: no two dimensions name one <c>*D</c> block, which AutoCAD 2021
    /// refuses in a DXF ("Invalid dimension block name."), as it renames the blocks it names itself when it reads them.
    /// </summary>
    public class DxfDynamicBlockDimensionTests
    {
        private const string ConstraintLayer = "*ADSK_CONSTRAINTS";

        private static DxfRotatedDimension Dimension(DxfDatabase db, DxfBlockTableRecord block, double y, string layer)
        {
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, y + 20, 0), new GeoPoint3(900, y + 20, 0)));
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, y, 0),
                new GeoPoint3(900, y, 0),
                new GeoPoint3(900, y + 20, 0),
                string.Empty,
                null
            )
            {
                DimBlock = picture,
            };

            block.AppendEntity(dimension);

            if (layer != null)
            {
                PutOn(dimension, layer);
            }

            return dimension;
        }

        // AutoCAD's hidden layer of dynamic constraints, whose name the layer table refuses: written as the app writes it.
        private static void PutOn(DxfDimension dimension, string layer)
        {
            DxfDatabase db = dimension.Item.File.Database;

            if (!db.LayerTable.Has(layer))
            {
                db.File.AddTableRecord("LAYER", "AcDbLayerTableRecord", b =>
                {
                    b.Group(2, layer);
                    b.Group(70, "0");
                    b.Group(62, "7");
                    b.Group(6, "Continuous");
                    b.Group(370, "-3");
                    b.Group(390, db.LayerTable["0"].Item.Groups.First(g => g.TypeCode == 390).Value);
                });
            }

            dimension.Layer = "0";
            IReadOnlyList<DxfTypedValue> groups = dimension.Item.Groups;
            int at = Enumerable.Range(0, groups.Count).First(i => groups[i].TypeCode == 8);
            db.File.SetValueAt(dimension.Item, at, layer);
        }

        /// <summary>A block 900 wide that stretches, a dimension along its line, and an INSERT of it.</summary>
        private static DxfDatabase Stretching(
            out DxfBlockReference insert,
            string layer = null,
            string version = "AC1032"
        )
        {
            var db = new DxfDatabase(version);

            // A block name of the drawing's own, so that the picture of the definition is not the first of its letter.
            var block = new DxfBlockTableRecord { Name = "W" };
            db.BlockTable.Add(block);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(900, 0, 0));
            block.AppendEntity(line);
            DxfRotatedDimension dimension = Dimension(db, block, 0, layer);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(900, 0, 0),
                -90,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(850, -10), new GeoPoint2(950, 60), new DxfEntity[] { line });
            insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            return db;
        }

        private static void Set(DxfBlockReference insert, double width) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = width;

        private static IEnumerable<DxfDimension> Dimensions(DxfDatabase db) =>
            db.BlockTable.SelectMany(b => b.OfType<DxfDimension>());

        private static List<string> Pictures(DxfDatabase db) =>
            db
                .BlockTable.Where(b => b.Name.StartsWith("*D", StringComparison.OrdinalIgnoreCase))
                .Select(b => b.Name)
                .ToList();

        // No two dimensions name one block, and no picture is left that none names.
        private static void AssertEachItsOwn(DxfDatabase db)
        {
            DxfDatabase read = DxfDatabase.Parse(db.ToText());

            foreach (DxfDatabase drawing in new[] { db, read })
            {
                List<string> named = Dimensions(drawing)
                    .Where(d => d.DimBlock != null)
                    .Select(d => d.DimBlock.Name)
                    .ToList();
                Assert.Equal(named.Count, named.Distinct(StringComparer.OrdinalIgnoreCase).Count());
                Assert.Empty(Pictures(drawing).Except(named, StringComparer.OrdinalIgnoreCase));
            }
        }

        private static DxfDimension CopiedOf(DxfBlockReference insert) =>
            insert.AnonymousBlockTableRecord.OfType<DxfDimension>().Single();

        [Fact]
        public void AValueSet_GivesTheCopiedDimensionAPictureOfItsOwn_AndLeavesTheDefinitionsAsItWas()
        {
            DxfDatabase db = Stretching(out DxfBlockReference insert);
            DxfDimension definition = db.BlockTable["W"].OfType<DxfDimension>().Single();
            string picture = definition.DimBlock.Name;

            Set(insert, 1000);

            DxfDimension copy = CopiedOf(insert);
            Assert.NotEqual(picture, copy.DimBlock.Name);
            Assert.Equal(picture, definition.DimBlock.Name);
            Assert.Equal(900, definition.DimBlock.OfType<DxfLine>().Single().EndPoint.X, 6);
            AssertEachItsOwn(db);
        }

        [Fact]
        public void ADimensionOfTheConstraints_IsCopiedWithNoPicture_Hidden()
        {
            DxfDatabase db = Stretching(out DxfBlockReference insert, ConstraintLayer);
            string picture = db.BlockTable["W"].OfType<DxfDimension>().Single().DimBlock.Name;

            Set(insert, 1000);

            DxfDimension copy = CopiedOf(insert);
            Assert.Null(copy.DimBlock);
            Assert.False(copy.Visible);
            Assert.Equal(picture, db.BlockTable["W"].OfType<DxfDimension>().Single().DimBlock.Name);
            AssertEachItsOwn(db);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(ConstraintLayer)]
        public void SetAgain_Copied_Mirrored_Reset_AndInsertedElsewhere_EachDimensionHasItsOwnOrNone(string layer)
        {
            DxfDatabase db = Stretching(out DxfBlockReference insert, layer);
            Set(insert, 1000);
            Set(insert, 1100);
            AssertEachItsOwn(db);

            var copy = (DxfBlockReference)db.WblockCloneObjects(new DxfEntity[] { insert }, db.ModelSpace)[0];
            Set(copy, 1200);
            AssertEachItsOwn(db);

            copy.TransformBy(GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(0, 300, 0), GeoVector3.YAxis)));
            Set(copy, 1300);
            AssertEachItsOwn(db);

            var other = new DxfDatabase("AC1032");
            db.WblockCloneObjects(new DxfEntity[] { insert, copy }, other.ModelSpace);
            AssertEachItsOwn(other);

            var whole = new DxfDatabase("AC1032");
            whole.Insert(GeoTransform3.Identity, db, true);
            AssertEachItsOwn(whole);

            Set(insert, 900);
            Set(copy, 900);
            AssertEachItsOwn(db);
        }

        // A file written before this: the definition and the anonymous block name one picture.
        [Fact]
        public void AFileThatShares_ReadAndSaved_NamesThePictureByTheDefinitionAlone()
        {
            DxfDatabase db = Stretching(out DxfBlockReference insert, ConstraintLayer);
            string shared = db.BlockTable["W"].OfType<DxfDimension>().Single().DimBlock.Name;
            Set(insert, 1000);
            CopiedOf(insert).DimBlock = db.BlockTable[shared];
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dxf");

            try
            {
                DxfDatabase.Parse(db.ToText()).Save(path);
                DxfDatabase saved = DxfDatabase.Open(path);

                Assert.Equal(shared, saved.BlockTable["W"].OfType<DxfDimension>().Single().DimBlock.Name);
                Assert.Null(CopiedOf(saved.ModelSpace.OfType<DxfBlockReference>().Single()).DimBlock);
                AssertEachItsOwn(saved);
            }
            finally
            {
                File.Delete(path);
            }
        }

        // Array copies are dimensions too: each needs a picture of its own, drawn where it stands.
        [Theory]
        [InlineData(null)]
        [InlineData(ConstraintLayer)]
        public void AnArrayOfADimension_DrawsEachCopyWhereItStands(string layer)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "W" };
            db.BlockTable.Add(block);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(900, 0, 0));
            block.AppendEntity(line);
            DxfRotatedDimension dimension = Dimension(db, block, 0, layer);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(1000, 0, 0),
                -90,
                null
            );
            block.AddArrayAction(width, new DxfEntity[] { line, dimension }, 1000);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);

            foreach (double set in new[] { 4000.0, 3000.0, 5000.0 })
            {
                Set(insert, set);

                List<DxfRotatedDimension> copies = insert
                    .AnonymousBlockTableRecord.OfType<DxfRotatedDimension>()
                    .ToList();
                Assert.Equal((int)(set / 1000), copies.Count);

                foreach (DxfRotatedDimension copy in copies)
                {
                    if (layer == null)
                    {
                        Assert.Equal(copy.XLine1Point.X, copy.DimBlock.OfType<DxfLine>().Single().StartPoint.X, 6);
                    }
                    else
                    {
                        Assert.Null(copy.DimBlock);
                        Assert.False(copy.Visible);
                    }
                }

                AssertEachItsOwn(db);
            }
        }

        // An annotative dimension holds a picture for each scale, which its copy must not share either.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnAnnotativeDimensionMovedByAValueSet_LeavesTheDefinitionsPicturesWhereTheyStand(bool shared)
        {
            var db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            DxfObjectContextCollection scales = db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES");
            scales.AddContext(
                new DxfAnnotationScale
                {
                    Name = "1:50",
                    PaperUnits = 1,
                    DrawingUnits = 50,
                }
            );
            scales.AddContext(
                new DxfAnnotationScale
                {
                    Name = "1:100",
                    PaperUnits = 1,
                    DrawingUnits = 100,
                }
            );
            var block = new DxfBlockTableRecord { Name = "W" };
            db.BlockTable.Add(block);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(900, 0, 0));
            block.AppendEntity(line);
            DxfRotatedDimension dimension = Dimension(db, block, 0, null);
            dimension.MakeDimensionAnnotative((DxfAnnotationScale)scales.GetContext("1:50"));
            var second = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(second);
            second.AppendEntity(new DxfLine(new GeoPoint3(0, 40, 0), new GeoPoint3(900, 40, 0)));
            dimension.AddDimensionContext(
                (DxfAnnotationScale)scales.GetContext("1:100"),
                second,
                new GeoPoint3(450, 40, 0)
            );
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(900, 0, 0),
                -90,
                null
            );
            block.AddMoveAction(width, new DxfEntity[] { line, dimension });
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            int blocks = 0;

            double[] Starts(DxfDimension of) =>
                of.DimensionPictures().Select(p => p.Block.OfType<DxfLine>().Single().StartPoint.X).ToArray();

            foreach (double set in new[] { 1000.0, 1100.0 })
            {
                Set(insert, set);

                DxfDimension copy = CopiedOf(insert);
                Assert.Equal(new[] { 0.0, 0.0 }, Starts(dimension));
                Assert.Equal(new[] { set - 900, set - 900 }, Starts(copy));
                Assert.Empty(
                    copy.DimensionPictures()
                        .Select(p => p.Block.Name)
                        .Intersect(dimension.DimensionPictures().Select(p => p.Block.Name))
                );

                // As a file written before this holds them: the copy's contexts name the definition's pictures.
                if (shared)
                {
                    foreach (var scale in copy.DimensionPictures())
                    {
                        copy.SetContextBlock(
                            scale.Key,
                            dimension.DimensionPictures().Single(p => p.Key == scale.Key).Block
                        );
                    }

                    Set(insert, set + 50);
                    Assert.Equal(new[] { 0.0, 0.0 }, Starts(dimension));
                    continue;
                }

                // Set again, the pictures of the copy erased go with it.
                if (blocks > 0)
                {
                    Assert.Equal(blocks, Pictures(db).Count);
                }

                blocks = Pictures(db).Count;
            }
        }

        // The dimension exploded out of an INSERT draws by the anonymous block's picture, which stays when the INSERT is set.
        [Fact]
        public void SetAfterExploded_TheExplodedDimensionKeepsItsPicture()
        {
            DxfDatabase db = Stretching(out DxfBlockReference insert);
            Set(insert, 1000);
            insert.ExplodeToOwnerSpace();
            DxfDimension exploded = db.ModelSpace.OfType<DxfDimension>().Single();
            string picture = exploded.DimBlock.Name;

            Set(insert, 1100);

            Assert.Equal(picture, exploded.DimBlock.Name);
            Assert.NotEqual(picture, CopiedOf(insert).DimBlock.Name);
        }

        // AutoCAD 2021 explodes a dimension of constraints to a hidden one with no block, whether a value was set or not.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Exploded_ADimensionOfTheConstraintsNamesNoBlock(bool set)
        {
            DxfDatabase db = Stretching(out DxfBlockReference insert, ConstraintLayer);

            if (set)
            {
                Set(insert, 1000);
            }

            insert.ExplodeToOwnerSpace();

            DxfDimension exploded = db.ModelSpace.OfType<DxfDimension>().Single();
            Assert.Null(exploded.DimBlock);
            Assert.False(exploded.Visible);
            Assert.NotNull(db.BlockTable["W"].OfType<DxfDimension>().Single().DimBlock);
            AssertEachItsOwn(db);
        }
    }
}
