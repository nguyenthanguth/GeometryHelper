using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Lines hung on the sides of a box 100 by 50 whose right side is fixed, its width measured from left to right. The
    /// places expected are those AutoCAD 2021 gave blocks of these constraints.
    /// </summary>
    public class DxfDynamicBlockHungLineDragTests
    {
        private static DxfLine Line(DxfBlockTableRecord block, double x1, double y1, double x2, double y2)
        {
            var line = new DxfLine(new GeoPoint3(x1, y1, 0), new GeoPoint3(x2, y2, 0));
            block.AppendEntity(line);
            return line;
        }

        // The box, and each hung line: where it starts on the bottom or the top side, or at the end of the line before it.
        private static DxfBlockReference Box(bool fixedSide, bool fromRight, params double[][] hung) =>
            Box(fixedSide, fromRight, false, hung);

        // With byHungPoint, the width is taken from the point of the first hung line to the top left corner.
        private static DxfBlockReference Box(bool fixedSide, bool fromRight, bool byHungPoint, double[][] hung)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "Box" };
            db.BlockTable.Add(block);
            DxfLine[] sides =
            {
                Line(block, 0, 0, 100, 0),
                Line(block, 100, 0, 100, 50),
                Line(block, 100, 50, 0, 50),
                Line(block, 0, 50, 0, 0),
            };

            for (int i = 0; i < 4; i++)
            {
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Coincident,
                    DxfConstraintReference.EndOf(sides[i]),
                    DxfConstraintReference.StartOf(sides[(i + 1) % 4])
                );
            }

            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Horizontal,
                DxfConstraintReference.Object(sides[0])
            );

            foreach (int side in new[] { 1, 2, 3 })
            {
                block.AddGeometricConstraint(
                    side == 2 ? DxfGeometricConstraintType.Parallel : DxfGeometricConstraintType.Perpendicular,
                    DxfConstraintReference.Object(sides[0]),
                    DxfConstraintReference.Object(sides[side])
                );
            }

            DxfLine before = null;

            foreach (double[] at in hung)
            {
                DxfLine line = Line(block, at[0], at[1], at[2], at[3]);
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Coincident,
                    DxfConstraintReference.StartOf(line),
                    at[0] == 100.0 && at[1] == 50.0 ? DxfConstraintReference.EndOf(sides[1])
                        : at[1] == 0.0 ? DxfConstraintReference.Object(sides[0])
                        : at[1] == 50.0 ? DxfConstraintReference.Object(sides[2])
                        : DxfConstraintReference.EndOf(before)
                );
                before = line;
            }

            if (fixedSide)
            {
                block.AddGeometricConstraint(DxfGeometricConstraintType.Fix, DxfConstraintReference.Object(sides[1]));
            }

            DxfLine first = block.OfType<DxfLine>().Skip(4).FirstOrDefault();
            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                byHungPoint ? DxfConstraintReference.StartOf(first)
                    : fromRight ? DxfConstraintReference.EndOf(sides[0])
                    : DxfConstraintReference.StartOf(sides[0]),
                byHungPoint ? DxfConstraintReference.EndOf(sides[2])
                    : fromRight ? DxfConstraintReference.StartOf(sides[0])
                    : DxfConstraintReference.EndOf(sides[0]),
                -20
            );
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(reference);
            return reference;
        }

        // The hung lines the INSERT shows after its width is set.
        private static string Hung(DxfBlockReference reference, double width)
        {
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = width;
            IEnumerable<string> lines = reference
                .BlockTableRecord.OfType<DxfLine>()
                .Skip(4)
                .Select(line => At(line.StartPoint) + " " + At(line.EndPoint));
            return string.Join("; ", lines);
        }

        private static string At(GeoPoint3 point) =>
            (Math.Round(point.X, 6) + 0.0).ToString(CultureInfo.InvariantCulture)
            + ","
            + (Math.Round(point.Y, 6) + 0.0).ToString(CultureInfo.InvariantCulture);

        [Theory]
        [InlineData(150, "-20,0 10,-30; -20,50 10,80")]
        [InlineData(60, "70,0 100,-30; 70,50 100,80")]
        public void LinesHungOnTheBottomAndTheTop_GoWithTheSideTheWidthMoves(double width, string expected)
        {
            DxfBlockReference reference = Box(
                true,
                false,
                new double[] { 30, 0, 60, -30 },
                new double[] { 30, 50, 60, 80 }
            );

            Assert.Equal(expected, Hung(reference, width));
        }

        [Fact]
        public void AChainHungOnTheBottom_GoesWhole()
        {
            DxfBlockReference reference = Box(
                true,
                false,
                new double[] { 30, 0, 60, -30 },
                new double[] { 60, -30, 80, -20 }
            );

            Assert.Equal("-20,0 10,-30; 10,-30 30,-20", Hung(reference, 150));
        }

        // Nothing fixed: a distance taken by the side's own end keeps it and moves the other.
        [Fact]
        public void ADistanceTakenByTheSidesOwnEnd_LeavesTheHungLine()
        {
            DxfBlockReference reference = Box(false, true, false, new[] { new double[] { 100, 50, 130, 80 } });

            Assert.Equal("100,50 130,80", Hung(reference, 150));
        }

        // Taken first by a hung line's point: on an INSERT AutoCAD 2021 keeps the parameter's base point there too, moves the
        // left side (to x = -50 for 150, to x = 40 for 60) and leaves the line at (100,50)-(130,80). Where the block itself is
        // edited it moves the point taken. The library does not say what becomes of the line, and refuses.
        [Theory]
        [InlineData(150)]
        [InlineData(60)]
        public void ADistanceTakenByAHungLinesPoint_IsRefused(double width)
        {
            DxfBlockReference reference = Box(false, true, true, new[] { new double[] { 100, 50, 130, 80 } });

            var refused = Assert.Throws<NotSupportedException>(() => Hung(reference, width));

            Assert.Contains("the line from (100, 50) to (130, 80)", refused.Message);
        }

        [Fact]
        public void AWidthTakenFromTheFixedSide_LeavesTheLineWhereItWas()
        {
            DxfBlockReference reference = Box(true, true, new double[] { 30, 0, 60, -30 });

            Assert.Equal("30,0 60,-30", Hung(reference, 150));
        }
    }
}
