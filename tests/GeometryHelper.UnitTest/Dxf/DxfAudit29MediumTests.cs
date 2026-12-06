using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfAudit29MediumTests
    {
        private static readonly Tolerance Tight = new Tolerance(1E-6, 1E-6);

        private static IReadOnlyList<DxfTypedValue> OwnGroups(DxfEntity entity) =>
            entity.Item.File.OwnGroupsOf(entity.Item, 0);

        [Fact]
        public void A1_RegionShape_ShortLeadingLineWithinTolerance_ChainsIntoClosedLoop()
        {
            var tol = new Tolerance(1E-3, 1E-3);
            DxfCurve[] edges =
            {
                new DxfLine(new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(5E-4, 0.0, 0.0)),
                new DxfLine(new GeoPoint3(5E-4, 0.0, 0.0), new GeoPoint3(10.0, 0.0, 0.0)),
                new DxfLine(new GeoPoint3(10.0, 0.0, 0.0), new GeoPoint3(10.0, 10.0, 0.0)),
                new DxfLine(new GeoPoint3(10.0, 10.0, 0.0), new GeoPoint3(0.0, 0.0, 0.0)),
            };

            DxfRegionShape shape = DxfRegionShape.Create(edges, null, tol);

            Assert.Single(shape.Loops);
            Assert.Equal(50.0, shape.Area, 3);
        }

        [Fact]
        public void A2_RegionShape_ZeroLengthLine_IsRejected()
        {
            var tol = new Tolerance(1E-3, 1E-5);
            DxfCurve[] edges =
            {
                new DxfLine(new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(10.0, 0.0, 0.0)),
                new DxfLine(new GeoPoint3(10.0, 0.0, 0.0), new GeoPoint3(10.0, 0.0, 0.0)),
                new DxfLine(new GeoPoint3(10.0, 0.0, 0.0), new GeoPoint3(5.0, 10.0, 0.0)),
                new DxfLine(new GeoPoint3(5.0, 10.0, 0.0), new GeoPoint3(0.0, 0.0, 0.0)),
            };

            Assert.Throws<ArgumentException>(() => DxfRegionShape.Create(edges, null, tol));
        }

        [Fact]
        public void A3_AcisEllipseRatioAboveOne_ExplodesAndInvalidSatGeometryRejected()
        {
            // (a) Valid ACIS ellipse-curve with ratio = 2.0 (minor > major) converts to canonical DxfEllipse (ratio = 0.5)
            string satRatio2 =
                "700 0 1 0\n"
                + "@8 Geometry @14 GeometryHelper @24 Thu Jan 01 00:00:00 2026\n"
                + "1 9.9999999999999995e-007 1e-010\n"
                + "body $-1 $1 $-1 $-1 #\n"
                + "lump $-1 $-1 $2 $0 #\n"
                + "shell $-1 $-1 $-1 $3 $-1 $1 #\n"
                + "face $-1 $-1 $4 $2 $-1 $5 forward single #\n"
                + "loop $-1 $-1 $6 $3 #\n"
                + "plane-surface $-1 0 0 0 0 0 1 1 0 0 forward_v I I I I #\n"
                + "coedge $-1 $6 $6 $-1 $7 forward $4 $-1 #\n"
                + "edge $-1 $8 $8 $6 $9 forward #\n"
                + "vertex $-1 $7 $10 #\n"
                + "ellipse-curve $-1 0 0 0 0 0 1 5 0 0 2 I I #\n"
                + "point $-1 5 0 0 #\n"
                + "End-of-ACIS-data\n";

            AcisBody body = AcisReader.FromSat(satRatio2.Split('\n'));
            Assert.NotNull(body);
            var shape = new DxfRegionShape(body);
            DxfCurve curve = Assert.Single(shape.Loops[0].Curves);
            var ellipse = Assert.IsType<DxfEllipse>(curve);
            Assert.Equal(0.5, ellipse.RadiusRatio, 6);
            Assert.Equal(10.0, ellipse.MajorRadius, 6);
            Assert.Equal(5.0, ellipse.MinorRadius, 6);

            // (b) Corrupt SAT with plane-surface normal (0,0,0) or ellipse ratio=0 or NaN returns null
            string satZeroNormal = satRatio2.Replace(
                "plane-surface $-1 0 0 0 0 0 1 1 0 0",
                "plane-surface $-1 0 0 0 0 0 0 1 0 0"
            );
            Assert.Null(AcisReader.FromSat(satZeroNormal.Split('\n')));

            string satZeroRatio = satRatio2.Replace(
                "ellipse-curve $-1 0 0 0 0 0 1 5 0 0 2",
                "ellipse-curve $-1 0 0 0 0 0 1 5 0 0 0"
            );
            Assert.Null(AcisReader.FromSat(satZeroRatio.Split('\n')));

            string satNaN = satRatio2.Replace("point $-1 5 0 0 #", "point $-1 NaN 0 0 #");
            Assert.Null(AcisReader.FromSat(satNaN.Split('\n')));
        }

        [Fact]
        public void A4_AcisCorruptCoedgeRhoCycleAndOpenLoop_ReturnNullWithoutSpinning()
        {
            // Rho-shaped coedge cycle: $6 -> $11 -> $11 (never returns to $6)
            string satRhoCycle =
                "700 0 1 0\n"
                + "@8 Geometry @14 GeometryHelper @24 Thu Jan 01 00:00:00 2026\n"
                + "1 9.9999999999999995e-007 1e-010\n"
                + "body $-1 $1 $-1 $-1 #\n"
                + "lump $-1 $-1 $2 $0 #\n"
                + "shell $-1 $-1 $-1 $3 $-1 $1 #\n"
                + "face $-1 $-1 $4 $2 $-1 $5 forward single #\n"
                + "loop $-1 $-1 $6 $3 #\n"
                + "plane-surface $-1 0 0 0 0 0 1 1 0 0 forward_v I I I I #\n"
                + "coedge $-1 $11 $11 $-1 $7 forward $4 $-1 #\n"
                + "edge $-1 $8 $8 $6 $9 forward #\n"
                + "vertex $-1 $7 $10 #\n"
                + "ellipse-curve $-1 0 0 0 0 0 1 5 0 0 1 I I #\n"
                + "point $-1 5 0 0 #\n"
                + "coedge $-1 $11 $6 $-1 $7 forward $4 $-1 #\n"
                + "End-of-ACIS-data\n";

            Assert.Null(AcisReader.WiresFromSat(satRhoCycle.Split('\n')));
            Assert.Null(AcisReader.FromSat(satRhoCycle.Split('\n')));

            // Open coedge chain: $6 -> $-1 (null next)
            string satOpen = satRhoCycle.Replace("coedge $-1 $11 $11 $-1 $7", "coedge $-1 $-1 $-1 $-1 $7");
            Assert.Null(AcisReader.FromSat(satOpen.Split('\n')));
        }

        [Fact]
        public void EN21_MTextScaledHeightsOverflow_DoesNotThrowFormatException()
        {
            var mtext = new DxfMText { Contents = @"\H1e308;A", TextHeight = 10.0 };

            mtext.TransformBy(GeoTransform3.Scaling(10.0));

            Assert.NotNull(mtext.Contents);
            Assert.DoesNotContain("Infinity", mtext.Contents);
        }

        [Fact]
        public void EN22_ViewportClipWithClipOffAndErase_CleansReactorsAndSun()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord ps = db.BlockTable["*Paper_Space"];
            var vp = new DxfViewport();
            var c1 = new DxfCircle(new GeoPoint3(10.0, 10.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 5.0);
            var c2 = new DxfCircle(new GeoPoint3(20.0, 10.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 5.0);
            ps.AppendEntity(vp);
            ps.AppendEntity(c1);
            ps.AppendEntity(c2);

            // ClipTo while NonRectClipOn is turned off: must still remove old reactor on c1
            vp.ClipTo(c1);
            vp.NonRectClipOn = false;
            vp.ClipTo(c2);
            Assert.DoesNotContain(c1.Item.File.GroupsOf(c1.Item), p =>
                p.TypeCode == 330 && p.Value.Trim() == vp.Handle
            );

            // RemoveClip while NonRectClipOn is false: must still erase c2 and remove reactor
            vp.NonRectClipOn = false;
            vp.RemoveClip();
            Assert.True(c2.IsErased);

            // EraseViewport: must remove reactor on clip boundary and erase owned SUN
            var c3 = new DxfCircle(new GeoPoint3(30.0, 10.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 5.0);
            ps.AppendEntity(c3);
            vp.ClipTo(c3);
            vp.SetSun(new DxfSun());
            string sunHandle = OwnGroups(vp).First(g => g.TypeCode == 361).Value.Trim();
            Assert.NotNull(db.File.ObjectItem(sunHandle));

            vp.Erase();

            Assert.DoesNotContain(c3.Item.File.GroupsOf(c3.Item), p =>
                p.TypeCode == 330 && p.Value.Trim() == vp.Handle
            );
            Assert.Null(db.File.ObjectItem(sunHandle));
        }

        [Fact]
        public void EN23_Polyline2dSplineFitOpen_InterpolatesWidthToExactEndWidth()
        {
            var db = new DxfDatabase("AC1032");
            db.Splinesegs = 8;
            var poly = new DxfPolyline2d(
                DxfPoly2dType.SimplePoly,
                new[]
                {
                    new GeoPoint3(0.0, 0.0, 0.0),
                    new GeoPoint3(10.0, 10.0, 0.0),
                    new GeoPoint3(20.0, 0.0, 0.0),
                    new GeoPoint3(30.0, 10.0, 0.0),
                },
                0.0,
                false,
                0.0,
                10.0,
                null
            );
            db.ModelSpace.AppendEntity(poly);

            poly.ConvertToPolyType(DxfPoly2dType.CubicSplinePoly);

            DxfVertex2d[] splineVertices = poly.Where(v => v.VertexType == DxfVertex2dType.SplineFitVertex).ToArray();
            Assert.True(splineVertices.Length >= 2);
            // The last segment (second-to-last vertex) must reach EndWidth == 10.0
            Assert.Equal(10.0, splineVertices[splineVertices.Length - 2].EndWidth, 6);
        }

        [Fact]
        public void EN24_Polyline2dReverseCurve_PreservesTangentAndSeparatesSplineFrameFromFitVertices()
        {
            // (a) Curve-fit polyline with TangentUsed (flag 2) and group 50 on vertex 0
            var poly = new DxfPolyline2d(
                DxfPoly2dType.SimplePoly,
                new[] { new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(10.0, 5.0, 0.0), new GeoPoint3(20.0, 0.0, 0.0) },
                0.0,
                false,
                0.0,
                0.0,
                null
            );
            DxfVertex2d[] verts = poly.ToArray();
            verts[0].Tangent = Math.PI / 4.0;
            verts[0].TangentUsed = true;

            poly.ReverseCurve();

            DxfVertex2d[] after = poly.ToArray();
            // After reverse, vertex 0 moved to last (index 2) and must carry TangentUsed + reversed tangent (50), while index 0 has no TangentUsed.
            Assert.False(after[0].TangentUsed);
            Assert.True(after[2].TangentUsed);
            Assert.Equal(5.0 * Math.PI / 4.0, after[2].Tangent, 6);

            // (b) Closed spline-fit polyline with negative SPLINESEGS keeps closed arc bulge after ReverseCurve
            var db = new DxfDatabase("AC1032");
            db.Splinesegs = -4;
            var sp = new DxfPolyline2d(
                DxfPoly2dType.SimplePoly,
                new[]
                {
                    new GeoPoint3(0.0, 0.0, 0.0),
                    new GeoPoint3(10.0, 0.0, 0.0),
                    new GeoPoint3(10.0, 10.0, 0.0),
                    new GeoPoint3(0.0, 10.0, 0.0),
                },
                0.0,
                true,
                0.0,
                0.0,
                null
            );
            db.ModelSpace.AppendEntity(sp);
            sp.ConvertToPolyType(DxfPoly2dType.CubicSplinePoly);
            double areaBefore = sp.Area;

            sp.ReverseCurve();

            Assert.Equal(areaBefore, sp.Area, 2);
            // Control frame vertices remain control vertices and fit vertices remain fit vertices
            Assert.Equal(4, sp.Count(v => v.VertexType == DxfVertex2dType.SplineControlVertex));
            Assert.Contains(sp.Where(v => v.VertexType == DxfVertex2dType.SplineFitVertex), v =>
                Math.Abs(v.Bulge) > 1E-6
            );
        }

        [Fact]
        public void EN25_FaceRecordAndPolyFaceMesh_HandlesIntMinValueAndShortMinValueWithoutOverflow()
        {
            var faceMin = new DxfFaceRecord(short.MinValue, 1, 2, 0);
            Assert.True(faceMin.GetVertexAt(0) >= 0);

            var db = new DxfDatabase("AC1032");
            var mesh = new DxfPolyFaceMesh();
            db.ModelSpace.AppendEntity(mesh);
            mesh.AppendVertex(new DxfPolyFaceMeshVertex(new GeoPoint3(0.0, 0.0, 0.0)));
            mesh.AppendVertex(new DxfPolyFaceMeshVertex(new GeoPoint3(10.0, 0.0, 0.0)));
            mesh.AppendVertex(new DxfPolyFaceMeshVertex(new GeoPoint3(0.0, 10.0, 0.0)));
            mesh.AppendVertex(new DxfPolyFaceMeshVertex(new GeoPoint3(10.0, 10.0, 0.0)));
            mesh.AppendFaceRecord(new DxfFaceRecord(1, 2, 3, 0));

            string dxfMesh = db.ToText();
            int faceAt = dxfMesh.IndexOf("AcDbFaceRecord", StringComparison.Ordinal);
            Assert.True(faceAt > 0);
            string dxfCorrupt =
                dxfMesh.Substring(0, faceAt)
                + new System.Text.RegularExpressions.Regex(@"(?m)^(\s*71\r?\n)\s*1\b").Replace(
                    dxfMesh.Substring(faceAt),
                    "${1}-2147483648",
                    1
                );
            DxfDatabase loaded = DxfDatabase.Parse(dxfCorrupt);
            DxfPolyFaceMesh loadedMesh = loaded.ModelSpace.OfType<DxfPolyFaceMesh>().Single();
            DxfFaceRecord loadedFace = loadedMesh.OfType<DxfFaceRecord>().Single();

            Assert.True(loadedFace.GetVertexAt(0) >= 0);
            Assert.False(loadedFace.IsEdgeVisibleAt(0));
            // Erasing unused vertex 4 must not throw OverflowException while scanning faces
            loadedMesh.OfType<DxfPolyFaceMeshVertex>().ElementAt(3).Erase();
            loadedFace.MakeEdgeVisibleAt(0);
            Assert.True(loadedFace.IsEdgeVisibleAt(0));
        }

        [Fact]
        public void EN26_MInsertBlock_NegativeColumnsOrRows_DoesNotThrowArgumentOutOfRange()
        {
            var db = new DxfDatabase("AC1032");
            var blk = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(blk);
            blk.AppendEntity(new DxfCircle(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 5.0));

            var outer = new DxfBlockTableRecord { Name = "OUTER" };
            db.BlockTable.Add(outer);
            var minsert = new DxfMInsertBlock(new GeoPoint3(0.0, 0.0, 0.0), blk, 2, 2, 10.0, 10.0);
            outer.AppendEntity(minsert);
            var outerInsert = new DxfBlockReference(new GeoPoint3(0.0, 0.0, 0.0), outer);
            db.ModelSpace.AppendEntity(outerInsert);

            string dxf = db.ToText();
            int at = dxf.IndexOf("AcDbMInsertBlock", StringComparison.Ordinal);
            Assert.True(at > 0);
            string dxfBad =
                dxf.Substring(0, at)
                + new System.Text.RegularExpressions.Regex(@"(?m)^(\s*70\r?\n)\s*2\b").Replace(
                    dxf.Substring(at),
                    "${1}-1",
                    1
                );
            DxfDatabase loaded = DxfDatabase.Parse(dxfBad);
            DxfBlockReference loadedOuter = loaded.ModelSpace.OfType<DxfBlockReference>().Single();

            GeoAabb3 extents = loadedOuter.GeometryExtentsBestFit(
                GeoTransform3.Translation(new GeoVector3(1.0, 0.0, 0.0))
            );
            Assert.True(extents.IsValid);
        }

        [Fact]
        public void EN27_MlineBuilderMoveVertexAt_ValidatesPointAndMinimumVertexCount()
        {
            var db = new DxfDatabase("AC1032");
            DxfMlineStyle style = db.AddMlineStyle("S", new DxfMlineStyleSettings());
            var builder = new DxfMlineBuilder(style);
            builder.Points.Add(new GeoPoint3(0.0, 0.0, 0.0));

            // Moving vertex on a 1-point builder must not crash with negative index [-1]
            Assert.Throws<InvalidOperationException>(() => builder.MoveVertexAt(0, new GeoPoint3(1.0, 0.0, 0.0)));

            // NaN point must be rejected with ArgumentException
            builder.Points.Add(new GeoPoint3(10.0, 0.0, 0.0));
            Assert.Throws<ArgumentException>(() => builder.MoveVertexAt(0, new GeoPoint3(double.NaN, 0.0, 0.0)));
        }

        [Fact]
        public void EN28_MeshExplodeWithBogusOverrideCount_ThrowsInvalidOperationInsteadOfOverflowingLoop()
        {
            // Minimal MESH record with 3 vertices, 1 triangle face, 0 edges, 0 creases, and bogus 90 = 2000000000 overrides.
            string dxf =
                "0\nSECTION\n2\nENTITIES\n"
                + "0\nMESH\n5\nAA\n100\nAcDbEntity\n8\n0\n100\nAcDbSubDMesh\n"
                + "71\n2\n72\n0\n91\n0\n92\n3\n"
                + "10\n0\n20\n0\n30\n0\n"
                + "10\n10\n20\n0\n30\n0\n"
                + "10\n0\n20\n10\n30\n0\n"
                + "93\n4\n90\n3\n90\n0\n90\n1\n90\n2\n"
                + "94\n0\n95\n0\n"
                + "90\n2000000000\n"
                + "0\nENDSEC\n0\nEOF\n";

            DxfDatabase db = DxfDatabase.Parse(dxf);
            DxfUnknownEntity mesh = db.ModelSpace.OfType<DxfUnknownEntity>().Single();

            Assert.Throws<InvalidOperationException>(() => mesh.Explode());
        }

        [Fact]
        public void EN29_ConcurrentReadsOnPolylineAndHatch_DoNotRaceOrThrow()
        {
            var poly = new DxfPolyline();
            for (int i = 0; i < 20; i++)
            {
                poly.AddVertexAt(i, new GeoPoint2(i * 10.0, (i % 2) * 5.0), 0.0, 0.0, 0.0);
            }

            var hatch = new DxfHatch();
            hatch.AppendLoop(
                DxfHatchLoopTypes.External,
                new[]
                {
                    new GeoPoint2(0.0, 0.0),
                    new GeoPoint2(10.0, 0.0),
                    new GeoPoint2(10.0, 10.0),
                    new GeoPoint2(0.0, 10.0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0 }
            );
            hatch.AppendLoop(
                DxfHatchLoopTypes.Default,
                new[]
                {
                    new GeoPoint2(2.0, 2.0),
                    new GeoPoint2(8.0, 2.0),
                    new GeoPoint2(8.0, 8.0),
                    new GeoPoint2(2.0, 8.0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0 }
            );

            // Stress concurrent reads across threads
            Exception caught = null;
            System.Threading.Tasks.Parallel.For(0, 16, _ =>
            {
                try
                {
                    for (int k = 0; k < 50; k++)
                    {
                        GeoPoint2 p = poly.GetPoint2dAt(10);
                        double a = hatch.Area;
                        if (!p.IsValid || !(a > 0.0))
                        {
                            throw new InvalidOperationException("Corrupt concurrent read.");
                        }
                    }
                }
                catch (Exception ex)
                {
                    caught = ex;
                }
            });
            Assert.Null(caught);
        }

        [Fact]
        public void EN30_ZeroRadiusCircleArcEllipse_RejectsOutOfRangeParameters()
        {
            var circle = new DxfCircle();
            Assert.Throws<ArgumentOutOfRangeException>(() => circle.GetSplitCurves(new[] { 100.0, 200.0 }));

            var arc = new DxfArc();
            Assert.Throws<ArgumentOutOfRangeException>(() => arc.GetPointAtParameter(100.0));

            var ellipse = new DxfEllipse();
            Assert.Throws<ArgumentOutOfRangeException>(() => ellipse.GetPointAtParameter(100.0));
        }

        [Fact]
        public void EN31_TableConstructorWithIntOverflowCellCount_ThrowsArgumentOutOfRange()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 50000, 50000, 10.0, 10.0)
            );
        }

        [Fact]
        public void EN32_TableCopyFrom_CopiesTableContentDataLinksAndSyncsExpandedDimensions()
        {
            string withLink = DxfDimensionDrawings
                .R2018.Replace("$HANDSEED\n  5\n10A\n", "$HANDSEED\n  5\nA03\n")
                .Replace("  3\nEZDXF_META\n350\n2D\n", "  3\nACAD_DATALINK\n350\nA00\n  3\nEZDXF_META\n350\n2D\n")
                .Replace(
                    "  0\nENDSEC\n  0\nEOF\n",
                    "  0\nDICTIONARY\n  5\nA00\n330\nA\n100\nAcDbDictionary\n281\n1\n  3\nParts\n350\nA01\n"
                        + "  0\nDATALINK\n  5\nA01\n102\n{ACAD_REACTORS\n330\nA00\n102\n}\n330\nA00\n100\nAcDbDataLink\n  1\nAcExcel\n300\nBill of parts\n301\nData source file: parts.xlsx\n302\nparts.xlsx!Sheet1!A1:A2\n"
                        + " 90\n2\n 91\n1179649\n 92\n1\n170\n2026\n171\n10\n172\n20\n173\n13\n174\n31\n175\n10\n176\n484\n177\n1\n 93\n0\n304\nUpdated\n"
                        + " 94\n0\n305\nCUSTOMDATA\n  1\nDATAMAP_BEGIN\n309\nDATAMAP_END\n360\nA02\n"
                        + "  0\nXRECORD\n  5\nA02\n330\nA01\n100\nAcDbXrecord\n280\n1\n  1\ncached\n  0\nENDSEC\n  0\nEOF\n"
                );
            DxfDatabase db = DxfDatabase.Parse(withLink);
            DxfDataLink link = (DxfDataLink)db.DataLinkDictionary.GetAt("Parts");
            DxfTable table = db.ModelSpace.OfType<DxfTable>().First();

            table.SetDataLink(1, 0, link);
            Assert.NotNull(table.GetDataLink(1, 0));

            // Copy cell (1,0) to (2,0) — must copy TABLECONTENT data link too
            table.CopyFrom(table, DxfTableCopyOptions.None, new DxfCellRange(1, 0, 1, 0), new DxfCellRange(2, 0, 2, 0));
            Assert.NotNull(table.GetDataLink(2, 0));

            // Expand table via CopyFrom with ExpandOrContractTable and verify TABLECONTENT rows match
            table.CopyFrom(
                table,
                DxfTableCopyOptions.ExpandOrContractTable,
                new DxfCellRange(1, 0, 2, 1),
                new DxfCellRange(3, 0, 4, 1)
            );
            Assert.Equal(5, table.NumRows);
            table.SetValue(4, 0, "Expanded");
            Assert.Equal("Expanded", table.TextString(4, 0));
        }

        [Fact]
        public void EN33_DimensionNormalSetter_DoesNotInsertNonExistentPointGroup16()
        {
            var dim = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(10.0, 0.0, 0.0),
                new GeoPoint3(5.0, 5.0, 0.0),
                string.Empty,
                null
            );

            Assert.DoesNotContain(OwnGroups(dim), g => g.TypeCode == 16 || g.TypeCode == 26 || g.TypeCode == 36);

            dim.Normal = new GeoVector3(-1.0, -1.0, -1.0);

            Assert.DoesNotContain(OwnGroups(dim), g => g.TypeCode == 16 || g.TypeCode == 26 || g.TypeCode == 36);
        }

        [Fact]
        public void EN34_FlatMLeaderTransformBy_RejectsZeroZScaleAndZShearWithoutPartialMutation()
        {
            var db = new DxfDatabase("AC1032");
            var styles = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", styles);
            styles.SetAt("Standard", new DxfMLeaderStyle());
            var blk = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(blk);

            var ml = new DxfMLeader();
            db.ModelSpace.AppendEntity(ml);
            ml.BlockContent = blk;
            string before = db.ToText();

            Assert.Throws<ArgumentException>(() => ml.TransformBy(GeoTransform3.Scaling(1.0, 1.0, 0.0)));
            Assert.Equal(before, db.ToText());

            var zShear = new GeoTransform3(
                new double[,]
                {
                    { 1.0, 0.0, 1.0, 0.0 },
                    { 0.0, 1.0, 0.0, 0.0 },
                    { 0.0, 0.0, 1.0, 0.0 },
                    { 0.0, 0.0, 0.0, 1.0 },
                }
            );
            Assert.Throws<ArgumentException>(() => ml.TransformBy(zShear));
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void EN35_LeaderAndMLeaderExplode_ZeroArrowSizeAndSegmentParallelToNormal_DoNotCrash()
        {
            var db = new DxfDatabase("AC1032");
            var arrow = new DxfBlockTableRecord { Name = "ARR" };
            db.BlockTable.Add(arrow);
            arrow.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(-1, 0.5, 0)));

            // (a) DxfLeader with Dimasz = 0 and block arrow
            var leaderZero = new DxfLeader();
            leaderZero.AppendVertex(new GeoPoint3(0.0, 0.0, 0.0));
            leaderZero.AppendVertex(new GeoPoint3(10.0, 0.0, 0.0));
            db.ModelSpace.AppendEntity(leaderZero);
            leaderZero.Dimasz = 0.0;
            leaderZero.Dimldrblk = arrow;
            IReadOnlyList<DxfEntity> partsZero = leaderZero.Explode();
            Assert.NotEmpty(partsZero);

            // (b) DxfLeader whose first segment is parallel to Normal (0,0,1)
            var leaderParallel = new DxfLeader();
            leaderParallel.AppendVertex(new GeoPoint3(0.0, 0.0, 0.0));
            leaderParallel.AppendVertex(new GeoPoint3(0.0, 0.0, 10.0));
            db.ModelSpace.AppendEntity(leaderParallel);
            IReadOnlyList<DxfEntity> partsParallel = leaderParallel.Explode();
            Assert.NotEmpty(partsParallel);
        }

        [Fact]
        public void EN36_HatchEdgeChords_HugeRadiusIsBoundedAndAccurate()
        {
            // Circle of radius 1e16: 1.0 - 0.1/r == 1.0 caused Acos(1) == 0 -> Infinity -> int.MinValue -> collapsed to 33 chords.
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
            hatch.AppendLoop(
                DxfHatchLoopTypes.External,
                new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(2E16, 0.0) },
                new[] { 1.0, 1.0 }
            );
            IReadOnlyList<DxfEntity> solids = hatch.FillSolids();
            Assert.InRange(solids.OfType<DxfSolid>().Count(), 100, 8192);

            // Also verify r = 1e9 does not blow up (previously 444,288 entities / ~2 min).
            var hatchBig = new DxfHatch();
            hatchBig.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
            hatchBig.AppendLoop(
                DxfHatchLoopTypes.External,
                new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(2E9, 0.0) },
                new[] { 1.0, 1.0 }
            );
            IReadOnlyList<DxfEntity> solidsBig = hatchBig.FillSolids();
            Assert.InRange(solidsBig.OfType<DxfSolid>().Count(), 100, 8192);
        }

        [Fact]
        public void EN37_TableDate_SingleCharFormatAndTurkishLocaleMonthName()
        {
            var date = new DateTime(2020, 1, 5);
            var enUs = System.Globalization.CultureInfo.GetCultureInfo("en-US");

            // (a) Single-char formats "." and "y" must not throw or emit standard format "January 2020"
            Assert.Equal(".", DxfTableDate.Text(date, ".", enUs));
            Assert.Equal("20", DxfTableDate.Text(date, "y", enUs));

            // (b) Month name matching uses passed culture, not CurrentCulture (tr-TR maps 'I' -> 'ı' not 'i')
            var prev = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(
                    "tr-TR"
                );
                Assert.True(DxfTableDate.TryRead("APRIL 1 2020", enUs, out DateTime parsed));
                Assert.Equal(new DateTime(2020, 4, 1), parsed);
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = prev;
            }
        }

        [Fact]
        public void EN38_TableEditingTextEngineering_Carries12InchesToNextFoot()
        {
            Assert.Equal("2'", DxfTableEditingText.Engineering(23.999999999999996));
            Assert.Equal("1'", DxfTableEditingText.Engineering(11.999999999999998));
        }
    }
}
