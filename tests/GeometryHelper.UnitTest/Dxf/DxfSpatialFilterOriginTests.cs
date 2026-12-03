using System.Collections.Generic;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The clip of a block whose origin is not (0, 0, 0), as AutoCAD 2021 keeps and draws it (accoreconsole probes: XCLIP New
    /// on a block of origin (1000, 500) inserted at (5000, 2000) and clipped to (5020, 2020) to (5080, 2080) wrote the inverse of
    /// the whole placing, a shift by -4000 and -1500, and draws the boundary at 5020 to 5080, not shifted by the block's
    /// origin). The origin is part of the placing, so the clip is read and written with it and no separate shift.
    /// </summary>
    public class DxfSpatialFilterOriginTests
    {
        /// <summary>A block NZ whose origin is (1000, 500, 0), a line in it, inserted at (5000, 2000).</summary>
        private static DxfBlockReference Inserted(out DxfDatabase db, double scale = 1.0, double degrees = 0.0)
        {
            db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "NZ", Origin = new GeoPoint3(1000, 500, 0) };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(1000, 500, 0), new GeoPoint3(1100, 600, 0)));
            var insert = new DxfBlockReference(new GeoPoint3(5000, 2000, 0), block)
            {
                ScaleFactors = new GeoVector3(scale, scale, scale),
                Rotation = degrees * System.Math.PI / 180.0,
            };
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        /// <summary>
        /// Gives the reference a filter with the groups AutoCAD wrote (exp2 case A): a rectangle of the world (5020, 2020) to
        /// (5080, 2080), the inverse of the placing a shift by -4000 and -1500, the world as the clip system.
        /// </summary>
        private static DxfSpatialFilter GivenAutoCadsFilter(DxfBlockReference insert)
        {
            insert.CreateExtensionDictionary();
            DxfItem made = insert.ExtensionDictionary.Add("ACAD_FILTER", "DICTIONARY", b =>
            {
                b.Group(100, "AcDbDictionary");
                b.Group(280, "1");
                b.Group(281, "1");
            });
            var filters = (DxfDBDictionary)DxfDBObject.OfObject(made);
            double[] matrices = { 1, 0, 0, -4000, 0, 1, 0, -1500, 0, 0, 1, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 };
            filters.Add("SPATIAL", "SPATIAL_FILTER", b =>
            {
                b.Group(100, "AcDbFilter");
                b.Group(100, "AcDbSpatialFilter");
                b.Group(70, "2");
                b.Group(10, "5020");
                b.Group(20, "2020");
                b.Group(10, "5080");
                b.Group(20, "2080");
                b.Group(210, "0");
                b.Group(220, "0");
                b.Group(230, "1");
                b.Group(11, "0");
                b.Group(21, "0");
                b.Group(31, "0");
                b.Group(71, "1");
                b.Group(72, "0");
                b.Group(73, "0");

                foreach (double value in matrices)
                {
                    b.Group(40, DxfSpatialFilter.Real(value));
                }
            });
            return insert.SpatialFilter;
        }

        private static void Near(IReadOnlyList<double> expected, IReadOnlyList<double> actual)
        {
            Assert.Equal(expected.Count, actual.Count);

            for (int i = 0; i < expected.Count; i++)
            {
                Assert.Equal(expected[i], actual[i], 4);
            }
        }

        private static void StandsAt(DxfBlockReference insert, double x0, double y0, double x1, double y1)
        {
            IReadOnlyList<GeoPoint2> ring = insert.ClipOutline;
            Assert.Equal(4, ring.Count);
            double[][] want = { new[] { x0, y0 }, new[] { x1, y0 }, new[] { x1, y1 }, new[] { x0, y1 } };
            GeoTransform3 placing = insert.BlockTransform;

            for (int i = 0; i < 4; i++)
            {
                GeoPoint3 world = placing.Transform(new GeoPoint3(ring[i].X, ring[i].Y, 0.0));
                Assert.Equal(want[i][0], world.X, 4);
                Assert.Equal(want[i][1], world.Y, 4);
            }
        }

        [Fact]
        public void AClipAutoCadMadeOnABlockWithAnOrigin_StandsWhereAutoCadDrawsIt()
        {
            DxfBlockReference insert = Inserted(out _);
            DxfSpatialFilter filter = GivenAutoCadsFilter(insert);

            // The outline is in the block's own coordinates, as the line is: 20 and 20 in from its origin, 60 by 60.
            Assert.Equal(1020.0, insert.ClipOutline[0].X, 6);
            Assert.Equal(520.0, insert.ClipOutline[0].Y, 6);
            Assert.Equal(1080.0, insert.ClipOutline[2].X, 6);
            Assert.Equal(580.0, insert.ClipOutline[2].Y, 6);
            StandsAt(insert, 5020, 2020, 5080, 2080);
            GeoPoint3 corner = insert.ClipPointInWorld(filter, new GeoPoint2(5080, 2080));
            Assert.Equal(5080.0, corner.X, 6);
            Assert.Equal(2080.0, corner.Y, 6);
            Assert.True(insert.TryClipPointOfWorld(filter, corner, out GeoPoint2 back));
            Assert.Equal(5080.0, back.X, 6);
            Assert.Equal(2080.0, back.Y, 6);
        }

        [Fact]
        public void AClipAutoCadMadeOnABlockWithAnOrigin_GoesWithTheContentWhenTheReferenceIsMoved()
        {
            DxfBlockReference insert = Inserted(out _);
            GivenAutoCadsFilter(insert);

            // AutoCAD's MOVE by (1000, 1000), then XCLIP Polyline: the boundary at 6020, 3020 to 6080, 3080.
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(1000, 1000, 0)));

            StandsAt(insert, 6020, 3020, 6080, 3080);
        }

        [Fact]
        public void TheSectionAndTheSlabOfATiltedClipOnABlockWithAnOrigin_AreMeasuredInTheBlocksCoordinates()
        {
            DxfBlockReference insert = Inserted(out _);
            double tilt = 30.0 * System.Math.PI / 180.0;
            insert.ClipTo(new[] { new GeoPoint2(5020, 20), new GeoPoint2(5080, 80) }, GeoTransform3.RotationX(tilt));
            DxfSpatialFilter filter = insert.SpatialFilter;
            filter.FrontClip = 5.0;
            IReadOnlyList<double> c = filter.WorldToClip;
            GeoTransform3 placing = insert.BlockTransform;

            // The planes: the height of a point of the block above the boundary's plane is the clip system's z of where the
            // reference places it.
            DxfSpatialFilter.Slab slab = filter.GetSlab();
            Assert.NotNull(slab);
            GeoPoint3 w = placing.Transform(new GeoPoint3(1100, 600, 10));
            Assert.Equal(c[8] * w.X + c[9] * w.Y + c[10] * w.Z + c[11], slab.HeightAt(1100, 600, 10), 6);

            // The section: where the prism cuts the block's plane stands, in the clip system, at the corners of the boundary.
            IReadOnlyList<GeoPoint2> cut = insert.GetClipSectionAt(filter, 0.0);
            Assert.NotNull(cut);
            Assert.Equal(4, cut.Count);
            double[][] want =
            {
                new[] { 5020.0, 20.0 },
                new[] { 5080.0, 20.0 },
                new[] { 5080.0, 80.0 },
                new[] { 5020.0, 80.0 },
            };

            for (int i = 0; i < 4; i++)
            {
                GeoPoint3 world = placing.Transform(new GeoPoint3(cut[i].X, cut[i].Y, 0.0));
                Assert.Equal(want[i][0], c[0] * world.X + c[1] * world.Y + c[2] * world.Z + c[3], 4);
                Assert.Equal(want[i][1], c[4] * world.X + c[5] * world.Y + c[6] * world.Z + c[7], 4);
            }
        }

        [Fact]
        public void AClipMadeOnAScaledTurnedReferenceOfABlockWithAnOrigin_IsWrittenAsAutoCadWritesIt()
        {
            // exp2 case B: origin (1000, 500) at (5000, 2000), scaled by 2 and turned by 30 degrees, clipped to the world
            // (5020, 2020) to (5080, 2080): AutoCAD wrote 0.433013, 0.25 and -1665.06 in the first row, -0.25, 0.433013 and
            // 883.975 in the second, and drew the boundary at 5020 to 5080.
            DxfBlockReference insert = Inserted(out _, 2.0, 30.0);

            insert.ClipTo(new[] { new GeoPoint2(5020, 2020), new GeoPoint2(5080, 2080) }, GeoTransform3.Identity);

            Near(
                new[] { 0.433013, 0.25, 0, -1665.0635, -0.25, 0.433013, 0, 883.9746, 0, 0, 0.5, 0 },
                insert.SpatialFilter.InverseBlockTransform
            );
            StandsAt(insert, 5020, 2020, 5080, 2080);
        }

        [Fact]
        public void AClipMadeOnABlockWithAnOrigin_IsWrittenAsTheInverseOfTheWholePlacing()
        {
            DxfBlockReference insert = Inserted(out _);

            insert.ClipTo(new[] { new GeoPoint2(5020, 2020), new GeoPoint2(5080, 2080) }, GeoTransform3.Identity);

            Near(new[] { 1.0, 0, 0, -4000, 0, 1, 0, -1500, 0, 0, 1, 0 }, insert.SpatialFilter.InverseBlockTransform);
            StandsAt(insert, 5020, 2020, 5080, 2080);
            GeoPoint3 corner = insert.ClipPointInWorld(insert.SpatialFilter, new GeoPoint2(5020, 2020));
            Assert.Equal(5020.0, corner.X, 6);
            Assert.Equal(2020.0, corner.Y, 6);
        }

        [Fact]
        public void AClipOfABlockBoundFromAnExternalReference_IsKeptAsAutoCadKeepsIt()
        {
            // -XREF Bind leaves a block of flags 0 and the base point as its origin (probe D): attached at (100, 0), origin
            // (70, 0), clipped to the world (130, 10) to (190, 40), the inverse of the placing is a shift by -30.
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "BOUND", Origin = new GeoPoint3(70, 0, 0) };
            db.BlockTable.Add(block);
            var reference = new DxfBlockReference(new GeoPoint3(100, 0, 0), block);
            db.ModelSpace.AppendEntity(reference);

            reference.ClipTo(new[] { new GeoPoint2(130, 10), new GeoPoint2(190, 40) }, GeoTransform3.Identity);

            Near(new[] { 1.0, 0, 0, -30, 0, 1, 0, 0, 0, 0, 1, 0 }, reference.SpatialFilter.InverseBlockTransform);
            StandsAt(reference, 130, 10, 190, 40);
        }
    }
}
