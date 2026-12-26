using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The words of a dimension in one annotation scale (points 10 and 20, flag 294 of the context), read back as
    /// <see cref="DxfDBObject.SetDimensionWords"/> writes them.
    /// </summary>
    public class DxfDimensionWordsReadTests
    {
        private static DxfRotatedDimension Dimension(DxfDatabase db)
        {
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
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, 20, 0), new GeoPoint3(900, 20, 0)));
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(900, 0, 0),
                new GeoPoint3(0, 20, 0),
                "",
                null
            )
            {
                DimBlock = picture,
            };
            db.ModelSpace.AppendEntity(dimension);
            dimension.MakeDimensionAnnotative((DxfAnnotationScale)scales.GetContext("1:50"));
            var second = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(second);
            second.AppendEntity(new DxfLine(new GeoPoint3(0, 40, 0), new GeoPoint3(900, 40, 0)));
            dimension.AddDimensionContext(
                (DxfAnnotationScale)scales.GetContext("1:100"),
                second,
                new GeoPoint3(450, 40, 0)
            );
            return dimension;
        }

        [Fact]
        public void TheWordsWritten_AreReadBack()
        {
            var db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            DxfRotatedDimension dimension = Dimension(db);
            string key = dimension.DimensionPictures().Single(p => !p.IsDefault).Key;

            Assert.True(dimension.TryGetDimensionWords(key, out GeoPoint3 words, out bool placed));
            Assert.Equal(450.0, words.X, 9);
            Assert.Equal(40.0, words.Y, 9);
            Assert.False(placed);

            dimension.SetDimensionWords(key, new GeoPoint3(460, 45, 0));

            Assert.True(dimension.TryGetDimensionWords(key, out words, out _));
            Assert.Equal(460.0, words.X, 9);
            Assert.Equal(45.0, words.Y, 9);
        }

        [Fact]
        public void AKeyOfNoContext_GivesNone()
        {
            var db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            DxfRotatedDimension dimension = Dimension(db);

            Assert.False(dimension.TryGetDimensionWords("none", out _, out bool placed));
            Assert.False(placed);
        }
    }
}
