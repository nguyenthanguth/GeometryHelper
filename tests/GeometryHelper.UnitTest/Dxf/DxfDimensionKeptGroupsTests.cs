using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The groups a dimension keeps of its record between readings: read again once the record is written anew, by whatever
    /// writes it.
    /// </summary>
    public class DxfDimensionKeptGroupsTests
    {
        private static DxfRotatedDimension Dimension(DxfDatabase db, double length)
        {
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(length, 0, 0),
                new GeoPoint3(length / 2, 20, 0),
                string.Empty,
                null
            );
            var picture = new DxfBlockTableRecord { Name = "PICTURE_" + (db.ModelSpace.Count + 1) };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, 20, 0), new GeoPoint3(length, 20, 0)));
            dimension.DimBlock = picture;
            db.ModelSpace.AppendEntity(dimension);
            return dimension;
        }

        // What the dimension says of the groups of its record.
        private static string Said(DxfDimension d) =>
            string.Join(
                "|",
                d.DimensionText,
                d.TextPosition,
                d.TextRotation,
                d.Elevation,
                d.DimensionStyleName,
                d.DimBlockPosition,
                ((DxfRotatedDimension)d).XLine2Point,
                d.TextLineSpacingFactor,
                d.Measurement
            );

        // The drawing read anew from its text says the same of it: nothing was kept that no longer stands.
        private static void SaysWhatItsRecordHolds(DxfDatabase db, DxfDimension dimension) =>
            Assert.Equal(
                Said((DxfDimension)DxfDatabase.Parse(db.ToText()).ModelSpace.Single(e => e.Handle == dimension.Handle)),
                Said(dimension)
            );

        [Fact]
        public void EveryWayItsRecordIsWrittenAnew_IsReadByTheNextProperty()
        {
            var db = new DxfDatabase("AC1027");
            DxfRotatedDimension d = Dimension(db, 100);
            var style = new DxfDimStyleTableRecord { Name = "GH_KEPT" };
            db.DimStyleTable.Add(style);
            d.DimensionStyleName = "GH_KEPT";
            var writes = new Action[]
            {
                () => d.DimensionText = "here <>",
                () => d.TextPosition = new GeoPoint3(30, 40, 0),
                () => d.TextRotation = 0.5,
                () => d.XLine2Point = new GeoPoint3(70, 0, 0),
                () => d.TextLineSpacingFactor = 1.5,
                () => d.Elevation = 4,
                () => d.TransformBy(GeoTransform3.Translation(new GeoVector3(5, 6, 7))),
                () => d.Layer = "other",
                () => style.Name = "GH_RENAMED",
                () => d.Annotative = DxfAnnotativeStates.False,
                () => d.TextLineSpacingStyle = DxfLineSpacingStyle.Exactly,
            };

            foreach (Action write in writes)
            {
                Said(d);
                write();
                SaysWhatItsRecordHolds(db, d);
            }

            Assert.Equal("GH_RENAMED", d.DimensionStyleName);
            Assert.Equal("here <>", d.DimensionText);
        }

        [Fact]
        public void ErasedBroughtBackAndHandedOver_ItSaysWhatItsRecordHolds()
        {
            var db = new DxfDatabase("AC1027");
            DxfRotatedDimension d = Dimension(db, 100);
            d.DimensionText = "kept";
            Assert.Equal("kept", d.DimensionText);
            d.Erase();
            db.UneraseObjects(new DxfEntity[] { d });
            d.DimensionText = "back";
            SaysWhatItsRecordHolds(db, d);

            var other = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 0, 0),
                new GeoPoint3(5, 5, 0),
                "new",
                null
            );
            other.DimBlock = d.DimBlock;
            d.HandOverTo(other, true, true);
            Assert.Equal("new", other.DimensionText);
            SaysWhatItsRecordHolds(db, other);
            Assert.Equal("back", d.DimensionText);
        }

        [Fact]
        public void TwoReadingsOfARecordNotWrittenBetween_ParseItOnce()
        {
            var db = new DxfDatabase("AC1027");
            DxfRotatedDimension d = Dimension(db, 100);
            System.Reflection.MethodInfo own = typeof(DxfDimension).GetMethod(
                "Own",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance
            );
            object first = own.Invoke(d, null);

            Assert.Same(first, own.Invoke(d, null));
            d.DimensionText = "written";
            Assert.NotSame(first, own.Invoke(d, null));
        }
    }
}
