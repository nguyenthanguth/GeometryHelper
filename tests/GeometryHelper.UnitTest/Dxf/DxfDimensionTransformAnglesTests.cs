using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Explicit text rotation (group 53) and horizontal direction (group 51) of a <see cref="DxfDimension"/> under
    /// <see cref="DxfEntity.TransformBy(GeoTransform3)"/>, <see cref="DxfBlockReference.Explode"/> and
    /// <see cref="DxfDimension.Normal"/>, compared against AutoCAD 2021 (measured with headless accoreconsole).
    /// </summary>
    public class DxfDimensionTransformAnglesTests
    {
        private const double Degree = Math.PI / 180.0;

        private static DxfRotatedDimension MakeLinear(
            out DxfDatabase db,
            double rotationDeg = 0.0,
            double textRotationDeg = 25.0,
            double horizontalRotationDeg = 0.0
        )
        {
            db = new DxfDatabase("AC1032");
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0.0, 20.0, 0.0), new GeoPoint3(100.0, 20.0, 0.0)));
            var dim = new DxfRotatedDimension(
                rotationDeg * Degree,
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(100.0, 0.0, 0.0),
                new GeoPoint3(100.0, 20.0, 0.0),
                string.Empty,
                null
            )
            {
                DimBlock = picture,
                TextPosition = new GeoPoint3(50.0, 20.0, 0.0),
                UsingDefaultTextPosition = true,
            };

            if (textRotationDeg != 0.0)
            {
                dim.TextRotation = textRotationDeg * Degree;
            }

            if (horizontalRotationDeg != 0.0)
            {
                dim.HorizontalRotation = horizontalRotationDeg * Degree;
            }

            db.ModelSpace.AppendEntity(dim);
            return dim;
        }

        private static DxfRotatedDimension ExplodeBlockLinear(
            double sx,
            double sy,
            double rotDeg,
            double rotationDeg = 0.0,
            double textRotationDeg = 25.0,
            double horizontalRotationDeg = 0.0,
            double? sz = null
        )
        {
            var db = new DxfDatabase("AC1032");
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0.0, 20.0, 0.0), new GeoPoint3(100.0, 20.0, 0.0)));
            var dim = new DxfRotatedDimension(
                rotationDeg * Degree,
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(100.0, 0.0, 0.0),
                new GeoPoint3(100.0, 20.0, 0.0),
                string.Empty,
                null
            )
            {
                DimBlock = picture,
                TextPosition = new GeoPoint3(50.0, 20.0, 0.0),
                UsingDefaultTextPosition = true,
            };

            if (textRotationDeg != 0.0)
            {
                dim.TextRotation = textRotationDeg * Degree;
            }

            if (horizontalRotationDeg != 0.0)
            {
                dim.HorizontalRotation = horizontalRotationDeg * Degree;
            }

            var block = new DxfBlockTableRecord { Name = "BDIM" };
            db.BlockTable.Add(block);
            block.AppendEntity(dim);

            var insert = new DxfBlockReference(new GeoPoint3(200.0, 50.0, 0.0), block)
            {
                ScaleFactors = new GeoVector3(sx, sy, sz ?? Math.Abs(sx)),
                Rotation = rotDeg * Degree,
            };
            db.ModelSpace.AppendEntity(insert);

            DxfRotatedDimension exploded = insert.Explode().OfType<DxfRotatedDimension>().Single();

            if (sx * sy < 0.0)
            {
                exploded.Normal = new GeoVector3(0.0, 0.0, 1.0);
            }

            return exploded;
        }

        [Fact]
        public void ADimensionWithTextRotation_UnderUniformTransformsAndNormalChange_KeepsTextRotation()
        {
            // AutoCAD 2021 (A_ROT_30, A_ROT_M30, A_SCALE_2, A_MIRR0_X/Y/DIAG, P5_ROT3D_X180_TR25, P6_ROT3D_X90_TR25):
            // 53 stays 25 degrees and 51 stays 0 through every uniform transform and normal change.
            GeoTransform3[] transforms =
            {
                GeoTransform3.RotationZ(30.0 * Degree),
                GeoTransform3.RotationZ(-30.0 * Degree),
                GeoTransform3.Scaling(2.0),
                GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(200.0, 0.0, 0.0), new GeoVector3(1.0, 0.0, 0.0))),
                GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(0.0, 100.0, 0.0), new GeoVector3(0.0, 1.0, 0.0))),
                GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(1.0, -1.0, 0.0))),
                GeoTransform3.RotationX(Math.PI),
                GeoTransform3.RotationX(Math.PI / 2.0),
            };

            foreach (GeoTransform3 transform in transforms)
            {
                DxfRotatedDimension dim = MakeLinear(out _);
                dim.TransformBy(transform);
                Assert.Equal(25.0 * Degree, dim.TextRotation, 9);
                Assert.Equal(0.0, dim.HorizontalRotation, 9);
            }

            DxfRotatedDimension flipped = MakeLinear(out _);
            flipped.Normal = new GeoVector3(0.0, 0.0, -1.0);
            Assert.Equal(25.0 * Degree, flipped.TextRotation, 9);
            flipped.Normal = new GeoVector3(0.0, 0.0, 1.0);
            Assert.Equal(25.0 * Degree, flipped.TextRotation, 9);
        }

        [Theory]
        [InlineData(-1.0, 1.0, 0.0)]
        [InlineData(-1.0, 1.0, 30.0)]
        [InlineData(1.0, -1.0, 0.0)]
        [InlineData(1.0, 1.0, 30.0)]
        [InlineData(-2.0, 2.0, 30.0)]
        [InlineData(2.0, 2.0, 30.0)]
        [InlineData(-1.0, -1.0, 30.0)]
        public void ADimensionExplodedFromUniformInsert_KeepsTextRotationAndZeroHorizontalDirection(
            double sx,
            double sy,
            double rotDeg
        )
        {
            // AutoCAD 2021 (BTR, CTR1, CTR2, CTR3, C_U_*): 53 stays 25 degrees and 51 stays 0.
            DxfRotatedDimension exploded = ExplodeBlockLinear(sx, sy, rotDeg);
            Assert.Equal(25.0 * Degree, exploded.TextRotation, 9);
            Assert.Equal(0.0, exploded.HorizontalRotation, 9);
        }

        [Theory]
        [InlineData(-1.0, 2.0, 30.0, 150.0)]
        [InlineData(-2.0, 1.0, 0.0, 180.0)]
        [InlineData(2.0, 1.0, 30.0, 330.0)]
        [InlineData(1.0, 2.0, 30.0, 330.0)]
        [InlineData(2.0, 1.0, 0.0, 0.0)]
        [InlineData(1.0, 2.0, 0.0, 0.0)]
        [InlineData(1.0, -2.0, 30.0, 330.0)]
        [InlineData(1.0, -2.0, 0.0, 0.0)]
        [InlineData(-1.0, -2.0, 30.0, 150.0)]
        public void ADimensionExplodedFromNonUniformInsert_WritesHorizontalDirectionAndKeepsTextRotation(
            double sx,
            double sy,
            double rotDeg,
            double expected51Deg
        )
        {
            // AutoCAD 2021 (BNU1, BNU2, BNM2, C_*): 51 is the negative of the transformed horizontal axis in [0, 360),
            // and 53 stays 25 degrees.
            DxfRotatedDimension exploded = ExplodeBlockLinear(sx, sy, rotDeg);
            Assert.Equal(25.0 * Degree, exploded.TextRotation, 9);
            Assert.Equal(expected51Deg * Degree, exploded.HorizontalRotation, 6);
        }

        [Fact]
        public void ARotatedDimensionAt45Degrees_ExplodedFromNonUniformInsert_TracksHorizontalAxisNotDimensionLine()
        {
            // AutoCAD 2021 (C_2_1_30_R45): 50 = 45 deg, 51 = 0 deg under (2, 1, R30) gives 50 = 56.5651 deg, 51 = 330 deg.
            DxfRotatedDimension exploded = ExplodeBlockLinear(2.0, 1.0, 30.0, rotationDeg: 45.0, textRotationDeg: 0.0);
            double expected50 = (Math.Atan2(1.0, 2.0) * (180.0 / Math.PI) + 30.0) * Degree;
            Assert.Equal(expected50, exploded.Rotation, 6);
            Assert.Equal(330.0 * Degree, exploded.HorizontalRotation, 6);
        }

        [Fact]
        public void ADimensionWithExistingHorizontalDirection_MatchesAutoCadUnderUniformAndNonUniformTransforms()
        {
            // AutoCAD 2021 (P1_UCS20_DIRECT_ROT30, P1_UCS20_DIRECT_SCALE2): 51 = 340 deg (-20 deg from UCS Z 20) stays 340
            // under uniform ROTATE and SCALE, and 53 stays 25.
            DxfRotatedDimension rotated = MakeLinear(
                out _,
                rotationDeg: 20.0,
                textRotationDeg: 25.0,
                horizontalRotationDeg: 340.0
            );
            rotated.TransformBy(GeoTransform3.RotationZ(30.0 * Degree));
            Assert.Equal(340.0 * Degree, rotated.HorizontalRotation, 9);
            Assert.Equal(25.0 * Degree, rotated.TextRotation, 9);

            DxfRotatedDimension scaled = MakeLinear(
                out _,
                rotationDeg: 20.0,
                textRotationDeg: 25.0,
                horizontalRotationDeg: 340.0
            );
            scaled.TransformBy(GeoTransform3.Scaling(2.0));
            Assert.Equal(340.0 * Degree, scaled.HorizontalRotation, 9);
            Assert.Equal(25.0 * Degree, scaled.TextRotation, 9);

            // AutoCAD 2021 (B_UCS20_EXPL_2_1_30 -> 51 = 319.6859 deg; B_UCS20_EXPL_M1_2_30 -> 51 = 186.0524 deg).
            DxfRotatedDimension nu = ExplodeBlockLinear(
                2.0,
                1.0,
                30.0,
                rotationDeg: 20.0,
                textRotationDeg: 25.0,
                horizontalRotationDeg: 340.0
            );
            Assert.Equal(319.6859 * Degree, nu.HorizontalRotation, 4);
            Assert.Equal(25.0 * Degree, nu.TextRotation, 9);

            DxfRotatedDimension mnu = ExplodeBlockLinear(
                -1.0,
                2.0,
                30.0,
                rotationDeg: 20.0,
                textRotationDeg: 25.0,
                horizontalRotationDeg: 340.0
            );
            Assert.Equal(186.0524 * Degree, mnu.HorizontalRotation, 4);
            Assert.Equal(25.0 * Degree, mnu.TextRotation, 9);
        }

        [Fact]
        public void AlignedRadialAndOrdinateDimensions_KeepTextRotationAndWriteHorizontalDirectionWhenNonUniform()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "BMULTI" };
            db.BlockTable.Add(block);

            DxfBlockTableRecord Pic()
            {
                var p = new DxfBlockTableRecord { Name = "*D" };
                db.BlockTable.Add(p);
                p.AppendEntity(new DxfLine(new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(10.0, 0.0, 0.0)));
                return p;
            }

            block.AppendEntity(
                new DxfAlignedDimension(
                    new GeoPoint3(0.0, 0.0, 0.0),
                    new GeoPoint3(100.0, 50.0, 0.0),
                    new GeoPoint3(50.0, 60.0, 0.0),
                    string.Empty,
                    null
                )
                {
                    DimBlock = Pic(),
                    TextRotation = 25.0 * Degree,
                }
            );
            block.AppendEntity(
                new DxfRadialDimension(
                    new GeoPoint3(0.0, 0.0, 0.0),
                    new GeoPoint3(50.0, 0.0, 0.0),
                    10.0,
                    string.Empty,
                    null
                )
                {
                    DimBlock = Pic(),
                    TextRotation = 25.0 * Degree,
                }
            );
            block.AppendEntity(
                new DxfOrdinateDimension(
                    true,
                    new GeoPoint3(50.0, 30.0, 0.0),
                    new GeoPoint3(50.0, 80.0, 0.0),
                    string.Empty,
                    null
                )
                {
                    DimBlock = Pic(),
                    TextRotation = 25.0 * Degree,
                }
            );

            var insert = new DxfBlockReference(new GeoPoint3(200.0, 50.0, 0.0), block)
            {
                ScaleFactors = new GeoVector3(2.0, 1.0, 1.0),
                Rotation = 30.0 * Degree,
            };
            db.ModelSpace.AppendEntity(insert);

            // AutoCAD 2021 (D_ALN_2_1_30, D_RAD_2_1_30, D_ORD_EXPL_2_1_30): all keep 53 = 25 deg and write 51 = 330 deg
            // (ordinate stores -30 deg in GeometryHelper before [0, 360) normalisation).
            var pieces = insert.Explode();
            DxfAlignedDimension aligned = pieces.OfType<DxfAlignedDimension>().Single();
            DxfRadialDimension radial = pieces.OfType<DxfRadialDimension>().Single();
            DxfOrdinateDimension ordinate = pieces.OfType<DxfOrdinateDimension>().Single();

            Assert.Equal(25.0 * Degree, aligned.TextRotation, 9);
            Assert.Equal(330.0 * Degree, aligned.HorizontalRotation, 6);

            Assert.Equal(25.0 * Degree, radial.TextRotation, 9);
            Assert.Equal(330.0 * Degree, radial.HorizontalRotation, 6);

            Assert.Equal(25.0 * Degree, ordinate.TextRotation, 9);
            Assert.Equal(-30.0 * Degree, ordinate.HorizontalRotation, 6);
        }

        [Theory]
        [InlineData(2.0, 2.0, 1.0, 30.0, 0.0, 0.0, 330.0)]
        [InlineData(-2.0, 2.0, 1.0, 30.0, 0.0, 0.0, 150.0)]
        [InlineData(1.0, 1.0, 2.0, 30.0, 0.0, 0.0, 330.0)]
        [InlineData(2.0, 2.0, 1.0, 30.0, 20.0, 340.0, 310.0)]
        [InlineData(-2.0, 2.0, 1.0, 30.0, 20.0, 340.0, 170.0)]
        [InlineData(1.0, 1.0, 2.0, 30.0, 20.0, 340.0, 310.0)]
        [InlineData(2.0, 2.0, 1.0, 0.0, 20.0, 340.0, 340.0)]
        public void ADimensionExplodedFromInsertNonUniformInZ_WritesTransformedHorizontalDirectionAsAutoCad(
            double sx,
            double sy,
            double sz,
            double rotDeg,
            double rotationDeg,
            double horizontalDeg,
            double expected51Deg
        )
        {
            // AutoCAD 2021 (Z2, Z4, Z5, Z8, Z10, Z11, Z13): |sx| == |sy| != |sz| is non-uniform in 3D, so 51 is
            // transformed in [0, 360) and 53 stays 25 degrees.
            DxfRotatedDimension exploded = ExplodeBlockLinear(
                sx,
                sy,
                rotDeg,
                rotationDeg: rotationDeg,
                textRotationDeg: 25.0,
                horizontalRotationDeg: horizontalDeg,
                sz: sz
            );
            Assert.Equal(25.0 * Degree, exploded.TextRotation, 9);
            Assert.Equal(expected51Deg * Degree, exploded.HorizontalRotation, 5);
        }

        [Theory]
        [InlineData(1.0, 1.0, 1.0, 30.0)]
        [InlineData(-1.0, 1.0, 1.0, 0.0)]
        [InlineData(-1.0, 1.0, 1.0, 30.0)]
        [InlineData(2.0, 2.0, 2.0, 30.0)]
        [InlineData(-2.0, 2.0, 2.0, 30.0)]
        [InlineData(2.0, 2.0, 2.0, 0.0)]
        public void ADimensionWithExistingHorizontalDirection_ExplodedFrom3DUniformInsert_Resets51ToZeroAsAutoCad(
            double sx,
            double sy,
            double sz,
            double rotDeg
        )
        {
            // AutoCAD 2021 (E1_U20_1_1_30, E1_U20_M1_1_0, E1_U20_M1_1_30, Z7, Z9, Z12): 3D-uniform EXPLODE resets
            // non-ordinate group 51 from 340 degrees to 0 and keeps 53 = 25 degrees.
            DxfRotatedDimension exploded = ExplodeBlockLinear(
                sx,
                sy,
                rotDeg,
                rotationDeg: 20.0,
                textRotationDeg: 25.0,
                horizontalRotationDeg: 340.0,
                sz: sz
            );
            Assert.Equal(25.0 * Degree, exploded.TextRotation, 9);
            Assert.Equal(0.0, exploded.HorizontalRotation, 6);
        }

        [Theory]
        [InlineData(-1.0, 1.0, 1.0, 0.0, -1.0, 1.0, 1.0, 0.0, 0.0, 0.0, 0.0, 0.0)]
        [InlineData(-1.0, 1.0, 1.0, 30.0, -1.0, 1.0, 1.0, 20.0, 0.0, 0.0, 350.0, 0.0)]
        [InlineData(1.0, 1.0, 1.0, 30.0, -1.0, 1.0, 1.0, 0.0, 0.0, 0.0, 150.0, 0.0)]
        [InlineData(2.0, 1.0, 1.0, 0.0, -1.0, 1.0, 1.0, 30.0, 0.0, 0.0, 210.0, 150.0)]
        [InlineData(-1.0, 1.0, 1.0, 0.0, -1.0, 2.0, 1.0, 30.0, 0.0, 0.0, 30.0, 330.0)]
        [InlineData(-1.0, 1.0, 1.0, 0.0, -1.0, 1.0, 1.0, 30.0, 20.0, 340.0, 50.0, 0.0)]
        [InlineData(2.0, 1.0, 1.0, 0.0, -1.0, 1.0, 1.0, 30.0, 20.0, 340.0, 199.6859, 160.3141)]
        [InlineData(-1.0, 1.0, 1.0, 0.0, 1.0, -1.0, 1.0, 0.0, 0.0, 0.0, 180.0, 0.0)]
        [InlineData(1.0, 2.0, 1.0, 0.0, 2.0, 1.0, 1.0, 0.0, 20.0, 340.0, 20.0, 340.0)]
        [InlineData(-1.0, 2.0, 1.0, 0.0, -2.0, 1.0, 1.0, 0.0, 20.0, 340.0, 20.0, 340.0)]
        [InlineData(1.0, 2.0, 1.0, 0.0, -1.0, 1.0, 1.0, 30.0, 20.0, 340.0, 173.9476, 186.0524)]
        public void NestedMirroredAndNonUniformInserts_ExplodedInTwoSteps_MatchAutoCadAngles(
            double inSx,
            double inSy,
            double inSz,
            double inRotDeg,
            double outSx,
            double outSy,
            double outSz,
            double outRotDeg,
            double dimRotDeg,
            double dim51Deg,
            double expected50Deg,
            double expected51Deg
        )
        {
            // AutoCAD 2021 (N1..N5, N10..N12, N14, N15, N17): two-step EXPLODE of nested inserts preserves 53 = 25 deg
            // and yields AutoCAD's 50 and 51.
            var db = new DxfDatabase("AC1032");
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0.0, 20.0, 0.0), new GeoPoint3(100.0, 20.0, 0.0)));
            var dim = new DxfRotatedDimension(
                dimRotDeg * Degree,
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(100.0, 0.0, 0.0),
                new GeoPoint3(100.0, 20.0, 0.0),
                string.Empty,
                null
            )
            {
                DimBlock = picture,
                TextPosition = new GeoPoint3(50.0, 20.0, 0.0),
                UsingDefaultTextPosition = true,
                TextRotation = 25.0 * Degree,
            };

            if (dim51Deg != 0.0)
            {
                dim.HorizontalRotation = dim51Deg * Degree;
            }

            var innerBlock = new DxfBlockTableRecord { Name = "INNER" };
            db.BlockTable.Add(innerBlock);
            innerBlock.AppendEntity(dim);

            var outerBlock = new DxfBlockTableRecord { Name = "OUTER" };
            db.BlockTable.Add(outerBlock);
            outerBlock.AppendEntity(
                new DxfBlockReference(GeoPoint3.Origin, innerBlock)
                {
                    ScaleFactors = new GeoVector3(inSx, inSy, inSz),
                    Rotation = inRotDeg * Degree,
                }
            );

            var outerInsert = new DxfBlockReference(new GeoPoint3(200.0, 50.0, 0.0), outerBlock)
            {
                ScaleFactors = new GeoVector3(outSx, outSy, outSz),
                Rotation = outRotDeg * Degree,
            };
            db.ModelSpace.AppendEntity(outerInsert);

            DxfBlockReference midInsert = outerInsert.Explode().OfType<DxfBlockReference>().Single();
            db.ModelSpace.AppendEntity(midInsert);
            DxfRotatedDimension exploded = midInsert.Explode().OfType<DxfRotatedDimension>().Single();

            if (exploded.Normal.Z < 0.0)
            {
                exploded.Normal = new GeoVector3(0.0, 0.0, 1.0);
            }

            double actual50Deg = DxfOcsTransform.WholeTurn(exploded.Rotation / Degree);
            double actual51Deg = DxfOcsTransform.WholeTurn(exploded.HorizontalRotation / Degree);
            Assert.Equal(25.0 * Degree, exploded.TextRotation, 9);
            Assert.Equal(expected50Deg, actual50Deg, 3);
            Assert.Equal(expected51Deg, actual51Deg, 3);
        }

        [Fact]
        public void NestedShearedMirroredInsertExplodedByGeometryHelper_ComposesTransformsForHorizontalDirectionAndKeeps53()
        {
            // When GeometryHelper auto-explodes a sheared nested mirrored insert (inner (-1, 1, 1, R30) inside
            // outer (2, 1, 1, R0)), composing outer * inner maps (1, 0, 0) to (-sqrt(3), -0.5, 0) at 196.1021 deg?
            // Check exact vector: inner (-1, 1, R30) maps (1, 0) -> (-cos30, -sin30) = (-0.866025, -0.5);
            // outer (2, 1, R0) maps (-cos30, -sin30) -> (-2*cos30, -sin30) = (-1.732051, -0.5), angle 196.102114 deg,
            // so 50 = 196.102114 deg and 51 = 360 - 196.102114 = 163.897886 deg, while 53 stays 25 deg.
            var db = new DxfDatabase("AC1032");
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0.0, 20.0, 0.0), new GeoPoint3(100.0, 20.0, 0.0)));
            var dim = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(100.0, 0.0, 0.0),
                new GeoPoint3(100.0, 20.0, 0.0),
                string.Empty,
                null
            )
            {
                DimBlock = picture,
                TextPosition = new GeoPoint3(50.0, 20.0, 0.0),
                UsingDefaultTextPosition = true,
                TextRotation = 25.0 * Degree,
            };

            var innerBlock = new DxfBlockTableRecord { Name = "INNER" };
            db.BlockTable.Add(innerBlock);
            innerBlock.AppendEntity(dim);

            var outerBlock = new DxfBlockTableRecord { Name = "OUTER" };
            db.BlockTable.Add(outerBlock);
            outerBlock.AppendEntity(
                new DxfBlockReference(GeoPoint3.Origin, innerBlock)
                {
                    ScaleFactors = new GeoVector3(-1.0, 1.0, 1.0),
                    Rotation = 30.0 * Degree,
                }
            );

            var outerInsert = new DxfBlockReference(new GeoPoint3(200.0, 50.0, 0.0), outerBlock)
            {
                ScaleFactors = new GeoVector3(2.0, 1.0, 1.0),
                Rotation = 0.0,
            };
            db.ModelSpace.AppendEntity(outerInsert);

            DxfRotatedDimension exploded = outerInsert.Explode().OfType<DxfRotatedDimension>().Single();
            exploded.Normal = new GeoVector3(0.0, 0.0, 1.0);

            double expected50Deg = DxfOcsTransform.WholeTurn(
                Math.Atan2(-Math.Sin(30.0 * Degree), -2.0 * Math.Cos(30.0 * Degree)) / Degree
            );
            double expected51Deg = DxfOcsTransform.WholeTurn(-expected50Deg);
            Assert.Equal(25.0 * Degree, exploded.TextRotation, 9);
            Assert.Equal(expected50Deg, DxfOcsTransform.WholeTurn(exploded.Rotation / Degree), 4);
            Assert.Equal(expected51Deg, DxfOcsTransform.WholeTurn(exploded.HorizontalRotation / Degree), 4);
        }
    }
}
