using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Distances of nought and below, as AutoCAD 2021 took them in its console: a line from (20, 10) to (40, 25) moved, or
    /// the end of one from (0, 0) stretched, by a parameter of 90 (the XY parameter's, 90 by 45).
    /// </summary>
    public class DxfDynamicBlockNoughtTests
    {
        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        [Fact]
        public void APolarDistanceOfNought_IsLeft_AndOneBelowTurnsByHalfATurn()
        {
            DxfBlockReference insert = Insert(
                (block, moved, line) =>
                    block.AddMoveAction(
                        block.AddPolarParameter("Reach", null, "Turn", null, P(0, 0), P(90, 0), -20, null, null),
                        new DxfEntity[] { moved }
                    )
            );

            Set(insert, "Reach", 0.0);

            Assert.Equal((90.0, 0.0), (Value(insert, "Reach"), Value(insert, "Turn")));
            Shows(insert, P(20, 10), P(40, 25));

            Set(insert, "Reach", -30.0);

            Assert.Equal(30.0, Value(insert, "Reach"), 6);
            Assert.Equal(Math.PI, Value(insert, "Turn"), 6);
            Shows(insert, P(-100, 10), P(-80, 25));
        }

        [Fact]
        public void AnXyDistanceOfNought_IsSetAgainByOneBelowAlone_AndOneBelowIsElseLeft()
        {
            DxfBlockReference insert = Insert(
                (block, moved, line) =>
                    block.AddMoveAction(
                        block.AddXYParameter("X", null, "Y", null, P(0, 0), P(90, 45)),
                        new DxfEntity[] { moved }
                    )
            );

            Set(insert, "X", -30.0);

            Assert.Equal(90.0, Value(insert, "X"), 6);
            Shows(insert, P(20, 10), P(40, 25));

            Set(insert, "X", 0.0);
            Set(insert, "X", 30.0);
            Set(insert, "Y", 30.0);

            Assert.Equal((0.0, 30.0), (Value(insert, "X"), Value(insert, "Y")));
            Shows(insert, P(-70, -5), P(-50, 10));

            Set(insert, "X", -30.0);

            Assert.Equal(30.0, Value(insert, "X"), 6);
            Shows(insert, P(-40, -5), P(-20, 10));

            Set(insert, "X", 45.0);

            Shows(insert, P(-25, -5), P(-5, 10));
        }

        [Fact]
        public void ALinearDistanceOfNought_IsTakenWithNoValueSet_AndSetAgain()
        {
            DxfBlockReference insert = Insert(
                (block, moved, line) =>
                    block.AddMoveAction(
                        block.AddLinearParameter("Width", null, P(0, 0), P(90, 0), -20, null),
                        new DxfEntity[] { moved }
                    )
            );

            Set(insert, "Width", 0.0);

            Assert.Equal(0.0, Value(insert, "Width"));
            Shows(insert, P(-70, 10), P(-50, 25));

            Set(insert, "Width", 30.0);

            Shows(insert, P(-40, 10), P(-20, 25));
        }

        [Fact]
        public void ALinearDistanceBelowNought_IsRefused_WhereTheValueSetHasAMinimum()
        {
            DxfBlockReference insert = Insert(
                (block, moved, line) =>
                    block.AddMoveAction(
                        block.AddLinearParameter(
                            "Width",
                            null,
                            P(0, 0),
                            P(90, 0),
                            -20,
                            DxfBlockParameterValueSet.Increments(15, 300, 15)
                        ),
                        new DxfEntity[] { moved }
                    )
            );

            Assert.Throws<ArgumentOutOfRangeException>(() => Set(insert, "Width", -30.0));
            Assert.Equal(90.0, Value(insert, "Width"), 6);
        }

        // AutoCAD 2021 took 177.9405 of a maximum of 177.94, half a thousandth above it, to the greatest step within it, 160.88 of
        // an own 56.96 and steps of 17.32, and not on to 178.2 (check C47: 160 values of 40 blocks).
        [Fact]
        public void ALinearDistanceAHairAboveTheMaximum_GoesToTheGreatestStepWithinIt()
        {
            DxfBlockReference insert = Insert(
                (block, moved, line) =>
                    block.AddMoveAction(
                        block.AddLinearParameter(
                            "Width",
                            null,
                            P(0, 0),
                            P(56.96, 0),
                            -20,
                            DxfBlockParameterValueSet.Increments(5, 177.94, 17.32)
                        ),
                        new DxfEntity[] { moved }
                    )
            );

            Set(insert, "Width", 177.9405);

            Assert.Equal(160.88, Value(insert, "Width"), 6);
        }

        // Of a flipped array and stretch set to nought, AutoCAD 2021 grew both the other way at the next set.
        [Fact]
        public void AFlippedParameterAtNought_IsNotSetAgain_UntilFlippedBack()
        {
            DxfBlockReference insert = Insert(
                (block, moved, line) =>
                {
                    DxfBlockLinearParameter width = block.AddLinearParameter(
                        "Width",
                        null,
                        P(0, 0),
                        P(90, 0),
                        -20,
                        null
                    );
                    block.AddArrayAction(width, new DxfEntity[] { moved }, 50);
                    DxfBlockFlipParameter hand = block.AddFlipParameter("Hand", null, P(10, -30), P(10, 30));
                    block.AddFlipAction(hand, new DxfEntity[] { moved });
                }
            );

            Set(insert, "Hand", 1);
            Set(insert, "Width", 0.0);

            Assert.Throws<NotSupportedException>(() => Set(insert, "Width", 105.0));
            Assert.Equal(0.0, Value(insert, "Width"));

            Set(insert, "Hand", 0);
            Set(insert, "Width", 105.0);

            Assert.Equal(105.0, Value(insert, "Width"), 6);
            Shows(insert, P(70, 10), P(90, 25));
        }

        private static DxfBlockReference Insert(Action<DxfBlockTableRecord, DxfLine, DxfLine> build)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var moved = new DxfLine(P(20, 10), P(40, 25));
            var line = new DxfLine(P(0, 0), P(90, 0));
            block.AppendEntity(moved);
            block.AppendEntity(line);
            build(block, moved, line);
            var insert = new DxfBlockReference(P(0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        private static void Set(DxfBlockReference insert, string name, object value) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;

        private static double Value(DxfBlockReference insert, string name) =>
            Convert.ToDouble(insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value);

        private static void Shows(DxfBlockReference insert, GeoPoint3 start, GeoPoint3 end)
        {
            DxfBlockTableRecord record = insert.AnonymousBlockTableRecord ?? insert.BlockTableRecord;
            Assert.Contains(record.OfType<DxfLine>(), l =>
                l.Visible && l.StartPoint.DistanceTo(start) < 1E-6 && l.EndPoint.DistanceTo(end) < 1E-6
            );
        }
    }
}
