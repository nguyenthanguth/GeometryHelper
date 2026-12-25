using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>A dimension copied into a space without its objects, as AutoCAD 2021's COPY, MIRROR and ARRAY leave it.</summary>
    public class DxfCloneDimAloneTests
    {
        private static DxfDatabase Tied(out DxfLine first, out DxfLine second, out DxfRotatedDimension dimension)
        {
            var db = new DxfDatabase("AC1027");
            first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            second = new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(110, 0, 0));
            db.ModelSpace.AppendEntity(first);
            db.ModelSpace.AppendEntity(second);
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            dimension = new DxfRotatedDimension(
                0,
                first.StartPoint,
                second.StartPoint,
                new GeoPoint3(50, -20, 0),
                "",
                null
            )
            {
                DimBlock = picture,
            };
            db.ModelSpace.AppendEntity(dimension);
            dimension.SetDimAssoc(
                new[]
                {
                    new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, first.Handle, 0, 0.0, first.StartPoint, null),
                    new DxfOsnapPointRef(1, DxfOsnapType.StartPoint, second.Handle, 0, 0.0, second.StartPoint, null),
                }
            );
            return db;
        }

        [Fact]
        public void ADimensionCopiedAloneIntoModelSpace_IsTiedToNothing_AndTheOriginalStaysTied()
        {
            DxfDatabase db = Tied(out _, out DxfLine second, out DxfRotatedDimension dimension);

            IReadOnlyList<DxfEntity> made = db.WblockCloneObjects(new DxfEntity[] { dimension }, db.ModelSpace);

            Assert.Null(((DxfDimension)made[0]).DimAssoc);
            Assert.NotNull(dimension.DimAssoc);
            Assert.Equal(new[] { dimension.DimAssoc.Handle }, second.GetPersistentReactorIds());
        }

        [Fact]
        public void ADimensionCopiedWithOneLineIntoModelSpace_IsTiedToTheCopiedLineOnly()
        {
            DxfDatabase db = Tied(out DxfLine first, out DxfLine second, out DxfRotatedDimension dimension);

            IReadOnlyList<DxfEntity> made = db.WblockCloneObjects(new DxfEntity[] { first, dimension }, db.ModelSpace);

            DxfOsnapPointRef reference = ((DxfDimension)made[1]).DimAssoc.PointReferences.Single();
            Assert.Equal(made[0].Handle, reference.ObjectHandle);
            Assert.Equal(0, reference.PointIndex);
            Assert.Equal(new[] { dimension.DimAssoc.Handle }, second.GetPersistentReactorIds());
        }

        [Fact]
        public void ADimensionCopiedAloneIntoABlock_KeepsBothTies()
        {
            DxfDatabase db = Tied(out DxfLine first, out DxfLine second, out DxfRotatedDimension dimension);
            var block = new DxfBlockTableRecord { Name = "COPY" };
            db.BlockTable.Add(block);

            IReadOnlyList<DxfEntity> made = db.WblockCloneObjects(new DxfEntity[] { dimension }, block);

            Assert.Equal(
                new[] { first.Handle, second.Handle },
                ((DxfDimension)made[0]).DimAssoc.PointReferences.Select(r => r.ObjectHandle)
            );
        }
    }
}
