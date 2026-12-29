using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A read of a LWPOLYLINE, HATCH or SPLINE after its colour or layer is written, or after a write of another entity, does
    /// not read its vertices, loops or control points again: 10,000 polylines of 100 vertices took 1 s.
    /// </summary>
    public class DxfReadsAfterAColourTests
    {
        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        private static DxfPolyline Polyline(int vertices)
        {
            var polyline = new DxfPolyline();

            for (int i = 0; i < vertices; i++)
            {
                polyline.AddVertexAt(i, new GeoPoint2(i, i % 7), 0, 0, 0);
            }

            return polyline;
        }

        private static DxfSpline Spline(int points) =>
            new DxfSpline(
                3,
                false,
                false,
                false,
                Enumerable.Range(0, points).Select(i => P(i, i % 5)),
                Enumerable.Range(0, points + 4).Select(i => (double)Math.Min(points - 3, Math.Max(0, i - 3))),
                null,
                1e-10,
                1e-10
            );

        private static DxfHatch Hatch(int loops)
        {
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");

            for (int i = 0; i < loops; i++)
            {
                hatch.AppendLoop(
                    DxfHatchLoopTypes.Default,
                    new[]
                    {
                        new GeoPoint2(i * 3, 0),
                        new GeoPoint2(i * 3 + 2, 0),
                        new GeoPoint2(i * 3 + 2, 2),
                        new GeoPoint2(i * 3, 0),
                    },
                    new[] { 0.0, 0.0, 0.0, 0.0 }
                );
            }

            return hatch;
        }

        // 200 rounds of a colour and a layer written, then read: each read anew took milliseconds an entity.
        [Fact]
        public void AReadAfterAColourOrALayer_DoesNotReadTheEntityAnew()
        {
            var db = new DxfDatabase("AC1032");
            DxfPolyline polyline = Polyline(5000);
            DxfSpline spline = Spline(5000);
            DxfHatch hatch = Hatch(500);

            foreach (DxfEntity entity in new DxfEntity[] { polyline, spline, hatch })
            {
                db.ModelSpace.AppendEntity(entity);
            }

            Assert.Equal(3.0, polyline.GetPoint2dAt(3).X, 9);
            Assert.Equal(5000, spline.NumControlPoints);
            Assert.Equal(500, hatch.NumberOfLoops);
            var watch = new Stopwatch();

            // The reads alone are timed: the writes copy the records, whoever reads them.
            for (int i = 0; i < 200; i++)
            {
                foreach (DxfEntity entity in new DxfEntity[] { polyline, spline, hatch })
                {
                    entity.ColorIndex = 1 + i % 7;
                    entity.Layer = i % 2 == 0 ? "0" : "A LONGER NAME";
                }

                watch.Start();
                Assert.Equal(3.0, polyline.GetPoint3dAt(3).X, 9);
                Assert.Equal(5000, polyline.NumberOfVertices);
                Assert.Equal(5000, spline.NumControlPoints);
                Assert.Equal(500, hatch.NumberOfLoops);
                watch.Stop();
            }

            // Comparing the bytes costs some milliseconds; reading the three 200 times took seconds.
            Assert.True(watch.ElapsedMilliseconds < 500, watch.ElapsedMilliseconds + " ms");
        }

        // What is read and written after the colour, the layer, the linetype and the extended data is what a drawing saved and
        // opened reads: the places the writes are spliced at have moved with the record.
        [Fact]
        public void TheReadsAndWritesAfterALook_AreThoseOfTheDrawingOpened()
        {
            var db = new DxfDatabase("AC1032");
            DxfPolyline polyline = Polyline(20);
            DxfSpline spline = Spline(20);
            DxfHatch hatch = Hatch(5);

            foreach (DxfEntity entity in new DxfEntity[] { polyline, spline, hatch })
            {
                db.ModelSpace.AppendEntity(entity);
            }

            for (int i = 0; i < 12; i++)
            {
                _ = polyline.GetPoint3dAt(1);
                _ = spline.NumControlPoints;
                _ = hatch.NumberOfLoops;

                foreach (DxfEntity entity in new DxfEntity[] { polyline, spline, hatch })
                {
                    entity.Layer = new string('L', 1 + i);
                    entity.ColorIndex = i % 2 == 0 ? 3 : 256;
                    entity.LinetypeScale = i % 3 == 0 ? 1.0 : 2.5;
                    entity.LineWeight = i % 2 == 0 ? DxfLineWeight.LineWeight050 : DxfLineWeight.ByLayer;

                    if (i == 5)
                    {
                        entity.XData = new[] { new DxfTypedValue(1001, "APPQ"), new DxfTypedValue(1000, "x") };
                    }
                }

                polyline.SetPointAt(4, new GeoPoint2(4, 100 + i));
                polyline.RemoveVertexAt(10);
                polyline.AddVertexAt(polyline.NumberOfVertices, new GeoPoint2(50 + i, 0), 0, 0, 0);
                spline.SetControlPointAt(2, P(2, 30 + i));
                hatch.RemoveLoopAt(1);
                hatch.AppendLoop(
                    DxfHatchLoopTypes.Default,
                    new[]
                    {
                        new GeoPoint2(100 + i, 0),
                        new GeoPoint2(102 + i, 0),
                        new GeoPoint2(102 + i, 2),
                        new GeoPoint2(100 + i, 0),
                    },
                    new[] { 0.0, 0.0, 0.0, 0.0 }
                );
            }

            var stream = new MemoryStream();
            db.Save(stream);
            DxfDatabase opened = DxfDatabase.Open(new MemoryStream(stream.ToArray()));
            DxfPolyline read = opened.ModelSpace.OfType<DxfPolyline>().Single();
            Assert.Equal(20, read.NumberOfVertices);

            for (int i = 0; i < 20; i++)
            {
                Assert.Equal(read.GetPoint2dAt(i).X, polyline.GetPoint2dAt(i).X, 9);
                Assert.Equal(read.GetPoint2dAt(i).Y, polyline.GetPoint2dAt(i).Y, 9);
                Assert.Equal(
                    opened.ModelSpace.OfType<DxfSpline>().Single().GetControlPointAt(i).Y,
                    spline.GetControlPointAt(i).Y,
                    9
                );
            }

            DxfHatch loops = opened.ModelSpace.OfType<DxfHatch>().Single();
            Assert.Equal(5, loops.NumberOfLoops);
            Assert.Equal(loops.Area, hatch.Area, 9);
        }
    }
}
