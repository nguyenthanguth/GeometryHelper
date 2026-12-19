using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The box of an INSERT of blocks nested three deep, turned, mirrored and scaled unlike along x and y: the same box to the
    /// bit as the extents of every shape it places written out as records give, the measuring of a shape leaving the records
    /// unwritten, a thousand of them each costing the printing of their numbers, and the same boxes as the build before it
    /// gave, for a drawing that has a MINSERT and a point to be drawn.
    /// </summary>
    public class DxfNestedInsertExtentsTests
    {
        private static readonly Tolerance Tol = new Tolerance(1E-9, 1E-9);

        /// <summary>The extents of one shape the way they were taken before: the records of the shape written, the extents they reach kept.</summary>
        private static double[] Written(object shape)
        {
            DxfWriter.RecordsOf(shape, 0, 0.0, true, true, out double[] extents);
            return extents;
        }

        /// <summary>The box of an entity as it was taken before: every shape it places, each written as records, the least and greatest kept.</summary>
        private static GeoAabb3 Before(DxfEntity entity)
        {
            double[] box = null;

            foreach (object shape in entity.GetGeometry())
            {
                if (!DxfWriter.CanWrite(shape))
                {
                    continue;
                }

                double[] part = Written(shape);

                if (part == null)
                {
                    continue;
                }

                if (box == null)
                {
                    box = (double[])part.Clone();
                    continue;
                }

                for (int i = 0; i < 3; i++)
                {
                    box[i] = Math.Min(box[i], part[i]);
                    box[i + 3] = Math.Max(box[i + 3], part[i + 3]);
                }
            }

            Assert.NotNull(box);
            return new GeoAabb3(new GeoPoint3(box[0], box[1], box[2]), new GeoPoint3(box[3], box[4], box[5]));
        }

        private static string BoxBits(GeoAabb3 box) => Bits(box.Min) + ";" + Bits(box.Max);

        [Fact]
        public void TheBoxOfAnInsertOfNestedBlocks_IsTheBoxOfTheRecordsOfEveryShapeItPlaces()
        {
            DxfDatabase db = DxfNestedInsertDrawing.Opened(30);
            DxfBlockReference[] inserts = db
                .ModelSpace.OfType<DxfBlockReference>()
                .Where(i => !(i is DxfMInsertBlock))
                .ToArray();

            Assert.Equal(36, inserts.Length);

            foreach (DxfBlockReference insert in inserts)
            {
                Assert.Equal(BoxBits(Before(insert)), BoxBits(insert.GeometricExtents));
            }
        }

        [Fact]
        public void TheBoxOfAnEntityOfABlock_IsTheBoxOfTheRecordsOfItsShapes()
        {
            DxfDatabase db = DxfNestedInsertDrawing.Opened(0);
            var measured = new List<string>();

            foreach (DxfEntity entity in Everything(db).Where(e => !(e is DxfAttributeDefinition)))
            {
                if (entity is DxfMInsertBlock || entity.GetGeometry().Count == 0)
                {
                    continue;
                }

                Assert.Equal(BoxBits(Before(entity)), BoxBits(entity.GeometricExtents));
                measured.Add(entity.GetType().Name);
            }

            foreach (
                string kind in new[] { "DxfLine", "DxfCircle", "DxfArc", "DxfEllipse", "DxfPolyline", "DxfSpline" }
            )
            {
                Assert.Contains(kind, measured);
            }
        }

        [Fact]
        public void TheExtentsOfAShape_AreThoseItsRecordsReach_ToTheBit()
        {
            DxfDatabase db = DxfNestedInsertDrawing.Opened(5);
            var shapes = new List<object>();

            foreach (DxfEntity entity in Everything(db))
            {
                shapes.AddRange(entity.GetGeometry());
            }

            Assert.True(shapes.Count > 500, shapes.Count.ToString());
            Assert.Contains(shapes, s => s is GeoLine3);
            Assert.Contains(shapes, s => s is GeoSpline3);
            Assert.Contains(shapes, s => s is GeoEllipse3);

            foreach (object shape in shapes.Where(DxfWriter.CanWrite))
            {
                double[] written = Written(shape);
                double[] measured = DxfWriter.ExtentsOf(shape);

                Assert.Equal(written == null, measured == null);

                if (written != null)
                {
                    Assert.Equal(written.Select(d => Bits(d)), measured.Select(d => Bits(d)));
                }
            }
        }

        [Fact]
        public void TheExtentsOfAShapeWithNoNumberToWrite_RefuseWhatItsRecordsRefuse()
        {
            object far = new GeoLine3(new GeoPoint3(0, 0, 0), new GeoPoint3(double.NaN, 1, 1));

            ArgumentException written = Assert.ThrowsAny<ArgumentException>(() => Written(far));
            ArgumentException measured = Assert.ThrowsAny<ArgumentException>(() => DxfWriter.ExtentsOf(far));
            Assert.Equal(written.GetType(), measured.GetType());

            Assert.Equal(written.Message, measured.Message);
            Assert.Throws<ArgumentException>(() => DxfWriter.ExtentsOf("not a shape"));
            Assert.Throws<ArgumentException>(() => DxfWriter.ExtentsOf(null));
        }

        [Fact]
        public void TheBoxesOfTheDrawing_AreThoseTheBuildBeforeGave()
        {
            // Taken from the build before the extents of a shape were measured without its records, to 17 digits;
            // pinned within 1e-9 here (the tests above pin the boxes bit for bit).
            double[][] plain =
            {
                new[] { -81.524051788136958, -40, 0, 245.460964043403, 111.94556746868012, 0 },
                new[] { 325.85059215798162, -97.4581310051154, 0, 811.00378328448232, 417.9547025986214, 0 },
                new[] { 754.539035956597, -40, 0, 1081.5240517881368, 111.94556746868012, 0 },
                new[] { 1385.9247546901126, -44.839820942277775, 0, 1827.4347538980462, 174.07187158882027, 0 },
                new[] { 1906.8180409025883, -37.5574424538216, 0, 2011.1222678535667, 43.571921378648049, 0 },
                new[] { 2418.4759482118629, -40, 0, 2745.4609640434032, 111.94556746868011, 0 },
                new[] { 2918.4759482118629, -40, 0, 3245.4609640434028, 111.94556746868012, 0 },
            };
            double[][] points =
            {
                new[] { -142.49458623901342, -57.6300960351313, 0, 295.46768795910407, 172.71182606928929, 0 },
                new[] { 219.57896659590543, -191.06717783392543, 0, 953.02125330953891, 589.80940434682589, 0 },
                new[] { 704.53231204089593, -57.6300960351313, 0, 1142.4945862390134, 172.71182606928929, 0 },
                new[] { 1304.272016825061, -85.93449508011895, 0, 1895.8600422625136, 248.14003252655891, 0 },
                new[] { 1853.8914426667386, -78.528466687920329, 0, 2068.104053234189, 89.810611188239989, 0 },
                new[] { 2357.5054137609864, -57.6300960351313, 0, 2795.4676879591038, 172.71182606928929, 0 },
                new[] { 2857.5054137609864, -57.6300960351313, 0, 3295.4676879591038, 172.71182606928929, 0 },
            };

            DxfDatabase db = DxfNestedInsertDrawing.Opened(0);
            AssertBoxes(plain, db);

            // Points drawn as a circle 60 across, so that the boxes grow by their symbols.
            db.Pdmode = 3;
            db.Pdsize = 60.0;
            AssertBoxes(points, db);
        }

        private static void AssertBoxes(double[][] expected, DxfDatabase db)
        {
            DxfBlockReference[] inserts = db.ModelSpace.OfType<DxfBlockReference>().ToArray();
            Assert.Equal(expected.Length, inserts.Length);

            for (int i = 0; i < inserts.Length; i++)
            {
                GeoAabb3 box = inserts[i].GeometricExtents;
                double[] e = expected[i];
                var min = new GeoPoint3(e[0], e[1], e[2]);
                var max = new GeoPoint3(e[3], e[4], e[5]);

                Assert.True(min.IsEqualTo(box.Min, Tol) && max.IsEqualTo(box.Max, Tol), i + ": " + box);
            }
        }

        [Fact]
        public void ABlockEditedAfterItsInsertWasMeasured_IsMeasuredAsItIsNow()
        {
            DxfDatabase db = DxfNestedInsertDrawing.Opened(0);
            DxfBlockTableRecord leaf = db.BlockTable["LEAF"];
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), leaf);
            db.ModelSpace.AppendEntity(insert);

            GeoAabb3 before = insert.GeometricExtents;
            Assert.True(before.Max.X < 20.0, before.ToString());

            leaf.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)));

            Assert.True(
                new GeoPoint3(100, before.Max.Y, 0).IsEqualTo(
                    new GeoPoint3(insert.GeometricExtents.Max.X, before.Max.Y, 0),
                    Tol
                )
            );
            Assert.Equal(BoxBits(Before(insert)), BoxBits(insert.GeometricExtents));
        }

        [Fact]
        public void TheBoxOfAnInsertOfNestedBlocks_IsTakenInUnderThreeQuartersOfTheTimeWritingTheRecordsOfItsShapesTook()
        {
            DxfDatabase db = DxfNestedInsertDrawing.Opened(60);
            DxfBlockReference[] inserts = db
                .ModelSpace.OfType<DxfBlockReference>()
                .Where(i => !(i is DxfMInsertBlock))
                .ToArray();
            var before = new List<double>();
            var now = new List<double>();

            // Each shape was written as records to read its extents off them, the printing of its numbers the larger part of
            // its cost; now it is measured alone. Both are timed on the same drawing, so that a slow machine judges itself.
            for (int run = 0; run < 5; run++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                var watch = Stopwatch.StartNew();

                foreach (DxfBlockReference insert in inserts)
                {
                    Before(insert);
                }

                before.Add(watch.Elapsed.TotalMilliseconds);
                watch.Restart();

                foreach (DxfBlockReference insert in inserts)
                {
                    GeoAabb3 box = insert.GeometricExtents;
                    Assert.False(box.IsEmpty);
                }

                now.Add(watch.Elapsed.TotalMilliseconds);
            }

            Assert.True(
                now.Min() < before.Min() * 0.7,
                "before " + SpeedGuard.Describe(before) + "; now " + SpeedGuard.Describe(now)
            );
        }
    }
}
