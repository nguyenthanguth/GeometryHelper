using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The options of a block's parameters and actions, read and set: an INSERT of a block built here, its values set, puts its
    /// line where AutoCAD 2021 put the line of the same block.
    /// </summary>
    public class DxfBlockAuthoringOptionsTests
    {
        private static DxfBlockTableRecord Block(out DxfDatabase database, GeoPoint3 from, GeoPoint3 to)
        {
            database = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            database.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(from, to));
            return block;
        }

        private static DxfBlockElement Element(DxfBlockTableRecord block, DxfBlockElementKind kind) =>
            DxfBlockAuthoring.Elements(block).Single(e => e.Kind == kind);

        // Where the line of a new INSERT starts, once its properties are set.
        private static GeoPoint3 Set(DxfDatabase database, DxfBlockTableRecord block, params (string, double)[] values)
        {
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            database.ModelSpace.AppendEntity(insert);

            foreach ((string name, double value) in values)
            {
                insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;
            }

            return insert.BlockTableRecord.OfType<DxfLine>().Single(l => l.Visible).StartPoint;
        }

        [Theory]
        [InlineData(0, 150, 80)]
        [InlineData(1, 150, 50)]
        [InlineData(2, 100, 80)]
        public void AMoveOfADistanceType_FollowsThatDistance(int kind, double x, double y)
        {
            var type = (DxfMoveDistanceType)kind;
            DxfBlockTableRecord block = Block(out DxfDatabase database, new(100, 50, 0), new(110, 50, 0));
            DxfBlockXYParameter xy = block.AddXYParameter("Wide", null, "Deep", null, new(0, 0, 0), new(100, 50, 0));
            block.AddMoveAction(xy, block.OfType<DxfLine>().ToArray());
            Assert.Equal(
                DxfMoveDistanceType.XY,
                DxfBlockAuthoring.DistanceType(Element(block, DxfBlockElementKind.Move))
            );

            DxfBlockAuthoring.SetDistanceType(Element(block, DxfBlockElementKind.Move), type);

            Assert.Equal(type, DxfBlockAuthoring.DistanceType(Element(block, DxfBlockElementKind.Move)));
            GeoPoint3 at = Set(database, block, ("Wide", 150.0), ("Deep", 80.0));
            Assert.True(at.DistanceTo(new GeoPoint3(x, y, 0)) < 1E-9, at.ToString());
        }

        [Fact]
        public void AScaleWithItsOwnBasePoint_ScalesAboutIt()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase database, new(30, 20, 0), new(40, 20, 0));
            DxfBlockLinearParameter wide = block.AddLinearParameter(
                "Wide",
                null,
                new(10, 0, 0),
                new(110, 0, 0),
                -10,
                null
            );
            block.AddScaleAction(wide, block.OfType<DxfLine>().ToArray());
            DxfBlockElement scale = Element(block, DxfBlockElementKind.Scale);
            Assert.Null(DxfBlockAuthoring.IndependentBasePoint(scale));

            DxfBlockAuthoring.SetIndependentBasePoint(scale, new GeoPoint3(5, 0, 0));

            Assert.Equal(new GeoPoint3(5, 0, 0), DxfBlockAuthoring.IndependentBasePoint(Element(block, scale.Kind)));
            GeoPoint3 at = Set(database, block, ("Wide", 200.0));
            Assert.True(at.DistanceTo(new GeoPoint3(55, 40, 0)) < 1E-9, at.ToString());

            DxfBlockAuthoring.SetIndependentBasePoint(Element(block, scale.Kind), null);
            Assert.Null(DxfBlockAuthoring.IndependentBasePoint(Element(block, scale.Kind)));
        }

        [Fact]
        public void ARotateWithItsOwnBasePoint_TurnsAboutIt()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase database, new(30, 0, 0), new(40, 0, 0));
            DxfBlockRotationParameter turn = block.AddRotationParameter("Turn", null, new(10, 0, 0), 20.0, 0.0);
            block.AddRotateAction(turn, block.OfType<DxfLine>().ToArray());

            DxfBlockAuthoring.SetIndependentBasePoint(Element(block, DxfBlockElementKind.Rotate), new(5, 0, 0));

            GeoPoint3 at = Set(database, block, ("Turn", Math.PI / 2.0));
            Assert.True(at.DistanceTo(new GeoPoint3(5, 25, 0)) < 1E-9, at.ToString());
        }

        [Fact]
        public void ABaseAngle_IsWhatTheAngleIsCountedFrom()
        {
            DxfBlockTableRecord block = Block(out DxfDatabase database, new(30, 0, 0), new(40, 0, 0));
            DxfBlockRotationParameter turn = block.AddRotationParameter("Turn", null, new(10, 0, 0), 20.0, 0.0);
            block.AddRotateAction(turn, block.OfType<DxfLine>().ToArray());
            Assert.Equal(0.0, DxfBlockAuthoring.BaseAngle(Element(block, DxfBlockElementKind.Rotation)), 9);

            DxfBlockAuthoring.SetBaseAngle(Element(block, DxfBlockElementKind.Rotation), Math.PI / 2.0);

            Assert.Equal(Math.PI / 2.0, DxfBlockAuthoring.BaseAngle(Element(block, DxfBlockElementKind.Rotation)), 9);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            database.ModelSpace.AppendEntity(insert);
            Assert.Equal(
                1.5 * Math.PI,
                (double)insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Turn").Value,
                9
            );
        }

        [Fact]
        public void AnAlignmentTypeAndAPolarBaseLocation_AreReadBack()
        {
            DxfBlockTableRecord block = Block(out _, new(0, 0, 0), new(10, 0, 0));
            block.AddAlignmentParameter(new(0, 0, 0), new(10, 0, 0));
            block.AddPolarParameter("Length", null, "Angle", null, new(0, 0, 0), new(30, 40, 0), -10, null, null);
            DxfBlockElement align = Element(block, DxfBlockElementKind.Alignment);
            DxfBlockElement polar = Element(block, DxfBlockElementKind.Polar);
            bool was = DxfBlockAuthoring.AlignmentIsPerpendicular(align);

            DxfBlockAuthoring.SetAlignmentPerpendicular(align, !was);
            DxfBlockAuthoring.SetBaseLocation(polar, true);

            Assert.Equal(!was, DxfBlockAuthoring.AlignmentIsPerpendicular(Element(block, align.Kind)));
            Assert.True(DxfBlockAuthoring.BaseLocationIsMidpoint(Element(block, polar.Kind)));
            Assert.Throws<NotSupportedException>(() => DxfBlockAuthoring.BaseAngle(polar));
        }
    }
}
