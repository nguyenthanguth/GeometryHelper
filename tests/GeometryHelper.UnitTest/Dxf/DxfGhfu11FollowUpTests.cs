using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Follow-up parity checks against AutoCAD 2021 (audit46 rows 2, 4, 23 and audit45 row 4): purging and erasing
    /// layers/linetypes held by soft pointers in ACAD_LAYERSTATES (including ACAD_VIEWS_* snapshots), true-colour
    /// $CECOLOR in DXF/DWG and SetDatabaseDefaults, layer AcCmTransparency (1071 . 0) read as solid, and
    /// DxfMLeader.AddMadeLeader with EnableDogleg disabled.
    /// </summary>
    public class DxfGhfu11FollowUpTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        [Fact]
        public void Row02_ALayerAndLinetypeInLayerStatesOrViewSnapshots_ArePurgedAndErased_AndSoftPointersStay()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfObjectsEzdxfDrawings.R2018);

            var ltHidden = new DxfLinetypeTableRecord { Name = "GH_LT_STATE" };
            var ltDashed = new DxfLinetypeTableRecord { Name = "GH_LT_VIEW" };
            db.LinetypeTable.Add(ltHidden);
            db.LinetypeTable.Add(ltDashed);

            var layState = new DxfLayerTableRecord { Name = "L_IN_STATE", LinetypeName = "GH_LT_STATE" };
            var layView = new DxfLayerTableRecord { Name = "L_VIEW_SNAP", LinetypeName = "GH_LT_VIEW" };
            var layBlocked = new DxfLayerTableRecord { Name = "L_OTHER_XREC" };
            db.LayerTable.Add(layState);
            db.LayerTable.Add(layView);
            db.LayerTable.Add(layBlocked);

            db.LayerTable.CreateExtensionDictionary();
            DxfDBDictionary layerExt = db.LayerTable.ExtensionDictionary;
            layerExt.SetAt("ACAD_LAYERSTATES", new DxfDBDictionary());
            var states = (DxfDBDictionary)layerExt.GetAt("ACAD_LAYERSTATES");

            states.SetAt(
                "ST_PURGE",
                new DxfXrecord
                {
                    Data = new[]
                    {
                        new DxfTypedValue(91, "2047"),
                        new DxfTypedValue(301, string.Empty),
                        new DxfTypedValue(290, "0"),
                        new DxfTypedValue(302, "0"),
                        new DxfTypedValue(330, layState.Handle),
                        new DxfTypedValue(90, "8"),
                        new DxfTypedValue(62, "1"),
                        new DxfTypedValue(370, "-3"),
                        new DxfTypedValue(331, ltHidden.Handle),
                        new DxfTypedValue(1, "Color_1"),
                        new DxfTypedValue(440, "0"),
                    },
                }
            );

            states.SetAt(
                "ACAD_VIEWS_V1",
                new DxfXrecord
                {
                    Data = new[]
                    {
                        new DxfTypedValue(91, "33280"),
                        new DxfTypedValue(301, string.Empty),
                        new DxfTypedValue(290, "0"),
                        new DxfTypedValue(302, "0"),
                        new DxfTypedValue(330, layView.Handle),
                        new DxfTypedValue(90, "8"),
                        new DxfTypedValue(62, "3"),
                        new DxfTypedValue(370, "-3"),
                        new DxfTypedValue(331, ltDashed.Handle),
                        new DxfTypedValue(1, "Color_3"),
                        new DxfTypedValue(440, "0"),
                    },
                }
            );

            // A soft pointer in an XRECORD outside ACAD_LAYERSTATES still blocks Purge and Erase.
            db.NamedObjectsDictionary.SetAt(
                "GH_KEEP_LAYER",
                new DxfXrecord { Data = new[] { new DxfTypedValue(330, layBlocked.Handle) } }
            );

            string hLayState = layState.Handle;
            string hLayView = layView.Handle;
            string hHidden = ltHidden.Handle;
            string hDashed = ltDashed.Handle;

            List<string> purgeableLayers = db.Purge(db.LayerTable.Cast<DxfDBObject>().ToList())
                .Select(o => ((DxfLayerTableRecord)o).Name)
                .ToList();
            Assert.Contains("L_IN_STATE", purgeableLayers);
            Assert.Contains("L_VIEW_SNAP", purgeableLayers);
            Assert.DoesNotContain("L_OTHER_XREC", purgeableLayers);

            layState.Erase();
            layView.Erase();
            Assert.False(db.LayerTable.Has("L_IN_STATE"));
            Assert.False(db.LayerTable.Has("L_VIEW_SNAP"));
            Assert.Throws<InvalidOperationException>(() => layBlocked.Erase());

            // Once the layers drawing with GH_LT_STATE and GH_LT_VIEW are gone, the linetypes are purgeable and erasable too.
            List<string> purgeableLinetypes = db.Purge(db.LinetypeTable.Cast<DxfDBObject>().ToList())
                .Select(o => ((DxfLinetypeTableRecord)o).Name)
                .ToList();
            Assert.Contains("GH_LT_STATE", purgeableLinetypes);
            Assert.Contains("GH_LT_VIEW", purgeableLinetypes);

            ltHidden.Erase();
            ltDashed.Erase();
            Assert.False(db.LinetypeTable.Has("GH_LT_STATE"));
            Assert.False(db.LinetypeTable.Has("GH_LT_VIEW"));

            // As AutoCAD 2021 leaves ST_PURGE after purging layers and linetypes, the XRECORDs keep their dangling 330/331.
            DxfDatabase again = DxfDatabase.Parse(db.ToText());
            DxfDBDictionary statesAgain = again.LayerStateManager.LayerStatesDictionary;
            Assert.NotNull(statesAgain);
            var stAgain = Assert.IsType<DxfXrecord>(statesAgain.GetAt("ST_PURGE"));
            Assert.Contains(stAgain.Data, g => g.TypeCode == 330 && g.Value.Trim() == hLayState);
            Assert.Contains(stAgain.Data, g => g.TypeCode == 331 && g.Value.Trim() == hHidden);
            var viewAgain = Assert.IsType<DxfXrecord>(statesAgain.GetAt("ACAD_VIEWS_V1"));
            Assert.Contains(viewAgain.Data, g => g.TypeCode == 330 && g.Value.Trim() == hLayView);
            Assert.Contains(viewAgain.Data, g => g.TypeCode == 331 && g.Value.Trim() == hDashed);
        }

        [Fact]
        public void Row04_CurrentColor_KeepsDxfIndexOnly_RoundTripsRgbAndBookInDwg_AndAppliesInSetDatabaseDefaults()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            Assert.Equal(DxfColor.ByLayer, db.CurrentColor);

            DxfColor rgb = DxfColor.FromRgb(10, 20, 30);
            db.CurrentColor = rgb;

            Assert.Equal(rgb, db.CurrentColor);
            Assert.Equal(DxfColorMethod.ByColor, db.CurrentColor.ColorMethod);
            Assert.Equal(168, db.CurrentColor.ColorIndex);
            Assert.Equal(660510, db.CurrentColor.ColorValue);

            // Existing Cecolor index API stays unbroken: reads nearest index and still refuses true colour on set.
            Assert.Equal(DxfColor.FromColorIndex(DxfColorMethod.ByAci, 168), db.Cecolor);
            Assert.Throws<ArgumentException>(() => db.Cecolor = rgb);

            // DXF writes only group 62 under $CECOLOR (never 420 or 430), as AutoCAD 2021 requires.
            IReadOnlyList<DxfTypedValue> header = db.GetHeader("$CECOLOR");
            Assert.NotNull(header);
            DxfTypedValue onlyGroup = Assert.Single(header);
            Assert.Equal(62, onlyGroup.TypeCode);
            Assert.Equal("168", onlyGroup.Value.Trim());

            // Setting the same true colour again writes nothing.
            string dxfText = db.ToText();
            db.CurrentColor = DxfColor.FromRgb(10, 20, 30);
            Assert.Equal(dxfText, db.ToText());

            // DXF round-trip carries only the nearest index (168), with no 420/430 under $CECOLOR.
            DxfDatabase fromDxf = DxfDatabase.Parse(dxfText);
            Assert.Equal(DxfColor.FromColorIndex(DxfColorMethod.ByAci, 168), fromDxf.CurrentColor);
            Assert.Equal(168, fromDxf.Cecolor.ColorIndex);
            Assert.Single(fromDxf.GetHeader("$CECOLOR"));

            // SetDatabaseDefaults copies 62 + 420 from the in-memory CurrentColor to new entities.
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            line.SetDatabaseDefaults(db);
            Assert.Equal(rgb, line.Color);
            Assert.Equal(168, line.ColorIndex);
            Assert.Equal(660510, line.TrueColor);

            // DWG round-trip (R2004 and R2018) preserves CMC true colour in header, while saving that DWG to DXF keeps only 62.
            foreach (string version in new[] { "AC1018", "AC1032" })
            {
                using (var dwgStream = new MemoryStream())
                {
                    DwgWriter.Write(db, dwgStream, version);
                    dwgStream.Position = 0;
                    DxfDatabase fromDwg = DwgReader.Open(dwgStream);
                    Assert.Equal(rgb, fromDwg.CurrentColor);
                    Assert.Equal(168, fromDwg.Cecolor.ColorIndex);

                    DxfTypedValue dwgToDxfGroup = Assert.Single(fromDwg.GetHeader("$CECOLOR"));
                    Assert.Equal(62, dwgToDxfGroup.TypeCode);
                    Assert.Equal("168", dwgToDxfGroup.Value.Trim());

                    // Re-saving that opened DWG database as DXF keeps only group 62 under $CECOLOR.
                    DxfDatabase savedDxf = DxfDatabase.Parse(fromDwg.ToText());
                    Assert.Single(savedDxf.GetHeader("$CECOLOR"));
                    Assert.DoesNotContain(savedDxf.GetHeader("$CECOLOR"), g => g.TypeCode == 420 || g.TypeCode == 430);
                }
            }

            // Colour-book CECOLOR round-trips through R2004 and R2018 DWG (CMC RawChar(3) + colour name + book name),
            // while DXF keeps only group 62.
            DxfColor bookColor = DxfColor.OfRgb(0xC5BC8E, "RAL CLASSIC$RAL 1000");
            db.CurrentColor = bookColor;
            Assert.Equal(bookColor, db.CurrentColor);
            Assert.Equal("RAL CLASSIC$RAL 1000", db.CurrentColor.ColorName);
            Assert.Single(db.GetHeader("$CECOLOR"));

            foreach (string version in new[] { "AC1018", "AC1032" })
            {
                using (var bookDwgStream = new MemoryStream())
                {
                    DwgWriter.Write(db, bookDwgStream, version);
                    bookDwgStream.Position = 0;
                    DxfDatabase bookFromDwg = DwgReader.Open(bookDwgStream);
                    Assert.Equal(bookColor, bookFromDwg.CurrentColor);
                    Assert.Equal("RAL CLASSIC$RAL 1000", bookFromDwg.CurrentColor.ColorName);
                    Assert.Equal(0xC5BC8E, bookFromDwg.CurrentColor.ColorValue);
                    Assert.Single(bookFromDwg.GetHeader("$CECOLOR"));
                }
            }

            // R2000 DWG falls back to the nearest index and R2000 DXF refuses true colours on set.
            db.CurrentColor = rgb;

            using (var dwg2000Stream = new MemoryStream())
            {
                DwgWriter.Write(db, dwg2000Stream, "AC1015");
                dwg2000Stream.Position = 0;
                DxfDatabase fromDwg2000 = DwgReader.Open(dwg2000Stream);
                Assert.Equal(DxfColor.FromColorIndex(DxfColorMethod.ByAci, 168), fromDwg2000.CurrentColor);
            }

            using (var ms = new MemoryStream())
            {
                db.Save(ms, "AC1015");
                ms.Position = 0;
                DxfDatabase r2000 = DxfDatabase.Open(ms);
                Assert.Equal(DxfColor.FromColorIndex(DxfColorMethod.ByAci, 168), r2000.CurrentColor);
                Assert.Throws<InvalidOperationException>(() => r2000.CurrentColor = rgb);
            }

            // Setting Cecolor to the same index (168) clears the in-memory true colour.
            db.Cecolor = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 168);
            Assert.Equal(DxfColor.FromColorIndex(DxfColorMethod.ByAci, 168), db.CurrentColor);
            Assert.Equal(DxfColorMethod.ByAci, db.CurrentColor.ColorMethod);
        }

        [Fact]
        public void Row23_ALayerWithAcCmTransparencyZero_ReadsAsSolid()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            DxfLayerTableRecord steel = db.LayerTable["steel"];
            steel.XData = new[] { new DxfTypedValue(1001, "AcCmTransparency"), new DxfTypedValue(1071, "0") };

            string text = db.ToText();
            DxfDatabase again = DxfDatabase.Parse(text);
            DxfLayerTableRecord read = again.LayerTable["steel"];

            Assert.Equal(new DxfTransparency(255), read.Transparency);
            Assert.True(read.Transparency.IsSolid);
            Assert.True(read.Transparency.IsByAlpha);
            Assert.Equal(255, read.Transparency.Alpha);

            // Setting back to the transparency it reports changes nothing.
            read.Transparency = read.Transparency;
            Assert.Equal(text, again.ToText());
        }

        [Fact]
        public void Audit45Row04_AddMadeLeaderWithDoglegDisabled_PlacesContentBaseAtLandingAndLeaderStartBackByDogleg()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            var mleader = new DxfMLeader
            {
                EnableLanding = true,
                EnableDogleg = false,
                DoglegLength = 0.36,
                LandingGap = 0.09,
                Scale = 1.0,
                MText = new DxfMText
                {
                    Contents = "NoDogleg",
                    TextHeight = 0.18,
                    Location = new GeoPoint3(10.09, 60.09, 0.0),
                    Attachment = DxfAttachmentPoint.TopLeft,
                },
            };
            db.ModelSpace.AppendEntity(mleader);
            mleader.EnableDogleg = false;
            mleader.DoglegLength = 0.36;
            mleader.LandingGap = 0.09;
            mleader.Scale = 1.0;

            var arrow = new GeoPoint3(0.0, 50.0, 0.0);
            var landing = new GeoPoint3(10.0, 60.0, 0.0);
            int lineIndex = mleader.AddMadeLeader(arrow, landing, new GeoVector3(1.0, 0.0, 0.0));

            // Matches AutoCAD 2021 ML_NODOG: CONTEXT_DATA (10) = (10, 60, 0), LEADER (10) = (9.64, 60, 0).
            GeoPoint3 lastVertex = mleader.GetLastVertex(lineIndex);
            Assert.True(
                lastVertex.IsEqualTo(landing, Tol),
                "Expected GetLastVertex at landing (10, 60, 0), got " + lastVertex
            );

            // Check raw DXF CONTEXT_DATA (10) and LEADER (10).
            List<KeyValuePair<int, string>> groups = GroupsOf(db.ToText(), mleader.Handle);
            GeoPoint3 contextBase = PointAfter(groups, 300, "CONTEXT_DATA{", 10);
            GeoPoint3 leaderStart = PointAfter(groups, 302, "LEADER{", 10);
            Assert.True(
                contextBase.IsEqualTo(landing, Tol),
                "Expected CONTEXT_DATA 10 at landing (10, 60, 0), got " + contextBase
            );
            Assert.True(
                leaderStart.IsEqualTo(new GeoPoint3(9.64, 60.0, 0.0), Tol),
                "Expected LEADER 10 at (9.64, 60, 0), got " + leaderStart
            );

            // Explode draws no dogleg LINE and ends the shaft polyline cleanly at landing (10, 60, 0).
            IReadOnlyList<DxfEntity> exploded = mleader.Explode();
            Assert.Empty(exploded.OfType<DxfLine>());
            DxfPolyline shaft = Assert.Single(exploded.OfType<DxfPolyline>());
            GeoPoint3 shaftEnd = shaft.GetPoint3dAt(shaft.NumberOfVertices - 1);
            Assert.True(
                shaftEnd.IsEqualTo(landing, Tol),
                "Expected exploded shaft end at landing (10, 60, 0), got " + shaftEnd
            );

            // Also check left direction and Scale = 2.0 with dogleg disabled.
            var leftMl = new DxfMLeader
            {
                MText = new DxfMText
                {
                    Contents = "LeftNoDog",
                    TextHeight = 0.18,
                    Location = new GeoPoint3(9.82, 90.18, 0.0),
                    Attachment = DxfAttachmentPoint.TopRight,
                },
            };
            db.ModelSpace.AppendEntity(leftMl);
            leftMl.EnableLanding = true;
            leftMl.EnableDogleg = false;
            leftMl.DoglegLength = 0.36;
            leftMl.Scale = 2.0;

            var leftArrow = new GeoPoint3(20.0, 80.0, 0.0);
            var leftLanding = new GeoPoint3(10.0, 90.0, 0.0);
            int leftIdx = leftMl.AddMadeLeader(leftArrow, leftLanding, new GeoVector3(-1.0, 0.0, 0.0));
            Assert.True(leftMl.GetLastVertex(leftIdx).IsEqualTo(leftLanding, Tol));
            List<KeyValuePair<int, string>> leftGroups = GroupsOf(db.ToText(), leftMl.Handle);
            Assert.True(PointAfter(leftGroups, 300, "CONTEXT_DATA{", 10).IsEqualTo(leftLanding, Tol));
            Assert.True(PointAfter(leftGroups, 302, "LEADER{", 10).IsEqualTo(new GeoPoint3(10.72, 90.0, 0.0), Tol));

            // With EnableDogleg = true, AddMadeLeader keeps LEADER 10 at landing and CONTEXT_DATA 10 at landing + along * length.
            var dogMl = new DxfMLeader
            {
                MText = new DxfMText
                {
                    Contents = "WithDog",
                    TextHeight = 0.18,
                    Location = new GeoPoint3(10.45, 120.09, 0.0),
                    Attachment = DxfAttachmentPoint.TopLeft,
                },
            };
            db.ModelSpace.AppendEntity(dogMl);
            dogMl.EnableLanding = true;
            dogMl.EnableDogleg = true;
            dogMl.DoglegLength = 0.36;
            dogMl.Scale = 1.0;

            var dogLanding = new GeoPoint3(10.0, 120.0, 0.0);
            int dogIdx = dogMl.AddMadeLeader(new GeoPoint3(0.0, 110.0, 0.0), dogLanding, new GeoVector3(1.0, 0.0, 0.0));
            Assert.True(dogMl.GetLastVertex(dogIdx).IsEqualTo(dogLanding, Tol));
            List<KeyValuePair<int, string>> dogGroups = GroupsOf(db.ToText(), dogMl.Handle);
            Assert.True(
                PointAfter(dogGroups, 300, "CONTEXT_DATA{", 10).IsEqualTo(new GeoPoint3(10.36, 120.0, 0.0), Tol)
            );
            Assert.True(PointAfter(dogGroups, 302, "LEADER{", 10).IsEqualTo(dogLanding, Tol));

            // Splined leader with EnableDogleg = true (measured in AutoCAD 2021 ML_SPLINE_DOG1_RIGHT):
            // CONTEXT_DATA 10 stays at landing and LEADER 10 is set back by dogleg length.
            var splMl = new DxfMLeader
            {
                MText = new DxfMText
                {
                    Contents = "SplDog1",
                    TextHeight = 0.18,
                    Location = new GeoPoint3(10.09, 70.12, 0.0),
                    Attachment = DxfAttachmentPoint.TopLeft,
                },
            };
            db.ModelSpace.AppendEntity(splMl);
            splMl.LeaderLineType = DxfLeaderType.SplineLeader;
            splMl.EnableLanding = true;
            splMl.EnableDogleg = true;
            splMl.DoglegLength = 0.36;
            splMl.Scale = 1.0;

            var splLanding = new GeoPoint3(10.0, 70.0, 0.0);
            int splIdx = splMl.AddMadeLeader(new GeoPoint3(0.0, 60.0, 0.0), splLanding, new GeoVector3(1.0, 0.0, 0.0));
            Assert.True(splMl.GetLastVertex(splIdx).IsEqualTo(splLanding, Tol));
            List<KeyValuePair<int, string>> splGroups = GroupsOf(db.ToText(), splMl.Handle);
            Assert.True(PointAfter(splGroups, 300, "CONTEXT_DATA{", 10).IsEqualTo(splLanding, Tol));
            Assert.True(PointAfter(splGroups, 302, "LEADER{", 10).IsEqualTo(new GeoPoint3(9.64, 70.0, 0.0), Tol));

            // Vertical attachment (271 = 1) with EnableDogleg = true (measured in AutoCAD 2021 ML_VERT_DOG1_ABOVE):
            // both CONTEXT_DATA 10 and LEADER 10 stay at landing.
            var vertMl = new DxfMLeader
            {
                MText = new DxfMText
                {
                    Contents = "VertDog1",
                    TextHeight = 0.18,
                    Location = new GeoPoint3(10.0, 10.33, 0.0),
                    Attachment = DxfAttachmentPoint.TopCenter,
                },
            };
            db.ModelSpace.AppendEntity(vertMl);
            vertMl.TextAttachmentDirection = DxfTextAttachmentDirection.AttachmentVertical;
            vertMl.EnableLanding = true;
            vertMl.EnableDogleg = true;
            vertMl.DoglegLength = 0.36;
            vertMl.Scale = 1.0;

            var vertLanding = new GeoPoint3(10.0, 10.0, 0.0);
            int vertIdx = vertMl.AddMadeLeader(
                new GeoPoint3(0.0, 0.0, 0.0),
                vertLanding,
                new GeoVector3(1.0, 0.0, 0.0)
            );
            Assert.True(vertMl.GetLastVertex(vertIdx).IsEqualTo(vertLanding, Tol));
            List<KeyValuePair<int, string>> vertGroups = GroupsOf(db.ToText(), vertMl.Handle);
            Assert.True(PointAfter(vertGroups, 300, "CONTEXT_DATA{", 10).IsEqualTo(vertLanding, Tol));
            Assert.True(PointAfter(vertGroups, 302, "LEADER{", 10).IsEqualTo(vertLanding, Tol));
        }

        private static List<KeyValuePair<int, string>> GroupsOf(string dxfText, string handle)
        {
            string[] lines = dxfText.Replace("\r\n", "\n").Split('\n');
            var groups = new List<KeyValuePair<int, string>>();
            var current = new List<KeyValuePair<int, string>>();
            bool matched = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (!int.TryParse(lines[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
                {
                    continue;
                }

                string val = lines[i + 1];

                if (code == 0)
                {
                    if (matched)
                    {
                        return current;
                    }

                    current = new List<KeyValuePair<int, string>>();
                }

                current.Add(new KeyValuePair<int, string>(code, val));

                if (code == 5 && string.Equals(val.Trim(), handle, StringComparison.OrdinalIgnoreCase))
                {
                    matched = true;
                }
            }

            return matched ? current : groups;
        }

        private static GeoPoint3 PointAfter(
            List<KeyValuePair<int, string>> groups,
            int markerCode,
            string markerValue,
            int xCode
        )
        {
            int start = groups.FindIndex(g => g.Key == markerCode && g.Value.Trim() == markerValue);
            Assert.True(start >= 0, "Marker not found: " + markerCode + " " + markerValue);
            double x = 0.0;
            double y = 0.0;
            double z = 0.0;
            bool gotX = false;

            for (int i = start + 1; i < groups.Count; i++)
            {
                int code = groups[i].Key;

                if (code == xCode && !gotX)
                {
                    x = double.Parse(groups[i].Value.Trim(), CultureInfo.InvariantCulture);
                    gotX = true;
                }
                else if (gotX && code == xCode + 10)
                {
                    y = double.Parse(groups[i].Value.Trim(), CultureInfo.InvariantCulture);
                }
                else if (gotX && code == xCode + 20)
                {
                    z = double.Parse(groups[i].Value.Trim(), CultureInfo.InvariantCulture);
                    return new GeoPoint3(x, y, z);
                }
            }

            throw new InvalidOperationException("Point group " + xCode + " not found after " + markerValue);
        }
    }
}
