using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A rectangle of two constraint parameters taken through a height of 0, a width of 0 and back, as AutoCAD 2021 takes it:
    /// a distance the solver leaves a hair off 0 (a width of 3.6E-15) still takes what it measures to a point.
    /// </summary>
    public class DxfDynamicBlockZeroDistanceTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARectangleOfNoHeightAndNoWidth_TakesANewWidthAndHeight(bool lines)
        {
            var random = new Random(7);
            var faults = new List<string>();

            for (int i = 0; i < 200; i++)
            {
                double x = Coordinate(random, -30.0),
                    y = Coordinate(random, -30.0),
                    u = x + 10.0 + Coordinate(random, 110.0),
                    v = y + 10.0 + Coordinate(random, 50.0);
                string fault = Fault(x, y, u, v, lines);

                if (fault != null)
                {
                    faults.Add("(" + x + ", " + y + ") to (" + u + ", " + v + "): " + fault);
                }
            }

            Assert.Empty(faults);
        }

        /// <summary>The two rectangles of the report: of a polyline and of lines.</summary>
        [Theory]
        [InlineData(-15.96, 22.36, 110.25, 84.14, false)]
        [InlineData(26.8, 1.03, 122.08, 79.73, true)]
        public void TheReportedRectangle_EndsFortyByThirty(double x, double y, double u, double v, bool lines)
        {
            Assert.Null(Fault(x, y, u, v, lines));
        }

        private static double Coordinate(Random random, double from) =>
            Math.Round(from + 60.0 * random.NextDouble(), 2);

        // What goes wrong of Height 0, Width 0, Width 40, Height 30 on a new INSERT; null where each value reads as set.
        private static string Fault(double x, double y, double u, double v, bool lines)
        {
            var db = new DxfDatabase("AC1032");
            Rectangle(db, x, y, u, v, lines);
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable["R"]);
            db.ModelSpace.AppendEntity(reference);
            var steps = new[] { ("Height", 0.0), ("Width", 0.0), ("Width", 40.0), ("Height", 30.0) };
            double width = Math.Round(u - x, 2),
                height = Math.Round(v - y, 2);

            foreach ((string name, double value) in steps)
            {
                try
                {
                    Property(reference, name).Value = value;
                }
                catch (NotSupportedException exception)
                {
                    return name + " " + value + " refused: " + exception.Message;
                }

                width = name == "Width" ? value : width;
                height = name == "Height" ? value : height;
                double readWidth = (double)Property(reference, "Width").Value,
                    readHeight = (double)Property(reference, "Height").Value;

                // A value set to 0 reads 0 to the last digit; the others within the noise of the solver.
                if (
                    Math.Abs(readWidth - width) > 1E-9
                    || Math.Abs(readHeight - height) > 1E-9
                    || width == 0.0 && readWidth != 0.0
                    || height == 0.0 && readHeight != 0.0
                )
                {
                    return name + " " + value + " reads " + readWidth + " by " + readHeight;
                }
            }

            GeoAabb3 box = GeoAabb3.Empty;

            foreach (DxfEntity entity in reference.BlockTableRecord.Where(e => e.Visible))
            {
                if (entity is DxfLine || entity is DxfPolyline)
                {
                    box = box.Union(entity.GeometricExtents);
                }
            }

            return Math.Abs(box.Max.X - box.Min.X - 40.0) <= 1E-6 && Math.Abs(box.Max.Y - box.Min.Y - 30.0) <= 1E-6
                ? null
                : "drawn " + (box.Max.X - box.Min.X) + " by " + (box.Max.Y - box.Min.Y);
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference reference, string name) =>
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name);

        private static void Rectangle(DxfDatabase db, double x, double y, double u, double v, bool lines)
        {
            var block = new DxfBlockTableRecord { Name = "R" };
            db.BlockTable.Add(block);
            var corners = new[] { new GeoPoint2(x, y), new GeoPoint2(u, y), new GeoPoint2(u, v), new GeoPoint2(x, v) };
            var sides = new DxfConstraintReference[4];
            var vertices = new DxfConstraintReference[3];

            if (lines)
            {
                var drawn = new DxfLine[4];

                for (int i = 0; i < 4; i++)
                {
                    GeoPoint2 a = corners[i],
                        b = corners[(i + 1) % 4];
                    drawn[i] = new DxfLine(new GeoPoint3(a.X, a.Y, 0), new GeoPoint3(b.X, b.Y, 0));
                    block.AppendEntity(drawn[i]);
                    sides[i] = DxfConstraintReference.Object(drawn[i]);
                }

                for (int i = 0; i < 4; i++)
                {
                    block.AddGeometricConstraint(
                        DxfGeometricConstraintType.Coincident,
                        DxfConstraintReference.EndOf(drawn[i]),
                        DxfConstraintReference.StartOf(drawn[(i + 1) % 4])
                    );
                }

                vertices[0] = DxfConstraintReference.StartOf(drawn[0]);
                vertices[1] = DxfConstraintReference.EndOf(drawn[0]);
                vertices[2] = DxfConstraintReference.EndOf(drawn[1]);
            }
            else
            {
                var polyline = new DxfPolyline { Closed = true };

                for (int i = 0; i < 4; i++)
                {
                    polyline.AddVertexAt(i, corners[i], 0, 0, 0);
                }

                block.AppendEntity(polyline);

                for (int i = 0; i < 4; i++)
                {
                    sides[i] = DxfConstraintReference.Segment(polyline, i);
                }

                for (int i = 0; i < 3; i++)
                {
                    vertices[i] = DxfConstraintReference.Vertex(polyline, i);
                }
            }

            for (int i = 0; i < 4; i++)
            {
                block.AddGeometricConstraint(
                    i % 2 == 0 ? DxfGeometricConstraintType.Horizontal : DxfGeometricConstraintType.Vertical,
                    sides[i]
                );
            }

            block.AddHorizontalConstraintParameter("Width", string.Empty, vertices[0], vertices[1], -20);
            block.AddVerticalConstraintParameter("Height", string.Empty, vertices[1], vertices[2], -20);
        }
    }
}
