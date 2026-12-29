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
            // AutoCAD 2021 writes an entity opened erased (g57/acad, ms/probe/qa.cs), and it stays erased.
            point.Position = new GeoPoint3(1, 1, 1);
            Assert.Equal(1.0, point.Position.X, 9);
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

            // Tilted normal (1, 1, 1)/sqrt(3) with circle PDM=32: exact circle reach = 5 * sqrt(2/3) = 4.082482904639
            // on each axis (AutoCAD's display tessellates the circle as a polygon, within tolerance of exact).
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

        [Fact]
        public void APointInsideAnInsertOrNestedInsert_ScalesItsExtentsWithTheInsert_AndModeOneHasNoExtents()
        {
            // AutoCAD 2021 (accoreconsole, measure.utf8.txt & measure-r2.utf8.txt):
            // PTB has POINT (10,20,0).
            // - INSERT at (50,50) scale (2,2,2), PDMODE=34 PDSIZE=10 -> (50,70)-(90,110); PDMODE=1 -> empty extents.
            // - INSERT at (50,50) scale (2,3,1), PDMODE=34 PDSIZE=10 -> (50,80)-(90,140); PDMODE=32 -> (60,95)-(80,125).
            // - Nested OUTER (scale 3 at (100,0)) -> PTB (scale 2 at (5,0)), PDMODE=34 -> (115,60)-(235,180); PDMODE=1 -> empty.
            DxfDatabase db = DxfDatabase.Parse(new DxfWriter().ToString());
            var ptb = new DxfBlockTableRecord { Name = "PTB" };
            db.BlockTable.Add(ptb);
            ptb.AppendEntity(new DxfDBPoint(new GeoPoint3(10, 20, 0)));

            var insert = new DxfBlockReference(new GeoPoint3(50, 50, 0), ptb)
            {
                ScaleFactors = new GeoVector3(2, 2, 2),
            };
            db.ModelSpace.AppendEntity(insert);

            db.Pdmode = 34;
            db.Pdsize = 10.0;
            db.UpdateExt(true);
            Assert.True(
                insert.GeometricExtents.Min.IsEqualTo(new GeoPoint3(50, 70, 0), Tol),
                "Scale (2,2,2) Min was " + insert.GeometricExtents.Min
            );
            Assert.True(
                insert.GeometricExtents.Max.IsEqualTo(new GeoPoint3(90, 110, 0), Tol),
                "Scale (2,2,2) Max was " + insert.GeometricExtents.Max
            );
            Assert.True(db.Extmin.IsEqualTo(new GeoPoint3(50, 70, 0), Tol));
            Assert.True(db.Extmax.IsEqualTo(new GeoPoint3(90, 110, 0), Tol));

            // Non-uniform scale (2, 3, 1) with PDMODE 34 and PDMODE 32 (circle scaled into ellipse).
            insert.ScaleFactors = new GeoVector3(2, 3, 1);
            Assert.True(insert.GeometricExtents.Min.IsEqualTo(new GeoPoint3(50, 80, 0), Tol));
            Assert.True(insert.GeometricExtents.Max.IsEqualTo(new GeoPoint3(90, 140, 0), Tol));

            db.Pdmode = 32;
            Assert.True(insert.GeometricExtents.Min.IsEqualTo(new GeoPoint3(60, 95, 0), Tol));
            Assert.True(insert.GeometricExtents.Max.IsEqualTo(new GeoPoint3(80, 125, 0), Tol));

            // PDMODE=1 inside an INSERT has empty extents.
            db.Pdmode = 1;
            Assert.Throws<InvalidOperationException>(() => insert.GeometricExtents);
            db.UpdateExt(true);
            Assert.Equal(new GeoPoint3(1E+20, 1E+20, 1E+20), db.Extmin);
            Assert.Equal(new GeoPoint3(-1E+20, -1E+20, -1E+20), db.Extmax);

            // Nested INSERT: OUTER (scale 3 at (100,0)) -> PTB (scale 2 at (5,0)).
            insert.Erase();
            var outer = new DxfBlockTableRecord { Name = "OUTER" };
            db.BlockTable.Add(outer);
            outer.AppendEntity(
                new DxfBlockReference(new GeoPoint3(5, 0, 0), ptb) { ScaleFactors = new GeoVector3(2, 2, 2) }
            );
            var nestedInsert = new DxfBlockReference(new GeoPoint3(100, 0, 0), outer)
            {
                ScaleFactors = new GeoVector3(3, 3, 3),
            };
            db.ModelSpace.AppendEntity(nestedInsert);

            db.Pdmode = 34;
            db.UpdateExt(true);
            Assert.True(nestedInsert.GeometricExtents.Min.IsEqualTo(new GeoPoint3(115, 60, 0), Tol));
            Assert.True(nestedInsert.GeometricExtents.Max.IsEqualTo(new GeoPoint3(235, 180, 0), Tol));
            Assert.True(db.Extmin.IsEqualTo(new GeoPoint3(115, 60, 0), Tol));
            Assert.True(db.Extmax.IsEqualTo(new GeoPoint3(235, 180, 0), Tol));

            db.Pdmode = 1;
            Assert.Throws<InvalidOperationException>(() => nestedInsert.GeometricExtents);
            db.UpdateExt(true);
            Assert.Equal(new GeoPoint3(1E+20, 1E+20, 1E+20), db.Extmin);
            Assert.Equal(new GeoPoint3(-1E+20, -1E+20, -1E+20), db.Extmax);
        }

        [Fact]
        public void APointOnDefpointsOrInADimensionBlock_IgnoresPdmodeAndPdsize_WhileNormalPointInDimBlockUsesThem()
        {
            // AutoCAD 2021 (accoreconsole, measure-r2c.utf8.txt):
            // Any POINT on layer Defpoints (model space, normal block, or *D dimension block) always stays at Position
            // regardless of PDMODE=34/PDSIZE=50 or PDMODE=1.
            DxfDatabase db = DxfDatabase.Parse(new DxfWriter().ToString());
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "Defpoints" });
            var defPt = new DxfDBPoint(new GeoPoint3(100, 200, 0)) { Layer = "Defpoints" };
            db.ModelSpace.AppendEntity(defPt);

            db.Pdsize = 50.0;
            foreach (int mode in new[] { 34, 1 })
            {
                db.Pdmode = mode;
                db.UpdateExt(true);
                Assert.True(
                    defPt.GeometricExtents.Min.IsEqualTo(new GeoPoint3(100, 200, 0), Tol),
                    "Defpoints model POINT PDM=" + mode + " Min was " + defPt.GeometricExtents.Min
                );
                Assert.True(defPt.GeometricExtents.Max.IsEqualTo(new GeoPoint3(100, 200, 0), Tol));
                Assert.True(db.Extmin.IsEqualTo(new GeoPoint3(100, 200, 0), Tol));
                Assert.True(db.Extmax.IsEqualTo(new GeoPoint3(100, 200, 0), Tol));
            }

            // Defpoints POINT inside a normal BLOCK/INSERT also stays at Position.
            defPt.Erase();
            var defBlk = new DxfBlockTableRecord { Name = "DEFBLK" };
            db.BlockTable.Add(defBlk);
            defBlk.AppendEntity(new DxfDBPoint(new GeoPoint3(10, 20, 0)) { Layer = "Defpoints" });
            var defIns = new DxfBlockReference(new GeoPoint3(0, 0, 0), defBlk);
            db.ModelSpace.AppendEntity(defIns);

            foreach (int mode in new[] { 34, 1 })
            {
                db.Pdmode = mode;
                Assert.True(defIns.GeometricExtents.Min.IsEqualTo(new GeoPoint3(10, 20, 0), Tol));
                Assert.True(defIns.GeometricExtents.Max.IsEqualTo(new GeoPoint3(10, 20, 0), Tol));
            }

            // Dimension block *D: Defpoints points stay at (0,0)-(100,0) under PDMODE 34 and 1; a non-Defpoints point
            // inside the block still follows PDMODE/PDSIZE.
            DxfDatabase dimDb = DxfDatabase.Parse(DxfDimensionDrawings.R2018);
            DxfDimension dim = dimDb.ModelSpace.OfType<DxfDimension>().First();
            GeoAabb3 baseline = dim.GeometricExtents;

            dimDb.Pdsize = 50.0;
            dimDb.Pdmode = 34;
            Assert.True(dim.GeometricExtents.Min.IsEqualTo(baseline.Min, Tol));
            Assert.True(dim.GeometricExtents.Max.IsEqualTo(baseline.Max, Tol));

            dimDb.Pdmode = 1;
            Assert.True(dim.GeometricExtents.Min.IsEqualTo(baseline.Min, Tol));
            Assert.True(dim.GeometricExtents.Max.IsEqualTo(baseline.Max, Tol));

            // Add a normal layer-0 POINT inside the dimension's block: PDMODE=34 expands it, PDMODE=1 skips it.
            DxfBlockTableRecord dimBlock = dim.DimBlock;
            dimBlock.AppendEntity(new DxfDBPoint(new GeoPoint3(0, 0, 0)) { Layer = "0" });
            dimDb.Pdmode = 34;
            Assert.True(dim.GeometricExtents.Min.X <= -49.0);
            dimDb.Pdmode = 1;
            Assert.True(dim.GeometricExtents.Min.IsEqualTo(baseline.Min, Tol));
            Assert.True(dim.GeometricExtents.Max.IsEqualTo(baseline.Max, Tol));
        }

        [Fact]
        public void UpdateExt_OnModeOnePoints_SkipsWithoutThrowingPerPoint()
        {
            DxfDatabase db = DxfDatabase.Parse(new DxfWriter().ToString());
            db.Pdmode = 1;
            db.Pdsize = 10.0;

            for (int i = 0; i < 500; i++)
            {
                db.ModelSpace.AppendEntity(new DxfDBPoint(new GeoPoint3(i, i * 2, 0)));
            }

            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));

            int thrown = 0;

            void Count(object sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
            {
                if (e.Exception is InvalidOperationException)
                {
                    System.Threading.Interlocked.Increment(ref thrown);
                }
            }

            AppDomain.CurrentDomain.FirstChanceException += Count;

            try
            {
                db.UpdateExt(true);
            }
            finally
            {
                AppDomain.CurrentDomain.FirstChanceException -= Count;
            }

            Assert.Equal(0, thrown);
            Assert.True(db.Extmin.IsEqualTo(new GeoPoint3(0, 0, 0), Tol));
            Assert.True(db.Extmax.IsEqualTo(new GeoPoint3(10, 0, 0), Tol));
        }

        [Fact]
        public void AnInsertWithAMissingNestedBlock_DoesNotThrowInUpdateExtOrGeometricExtents_AcrossPdmodes()
        {
            // Reviewer probe 1: block ABLK holds POINT (10,20), LINE (0,0)-(5,0) and an INSERT of a missing block NOPE;
            // inserted at origin beside model LINE (-50,-50)-(-40,-40). Must never throw under PDMODE 0, 34 or 1.
            DxfDatabase db = DxfDatabase.Parse(new DxfWriter().ToString());
            var temp = new DxfBlockTableRecord { Name = "TEMP_MISSING" };
            db.BlockTable.Add(temp);
            var ablk = new DxfBlockTableRecord { Name = "ABLK" };
            db.BlockTable.Add(ablk);
            ablk.AppendEntity(new DxfDBPoint(new GeoPoint3(10, 20, 0)));
            ablk.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, 0, 0)));
            ablk.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), temp));

            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), ablk));
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(-50, -50, 0), new GeoPoint3(-40, -40, 0)));

            // Rewrite only the nested INSERT's block name to a missing block NOPE, then reopen.
            string text = db.ToText();
            int ablkBlock = text.IndexOf(
                "\nABLK\n",
                text.IndexOf("BLOCKS\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            int refAt = text.IndexOf("\nTEMP_MISSING\n", ablkBlock, StringComparison.Ordinal);
            Assert.True(refAt > 0);
            text = text.Substring(0, refAt) + "\nNOPE\n" + text.Substring(refAt + "\nTEMP_MISSING\n".Length);

            db = DxfDatabase.Parse(text);
            DxfBlockReference ins = db.ModelSpace.OfType<DxfBlockReference>().Single();

            db.Pdsize = 10.0;

            db.Pdmode = 0;
            db.UpdateExt(true);
            Assert.True(ins.GeometricExtents.Min.IsEqualTo(new GeoPoint3(0, 0, 0), Tol));
            Assert.True(ins.GeometricExtents.Max.IsEqualTo(new GeoPoint3(10, 20, 0), Tol));
            Assert.True(db.Extmin.IsEqualTo(new GeoPoint3(-50, -50, 0), Tol));
            Assert.True(db.Extmax.IsEqualTo(new GeoPoint3(10, 20, 0), Tol));

            db.Pdmode = 34;
            db.UpdateExt(true);
            Assert.True(ins.GeometricExtents.Min.IsEqualTo(new GeoPoint3(0, 0, 0), Tol));
            Assert.True(ins.GeometricExtents.Max.IsEqualTo(new GeoPoint3(20, 30, 0), Tol));
            Assert.True(db.Extmin.IsEqualTo(new GeoPoint3(-50, -50, 0), Tol));
            Assert.True(db.Extmax.IsEqualTo(new GeoPoint3(20, 30, 0), Tol));

            db.Pdmode = 1;
            db.UpdateExt(true);
            Assert.True(ins.GeometricExtents.Min.IsEqualTo(new GeoPoint3(0, 0, 0), Tol));
            Assert.True(ins.GeometricExtents.Max.IsEqualTo(new GeoPoint3(5, 0, 0), Tol));
            Assert.True(db.Extmin.IsEqualTo(new GeoPoint3(-50, -50, 0), Tol));
            Assert.True(db.Extmax.IsEqualTo(new GeoPoint3(5, 0, 0), Tol));
        }

        [Fact]
        public void AnInsertExceedingMaxPlacedEntities_DoesNotThrowInUpdateExt_AcrossPdmodes()
        {
            // Reviewer probe 2: block A holds a POINT and 1100 INSERTs of a 2000-LINE block (> 2 000 000 entities),
            // beside LINE (-5,-5)-(-4,-4). UpdateExt skips the oversized INSERT without throwing at PDMODE 0, 34 and 1.
            DxfDatabase db = DxfDatabase.Parse(new DxfWriter().ToString());
            var inner = new DxfBlockTableRecord { Name = "L2000" };
            db.BlockTable.Add(inner);

            for (int i = 0; i < 2000; i++)
            {
                inner.AppendEntity(new DxfLine(new GeoPoint3(0, i, 0), new GeoPoint3(1, i, 0)));
            }

            var outer = new DxfBlockTableRecord { Name = "OVERSIZED" };
            db.BlockTable.Add(outer);
            outer.AppendEntity(new DxfDBPoint(new GeoPoint3(10, 20, 0)));

            for (int i = 0; i < 1100; i++)
            {
                outer.AppendEntity(new DxfBlockReference(new GeoPoint3(i, 0, 0), inner));
            }

            var ins = new DxfBlockReference(new GeoPoint3(0, 0, 0), outer);
            db.ModelSpace.AppendEntity(ins);
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(-5, -5, 0), new GeoPoint3(-4, -4, 0)));

            db.Pdsize = 10.0;

            foreach (int mode in new[] { 0, 34, 1 })
            {
                db.Pdmode = mode;
                db.UpdateExt(true);
                Assert.True(db.Extmin.IsEqualTo(new GeoPoint3(-5, -5, 0), Tol));
                Assert.True(db.Extmax.IsEqualTo(new GeoPoint3(-4, -4, 0), Tol));
                Assert.Throws<InvalidOperationException>(() => ins.GeometricExtents);
            }
        }
    }
}
