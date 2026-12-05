using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfAudit14EntitiesHighTests
    {
        private static readonly Tolerance Tight = new Tolerance(1E-6, 1E-6);

        private static IReadOnlyList<DxfTypedValue> OwnGroups(DxfEntity entity) =>
            entity.Item.File.OwnGroupsOf(entity.Item, 0);

        [Fact]
        public void Audit27_Clone3dSolidR2018_CopiesSabDataAndAssignsDistinctGuid()
        {
            var db = new DxfDatabase("AC1032");
            var shape = DxfRegionShape.Create(
                new DxfCurve[] { new DxfCircle(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 10.0) },
                null,
                new Tolerance(1E-3, 1E-5)
            );
            DxfUnknownEntity region = DxfUnknownEntity.CreateRegion(shape, db);
            db.ModelSpace.AppendEntity(region);

            string dxf = db.ToText().Replace("\nREGION\n", "\n3DSOLID\n");
            DxfDatabase loaded = DxfDatabase.Parse(dxf);
            DxfUnknownEntity solid = loaded.ModelSpace.OfType<DxfUnknownEntity>().Single(e => e.DxfName == "3DSOLID");

            var copy = (DxfUnknownEntity)solid.Clone();
            loaded.ModelSpace.AppendEntity(copy);

            string origGuid = OwnGroups(solid).First(g => g.TypeCode == 2).Value;
            string copyGuid = OwnGroups(copy).First(g => g.TypeCode == 2).Value;
            Assert.NotEqual(origGuid, copyGuid);

            DxfDatabase roundTrip = DxfDatabase.Parse(loaded.ToText());
            DxfUnknownEntity copyBack = roundTrip
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Single(e => e.Handle == copy.Handle);
            Assert.NotNull(copyBack.WireParts(out _));
        }

        [Fact]
        public void Audit31_LineWithNegativeThickness_TranslationDoesNotFlipExtrusionDirection()
        {
            var line = new DxfLine(new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(10.0, 0.0, 0.0))
            {
                Normal = new GeoVector3(0.0, 0.0, 1.0),
                Thickness = -5.0,
            };

            line.TransformBy(GeoTransform3.Translation(new GeoVector3(10.0, 0.0, 0.0)));

            GeoVector3 extrusion = line.Normal.Multiply(line.Thickness);
            Assert.True(extrusion.IsEqualTo(new GeoVector3(0.0, 0.0, -5.0), Tight));
        }

        [Fact]
        public void Audit32_SolidWithOmittedZOnCorners_TransformAndSetPointAtHonorInheritedElevation()
        {
            var db = new DxfDatabase("AC1032");
            var solid = new DxfSolid(
                new GeoPoint3(0.0, 0.0, 10.0),
                new GeoPoint3(5.0, 0.0, 10.0),
                new GeoPoint3(0.0, 5.0, 10.0),
                new GeoPoint3(5.0, 5.0, 10.0)
            );
            db.ModelSpace.AppendEntity(solid);

            string dxf = db.ToText();
            var lines = dxf.Split('\n').ToList();
            bool inSolid = false;
            var filtered = new List<string>();

            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                string code = lines[i].Trim();
                string val = lines[i + 1];

                if (code == "0")
                {
                    inSolid = val.Trim() == "SOLID";
                }

                if (inSolid && (code == "31" || code == "32" || code == "33"))
                {
                    continue;
                }

                filtered.Add(lines[i]);
                filtered.Add(val);
            }

            DxfDatabase dbSet = DxfDatabase.Parse(string.Join("\n", filtered));
            DxfSolid s1 = dbSet.ModelSpace.OfType<DxfSolid>().Single();
            Assert.Equal(10.0, s1.GetPointAt(1).Z, 9);
            s1.SetPointAt(1, new GeoPoint3(5.0, 0.0, 0.0));
            Assert.Equal(0.0, s1.GetPointAt(1).Z, 9);

            DxfDatabase dbRot = DxfDatabase.Parse(string.Join("\n", filtered));
            DxfSolid s2 = dbRot.ModelSpace.OfType<DxfSolid>().Single();
            GeoTransform3 rotX = GeoTransform3.RotationAxis(
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoVector3(1.0, 0.0, 0.0),
                Math.PI / 2.0
            );
            s2.TransformBy(rotX);

            Assert.True(s2.GetPointAt(0).IsEqualTo(rotX.Transform(new GeoPoint3(0.0, 0.0, 10.0)), Tight));
            Assert.True(s2.GetPointAt(1).IsEqualTo(rotX.Transform(new GeoPoint3(5.0, 0.0, 10.0)), Tight));
            Assert.True(s2.GetPointAt(2).IsEqualTo(rotX.Transform(new GeoPoint3(0.0, 5.0, 10.0)), Tight));
            Assert.True(s2.GetPointAt(3).IsEqualTo(rotX.Transform(new GeoPoint3(5.0, 5.0, 10.0)), Tight));
        }

        [Fact]
        public void Audit33_PolylineAndPolyline2d_SettingConstantWidthZeroClearsVaryingVertexWidths()
        {
            var lw = new DxfPolyline();
            lw.AddVertexAt(0, new GeoPoint2(0.0, 0.0), 0.0, 1.0, 2.0);
            lw.AddVertexAt(1, new GeoPoint2(10.0, 0.0), 0.0, 3.0, 4.0);
            lw.ConstantWidth = 0.0;

            Assert.Equal(0.0, lw.GetStartWidthAt(0), 9);
            Assert.Equal(0.0, lw.GetEndWidthAt(0), 9);
            Assert.Equal(0.0, lw.GetStartWidthAt(1), 9);
            Assert.Equal(0.0, lw.GetEndWidthAt(1), 9);

            var db = new DxfDatabase("AC1032");
            var p2d = new DxfPolyline2d(
                DxfPoly2dType.SimplePoly,
                new[] { new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(10.0, 0.0, 0.0) },
                0.0,
                false,
                0.0,
                0.0,
                null
            );
            db.ModelSpace.AppendEntity(p2d);
            List<DxfVertex2d> verts = p2d.ToList();
            verts[0].StartWidth = 1.0;
            verts[0].EndWidth = 2.0;
            verts[1].StartWidth = 3.0;
            verts[1].EndWidth = 4.0;
            p2d.ConstantWidth = 0.0;

            verts = p2d.ToList();
            Assert.Equal(0.0, verts[0].StartWidth, 9);
            Assert.Equal(0.0, verts[0].EndWidth, 9);
            Assert.Equal(0.0, verts[1].StartWidth, 9);
            Assert.Equal(0.0, verts[1].EndWidth, 9);
        }

        private static GeoVector3 StoredNormal(DxfEntity entity)
        {
            IReadOnlyList<DxfTypedValue> groups = OwnGroups(entity);
            double x = double.Parse(groups.First(g => g.TypeCode == 210).Value, CultureInfo.InvariantCulture);
            double y = double.Parse(groups.First(g => g.TypeCode == 220).Value, CultureInfo.InvariantCulture);
            double z = double.Parse(groups.First(g => g.TypeCode == 230).Value, CultureInfo.InvariantCulture);
            return new GeoVector3(x, y, z);
        }

        [Fact]
        public void Audit34_PlanarSplineTransform_KeepsUnitNormalPerpendicularToTransformedPlane()
        {
            var db = new DxfDatabase("AC1032");
            var spline = new DxfSpline(
                2,
                false,
                false,
                false,
                new[] { new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(5.0, 5.0, 5.0), new GeoPoint3(10.0, 0.0, 0.0) },
                new[] { 0.0, 0.0, 0.0, 1.0, 1.0, 1.0 },
                null,
                1E-7,
                1E-7
            );
            db.ModelSpace.AppendEntity(spline);
            // Write explicit planar normal (0, -1/sqrt(2), 1/sqrt(2)) on the spline record as AutoCAD writes for planar splines.
            double inv = 1.0 / Math.Sqrt(2.0);
            string dxf = db.ToText();
            int pos = dxf.IndexOf("AcDbSpline\n", StringComparison.Ordinal);
            string withNormal =
                dxf.Substring(0, pos + "AcDbSpline\n".Length)
                + "210\n0.0\n220\n"
                + (-inv).ToString("R", CultureInfo.InvariantCulture)
                + "\n230\n"
                + inv.ToString("R", CultureInfo.InvariantCulture)
                + "\n"
                + dxf.Substring(pos + "AcDbSpline\n".Length);

            DxfDatabase dbScale = DxfDatabase.Parse(withNormal);
            DxfSpline scaled = dbScale.ModelSpace.OfType<DxfSpline>().Single();
            scaled.TransformBy(GeoTransform3.Scaling(2.0));
            Assert.Equal(1.0, StoredNormal(scaled).Length, 9);

            DxfDatabase dbNonUniform = DxfDatabase.Parse(withNormal);
            DxfSpline tilted = dbNonUniform.ModelSpace.OfType<DxfSpline>().Single();
            tilted.TransformBy(GeoTransform3.Scaling(1.0, 1.0, 2.0));

            GeoVector3 n = StoredNormal(tilted);
            Assert.Equal(1.0, n.Length, 9);
            GeoVector3 e1 = tilted.GetControlPointAt(1) - tilted.GetControlPointAt(0);
            GeoVector3 e2 = tilted.GetControlPointAt(2) - tilted.GetControlPointAt(0);
            Assert.Equal(0.0, n.DotProduct(e1), 9);
            Assert.Equal(0.0, n.DotProduct(e2), 9);
        }

        [Fact]
        public void Audit35_SplineFitByKnots_SetAndRemoveFitPointAtSucceed()
        {
            var db = new DxfDatabase("AC1032");
            var spline = new DxfSpline(
                3,
                false,
                false,
                false,
                new[]
                {
                    new GeoPoint3(0.0, 0.0, 0.0),
                    new GeoPoint3(10.0, 5.0, 0.0),
                    new GeoPoint3(20.0, 0.0, 0.0),
                    new GeoPoint3(30.0, 5.0, 0.0),
                    new GeoPoint3(40.0, 0.0, 0.0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0, 0.5, 1.0, 1.0, 1.0, 1.0 },
                null,
                1E-7,
                1E-7
            );
            db.ModelSpace.AppendEntity(spline);

            string dxf = db.ToText();
            var lines = dxf.Split('\n').ToList();
            bool inSpline = false;
            var rewritten = new List<string>();

            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                string code = lines[i].Trim();
                string val = lines[i + 1];

                if (code == "0")
                {
                    inSpline = val.Trim() == "SPLINE";
                }

                if (inSpline && code == "70")
                {
                    int flags = int.Parse(val.Trim(), CultureInfo.InvariantCulture);
                    rewritten.Add(lines[i]);
                    rewritten.Add((flags | 1024).ToString(CultureInfo.InvariantCulture));
                    continue;
                }

                if (inSpline && (code == "11" || code == "21" || code == "31"))
                {
                    continue;
                }

                if (inSpline && code == "74")
                {
                    rewritten.Add(lines[i]);
                    rewritten.Add("0");
                    continue;
                }

                rewritten.Add(lines[i]);
                rewritten.Add(val);
            }

            DxfDatabase loaded = DxfDatabase.Parse(string.Join("\n", rewritten));
            DxfSpline fitByKnots = loaded.ModelSpace.OfType<DxfSpline>().Single();
            Assert.True(fitByKnots.NumFitPoints >= 3);

            fitByKnots.SetFitPointAt(1, new GeoPoint3(10.0, 8.0, 0.0));
            Assert.True(fitByKnots.GetFitPointAt(1).IsEqualTo(new GeoPoint3(10.0, 8.0, 0.0), Tight));

            int countBefore = fitByKnots.NumFitPoints;
            fitByKnots.RemoveFitPointAt(1);
            Assert.Equal(countBefore - 1, fitByKnots.NumFitPoints);
        }

        [Fact]
        public void Audit36_AttributeConstructors_EncodeCaretCharactersInValue()
        {
            var origin = new GeoPoint3(0.0, 0.0, 0.0);
            var attRef = new DxfAttributeReference(origin, "m^2", "TAG1", null);
            var attDef = new DxfAttributeDefinition(origin, "m^2", "TAG1", "Prompt", null);
            var attTab = new DxfAttributeReference(origin, "a\tb", "TAG2", null);

            Assert.Equal("m^2", attRef.TextString);
            Assert.Equal("m^2", attDef.TextString);
            Assert.Equal("a\tb", attTab.TextString);
            Assert.DoesNotContain(OwnGroups(attTab), g => g.TypeCode == 1 && g.Value.Contains("\t"));
        }

        [Fact]
        public void Audit37_MTextScaledHeights_HandlesEscapedBackslashUppercaseXAndExponents()
        {
            Assert.Equal("\\\\H10;Hi", DxfMText.ScaledHeights("\\\\H10;Hi", 2.0));
            Assert.Equal("\\H1.5X;Hi", DxfMText.ScaledHeights("\\H1.5X;Hi", 2.0));

            string once = DxfMText.ScaledHeights("\\H500;Hi", 2.0);
            string twice = DxfMText.ScaledHeights(once, 1000.0);
            Assert.Equal("\\H1e+06;Hi", twice);
        }

        [Fact]
        public void Audit38_PdfUnderlaySetDefinitionOnDetachedUnderlay_UpdatesDefinitionAndAppendsToNewDrawing()
        {
            var db1 = new DxfDatabase("AC1032");
            var def1 = new DxfPdfDefinition("a.pdf", "1");
            DxfPdfDefinition.CreatePdfDictionary(db1).SetAt("A", def1);

            var db2 = new DxfDatabase("AC1032");
            var def2 = new DxfPdfDefinition("b.pdf", "2");
            DxfPdfDefinition.CreatePdfDictionary(db2).SetAt("B", def2);

            var underlay = new DxfPdfUnderlay(def1);
            underlay.SetDefinition(def2);

            Assert.Same(def2, underlay.Definition);
            db2.ModelSpace.AppendEntity(underlay);
            Assert.Equal(1, def2.GetEntityCount());
        }

        [Fact]
        public void Audit39_ViewportR2000FrozenLayer341_ThawAllAndFreezeRemoveOld341()
        {
            var db = new DxfDatabase("AC1015");
            var layerA = new DxfLayerTableRecord { Name = "LayerA" };
            db.LayerTable.Add(layerA);
            var vp = new DxfViewport();
            db.PaperSpace.AppendEntity(vp);
            vp.FreezeLayersInViewport(new[] { layerA });

            string dxf = db.ToText();
            var lines = dxf.Split('\n').ToList();
            bool inVp = false;

            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    inVp = lines[i + 1].Trim() == "VIEWPORT";
                }
                else if (inVp && code == "331")
                {
                    lines[i] = "341";
                }
            }

            DxfDatabase loaded = DxfDatabase.Parse(string.Join("\n", lines));
            DxfViewport vp2 = loaded.PaperSpace.OfType<DxfViewport>().Single();
            Assert.Single(vp2.GetFrozenLayers());

            vp2.ThawAllLayersInViewport();
            Assert.Empty(vp2.GetFrozenLayers());
        }

        [Fact]
        public void Audit40_MLeaderAppending_UsesCurrentMLeaderstyleEvenWhenStandardAppearsFirst()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            DxfDBDictionary styles = db.MLeaderStyleDictionary;
            styles.SetAt("Standard", new DxfMLeaderStyle());
            styles.SetAt("Custom", new DxfMLeaderStyle());
            db.MLeaderstyle = "Custom";

            var leader = new DxfMLeader();
            db.ModelSpace.AppendEntity(leader);

            Assert.Equal("Custom", leader.MLeaderStyle);
        }

        [Fact]
        public void Audit41_MLeaderTransform_HandlesZeroAndNegativeDoglegLength()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            db.MLeaderStyleDictionary.SetAt("Standard", new DxfMLeaderStyle());
            var zero = new DxfMLeader();
            int idx0 = zero.AddLeader();
            int line0 = zero.AddLeaderLine(idx0);
            zero.AddFirstVertex(line0, new GeoPoint3(0.0, 0.0, 0.0));
            zero.AddLastVertex(line0, new GeoPoint3(10.0, 10.0, 0.0));
            zero.SetDogleg(idx0, new GeoVector3(1.0, 0.0, 0.0));
            zero.SetDoglegLength(idx0, 0.0);
            db.ModelSpace.AppendEntity(zero);

            zero.TransformBy(
                GeoTransform3.RotationAxis(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), Math.PI)
            );
            Assert.True(zero.GetDogleg(idx0).IsEqualTo(new GeoVector3(-1.0, 0.0, 0.0), Tight));

            var neg = new DxfMLeader();
            int idx1 = neg.AddLeader();
            int line1 = neg.AddLeaderLine(idx1);
            neg.AddFirstVertex(line1, new GeoPoint3(0.0, 0.0, 0.0));
            neg.AddLastVertex(line1, new GeoPoint3(10.0, 10.0, 0.0));
            neg.SetDogleg(idx1, new GeoVector3(1.0, 0.0, 0.0));
            neg.SetDoglegLength(idx1, 5.0);
            db.ModelSpace.AppendEntity(neg);

            string dxf = db.ToText();
            var lines = dxf.Split('\n').ToList();
            bool inNeg = false;
            bool inLeader = false;

            for (int i = 0; i < lines.Count - 1; i++)
            {
                if (lines[i].Trim() == "5" && lines[i + 1].Trim() == neg.Handle)
                {
                    inNeg = true;
                }
                else if (inNeg && lines[i].Trim() == "0")
                {
                    inNeg = false;
                }
                else if (inNeg && lines[i].Trim() == "302" && lines[i + 1].Trim() == "LEADER{")
                {
                    inLeader = true;
                }
                else if (inLeader && lines[i].Trim() == "40")
                {
                    lines[i + 1] = "-5.0";
                    break;
                }
            }

            DxfDatabase loaded = DxfDatabase.Parse(string.Join("\n", lines));
            DxfMLeader negLoaded = (DxfMLeader)loaded.GetObject(neg.Handle);
            negLoaded.TransformBy(GeoTransform3.Translation(new GeoVector3(10.0, 0.0, 0.0)));
            Assert.True(negLoaded.GetDogleg(0).IsEqualTo(new GeoVector3(1.0, 0.0, 0.0), Tight));
        }

        [Fact]
        public void Audit42_TableAppendedToR2004Database_PreservesPrePopulatedCellText()
        {
            string longText = new string('A', 300);

            DxfTable MakeTable()
            {
                var t = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 3, 2, 10.0, 40.0);
                t.SetTextString(0, 0, "Title");
                t.SetTextString(1, 1, longText);
                t.SetTextString(2, 0, "Plain");
                t.SetTextHeight(2, 0, 7.0);
                return t;
            }

            var r2004 = new DxfDatabase("AC1018");
            DxfTable appended = MakeTable();
            r2004.ModelSpace.AppendEntity(appended);

            Assert.Equal("Title", appended.TextString(0, 0));
            Assert.Equal(longText, appended.TextString(1, 1));
            Assert.Equal("Plain", appended.TextString(2, 0));
            Assert.Equal(7.0, appended.TextHeight(2, 0));

            // Compare written cell groups against the identical table made in R2018 and converted down via CellDown.
            var r2018 = new DxfDatabase("AC1032");
            DxfTable source = MakeTable();
            r2018.ModelSpace.AppendEntity(source);

            string convertedDxf;
            using (var stream = new System.IO.MemoryStream())
            {
                r2018.Save(stream, "AC1018");
                convertedDxf = System.Text.Encoding.UTF8.GetString(stream.ToArray());
            }

            List<KeyValuePair<int, string>> CellGroups(string dxf)
            {
                string[] lines = dxf.Replace("\r\n", "\n").Split('\n');
                bool inTable = false;
                bool inCells = false;
                var result = new List<KeyValuePair<int, string>>();

                for (int i = 0; i + 1 < lines.Length; i += 2)
                {
                    if (!int.TryParse(lines[i].Trim(), out int code))
                    {
                        continue;
                    }

                    string val = lines[i + 1];

                    if (code == 0)
                    {
                        if (inTable)
                        {
                            break;
                        }

                        inTable = val.Trim() == "ACAD_TABLE";
                        continue;
                    }

                    if (!inTable)
                    {
                        continue;
                    }

                    if (code == 171)
                    {
                        inCells = true;
                    }

                    if (inCells)
                    {
                        result.Add(new KeyValuePair<int, string>(code, val));
                    }
                }

                return result;
            }

            List<KeyValuePair<int, string>> actualCells = CellGroups(r2004.ToText());
            List<KeyValuePair<int, string>> expectedCells = CellGroups(convertedDxf);
            Assert.NotEmpty(actualCells);
            Assert.Equal(expectedCells.Count, actualCells.Count);

            for (int i = 0; i < expectedCells.Count; i++)
            {
                int code = expectedCells[i].Key;
                Assert.Equal(code, actualCells[i].Key);

                if (code == 1 || code == 3 || code == 177)
                {
                    Assert.Equal(expectedCells[i].Value, actualCells[i].Value);
                }
                else
                {
                    Assert.Equal(expectedCells[i].Value.Trim(), actualCells[i].Value.Trim());
                }
            }
        }
    }
}
