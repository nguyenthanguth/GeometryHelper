using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Inverted XCLIP boundaries on <see cref="DxfSpatialFilter"/>: persisted as AutoCAD 2021 writes them in every DXF and
    /// DWG version from R2000 to R2018 — the slit (keyhole) polygon in groups 10 and 20 (returned by <see cref="DxfSpatialFilter.Points"/>
    /// and <see cref="DxfSpatialFilter.GetRing"/>) together with the extension dictionary entry <c>ACAD_XREC_ROUNDTRIP</c>
    /// (<c>ACAD_INVERTEDCLIP_ROUNDTRIP</c> exposed via <see cref="DxfSpatialFilter.InvertedBoundary"/> and
    /// <c>ACAD_INVERTEDCLIP_ROUNDTRIP_COMPARE</c> matched within AutoCAD's 1E-10 tolerance; never group 290 on disk, which
    /// AutoCAD 2021 rejects with ErrorStatus=53).
    /// </summary>
    public class DxfSpatialFilterInvertedTests
    {
        private static readonly string[] Versions = { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };
        private static readonly Tolerance ExactTol = new Tolerance(1E-9, 1E-9);
        private static readonly Tolerance AutoCadTol = new Tolerance(1E-6, 1E-6);

        private static DxfBlockReference Inserted(
            out DxfDatabase db,
            string version = "AC1032",
            GeoPoint3? position = null,
            double scale = 1.0,
            double degrees = 0.0
        )
        {
            db = new DxfDatabase(version);
            var block = new DxfBlockTableRecord { Name = "BLK1" };
            db.BlockTable.Add(block);
            var square = new DxfPolyline();
            square.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            square.AddVertexAt(1, new GeoPoint2(100, 0), 0, 0, 0);
            square.AddVertexAt(2, new GeoPoint2(100, 80), 0, 0, 0);
            square.AddVertexAt(3, new GeoPoint2(0, 80), 0, 0, 0);
            square.Closed = true;
            block.AppendEntity(square);
            var insert = new DxfBlockReference(position ?? new GeoPoint3(200, 0, 0), block)
            {
                ScaleFactors = new GeoVector3(scale, scale, scale),
                Rotation = degrees * Math.PI / 180.0,
            };
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        private static DxfDatabase RoundTripDxf(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream, version);
                stream.Position = 0;
                return DxfDatabase.Open(stream);
            }
        }

        private static DxfDatabase RoundTripDwg(DxfDatabase db, string version)
        {
            DxfDatabase sized = RoundTripDxf(db, version);

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(sized, stream);
                stream.Position = 0;
                return DwgReader.Open(stream);
            }
        }

        private static void SamePoint(GeoPoint2 expected, GeoPoint2 actual, Tolerance tol) =>
            Assert.True(expected.IsEqualTo(actual, tol), $"Expected {expected} within {tol.EqualPoint}, got {actual}.");

        [Fact]
        public void AnInvertedClip_WritesAutoCadsSlitPolygonAndRoundtrip_AndRoundTripsDxfAndDwgAtEveryVersion()
        {
            // AutoCAD 2021 (sf_2018.dxf, sf_2007.dxf, sf_2000.dxf) on BLK1 (0,0..100,80) at (200,0), XCLIP Invert Rect
            // (220,20)-(260,50): writes 11-point slit polygon with 5% outer margin [-4..84] x [195..305] and slit 4E-5,
            // plus ACAD_XREC_ROUNDTRIP holding the plain 2-point boundary.
            GeoPoint2[] expectedSlit =
            {
                new GeoPoint2(220.0, 20.0),
                new GeoPoint2(259.99996, 20.0),
                new GeoPoint2(259.99996, -4.0),
                new GeoPoint2(195.0, -4.0),
                new GeoPoint2(195.0, 84.0),
                new GeoPoint2(305.0, 84.0),
                new GeoPoint2(305.0, -4.0),
                new GeoPoint2(260.0, -4.0),
                new GeoPoint2(260.0, 20.0),
                new GeoPoint2(260.0, 50.0),
                new GeoPoint2(220.0, 50.0),
            };

            foreach (string version in Versions)
            {
                DxfBlockReference insert = Inserted(out DxfDatabase db, version);
                insert.ClipTo(new[] { new GeoPoint2(220, 20), new GeoPoint2(260, 50) }, GeoTransform3.Identity);
                DxfSpatialFilter filter = insert.SpatialFilter;
                Assert.False(filter.IsInverted);
                Assert.Empty(filter.InvertedBoundary);

                filter.IsInverted = true;
                Assert.True(filter.IsInverted);
                Assert.Equal(11, filter.Points.Count);
                Assert.Equal(11, filter.GetRing().Count);
                Assert.Equal(2, filter.InvertedBoundary.Count);
                SamePoint(new GeoPoint2(220.0, 20.0), filter.InvertedBoundary[0], ExactTol);
                SamePoint(new GeoPoint2(260.0, 50.0), filter.InvertedBoundary[1], ExactTol);

                for (int i = 0; i < expectedSlit.Length; i++)
                {
                    SamePoint(expectedSlit[i], filter.Points[i], AutoCadTol);
                }

                // AutoCAD 2021 rejects group 290 inside SPATIAL_FILTER in DXF (ErrorStatus=53) and uses ACAD_XREC_ROUNDTRIP.
                Assert.NotNull(filter.ExtensionDictionary);
                Assert.True(filter.ExtensionDictionary.Contains("ACAD_XREC_ROUNDTRIP"));
                Assert.DoesNotContain(db.File.GroupsOf(filter.Item), g => g.TypeCode == 290);

                // DXF and DWG round-trip at this version
                foreach (DxfDatabase back in new[] { RoundTripDxf(db, version), RoundTripDwg(db, version) })
                {
                    DxfSpatialFilter backFilter = back.ModelSpace.OfType<DxfBlockReference>().Single().SpatialFilter;
                    Assert.NotNull(backFilter);
                    Assert.True(backFilter.IsInverted);
                    Assert.Equal(11, backFilter.Points.Count);
                    Assert.Equal(2, backFilter.InvertedBoundary.Count);
                    SamePoint(new GeoPoint2(220.0, 20.0), backFilter.InvertedBoundary[0], ExactTol);
                    SamePoint(new GeoPoint2(260.0, 50.0), backFilter.InvertedBoundary[1], ExactTol);

                    for (int i = 0; i < expectedSlit.Length; i++)
                    {
                        SamePoint(expectedSlit[i], backFilter.Points[i], AutoCadTol);
                    }
                }
            }
        }

        [Fact]
        public void AnInvertedClipOnARotatedScaledBlock_MatchesAutoCad2021SlitOuterBox()
        {
            // AutoCAD 2021 (slit_rot_2018.dxf, slit_rot_2007.dxf, slit_rot_2000.dxf): BLK1 (0,0..100,80) at (0,0),
            // scale 2, rotation 30 deg, inverted rect (20,20)-(80,60): outer box [-92.660254..185.865335] x [-11.928203..250.492268].
            DxfBlockReference insert = Inserted(out _, "AC1032", position: GeoPoint3.Origin, scale: 2.0, degrees: 30.0);
            insert.ClipTo(new[] { new GeoPoint2(20, 20), new GeoPoint2(80, 60) }, GeoTransform3.Identity);
            DxfSpatialFilter filter = insert.SpatialFilter;

            filter.IsInverted = true;

            Assert.True(filter.IsInverted);
            Assert.Equal(11, filter.Points.Count);
            SamePoint(new GeoPoint2(20.0, 20.0), filter.Points[0], AutoCadTol);
            SamePoint(new GeoPoint2(79.99996, 20.0), filter.Points[1], AutoCadTol);
            SamePoint(new GeoPoint2(79.99996, -11.92820323027552), filter.Points[2], AutoCadTol);
            SamePoint(new GeoPoint2(-92.66025403784437, -11.92820323027552), filter.Points[3], AutoCadTol);
            SamePoint(new GeoPoint2(-92.66025403784437, 250.4922678357857), filter.Points[4], AutoCadTol);
            SamePoint(new GeoPoint2(185.8653347947321, 250.4922678357857), filter.Points[5], AutoCadTol);
            SamePoint(new GeoPoint2(185.8653347947321, -11.92820323027552), filter.Points[6], AutoCadTol);
            SamePoint(new GeoPoint2(80.0, -11.92820323027552), filter.Points[7], AutoCadTol);
            SamePoint(new GeoPoint2(80.0, 20.0), filter.Points[8], AutoCadTol);
            SamePoint(new GeoPoint2(80.0, 60.0), filter.Points[9], AutoCadTol);
            SamePoint(new GeoPoint2(20.0, 60.0), filter.Points[10], AutoCadTol);
        }

        [Fact]
        public void InvertedState_IsKeptThroughIsEnabledFrontClipBackClipAndReInverting()
        {
            DxfBlockReference insert = Inserted(out DxfDatabase db);
            insert.ClipTo(
                new[] { new GeoPoint2(220, 20), new GeoPoint2(280, 20), new GeoPoint2(250, 60) },
                GeoTransform3.Identity
            );
            DxfSpatialFilter filter = insert.SpatialFilter;
            filter.IsInverted = true;
            Assert.Equal(10, filter.Points.Count);
            Assert.Equal(3, filter.InvertedBoundary.Count);

            filter.IsEnabled = false;
            Assert.True(filter.IsInverted);
            Assert.False(filter.IsEnabled);
            Assert.Equal(10, filter.Points.Count);

            filter.FrontClip = 5.0;
            filter.BackClip = -5.0;
            Assert.True(filter.IsInverted);
            Assert.Equal(5.0, filter.FrontClip);
            Assert.Equal(-5.0, filter.BackClip);

            filter.IsEnabled = true;
            filter.FrontClip = null;
            filter.BackClip = null;
            Assert.True(filter.IsInverted);
            Assert.True(filter.IsEnabled);
            Assert.Null(filter.FrontClip);
            Assert.Null(filter.BackClip);

            filter.IsInverted = false;
            filter.SetPoints(new[] { new GeoPoint2(225, 25), new GeoPoint2(275, 25), new GeoPoint2(250, 55) });
            filter.IsInverted = true;
            Assert.True(filter.IsInverted);
            Assert.Equal(10, filter.Points.Count);
            Assert.Equal(3, filter.InvertedBoundary.Count);
            SamePoint(new GeoPoint2(225.0, 25.0), filter.InvertedBoundary[0], ExactTol);
            SamePoint(new GeoPoint2(250.0, 55.0), filter.InvertedBoundary[2], ExactTol);

            DxfSpatialFilter back = RoundTripDxf(db, "AC1032")
                .ModelSpace.OfType<DxfBlockReference>()
                .Single()
                .SpatialFilter;
            Assert.True(back.IsInverted);
            Assert.Equal(10, back.Points.Count);
            Assert.Equal(3, back.InvertedBoundary.Count);
            SamePoint(new GeoPoint2(225.0, 25.0), back.InvertedBoundary[0], ExactTol);
            SamePoint(new GeoPoint2(250.0, 55.0), back.InvertedBoundary[2], ExactTol);
        }

        [Fact]
        public void SetPoints_OnAutoCadInvertedFilter_StoresKeyholeVerbatimKeepingInverted_AndStoresPlainTwoPointsNonInverted()
        {
            // OpenCAD2D's clip grips (CadGrips.Clip.cs:207 and :350) pass the stored form to SetPoints: a moved
            // 11-point keyhole for a drag, or a plain 2-point rectangle to flip an inverted clip back to normal.
            DxfDatabase fromDwg = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("xclip_AC1032"), false));
            DxfSpatialFilter filter = fromDwg
                .ModelSpace.OfType<DxfBlockReference>()
                .OrderBy(b => b.Position.X)
                .ElementAt(2)
                .SpatialFilter;
            Assert.True(filter.IsInverted);
            Assert.Equal(11, filter.Points.Count);
            GeoPoint2[] original11 = filter.Points.ToArray();

            // 1a) Move only one inner corner (1630, 520) -> (1625, 515) on the keyhole (as OpenCAD2D's corner clip grip
            //     does, reshaping the inner rectangle to (1625, 515)-(1680, 570) with the slit at x = 1625 while
            //     leaving the outer box (1585, 475)-(1695, 585) and opposite corner (1680, 570) fixed).
            GeoPoint2[] oneCornerDragged = (GeoPoint2[])original11.Clone();
            oneCornerDragged[0] = new GeoPoint2(1625.0, 515.0);
            oneCornerDragged[1] = new GeoPoint2(1680.0, 515.0);
            oneCornerDragged[3] = new GeoPoint2(1625.00004, 570.0);
            oneCornerDragged[4] = new GeoPoint2(1625.00004, 585.0);
            oneCornerDragged[9] = new GeoPoint2(1625.0, 585.0);
            oneCornerDragged[10] = new GeoPoint2(1625.0, 570.0);
            filter.SetPoints(oneCornerDragged);
            Assert.True(filter.IsInverted);
            Assert.Equal(11, filter.Points.Count);
            Assert.Equal(4, filter.InvertedBoundary.Count);

            for (int i = 0; i < oneCornerDragged.Length; i++)
            {
                SamePoint(oneCornerDragged[i], filter.Points[i], ExactTol);
            }

            SamePoint(new GeoPoint2(1625.0, 515.0), filter.InvertedBoundary[0], AutoCadTol);
            SamePoint(new GeoPoint2(1680.0, 515.0), filter.InvertedBoundary[1], AutoCadTol);
            SamePoint(new GeoPoint2(1680.0, 570.0), filter.InvertedBoundary[2], AutoCadTol);
            SamePoint(new GeoPoint2(1625.0, 570.0), filter.InvertedBoundary[3], AutoCadTol);

            foreach (DxfDatabase back in new[] { RoundTripDxf(fromDwg, "AC1032"), RoundTripDwg(fromDwg, "AC1032") })
            {
                DxfSpatialFilter reloaded = back
                    .ModelSpace.OfType<DxfBlockReference>()
                    .OrderBy(b => b.Position.X)
                    .ElementAt(2)
                    .SpatialFilter;
                Assert.True(reloaded.IsInverted);
                Assert.Equal(11, reloaded.Points.Count);
                Assert.Equal(4, reloaded.InvertedBoundary.Count);
                SamePoint(new GeoPoint2(1625.0, 515.0), reloaded.InvertedBoundary[0], AutoCadTol);
                SamePoint(new GeoPoint2(1680.0, 570.0), reloaded.InvertedBoundary[2], AutoCadTol);
            }

            // 1b) SetPoints with the stored 11 points moved by (-5, -5): keeps 11 points verbatim (no double-slit)
            //     and IsInverted == true.
            GeoPoint2[] moved11 = original11.Select(p => new GeoPoint2(p.X - 5.0, p.Y - 5.0)).ToArray();
            filter.SetPoints(moved11);
            Assert.True(filter.IsInverted);
            Assert.Equal(11, filter.Points.Count);
            Assert.Equal(4, filter.InvertedBoundary.Count);

            for (int i = 0; i < moved11.Length; i++)
            {
                SamePoint(moved11[i], filter.Points[i], ExactTol);
            }

            SamePoint(new GeoPoint2(1625.0, 515.0), filter.InvertedBoundary[0], AutoCadTol);
            SamePoint(new GeoPoint2(1675.0, 565.0), filter.InvertedBoundary[2], AutoCadTol);

            foreach (DxfDatabase back in new[] { RoundTripDxf(fromDwg, "AC1032"), RoundTripDwg(fromDwg, "AC1032") })
            {
                DxfSpatialFilter reloaded = back
                    .ModelSpace.OfType<DxfBlockReference>()
                    .OrderBy(b => b.Position.X)
                    .ElementAt(2)
                    .SpatialFilter;
                Assert.True(reloaded.IsInverted);
                Assert.Equal(11, reloaded.Points.Count);
                Assert.Equal(4, reloaded.InvertedBoundary.Count);
                SamePoint(new GeoPoint2(1625.0, 515.0), reloaded.InvertedBoundary[0], AutoCadTol);
            }

            // 2) SetPoints with a plain 2-point rectangle (as CadGrips.ClickClipFlip does) flips it cleanly to plain non-inverted.
            GeoPoint2[] plainTwo = { new GeoPoint2(1630.0, 520.0), new GeoPoint2(1680.0, 570.0) };
            filter.SetPoints(plainTwo);
            Assert.False(filter.IsInverted);
            Assert.Empty(filter.InvertedBoundary);
            Assert.Equal(2, filter.Points.Count);
            SamePoint(plainTwo[0], filter.Points[0], ExactTol);
            SamePoint(plainTwo[1], filter.Points[1], ExactTol);
            Assert.Null(filter.ExtensionDictionary);

            // 3) Setting IsInverted = false then SetPoints(2 points) also yields the plain clip.
            DxfDatabase second = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("xclip_AC1032"), false));
            DxfSpatialFilter secondFilter = second
                .ModelSpace.OfType<DxfBlockReference>()
                .OrderBy(b => b.Position.X)
                .ElementAt(2)
                .SpatialFilter;
            secondFilter.IsInverted = false;
            secondFilter.SetPoints(plainTwo);
            Assert.False(secondFilter.IsInverted);
            Assert.Empty(secondFilter.InvertedBoundary);
            Assert.Equal(2, secondFilter.Points.Count);
            SamePoint(plainTwo[0], secondFilter.Points[0], ExactTol);
            SamePoint(plainTwo[1], secondFilter.Points[1], ExactTol);
        }

        [Fact]
        public void AutoCadSavedInvertedClip_KeepsSlitInPoints_ExposesPlainInInvertedBoundary_AndTogglesOffCleanly()
        {
            foreach (string version in new[] { "AC1018", "AC1021", "AC1024", "AC1032" })
            {
                DxfDatabase fromDwg = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("xclip_" + version), false));
                DxfBlockReference[] inserts = fromDwg
                    .ModelSpace.OfType<DxfBlockReference>()
                    .OrderBy(b => b.Position.X)
                    .ToArray();
                Assert.Equal(3, inserts.Length);
                Assert.False(inserts[0].SpatialFilter.IsInverted);
                Assert.Empty(inserts[0].SpatialFilter.InvertedBoundary);
                Assert.False(inserts[1].SpatialFilter.IsInverted);
                Assert.Empty(inserts[1].SpatialFilter.InvertedBoundary);

                DxfSpatialFilter inverted = inserts[2].SpatialFilter;
                Assert.True(inverted.IsInverted);
                Assert.Equal(11, inverted.Points.Count);
                Assert.Equal(11, inverted.GetRing().Count);
                Assert.Equal(11, inserts[2].ClipOutline.Count);
                Assert.Equal(4, inverted.InvertedBoundary.Count);
                SamePoint(new GeoPoint2(1630.0, 520.0), inverted.InvertedBoundary[0], AutoCadTol);
                SamePoint(new GeoPoint2(1680.0, 570.0), inverted.InvertedBoundary[2], AutoCadTol);

                // Toggling IsEnabled / Clipdepth keeps IsInverted, the 11-point slit and the 4-point InvertedBoundary.
                inverted.IsEnabled = false;
                inverted.FrontClip = 10.0;
                Assert.True(inverted.IsInverted);
                Assert.Equal(11, inverted.Points.Count);
                Assert.Equal(4, inverted.InvertedBoundary.Count);

                DxfDatabase savedBack = RoundTripDxf(fromDwg, version);
                DxfSpatialFilter reloaded = savedBack
                    .ModelSpace.OfType<DxfBlockReference>()
                    .OrderBy(b => b.Position.X)
                    .ElementAt(2)
                    .SpatialFilter;
                Assert.True(reloaded.IsInverted);
                Assert.False(reloaded.IsEnabled);
                Assert.Equal(10.0, reloaded.FrontClip);
                Assert.Equal(11, reloaded.Points.Count);
                Assert.Equal(4, reloaded.InvertedBoundary.Count);

                // Setting IsInverted = false un-inverts cleanly to the 4 plain boundary points (not the 11-point slit).
                reloaded.IsInverted = false;
                Assert.False(reloaded.IsInverted);
                Assert.Empty(reloaded.InvertedBoundary);
                Assert.Equal(4, reloaded.Points.Count);
                SamePoint(new GeoPoint2(1630.0, 520.0), reloaded.Points[0], AutoCadTol);
                Assert.Null(reloaded.ExtensionDictionary);

                DxfSpatialFilter uninverted = RoundTripDwg(savedBack, version)
                    .ModelSpace.OfType<DxfBlockReference>()
                    .OrderBy(b => b.Position.X)
                    .ElementAt(2)
                    .SpatialFilter;
                Assert.False(uninverted.IsInverted);
                Assert.Empty(uninverted.InvertedBoundary);
                Assert.Equal(4, uninverted.Points.Count);
                SamePoint(new GeoPoint2(1630.0, 520.0), uninverted.Points[0], AutoCadTol);
            }
        }

        [Fact]
        public void RoundtripCompareTolerance_MatchesAutoCad2021ThresholdOf1eMinus10()
        {
            DxfBlockReference insert = Inserted(out DxfDatabase db);
            insert.ClipTo(new[] { new GeoPoint2(220, 20), new GeoPoint2(260, 50) }, GeoTransform3.Identity);
            insert.SpatialFilter.IsInverted = true;

            string text = db.ToText();
            int idx = text.IndexOf("ACAD_INVERTEDCLIP_ROUNDTRIP_COMPARE", StringComparison.Ordinal);
            Assert.True(idx > 0);

            // AutoCAD 2021 rejects 1E-9 perturbation (290 = 0) and accepts 1E-10 (290 = 1).
            string delta1e9 = text.Substring(0, idx) + text.Substring(idx).Replace("\n220\n", "\n220.000000001\n");
            DxfSpatialFilter rejected = DxfDatabase
                .Parse(delta1e9)
                .ModelSpace.OfType<DxfBlockReference>()
                .Single()
                .SpatialFilter;
            Assert.False(rejected.IsInverted);
            Assert.Empty(rejected.InvertedBoundary);

            string delta1e10 = text.Substring(0, idx) + text.Substring(idx).Replace("\n220\n", "\n220.0000000001\n");
            DxfSpatialFilter accepted = DxfDatabase
                .Parse(delta1e10)
                .ModelSpace.OfType<DxfBlockReference>()
                .Single()
                .SpatialFilter;
            Assert.True(accepted.IsInverted);
            Assert.Equal(2, accepted.InvertedBoundary.Count);
        }

        [Fact]
        public void ForeignGroup290InDxf_IsReadAsInverted_AndMigratedThroughWrite()
        {
            DxfBlockReference insert = Inserted(out DxfDatabase db);
            insert.ClipTo(new[] { new GeoPoint2(220, 20), new GeoPoint2(260, 50) }, GeoTransform3.Identity);

            // Inject a foreign group 290 = 1 directly after AcDbSpatialFilter's 24 matrix groups in OBJECTS.
            string text = db.ToText();
            int sfAt = text.LastIndexOf("AcDbSpatialFilter", StringComparison.Ordinal);
            Assert.True(sfAt > 0);
            int nextZero = text.IndexOf("\n  0\n", sfAt, StringComparison.Ordinal);

            if (nextZero < 0)
            {
                nextZero = text.IndexOf("\n0\n", sfAt, StringComparison.Ordinal);
            }

            Assert.True(nextZero > sfAt);
            string with290 = text.Insert(nextZero, "\n290\n1");

            DxfDatabase parsed = DxfDatabase.Parse(with290);
            DxfSpatialFilter filter = parsed.ModelSpace.OfType<DxfBlockReference>().Single().SpatialFilter;
            Assert.True(filter.IsInverted);
            Assert.Equal(2, filter.InvertedBoundary.Count);

            // Toggling IsEnabled preserves IsInverted and migrates to slit + ACAD_XREC_ROUNDTRIP without emitting 290.
            filter.IsEnabled = false;
            Assert.True(filter.IsInverted);
            Assert.Equal(11, filter.Points.Count);
            Assert.Equal(2, filter.InvertedBoundary.Count);
            Assert.DoesNotContain(parsed.File.GroupsOf(filter.Item), g => g.TypeCode == 290);

            DxfSpatialFilter back = RoundTripDxf(parsed, "AC1032")
                .ModelSpace.OfType<DxfBlockReference>()
                .Single()
                .SpatialFilter;
            Assert.True(back.IsInverted);
            Assert.False(back.IsEnabled);
            Assert.Equal(11, back.Points.Count);
            Assert.Equal(2, back.InvertedBoundary.Count);
        }

        [Fact]
        public void NormalClip_IsNotInverted_AndSettingFalseChangesNoBytes()
        {
            DxfBlockReference insert = Inserted(out DxfDatabase db);
            insert.ClipTo(new[] { new GeoPoint2(220, 20), new GeoPoint2(260, 50) }, GeoTransform3.Identity);
            string before = db.ToText();

            DxfSpatialFilter filter = insert.SpatialFilter;
            Assert.False(filter.IsInverted);
            Assert.Empty(filter.InvertedBoundary);
            filter.IsInverted = false;
            Assert.Equal(before, db.ToText());
        }
    }
}
