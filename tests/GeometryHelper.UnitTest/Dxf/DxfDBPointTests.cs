using System;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The POINT as a <see cref="DxfDBPoint"/>: read as ezdxf 1.4.5 reads it, set and read back to the bit, made in code and
    /// appended, erased, and moved as ezdxf moves one.
    /// </summary>
    public class DxfDBPointTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static readonly string[] Drawings =
        {
            DxfFileEzdxfDrawings.R12,
            DxfFileEzdxfDrawings.R2000,
            DxfFileEzdxfDrawings.R2018,
        };

        private static readonly GeoTransform3 Turn = new GeoTransform3(
            new[,]
            {
                { 0.7816391739070251, -0.4829292842142122, 0.3947397981737998, 10.0 },
                { 0.5501172307043584, 0.8320301337746346, -0.07139249941787586, -5.0 },
                { -0.29395787843858057, 0.27295633888831433, 0.9160150668873173, 2.5 },
                { 0.0, 0.0, 0.0, 1.0 },
            }
        );

        [Fact]
        public void ThePointsOfEzdxf_AreReadAsEzdxfReadsThem_ToTheBit()
        {
            // ezdxf 1.4.5: POINT 41 of R2000 (44 of R12) at (3, 4, 5); POINT 86 of the dimension's block *D1 at (0, -10, 0).
            foreach (
                var (text, handle) in new[]
                {
                    (DxfFileEzdxfDrawings.R12, "44"),
                    (DxfFileEzdxfDrawings.R2000, "41"),
                    (DxfFileEzdxfDrawings.R2018, "41"),
                }
            )
            {
                DxfDBPoint point = ByHandle<DxfDBPoint>(DxfDatabase.Parse(text), handle);
                Assert.Equal(Bits(new GeoPoint3(3, 4, 5)), Bits(point.Position));
                Assert.Equal(Bits(new GeoVector3(0, 0, 1)), Bits(point.Normal));
                Assert.Equal(0.0, point.Thickness);
                Assert.Equal(0.0, point.EcsRotation);
            }

            DxfDBPoint defining = ByHandle<DxfDBPoint>(DxfDatabase.Parse(DxfFileEzdxfDrawings.R2000), "86");
            Assert.Equal(Bits(new GeoPoint3(0, -10, 0)), Bits(defining.Position));
            Assert.Equal("Defpoints", defining.Layer);
        }

        [Fact]
        public void TheShapeOfAPoint_IsTheReadersPoint_ToTheBit()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2000);
            DxfDocument read = DxfReader.Parse(DxfFileEzdxfDrawings.R2000, new DxfReadOptions { Tolerance = Tol });
            DxfDBPoint point = ByHandle<DxfDBPoint>(db, "41");

            var shape = (GeoPoint3)Assert.Single(point.GetGeometry());
            Assert.Equal(Bits((GeoPoint3)read.Shapes.Single(s => s.Handle == "41").Shape), Bits(shape));
        }

        [Fact]
        public void EverySetterGivenTheValueItGives_LeavesTheFileByteForByte()
        {
            string writer = DxfReaderRoundTripTests.OneOfEach().ToString();

            foreach (string text in Drawings.Concat(new[] { writer }))
            {
                SettingWhatItHasChangesNothing<DxfDBPoint>(text, point =>
                {
                    point.Position = point.Position;
                    point.Normal = point.Normal;
                    point.Thickness = point.Thickness;
                    point.EcsRotation = point.EcsRotation;
                    point.Layer = point.Layer;
                    point.XData = point.XData;
                    point.TransformBy(GeoTransform3.Identity);
                });
            }
        }

        [Fact]
        public void APointGivenANewPlaceNormalThicknessAndTurn_IsThatRecordWrittenAnew_ReadBackToTheBit()
        {
            string text = DxfFileEzdxfDrawings.R2000;
            DxfDatabase db = DxfDatabase.Parse(text);
            DxfDBPoint point = ByHandle<DxfDBPoint>(db, "41");

            point.Position = new GeoPoint3(7.5, -8.25, 9.0);
            point.Normal = new GeoVector3(0.0, 0.6, 0.8);
            point.Thickness = 2.5;
            point.EcsRotation = Math.PI / 2;

            string saved = TextOf(Saved(db));
            OnlyTheseChanged(text, saved, "41");
            DxfDBPoint again = ByHandle<DxfDBPoint>(DxfDatabase.Parse(saved), "41");
            Assert.Equal(Bits(new GeoPoint3(7.5, -8.25, 9.0)), Bits(again.Position));
            Assert.Equal(Bits(new GeoVector3(0.0, 0.6, 0.8)), Bits(again.Normal));
            Assert.Equal(2.5, again.Thickness);
            Assert.Equal(Math.PI / 2, again.EcsRotation, 15);
            Assert.Contains(" 50\n90\n", Records(saved).Single(r => HandleOf(r) == "41"), StringComparison.Ordinal);
        }

        [Fact]
        public void APointMadeInCode_IsAppendedToEachVersion_AndReadBack()
        {
            foreach (string text in Drawings)
            {
                DxfDatabase db = DxfDatabase.Parse(text);
                var point = new DxfDBPoint(new GeoPoint3(9, 8, 7)) { ColorIndex = 2 };

                db.ModelSpace.AppendEntity(point);

                string saved = db.ToText();
                OnlyTheseChanged(text, saved, point.Handle);
                DxfDBPoint again = ByHandle<DxfDBPoint>(DxfDatabase.Parse(saved), point.Handle);
                Assert.Equal(Bits(new GeoPoint3(9, 8, 7)), Bits(again.Position));
                Assert.Equal(2, again.ColorIndex);
            }

            Assert.Equal(Bits(new GeoPoint3(0, 0, 0)), Bits(new DxfDBPoint().Position));
        }

        [Fact]
        public void APointErased_TakesItsRecordOut_AndRefusesASetter()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R12);
            DxfDBPoint point = ByHandle<DxfDBPoint>(db, "44");

            point.Erase();

            Assert.DoesNotContain(Records(db.ToText()), r => HandleOf(r) == "44");
            Assert.Throws<InvalidOperationException>(() => point.Position = new GeoPoint3(1, 1, 1));
        }

        [Fact]
        public void APointMoved_IsWhereEzdxfMovesIt()
        {
            // ezdxf 1.4.5 Point.transform on the oracle's turn: at (12.386899375733226, -0.37849026987776657, 7.290027054674102),
            // extrusion (0.3947397981737999, -0.07139249941787587, 0.9160150668873175).
            DxfDBPoint point = ByHandle<DxfDBPoint>(DxfDatabase.Parse(DxfFileEzdxfDrawings.R2000), "41");

            point.TransformBy(Turn);

            Assert.True(
                point.Position.DistanceTo(new GeoPoint3(12.386899375733226, -0.37849026987776657, 7.290027054674102))
                    <= 1E-12
            );
            Assert.True(
                point
                    .Normal.Subtract(new GeoVector3(0.3947397981737999, -0.07139249941787587, 0.9160150668873175))
                    .Length <= 1E-12
            );
        }

        [Fact]
        public void APointsExtents_FollowPdmodeAndPositivePdsize_AcrossAllTwentyValidModes()
        {
            // AutoCAD 2021 (accoreconsole, PDSIZE=10, POINT at (100, 200, 50), EcsRotation=0):
            // 0 = point itself; 1 = empty extents (1E+20..-1E+20); 2/34/66/98 = +/-10; 3/35/67/99 = +/-10/sqrt(2);
            // 4 = y in [200, 205]; 32/33/36/64/65/68/96/97/100 = +/-5.
            double diag = 10.0 * Math.Sqrt(0.5);
            var expected = new (int Mode, GeoPoint3? Min, GeoPoint3? Max)[]
            {
                (0, new GeoPoint3(100, 200, 50), new GeoPoint3(100, 200, 50)),
                (1, null, null),
                (2, new GeoPoint3(90, 190, 50), new GeoPoint3(110, 210, 50)),
                (3, new GeoPoint3(100 - diag, 200 - diag, 50), new GeoPoint3(100 + diag, 200 + diag, 50)),
                (4, new GeoPoint3(100, 200, 50), new GeoPoint3(100, 205, 50)),
                (32, new GeoPoint3(95, 195, 50), new GeoPoint3(105, 205, 50)),
                (33, new GeoPoint3(95, 195, 50), new GeoPoint3(105, 205, 50)),
                (34, new GeoPoint3(90, 190, 50), new GeoPoint3(110, 210, 50)),
                (35, new GeoPoint3(100 - diag, 200 - diag, 50), new GeoPoint3(100 + diag, 200 + diag, 50)),
                (36, new GeoPoint3(95, 195, 50), new GeoPoint3(105, 205, 50)),
                (64, new GeoPoint3(95, 195, 50), new GeoPoint3(105, 205, 50)),
                (65, new GeoPoint3(95, 195, 50), new GeoPoint3(105, 205, 50)),
                (66, new GeoPoint3(90, 190, 50), new GeoPoint3(110, 210, 50)),
                (67, new GeoPoint3(100 - diag, 200 - diag, 50), new GeoPoint3(100 + diag, 200 + diag, 50)),
                (68, new GeoPoint3(95, 195, 50), new GeoPoint3(105, 205, 50)),
                (96, new GeoPoint3(95, 195, 50), new GeoPoint3(105, 205, 50)),
                (97, new GeoPoint3(95, 195, 50), new GeoPoint3(105, 205, 50)),
                (98, new GeoPoint3(90, 190, 50), new GeoPoint3(110, 210, 50)),
                (99, new GeoPoint3(100 - diag, 200 - diag, 50), new GeoPoint3(100 + diag, 200 + diag, 50)),
                (100, new GeoPoint3(95, 195, 50), new GeoPoint3(105, 205, 50)),
            };

            DxfDatabase db = DxfDatabase.Parse(new DxfWriter().ToString());
            db.Pdsize = 10.0;
            var point = new DxfDBPoint(new GeoPoint3(100, 200, 50));
            db.ModelSpace.AppendEntity(point);

            foreach (var (mode, min, max) in expected)
            {
                db.Pdmode = mode;
                db.UpdateExt(true);

                if (min == null)
                {
                    Assert.Throws<InvalidOperationException>(() => point.GeometricExtents);
                    Assert.Equal(new GeoPoint3(1E+20, 1E+20, 1E+20), db.Extmin);
                    Assert.Equal(new GeoPoint3(-1E+20, -1E+20, -1E+20), db.Extmax);
                }
                else
                {
                    GeoAabb3 box = point.GeometricExtents;
                    Assert.True(
                        box.Min.IsEqualTo(min.Value, Tol),
                        "PDMODE=" + mode + " Min was " + box.Min + ", expected " + min.Value
                    );
                    Assert.True(
                        box.Max.IsEqualTo(max.Value, Tol),
                        "PDMODE=" + mode + " Max was " + box.Max + ", expected " + max.Value
                    );
                    Assert.True(db.Extmin.IsEqualTo(min.Value, Tol), "PDMODE=" + mode + " Extmin was " + db.Extmin);
                    Assert.True(db.Extmax.IsEqualTo(max.Value, Tol), "PDMODE=" + mode + " Extmax was " + db.Extmax);
                }
            }

            // PDMODE=1 contributes nothing when paired with another entity (AutoCAD: LINE (0,0)-(10,0) keeps (0,0)-(10,0)).
            db.Pdmode = 1;
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            db.UpdateExt(true);
            Assert.True(db.Extmin.IsEqualTo(new GeoPoint3(0, 0, 0), Tol));
            Assert.True(db.Extmax.IsEqualTo(new GeoPoint3(10, 0, 0), Tol));
        }

        [Fact]
        public void APointsExtents_TurnClockwiseByEcsRotation_LieInItsOcsPlane_AndIncludeThickness()
        {
            // AutoCAD 2021 (accoreconsole, PDSIZE=10, POINT at (100, 200, 50)):
            // ROT=30 deg: PDM=2 -> +/-8.660254; PDM=3/99 -> +/-9.659258; PDM=4 -> (100,200)-(102.5,204.330127);
            // PDM=64 -> +/-6.830127; ROT=90 deg PDM=4 -> (100,200)-(105,200).
            DxfDatabase db = DxfDatabase.Parse(new DxfWriter().ToString());
            db.Pdsize = 10.0;
            var point = new DxfDBPoint(new GeoPoint3(100, 200, 50)) { EcsRotation = Math.PI / 6.0 };
            db.ModelSpace.AppendEntity(point);

            db.Pdmode = 2;
            Assert.True(
                point.GeometricExtents.Min.IsEqualTo(new GeoPoint3(91.339745962156, 191.339745962156, 50), Tol)
            );
            Assert.True(
                point.GeometricExtents.Max.IsEqualTo(new GeoPoint3(108.660254037844, 208.660254037844, 50), Tol)
            );

            db.Pdmode = 99;
            Assert.True(
                point.GeometricExtents.Min.IsEqualTo(new GeoPoint3(90.340741737109, 190.340741737109, 50), Tol)
            );
            Assert.True(
                point.GeometricExtents.Max.IsEqualTo(new GeoPoint3(109.659258262891, 209.659258262891, 50), Tol)
            );

            db.Pdmode = 4;
            Assert.True(point.GeometricExtents.Min.IsEqualTo(new GeoPoint3(100, 200, 50), Tol));
            Assert.True(point.GeometricExtents.Max.IsEqualTo(new GeoPoint3(102.5, 204.330127018922, 50), Tol));

            db.Pdmode = 64;
            Assert.True(
                point.GeometricExtents.Min.IsEqualTo(new GeoPoint3(93.169872981078, 193.169872981078, 50), Tol)
            );
            Assert.True(
                point.GeometricExtents.Max.IsEqualTo(new GeoPoint3(106.830127018922, 206.830127018922, 50), Tol)
            );

            point.EcsRotation = Math.PI / 2.0;
            db.Pdmode = 4;
            Assert.True(point.GeometricExtents.Min.IsEqualTo(new GeoPoint3(100, 200, 50), Tol));
            Assert.True(point.GeometricExtents.Max.IsEqualTo(new GeoPoint3(105, 200, 50), Tol));

            // Non-Z normal (0, 1, 0): OCS u=(-1, 0, 0), v=(0, 0, 1). ROT=30 deg PDM=4 -> (97.5, 200, 50)..(100, 200, 54.330127).
            point.Normal = new GeoVector3(0, 1, 0);
            point.EcsRotation = Math.PI / 6.0;
            db.Pdmode = 4;
            Assert.True(point.GeometricExtents.Min.IsEqualTo(new GeoPoint3(97.5, 200, 50), Tol));
            Assert.True(point.GeometricExtents.Max.IsEqualTo(new GeoPoint3(100, 200, 54.330127018922), Tol));

            // Tilted normal (1, 1, 1)/sqrt(3) with circle PDM=32: reach = 5 * sqrt(2/3) = 4.082482904639 on each axis.
            point.Normal = new GeoVector3(1, 1, 1);
            point.EcsRotation = 0.0;
            db.Pdmode = 32;
            double tilted = 5.0 * Math.Sqrt(2.0 / 3.0);
            Assert.True(
                point.GeometricExtents.Min.IsEqualTo(new GeoPoint3(100 - tilted, 200 - tilted, 50 - tilted), Tol)
            );
            Assert.True(
                point.GeometricExtents.Max.IsEqualTo(new GeoPoint3(100 + tilted, 200 + tilted, 50 + tilted), Tol)
            );

            // Thickness 20 along (0, 0, 1): extrudes visible modes by +20 in Z; PDMODE=1 remains empty.
            point.Normal = new GeoVector3(0, 0, 1);
            point.Thickness = 20.0;
            db.Pdmode = 0;
            Assert.True(point.GeometricExtents.Min.IsEqualTo(new GeoPoint3(100, 200, 50), Tol));
            Assert.True(point.GeometricExtents.Max.IsEqualTo(new GeoPoint3(100, 200, 70), Tol));

            db.Pdmode = 2;
            Assert.True(point.GeometricExtents.Min.IsEqualTo(new GeoPoint3(90, 190, 50), Tol));
            Assert.True(point.GeometricExtents.Max.IsEqualTo(new GeoPoint3(110, 210, 70), Tol));

            db.Pdmode = 1;
            Assert.Throws<InvalidOperationException>(() => point.GeometricExtents);
        }

        [Fact]
        public void APointsExtents_ForViewDependentPdsize_StayAtThePoint_AndStayEmptyForModeOne()
        {
            // View-dependent PDSIZE (0 = 5% of screen height, negative = % of screen height): a standalone database has no
            // screen viewport, so visible modes stay at Position while PDMODE=1 stays empty.
            DxfDatabase db = DxfDatabase.Parse(new DxfWriter().ToString());
            var point = new DxfDBPoint(new GeoPoint3(100, 200, 0));
            db.ModelSpace.AppendEntity(point);

            foreach (double pdsize in new[] { 0.0, -10.0 })
            {
                db.Pdsize = pdsize;

                db.Pdmode = 1;
                db.UpdateExt(true);
                Assert.Throws<InvalidOperationException>(() => point.GeometricExtents);
                Assert.Equal(new GeoPoint3(1E+20, 1E+20, 1E+20), db.Extmin);
                Assert.Equal(new GeoPoint3(-1E+20, -1E+20, -1E+20), db.Extmax);

                foreach (int mode in new[] { 0, 2, 32, 34, 64, 99 })
                {
                    db.Pdmode = mode;
                    db.UpdateExt(true);
                    Assert.True(point.GeometricExtents.Min.IsEqualTo(new GeoPoint3(100, 200, 0), Tol));
                    Assert.True(point.GeometricExtents.Max.IsEqualTo(new GeoPoint3(100, 200, 0), Tol));
                    Assert.True(db.Extmin.IsEqualTo(new GeoPoint3(100, 200, 0), Tol));
                    Assert.True(db.Extmax.IsEqualTo(new GeoPoint3(100, 200, 0), Tol));
                }
            }
        }
    }
}
