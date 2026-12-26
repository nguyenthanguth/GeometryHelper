using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfAnnotativeSecondScaleTests;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An annotative dimension of the scales 1:50 (default) and 1:100, each with a picture of its own, copied into another
    /// drawing, exploded, moved, purged and edited: each scale keeps its picture and its points.
    /// </summary>
    public class DxfAnnotativeDimensionCopyTests
    {
        // The drawing with the scales and nothing in its model space.
        private static DxfDatabase Empty()
        {
            DxfDatabase db = Scaled();

            foreach (DxfEntity entity in db.ModelSpace.ToList())
            {
                entity.Erase();
            }

            return db;
        }

        private static DxfRotatedDimension Two(DxfDatabase db)
        {
            DxfRotatedDimension dimension = Linear(db);
            dimension.MakeDimensionAnnotative(Of(db, "1:50"));
            dimension.AddDimensionContext(Of(db, "1:100"), Picture(db), new GeoPoint3(177.5, 30, 0));
            return dimension;
        }

        // The block each context names, in the order of the contexts, and the points it holds after its block.
        private static string[] Named(DxfDatabase db, DxfDBObject dimension) =>
            Keys(dimension).Select(k => Context(db, dimension, k).First(g => g.Key == 2).Value).ToArray();

        private static string[] Points(DxfDatabase db, DxfDBObject dimension) =>
            Keys(dimension)
                .Select(k =>
                    string.Join(
                        " ",
                        Context(db, dimension, k)
                            .SkipWhile(g => g.Key != 340)
                            .Where(g => g.Key is 10 or 20 or 11 or 21 or 12 or 22 or 13 or 23)
                            .Select(g =>
                                g.Key + "=" + Math.Round(double.Parse(g.Value, Invariant), 3).ToString(Invariant)
                            )
                    )
                )
                .ToArray();

        private static readonly System.Globalization.CultureInfo Invariant = System
            .Globalization
            .CultureInfo
            .InvariantCulture;

        private static void NamesItsOwnBlocks(DxfDatabase db, DxfDimension dimension)
        {
            string[] named = Named(db, dimension);
            Assert.Equal(2, named.Length);
            Assert.Equal(dimension.DimBlock.Name, named[0]);
            Assert.NotEqual(named[0], named[1]);
            Assert.All(named, n => Assert.True(db.BlockTable.Has(n), "no block " + n));
            Assert.All(named, n => Assert.Single(db.BlockTable[n]));
        }

        // A drawing that has blocks *D1 and *D2 of its own, of three lines each, so that a name kept from the source shows.
        private static DxfDatabase Other()
        {
            DxfDatabase other = Empty();

            for (int i = 0; i < 2; i++)
            {
                DxfBlockTableRecord taken = Picture(other);
                taken.AppendEntity(new DxfLine(new GeoPoint3(0, 1, 0), new GeoPoint3(1, 1, 0)));
                taken.AppendEntity(new DxfLine(new GeoPoint3(0, 2, 0), new GeoPoint3(1, 2, 0)));
            }

            return other;
        }

        [Fact]
        public void CopiedIntoAnotherDrawing_ItBringsThePictureOfEveryScale()
        {
            DxfDatabase db = Empty();
            DxfRotatedDimension dimension = Two(db);
            DxfDatabase other = Other();

            db.WblockCloneObjects(new DxfEntity[] { dimension }, other.ModelSpace);

            NamesItsOwnBlocks(other, other.ModelSpace.OfType<DxfDimension>().Single());
            NamesItsOwnBlocks(db, dimension);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void InsertedFromAnotherDrawing_ItBringsThePictureOfEveryScale(bool asBlock)
        {
            DxfDatabase db = Empty();
            Two(db);
            DxfDatabase other = Other();
            DxfBlockTableRecord into = other.ModelSpace;

            if (asBlock)
            {
                into = other.Insert("PLATE", db, true);
            }
            else
            {
                other.Insert(GeoTransform3.Translation(new GeoVector3(0, 500, 0)), db, true);
            }

            NamesItsOwnBlocks(other, into.OfType<DxfDimension>().Single());
        }

        [Fact]
        public void InABlockBroughtByItsInsert_ItBringsThePictureOfEveryScale()
        {
            DxfDatabase db = Empty();
            DxfRotatedDimension dimension = Two(db);
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            db.WblockCloneObjects(new DxfEntity[] { dimension }, block);
            var insert = new DxfBlockReference(new GeoPoint3(0, 8000, 0), block);
            db.ModelSpace.AppendEntity(insert);
            DxfDatabase other = Other();

            db.WblockCloneObjects(new DxfEntity[] { insert }, other.ModelSpace);

            NamesItsOwnBlocks(other, other.BlockTable["B"].OfType<DxfDimension>().Single());
        }

        [Fact]
        public void AScaleWhoseBlockIsGone_IsListedWithNoBlock()
        {
            DxfDatabase db = Empty();
            DxfRotatedDimension dimension = Two(db);
            db.BlockTable[Named(db, dimension)[1]].Erase();

            var pictures = dimension.DimensionPictures();

            Assert.Equal(new[] { "1:50", "1:100" }, pictures.Select(p => p.Scale.Name).ToArray());
            Assert.Null(pictures[1].Block);
            dimension.TransformBy(GeoTransform3.Translation(new GeoVector3(100, 0, 0)));
            Assert.StartsWith("10=277.5 ", Points(db, dimension)[1], StringComparison.Ordinal);
        }

        [Fact]
        public void Exploded_EveryScaleStandsWhereTheRecordDoes()
        {
            DxfDatabase db = Empty();
            DxfRotatedDimension dimension = Two(db);
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            block.AppendEntity((DxfEntity)dimension.Clone());
            var insert = new DxfBlockReference(new GeoPoint3(0, 8000, 0), block);
            db.ModelSpace.AppendEntity(insert);

            DxfDimension piece = insert.Explode().OfType<DxfDimension>().Single();
            db.ModelSpace.AppendEntity(piece);

            Assert.Equal(new[] { "10=50 20=8030 11=50 21=8030", "10=177.5 20=8030 11=50 21=8030" }, Points(db, piece));
        }

        [Fact]
        public void ACopyThatSharesItsPicture_MovedTakesItsScalesWithIt()
        {
            DxfDatabase db = Empty();
            var copy = (DxfDimension)Two(db).Clone();
            db.ModelSpace.AppendEntity(copy);

            copy.TransformBy(GeoTransform3.Translation(new GeoVector3(100, 0, 0)));

            Assert.Equal(new[] { "10=150 20=30 11=150 21=30", "10=277.5 20=30 11=150 21=30" }, Points(db, copy));
        }

        [Fact]
        public void Purge_KeepsThePictureOfAScale()
        {
            DxfDatabase db = Empty();
            DxfRotatedDimension dimension = Two(db);
            var blocks = Named(db, dimension).Select(n => (DxfDBObject)db.BlockTable[n]).ToList();

            Assert.Empty(db.Purge(blocks));
        }

        [Fact]
        public void SetDimensionPoints_KeepsTheArcPointAScaleHoldsOnTheSameArc()
        {
            DxfDatabase db = Empty();
            var angle = new DxfPoint3AngularDimension(
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(70, 70, 0),
                new GeoPoint3(60, 25, 0),
                string.Empty,
                null
            );
            angle.DimBlock = Picture(db);
            db.ModelSpace.AppendEntity(angle);
            angle.MakeDimensionAnnotative(Of(db, "1:50"));
            angle.AddDimensionContext(Of(db, "1:100"), Picture(db), new GeoPoint3(60, 30, 0));
            string[] keys = Keys(angle);
            double radius = Math.Sqrt(60 * 60 + 25 * 25);
            var twoThirds = new GeoPoint3(radius * Math.Cos(Math.PI / 6), radius * Math.Sin(Math.PI / 6), 0);
            angle.SetDimensionArc(keys[1], twoThirds);
            string before = Points(db, angle)[1];

            angle.SetDimensionPoints(keys[0]);
            angle.SetDimensionPoints(keys[1]);

            Assert.Equal(before, Points(db, angle)[1]);
            Assert.EndsWith("11=60 21=25", Points(db, angle)[0], StringComparison.Ordinal);

            // The arc drawn out to another radius is every scale's.
            angle.ArcPoint = new GeoPoint3(120, 50, 0);
            angle.SetDimensionPoints(keys[1]);
            Assert.EndsWith("11=120 21=50", Points(db, angle)[1], StringComparison.Ordinal);
        }

        // The type and the name (2) of what each handle named by a group 340 to 349 of an object's contexts stands for.
        private static string[] NamedByContexts(DxfDatabase db, DxfDBObject o)
        {
            var records = DxfModel.Records(db.ToText()).Where(r => DxfModel.HandleOf(r) != null).ToList();
            return Keys(o)
                .SelectMany(k => Context(db, o, k).Where(g => g.Key is >= 340 and <= 349 && g.Value != "0"))
                .Select(g =>
                {
                    string[] lines = (
                        records.SingleOrDefault(r => DxfModel.HandleOf(r) == g.Value) ?? "0\nNOTHING\n"
                    ).Split('\n');
                    int name = Enumerable
                        .Range(1, lines.Length - 2)
                        .FirstOrDefault(i => i % 2 == 0 && lines[i].Trim() is "2" or "3" or "300");
                    return g.Key + " " + lines[1].Trim() + " " + (name == 0 ? string.Empty : lines[name + 1].Trim());
                })
                .ToArray();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AMultileaderCopiedIntoAnotherDrawing_ItsContextsNameThatDrawingsObjects(bool inABlock)
        {
            DxfDatabase db = Empty();
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "NOTES", FileName = "romans.shx" });
            var leader = new DxfMLeader
            {
                MText = new DxfMText
                {
                    Contents = "HELLO",
                    Location = new GeoPoint3(100, 100, 0),
                    TextHeight = 2.5,
                    TextStyleName = "NOTES",
                },
            };
            db.ModelSpace.AppendEntity(leader);
            leader.AddLeaderLine(new GeoPoint3(0, 0, 0));
            leader.Annotative = DxfAnnotativeStates.True;
            leader.AddContext(Of(db, "1:50"));
            var mark = new DxfBlockTableRecord { Name = "TAG" };
            db.BlockTable.Add(mark);
            mark.AppendEntity(new DxfCircle(new GeoPoint3(0, 0, 0), GeoVector3.ZAxis, 4));
            var tagged = new DxfMLeader();
            db.ModelSpace.AppendEntity(tagged);
            tagged.BlockContent = mark;
            tagged.BlockPosition = new GeoPoint3(300, 100, 0);
            tagged.AddLeaderLine(new GeoPoint3(200, 0, 0));
            tagged.Annotative = DxfAnnotativeStates.True;
            tagged.AddContext(Of(db, "1:50"));
            string[] words = NamedByContexts(db, leader);
            string[] block = NamedByContexts(db, tagged);
            Assert.Contains(words, n => n.EndsWith("NOTES", StringComparison.Ordinal));
            Assert.Contains(block, n => n.EndsWith("TAG", StringComparison.Ordinal));
            IEnumerable<DxfEntity> source = db.ModelSpace.ToList();

            if (inABlock)
            {
                var holder = new DxfBlockTableRecord { Name = "B" };
                db.BlockTable.Add(holder);
                db.WblockCloneObjects(source, holder);
                var insert = new DxfBlockReference(new GeoPoint3(0, 2000, 0), holder);
                db.ModelSpace.AppendEntity(insert);
                source = new DxfEntity[] { insert };
            }

            // A drawing whose handles have run on, so that a handle kept from the source names a line.
            var other = new DxfDatabase("AC1032");

            for (int i = 0; i < 60; i++)
            {
                other.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 1, 0)));
            }

            db.WblockCloneObjects(source, other.ModelSpace);

            DxfBlockTableRecord into = inABlock ? other.BlockTable["B"] : other.ModelSpace;
            DxfMLeader[] made = into.OfType<DxfMLeader>().ToArray();
            Assert.Equal(words, NamedByContexts(other, made[0]));
            Assert.Equal(block, NamedByContexts(other, made[1]));
        }

        [Fact]
        public void InABlockBroughtByItsInsert_AHatchKeepsItsScales()
        {
            DxfDatabase db = Empty();
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var hatch = new DxfHatch();
            block.AppendEntity(hatch);
            hatch.AppendLoop(
                DxfHatchLoopTypes.External,
                new[] { new GeoPoint2(0, 0), new GeoPoint2(100, 0), new GeoPoint2(100, 100) },
                new[] { 0.0, 0.0, 0.0 }
            );
            db.Cannoscale = "1:50";
            hatch.Annotative = DxfAnnotativeStates.True;
            hatch.AddContext(Of(db, "1:100"));
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            var other = new DxfDatabase("AC1032");

            db.WblockCloneObjects(new DxfEntity[] { insert }, other.ModelSpace);

            Assert.Equal(2, Keys(other.BlockTable["B"].OfType<DxfHatch>().Single()).Length);
        }
    }
}
