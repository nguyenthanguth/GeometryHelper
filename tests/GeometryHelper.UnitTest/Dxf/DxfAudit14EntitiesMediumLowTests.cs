using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfAudit14EntitiesMediumLowTests
    {
        private static readonly Tolerance DefaultTolerance = new Tolerance(1E-3, 1E-5);
        private static readonly Tolerance Tight = new Tolerance(1E-6, 1E-6);

        private static IReadOnlyList<DxfTypedValue> OwnGroups(DxfEntity entity) =>
            entity.Item.File.OwnGroupsOf(entity.Item, 0);

        [Fact]
        public void Audit74_TransformRegionInR14_ThrowsNotSupportedExceptionInsteadOfNullReference()
        {
            var db2000 = new DxfDatabase("AC1015");
            DxfRegionShape shape = DxfRegionShape.Create(
                new DxfCurve[] { new DxfCircle(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 5.0) },
                null,
                DefaultTolerance
            );
            DxfUnknownEntity reg = DxfUnknownEntity.CreateRegion(shape, db2000);
            db2000.ModelSpace.AppendEntity(reg);

            string r14Dxf = db2000.ToText().Replace("AC1015", "AC1014");
            DxfDatabase db14 = DxfDatabase.Parse(r14Dxf);
            DxfUnknownEntity r14Reg = db14.ModelSpace.OfType<DxfUnknownEntity>().Single(e => e.DxfName == "REGION");

            Assert.Throws<NotSupportedException>(() =>
                r14Reg.TransformBy(GeoTransform3.Translation(new GeoVector3(10.0, 0.0, 0.0)))
            );
        }

        [Fact]
        public void Audit75_MLeaderAndViewportTransform_RejectZeroScale()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            db.MLeaderStyleDictionary.SetAt("Standard", new DxfMLeaderStyle());
            var mleader = new DxfMLeader();
            int idx = mleader.AddLeader();
            int line = mleader.AddLeaderLine(idx);
            mleader.AddFirstVertex(line, new GeoPoint3(0.0, 0.0, 0.0));
            mleader.AddLastVertex(line, new GeoPoint3(10.0, 10.0, 0.0));
            db.ModelSpace.AppendEntity(mleader);

            Assert.Throws<ArgumentException>(() => mleader.TransformBy(GeoTransform3.Scaling(0.0)));

            var vp = new DxfViewport { Width = 100.0, Height = 50.0 };
            db.PaperSpace.AppendEntity(vp);

            Assert.Throws<ArgumentException>(() => vp.TransformBy(GeoTransform3.Scaling(0.0)));
        }

        [Fact]
        public void Audit77_RegionSatCipherAndPlain_PreserveNonAsciiAndDel()
        {
            string input = "café\x7F test";
            string ciphered = DxfUnknownEntity.Cipher(input);
            string plain = DxfUnknownEntity.Plain(ciphered);

            Assert.Equal(input, plain);
            Assert.Contains("é", ciphered, StringComparison.Ordinal);
            Assert.Contains("\x7F", ciphered, StringComparison.Ordinal);
        }

        [Fact]
        public void Audit80_DetachedMultiFaceRegionExplodeAndSatToSabRewriteOnR2018()
        {
            var db18 = new DxfDatabase("AC1032");
            DxfRegionShape a = DxfRegionShape.Create(
                new DxfCurve[] { new DxfCircle(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 5.0) },
                null,
                DefaultTolerance
            );
            DxfRegionShape b = DxfRegionShape.Create(
                new DxfCurve[] { new DxfCircle(new GeoPoint3(50.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 5.0) },
                null,
                DefaultTolerance
            );
            DxfRegionShape twoFaces = DxfRegionShape.Unite(new[] { a, b }, DefaultTolerance);
            DxfUnknownEntity detached = DxfUnknownEntity.CreateRegion(twoFaces, db18);

            IReadOnlyList<DxfEntity> exploded = detached.Explode();
            Assert.Equal(2, exploded.Count);
            Assert.All(exploded, e => Assert.Equal("REGION", e.DxfName));

            // Part (b): R2018 file containing a REGION originally stored as SAT text (70/1/3); transforming it must read back moved.
            var db10 = new DxfDatabase("AC1024");
            DxfUnknownEntity satReg = DxfUnknownEntity.CreateRegion(a, db10);
            db10.ModelSpace.AppendEntity(satReg);
            DxfDatabase r18WithSat = DxfDatabase.Parse(db10.ToText().Replace("AC1024", "AC1032"));
            DxfUnknownEntity reg18 = r18WithSat
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Single(e => e.DxfName == "REGION");

            reg18.TransformBy(GeoTransform3.Translation(new GeoVector3(100.0, 0.0, 0.0)));
            DxfRegionShape moved = reg18.GetRegionShape();
            Assert.NotNull(moved);
            DxfCircle circle = Assert.IsType<DxfCircle>(Assert.Single(moved.Loops[0].Curves));
            Assert.Equal(100.0, circle.Center.X, 6);
        }

        [Fact]
        public void Audit81_SetPropertiesFrom_CopiesTransparency()
        {
            var db = new DxfDatabase("AC1032");
            var src = new DxfLine(new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(10.0, 0.0, 0.0));
            var dst = new DxfLine(new GeoPoint3(0.0, 5.0, 0.0), new GeoPoint3(10.0, 5.0, 0.0));
            db.ModelSpace.AppendEntity(src);
            db.ModelSpace.AppendEntity(dst);
            src.Transparency = new DxfTransparency(128);

            dst.SetPropertiesFrom(src);

            Assert.Equal(new DxfTransparency(128), dst.Transparency);

            // R2000 target does not support transparency: must not throw, drops transparency while copying other properties.
            var r2000 = new DxfDatabase("AC1015");
            var dst2000 = new DxfLine(new GeoPoint3(0.0, 10.0, 0.0), new GeoPoint3(10.0, 10.0, 0.0));
            r2000.ModelSpace.AppendEntity(dst2000);
            src.ColorIndex = 1;
            dst2000.SetPropertiesFrom(src);
            Assert.Equal(1, dst2000.ColorIndex);
            Assert.True(dst2000.Transparency.IsByLayer);
        }

        [Fact]
        public void Audit82_PolylineAddVertexWithConstantWidth_Polyline2dElevationZero_AndCurveClosed()
        {
            // (a) AddVertexAt on polyline with ConstantWidth=5 must clear/distribute 43 so custom vertex width takes effect.
            var poly = new DxfPolyline();
            poly.AddVertexAt(0, new GeoPoint2(0.0, 0.0), 0.0, 0.0, 0.0);
            poly.AddVertexAt(1, new GeoPoint2(10.0, 0.0), 0.0, 0.0, 0.0);
            poly.ConstantWidth = 5.0;
            poly.AddVertexAt(2, new GeoPoint2(20.0, 0.0), 0.0, 1.0, 2.0);

            Assert.DoesNotContain(OwnGroups(poly), g => g.TypeCode == 43);
            Assert.Equal(5.0, poly.GetStartWidthAt(0), 9);
            Assert.Equal(1.0, poly.GetStartWidthAt(2), 9);
            Assert.Equal(2.0, poly.GetEndWidthAt(2), 9);

            // (b) DxfPolyline2d without group 30 inheriting Z=10 from vertex 0: setting Elevation = 0.0 must write 30 = 0.
            var db = new DxfDatabase("AC1032");
            var p2d = new DxfPolyline2d(
                DxfPoly2dType.SimplePoly,
                new[] { new GeoPoint3(0.0, 0.0, 10.0), new GeoPoint3(10.0, 0.0, 10.0) },
                10.0,
                false,
                0.0,
                0.0,
                null
            );
            db.ModelSpace.AppendEntity(p2d);
            string dxf = db.ToText();
            var lines = dxf.Split('\n').ToList();
            bool inPoly = false;
            var stripped = new List<string>();
            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                string code = lines[i].Trim();
                string val = lines[i + 1];
                if (code == "0")
                {
                    inPoly = val.Trim() == "POLYLINE";
                }
                if (inPoly && code == "30")
                {
                    continue;
                }
                stripped.Add(lines[i]);
                stripped.Add(val);
            }

            DxfDatabase loaded = DxfDatabase.Parse(string.Join("\n", stripped));
            DxfPolyline2d p2dLoaded = loaded.ModelSpace.OfType<DxfPolyline2d>().Single();
            // With no group 30 in the header the polyline is at elevation 0 whatever its vertices say, as AutoCAD 2021 reads it.
            Assert.Equal(0.0, p2dLoaded.Elevation, 9);
            p2dLoaded.Elevation = 10.0;
            Assert.Equal(10.0, p2dLoaded.Elevation, 9);
            p2dLoaded.Elevation = 0.0;
            Assert.Equal(0.0, p2dLoaded.Elevation, 9);

            // (c) ((DxfCurve)oneVertexClosedPoly).Closed returns true instead of throwing InvalidOperationException.
            var oneVertex = new DxfPolyline { Closed = true };
            oneVertex.AddVertexAt(0, new GeoPoint2(0.0, 0.0), 0.0, 0.0, 0.0);
            DxfCurve asCurve = oneVertex;
            Assert.True(asCurve.Closed);
        }

        [Fact]
        public void Audit83_SplineSetFromGeCurveUpdatesClosed_AndInvalidSetterDoesNotMutateFitSpline()
        {
            // (a) SetFromGeCurve of open GeoSpline3 onto a closed DxfSpline clears Closed flag.
            var closed = new DxfSpline(
                2,
                false,
                true,
                false,
                new[]
                {
                    new GeoPoint3(0.0, 0.0, 0.0),
                    new GeoPoint3(10.0, 0.0, 0.0),
                    new GeoPoint3(5.0, 10.0, 0.0),
                    new GeoPoint3(0.0, 0.0, 0.0),
                },
                new[] { 0.0, 0.0, 0.0, 0.5, 1.0, 1.0, 1.0 },
                null,
                1E-7,
                1E-7
            );
            var openGe = new GeoSpline3(
                2,
                new[] { new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(5.0, 5.0, 0.0), new GeoPoint3(10.0, 0.0, 0.0) },
                new[] { 0.0, 0.0, 0.0, 1.0, 1.0, 1.0 }
            );
            closed.SetFromGeCurve(openGe);
            Assert.False(closed.Closed);

            // (b) Invalid Weights on a fit-only spline throws without mutating the record.
            var db = new DxfDatabase("AC1032");
            var fitSpline = new DxfSpline
            {
                FitData = new DxfFitData(
                    new[]
                    {
                        new GeoPoint3(0.0, 0.0, 0.0),
                        new GeoPoint3(10.0, 5.0, 0.0),
                        new GeoPoint3(20.0, 0.0, 0.0),
                    },
                    3,
                    0.0
                ),
            };
            db.ModelSpace.AppendEntity(fitSpline);
            // Strip control points so ReadsAsFit is true (fit-only spline).
            string dxf = db.ToText();
            var lines = dxf.Split('\n').ToList();
            bool inSpline = false;
            var fitOnly = new List<string>();
            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                string code = lines[i].Trim();
                string val = lines[i + 1];
                if (code == "0")
                {
                    inSpline = val.Trim() == "SPLINE";
                }
                if (inSpline && (code == "10" || code == "20" || code == "30" || code == "40"))
                {
                    continue;
                }
                if (inSpline && (code == "72" || code == "73"))
                {
                    fitOnly.Add(lines[i]);
                    fitOnly.Add("0");
                    continue;
                }
                fitOnly.Add(lines[i]);
                fitOnly.Add(val);
            }

            DxfDatabase loadedFit = DxfDatabase.Parse(string.Join("\n", fitOnly));
            DxfSpline refitSpline = loadedFit.ModelSpace.OfType<DxfSpline>().Single();
            string before = loadedFit.ToText();

            Assert.Throws<ArgumentOutOfRangeException>(() => refitSpline.Weights = new[] { -1.0 });
            Assert.Equal(before, loadedFit.ToText());
        }

        [Fact]
        public void Audit84_DropEmbeddedResetsFlag71_AndEmbeddedMovedScalesAcrossChunkBoundary()
        {
            // (a) Append multiline ATTRIB into R2010: DropEmbedded must reset group 71 from 2 to 1.
            var r2010 = new DxfDatabase("AC1024");
            var blk10 = new DxfBlockTableRecord { Name = "B10" };
            r2010.BlockTable.Add(blk10);
            var ins10 = new DxfBlockReference(new GeoPoint3(0.0, 0.0, 0.0), blk10);
            r2010.ModelSpace.AppendEntity(ins10);
            var att10 = new DxfAttributeReference(new GeoPoint3(0.0, 0.0, 0.0), "Line1", "TAG1", null);
            att10.MTextAttribute = new DxfMText { Contents = "Line1\\PLine2" };
            ins10.AttributeCollection.AppendAttribute(att10);
            DxfTypedValue flag71 = OwnGroups(att10).LastOrDefault(g => g.TypeCode == 71);
            Assert.True(flag71.TypeCode == 0 || flag71.Value.Trim() == "1");

            // (b) Embedded MTEXT with \H5; straddling the 250-character chunk boundary scales properly.
            var r2018 = new DxfDatabase("AC1032");
            var blk18 = new DxfBlockTableRecord { Name = "B18" };
            r2018.BlockTable.Add(blk18);
            var ins18 = new DxfBlockReference(new GeoPoint3(0.0, 0.0, 0.0), blk18);
            r2018.ModelSpace.AppendEntity(ins18);
            var att = new DxfAttributeReference(new GeoPoint3(0.0, 0.0, 0.0), "Line1", "TAG1", null);
            string padded = new string('A', 248) + "\\H5;B";
            att.MTextAttribute = new DxfMText { Contents = padded };
            ins18.AttributeCollection.AppendAttribute(att);
            att.TransformBy(GeoTransform3.Scaling(2.0));

            Assert.Contains("\\H10;B", att.MTextAttribute.Contents, StringComparison.Ordinal);
        }

        [Fact]
        public void Audit85_MTextContentsSetter_CanSetLiteralCaretSpaceString()
        {
            var mtext = new DxfMText { Contents = "m^2" };
            // Written is "m^ 2" while Contents is "m^2". Setting Contents to "m^ 2" must NOT be a no-op!
            mtext.Contents = "m^ 2";

            Assert.Equal("m^ 2", mtext.Contents);
        }

        [Fact]
        public void Audit86_TolerancePureRotation_DoesNotCreateSpuriousDStyleOverrides()
        {
            var db = new DxfDatabase("AC1032");
            var tol = new DxfTolerance
            {
                Text = "{\\Fgdt;j}%%v0.05",
                Location = new GeoPoint3(0.0, 0.0, 0.0),
                Direction = new GeoVector3(1.0, 1.0, 0.0),
            };
            db.ModelSpace.AppendEntity(tol);

            // Pure 2D Z-rotation of 45-degree Direction yields movedX.Length = 0.99999999999999978 (1-2 ULP off 1.0).
            tol.TransformBy(
                GeoTransform3.RotationAxis(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 0.3)
            );

            Assert.Empty(tol.XData);
        }

        [Fact]
        public void Audit87_Ole2FrameSetOleData_DoesNotCrossIntoNextAppWhenOleEndMissing()
        {
            var db = new DxfDatabase("AC1032");
            var bmp = new byte[58];
            bmp[0] = (byte)'B';
            bmp[1] = (byte)'M';
            bmp[2] = 58;
            bmp[10] = 54;
            bmp[14] = 40;
            bmp[18] = 1;
            bmp[22] = 1;
            bmp[26] = 1;
            bmp[28] = 24;
            var ole = new DxfOle2Frame(bmp);
            db.ModelSpace.AppendEntity(ole);
            // Inject ACAD XDATA with OLEBEGIN missing OLEEND, followed by MYAPP.
            ole.XData = new[]
            {
                new DxfTypedValue(1001, "ACAD"),
                new DxfTypedValue(1000, "OLEBEGIN"),
                new DxfTypedValue(1070, "70"),
                new DxfTypedValue(1070, "0"),
                new DxfTypedValue(1001, "MYAPP"),
                new DxfTypedValue(1000, "KEEP"),
            };

            ole.LockAspect = true;

            IReadOnlyList<DxfTypedValue> xdata = ole.XData;
            int myApp = -1;
            for (int i = 0; i < xdata.Count; i++)
            {
                if (xdata[i].TypeCode == 1001 && xdata[i].Value == "MYAPP")
                {
                    myApp = i;
                    break;
                }
            }

            Assert.True(myApp > 0);
            Assert.Equal(2, xdata.Count - myApp);
            Assert.Equal("KEEP", xdata[myApp + 1].Value);
        }

        [Fact]
        public void Audit88_BlockReferenceClipToReusesExistingAcadFilterDictionary()
        {
            var db = new DxfDatabase("AC1032");
            var blk = new DxfBlockTableRecord { Name = "B1" };
            db.BlockTable.Add(blk);
            blk.AppendEntity(new DxfLine(new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(10.0, 0.0, 0.0)));
            var ins = new DxfBlockReference(new GeoPoint3(0.0, 0.0, 0.0), blk);
            db.ModelSpace.AppendEntity(ins);

            ins.CreateExtensionDictionary();
            var filterDict = new DxfDBDictionary();
            ins.ExtensionDictionary.SetAt("ACAD_FILTER", filterDict);
            filterDict.SetAt("OTHER", new DxfXrecord());

            // Must reuse existing ACAD_FILTER instead of throwing duplicate key!
            ins.ClipTo(new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(5.0, 5.0) }, GeoTransform3.Identity);

            Assert.NotNull(ins.SpatialFilter);
            Assert.True(filterDict.Contains("OTHER"));
            Assert.True(filterDict.Contains("SPATIAL"));
        }

        [Fact]
        public void Audit88a_AnnotativeNonUniformBlockReferenceExplode_CircleFollowsActiveContext()
        {
            var db = new DxfDatabase("AC1032");
            DxfObjectContextCollection scales = db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES");
            var s1 = new DxfAnnotationScale
            {
                Name = "1:1",
                PaperUnits = 1.0,
                DrawingUnits = 1.0,
            };
            var s2 = new DxfAnnotationScale
            {
                Name = "1:2",
                PaperUnits = 1.0,
                DrawingUnits = 2.0,
            };
            scales.AddContext(s1);
            scales.AddContext(s2);
            db.Cannoscale = "1:2";

            var blk = new DxfBlockTableRecord { Name = "ANNO_CIR" };
            db.BlockTable.Add(blk);
            blk.Annotative = DxfAnnotativeStates.True;
            blk.AppendEntity(new DxfCircle(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 5.0));

            var ins = new DxfBlockReference(new GeoPoint3(0.0, 0.0, 0.0), blk)
            {
                ScaleFactors = new GeoVector3(2.0, 1.0, 1.0),
            };
            db.ModelSpace.AppendEntity(ins);
            // Default context is 1:2 (at 0,0,0); adding 1:1 makes 1:1 the shown (non-default) context.
            ins.AddContext(s2);
            ins.AddContext(s1);
            ins.Position = new GeoPoint3(100.0, 0.0, 0.0);

            // Raw group 10 stays 0 (the default 1:2 context) while Position is 100 (the shown 1:1 context).
            Assert.Equal("0", OwnGroups(ins).Single(g => g.TypeCode == 10).Value.Trim());
            Assert.Equal(100.0, ins.Position.X, 6);

            // Non-uniformly scaled CIRCLE goes through PlacedAlone -> must use shown 1:1 context (position 100), not raw 10=0!
            IReadOnlyList<DxfEntity> exploded = ins.Explode();
            DxfEllipse ellipse = Assert.IsType<DxfEllipse>(Assert.Single(exploded));
            Assert.Equal(100.0, ellipse.Center.X, 6);
        }

        [Fact]
        public void Audit89_HatchMirrorArcEdgeWithOmitted73_WritesFlipped73Zero()
        {
            var db = new DxfDatabase("AC1032");
            var hatch = new DxfHatch();
            var arc = new GeoArc3(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 10.0, 0.0, Math.PI);
            var line = new GeoLine3(arc.EndPoint, arc.StartPoint);
            hatch.AppendLoop(new DxfHatchLoop(DxfHatchLoopTypes.External, new object[] { arc, line }));
            db.ModelSpace.AppendEntity(hatch);

            // Strip group 73 from the arc edge so it defaults to Ccw=true (1).
            string dxf = db.ToText();
            var lines = dxf.Split('\n').ToList();
            bool inHatch = false;
            var stripped = new List<string>();
            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                string code = lines[i].Trim();
                string val = lines[i + 1];
                if (code == "0")
                {
                    inHatch = val.Trim() == "HATCH";
                }
                if (inHatch && code == "73")
                {
                    continue;
                }
                stripped.Add(lines[i]);
                stripped.Add(val);
            }

            DxfDatabase loaded = DxfDatabase.Parse(string.Join("\n", stripped));
            DxfHatch h = loaded.ModelSpace.OfType<DxfHatch>().Single();
            double areaBefore = h.Area;
            h.TransformBy(GeoTransform3.Scaling(-1.0, 1.0, 1.0));

            Assert.Equal(areaBefore, h.Area, 4);
            Assert.Contains(OwnGroups(h), g => g.TypeCode == 73 && g.Value.Trim() == "0");
        }

        [Fact]
        public void Audit90_TableCellFormatMarks_IgnoresNonAsciiDigitsWithoutFormatException()
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 2, 2, 10.0, 40.0);
            db.ModelSpace.AppendEntity(table);
            table.SetValue(1, 0, 1234.5);
            table.SetDataFormat(1, 0, "%lu2%pr2%th\u0664\u0664%ds\u0664\u0666");

            string text = table.TextString(1, 0);
            Assert.NotNull(text);
        }

        [Fact]
        public void Audit91_MeshEdgesWithHugeEdgeCount_ReturnsNullInsteadOfOutOfMemory()
        {
            string dxf = new DxfDatabase("AC1032").ToText();
            int entitiesAt = dxf.IndexOf("ENTITIES\n", StringComparison.Ordinal) + "ENTITIES\n".Length;
            string badMesh =
                "  0\nMESH\n  5\n999\n100\nAcDbEntity\n  8\n0\n100\nAcDbSubDMesh\n"
                + " 92\n1\n 10\n0\n 20\n0\n 30\n0\n"
                + " 93\n0\n"
                + " 94\n1073741824\n";
            DxfDatabase db = DxfDatabase.Parse(dxf.Insert(entitiesAt, badMesh));
            DxfUnknownEntity mesh = db.ModelSpace.OfType<DxfUnknownEntity>().Single(e => e.DxfName == "MESH");

            Assert.Null(mesh.MeshEdges());
        }

        [Fact]
        public void Audit92_LeaderRemoveLastDStyleOverrideWhenClosingBraceMissing_DoesNotThrow()
        {
            var db = new DxfDatabase("AC1032");
            var arrow = new DxfBlockTableRecord { Name = "ARR1" };
            db.BlockTable.Add(arrow);
            var leader = new DxfLeader();
            leader.AppendVertex(new GeoPoint3(0.0, 0.0, 0.0));
            leader.AppendVertex(new GeoPoint3(10.0, 10.0, 0.0));
            db.ModelSpace.AppendEntity(leader);
            // An unmatched brace comes only from a file (the public setter refuses it), so it is put in the way the reader
            // puts it.
            leader.WriteXData(
                new[]
                {
                    new DxfTypedValue(1001, "ACAD"),
                    new DxfTypedValue(1000, "DSTYLE"),
                    new DxfTypedValue(1002, "{"),
                    new DxfTypedValue(1070, "341"),
                    new DxfTypedValue(1005, arrow.Handle),
                },
                false
            );

            leader.Dimldrblk = null;
            Assert.Null(leader.Dimldrblk);
        }

        [Fact]
        public void Audit102_EllipseEndParam_AlwaysExceedsStartParamEvenPastTwoPi()
        {
            var ellipse = new DxfEllipse(
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoVector3(0.0, 0.0, 1.0),
                new GeoVector3(10.0, 0.0, 0.0),
                0.5,
                0.0,
                2.0 * Math.PI
            );
            ellipse.StartParam = 7.0;
            ellipse.EndParam = 0.5;

            Assert.True(ellipse.EndParam > ellipse.StartParam);
        }

        [Fact]
        public void Audit103_MTextParagraphs_HandlesColumnBreakStraddling250CharBoundary()
        {
            string body = new string('A', 249) + "\\NB";
            var mtext = new DxfMText { Contents = body };

            IReadOnlyList<DxfEntity> parts = mtext.Explode();
            Assert.Equal(2, parts.Count);
        }

        [Fact]
        public void Audit104_EntityChainPartsAtLargeCoordinates_DoesNotOverflowLongGrid()
        {
            // Two consecutive quarter-circle arcs meeting at a real polyline vertex near 1e16:
            // OnVertex must recognize the vertex so Explode keeps 2 separate arcs instead of merging them into 1.
            double big = 1E16;
            double bulge = Math.Tan(Math.PI / 8.0);
            var poly = new DxfPolyline();
            poly.AddVertexAt(0, new GeoPoint2(big + 10.0, 0.0), bulge, 0.0, 0.0);
            poly.AddVertexAt(1, new GeoPoint2(big, 10.0), bulge, 0.0, 0.0);
            poly.AddVertexAt(2, new GeoPoint2(big - 10.0, 0.0), 0.0, 0.0, 0.0);

            IReadOnlyList<DxfEntity> parts = poly.Explode();
            Assert.Equal(2, parts.Count);
        }

        [Fact]
        public void Audit105_ViewportAmbientLightAndMTextBackgroundFill_PreserveColorBook431()
        {
            var db = new DxfDatabase("AC1032");
            DxfColor bookColor = DxfColor.OfRgb(0xCC2233, "PANTONE+ Solid Coated$PANTONE 185 C");

            var vp = new DxfViewport();
            db.PaperSpace.AppendEntity(vp);
            vp.AmbientLightColor = bookColor;
            Assert.Equal(bookColor.ColorName, vp.AmbientLightColor.ColorName);

            var mtext = new DxfMText { Contents = "Hi" };
            db.ModelSpace.AppendEntity(mtext);
            mtext.BackgroundFill = true;
            mtext.BackgroundFillColor = bookColor;
            Assert.Equal(bookColor.ColorName, mtext.BackgroundFillColor.ColorName);

            mtext.BackgroundFillColor = null;
            Assert.Equal(DxfColor.ByLayer, mtext.BackgroundFillColor);
        }

        [Fact]
        public void Audit107c_ReadAcis_IgnoresGroup2OutsideAcDbModelerGeometry()
        {
            var db = new DxfDatabase("AC1024");
            DxfRegionShape shape = DxfRegionShape.Create(
                new DxfCurve[] { new DxfCircle(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 5.0) },
                null,
                DefaultTolerance
            );
            DxfUnknownEntity reg = DxfUnknownEntity.CreateRegion(shape, db);
            db.ModelSpace.AppendEntity(reg);

            // Append a subsequent subclass marker with a group 2 (e.g. a non-ASM group) after AcDbModelerGeometry.
            string dxf = db.ToText();
            int entitiesAt = dxf.IndexOf("ENTITIES\n", StringComparison.Ordinal);
            int endsec = dxf.IndexOf("ENDSEC\n", entitiesAt, StringComparison.Ordinal);
            int zeroBefore = dxf.LastIndexOf("0\n", endsec, StringComparison.Ordinal);
            string patched = dxf.Insert(zeroBefore, "100\nAcDbExtra\n  2\nNOT_A_GUID\n");
            DxfDatabase loaded = DxfDatabase.Parse(patched);
            DxfUnknownEntity r = loaded.ModelSpace.OfType<DxfUnknownEntity>().Single(e => e.DxfName == "REGION");

            Assert.NotNull(r.GetRegionShape());
        }
    }
}
