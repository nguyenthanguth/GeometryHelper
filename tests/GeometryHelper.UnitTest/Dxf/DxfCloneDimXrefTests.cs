using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A dimension tied into an external reference copied into another drawing: AutoCAD 2021's WBLOCK drops the tie, its
    /// paste and INSERT keep it.
    /// </summary>
    public class DxfCloneDimXrefTests
    {
        private static DxfDatabase Tied(out DxfBlockReference insert, out DxfRotatedDimension dimension)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord x = db.AttachXref("x.dxf", "x");
            insert = new DxfBlockReference(GeoPoint3.Origin, x);
            db.ModelSpace.AppendEntity(insert);
            var start = new GeoPoint3(0, 0, 0);
            var end = new GeoPoint3(100, 0, 0);
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            dimension = new DxfRotatedDimension(0, start, end, new GeoPoint3(50, -20, 0), "", null)
            {
                DimBlock = picture,
            };
            db.ModelSpace.AppendEntity(dimension);
            string handle = insert.Handle;
            DxfOsnapPointRef Point(int index, DxfOsnapType snap, double parameter, GeoPoint3 at) =>
                new DxfOsnapPointRef(index, snap, handle, 2, 0, parameter, at, null, 2, 0, null, null, new[] { "155" });
            dimension.SetDimAssoc(
                new[] { Point(0, DxfOsnapType.StartPoint, 0.0, start), Point(1, DxfOsnapType.Endpoint, 1.0, end) }
            );
            return db;
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void CopiedIntoAnotherDrawing_TheTieIntoAReferenceIsKept_ButByWblock(bool wblock)
        {
            DxfDatabase db = Tied(out DxfBlockReference insert, out DxfRotatedDimension dimension);
            var host = new DxfDatabase("AC1032");

            IReadOnlyList<DxfEntity> made = db.CloneWithConstraints(
                new DxfEntity[] { insert, dimension },
                host.ModelSpace,
                null,
                wblock,
                out _
            );

            DxfDimAssoc assoc = ((DxfDimension)made[1]).DimAssoc;

            if (wblock)
            {
                Assert.Null(assoc);
            }
            else
            {
                Assert.Equal(2, assoc.PointReferences.Count);
                Assert.All(assoc.PointReferences, r => Assert.Equal(made[0].Handle, r.ObjectHandle));
            }

            Assert.Equal(2, dimension.DimAssoc.PointReferences.Count);
        }
    }
}
