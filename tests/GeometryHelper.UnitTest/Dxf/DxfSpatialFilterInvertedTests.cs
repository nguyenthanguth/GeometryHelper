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
    /// DWG version from R2000 to R2018 (the filter's extension dictionary entry <c>ACAD_XREC_ROUNDTRIP</c> with
    /// <c>ACAD_INVERTEDCLIP_ROUNDTRIP</c> and <c>ACAD_INVERTEDCLIP_ROUNDTRIP_COMPARE</c>; never group 290 on disk, which
    /// AutoCAD 2021 rejects with Premature end of object / ErrorStatus=53), kept across <c>IsEnabled</c>, <c>FrontClip</c>,
    /// <c>BackClip</c> and <c>SetPoints</c>, and also reading a foreign DXF group 290 defensively.
    /// </summary>
    public class DxfSpatialFilterInvertedTests
    {
        private static readonly string[] Versions = { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };

        private static DxfBlockReference Inserted(out DxfDatabase db, string version = "AC1032")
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
            var insert = new DxfBlockReference(new GeoPoint3(200, 0, 0), block);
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

        [Fact]
        public void AnInvertedClip_RoundTripsThroughDxfAndDwgAtEveryVersion()
        {
            foreach (string version in Versions)
            {
                DxfBlockReference insert = Inserted(out DxfDatabase db, version);
                insert.ClipTo(new[] { new GeoPoint2(220, 20), new GeoPoint2(260, 50) }, GeoTransform3.Identity);
                DxfSpatialFilter filter = insert.SpatialFilter;
                Assert.False(filter.IsInverted);

                filter.IsInverted = true;
                Assert.True(filter.IsInverted);
                Assert.Equal(2, filter.Points.Count);
                Assert.Equal(220.0, filter.Points[0].X, 9);
                Assert.Equal(50.0, filter.Points[1].Y, 9);

                // AutoCAD 2021 rejects group 290 inside SPATIAL_FILTER in DXF (ErrorStatus=53) and uses ACAD_XREC_ROUNDTRIP.
                Assert.NotNull(filter.ExtensionDictionary);
                Assert.True(filter.ExtensionDictionary.Contains("ACAD_XREC_ROUNDTRIP"));
                Assert.DoesNotContain(db.File.GroupsOf(filter.Item), g => g.TypeCode == 290);

                // DXF round-trip at this version
                DxfDatabase dxfBack = RoundTripDxf(db, version);
                DxfSpatialFilter dxfFilter = dxfBack.ModelSpace.OfType<DxfBlockReference>().Single().SpatialFilter;
                Assert.NotNull(dxfFilter);
                Assert.True(dxfFilter.IsInverted);
                Assert.Equal(2, dxfFilter.Points.Count);
                Assert.Equal(220.0, dxfFilter.Points[0].X, 9);
                Assert.Equal(20.0, dxfFilter.Points[0].Y, 9);
                Assert.Equal(260.0, dxfFilter.Points[1].X, 9);
                Assert.Equal(50.0, dxfFilter.Points[1].Y, 9);

                // DWG round-trip at this version
                DxfDatabase dwgBack = RoundTripDwg(db, version);
                DxfSpatialFilter dwgFilter = dwgBack.ModelSpace.OfType<DxfBlockReference>().Single().SpatialFilter;
                Assert.NotNull(dwgFilter);
                Assert.True(dwgFilter.IsInverted);
                Assert.Equal(2, dwgFilter.Points.Count);
                Assert.Equal(220.0, dwgFilter.Points[0].X, 9);
                Assert.Equal(20.0, dwgFilter.Points[0].Y, 9);
                Assert.Equal(260.0, dwgFilter.Points[1].X, 9);
                Assert.Equal(50.0, dwgFilter.Points[1].Y, 9);
            }
        }

        [Fact]
        public void InvertedState_IsKeptThroughIsEnabledFrontClipBackClipAndSetPoints()
        {
            DxfBlockReference insert = Inserted(out DxfDatabase db);
            insert.ClipTo(
                new[] { new GeoPoint2(220, 20), new GeoPoint2(280, 20), new GeoPoint2(250, 60) },
                GeoTransform3.Identity
            );
            DxfSpatialFilter filter = insert.SpatialFilter;
            filter.IsInverted = true;

            filter.IsEnabled = false;
            Assert.True(filter.IsInverted);
            Assert.False(filter.IsEnabled);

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

            filter.SetPoints(new[] { new GeoPoint2(225, 25), new GeoPoint2(275, 25), new GeoPoint2(250, 55) });
            Assert.True(filter.IsInverted);
            Assert.Equal(225.0, filter.Points[0].X, 9);
            Assert.Equal(55.0, filter.Points[2].Y, 9);

            DxfSpatialFilter back = RoundTripDxf(db, "AC1032")
                .ModelSpace.OfType<DxfBlockReference>()
                .Single()
                .SpatialFilter;
            Assert.True(back.IsInverted);
            Assert.Equal(225.0, back.Points[0].X, 9);
            Assert.Equal(55.0, back.Points[2].Y, 9);
        }

        [Fact]
        public void AutoCadSavedInvertedClip_ReadsIsInvertedAndCleanBoundary_AndTogglingOffRestoresNormalClip()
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
                Assert.False(inserts[1].SpatialFilter.IsInverted);

                DxfSpatialFilter inverted = inserts[2].SpatialFilter;
                Assert.True(inverted.IsInverted);
                Assert.Equal(4, inverted.Points.Count);
                Assert.Equal(1630.0, inverted.Points[0].X, 6);
                Assert.Equal(520.0, inverted.Points[0].Y, 6);
                Assert.Equal(1680.0, inverted.Points[2].X, 6);
                Assert.Equal(570.0, inverted.Points[2].Y, 6);
                Assert.Equal(4, inverted.GetRing().Count);

                // Toggling IsEnabled / Clipdepth keeps IsInverted and the clean 4-point boundary intact.
                inverted.IsEnabled = false;
                inverted.FrontClip = 10.0;
                Assert.True(inverted.IsInverted);
                Assert.Equal(4, inverted.Points.Count);

                DxfDatabase savedBack = RoundTripDxf(fromDwg, version);
                DxfSpatialFilter reloaded = savedBack
                    .ModelSpace.OfType<DxfBlockReference>()
                    .OrderBy(b => b.Position.X)
                    .ElementAt(2)
                    .SpatialFilter;
                Assert.True(reloaded.IsInverted);
                Assert.False(reloaded.IsEnabled);
                Assert.Equal(10.0, reloaded.FrontClip);
                Assert.Equal(4, reloaded.Points.Count);

                // Setting IsInverted = false un-inverts cleanly to the 4 boundary points (not the 11-point slit).
                reloaded.IsInverted = false;
                Assert.False(reloaded.IsInverted);
                Assert.Equal(4, reloaded.Points.Count);
                Assert.Equal(1630.0, reloaded.Points[0].X, 6);
                Assert.Null(reloaded.ExtensionDictionary);

                DxfSpatialFilter uninverted = RoundTripDwg(savedBack, version)
                    .ModelSpace.OfType<DxfBlockReference>()
                    .OrderBy(b => b.Position.X)
                    .ElementAt(2)
                    .SpatialFilter;
                Assert.False(uninverted.IsInverted);
                Assert.Equal(4, uninverted.Points.Count);
                Assert.Equal(1630.0, uninverted.Points[0].X, 6);
            }
        }

        [Fact]
        public void MismatchedRoundtripCompare_IsNotTreatedAsInverted()
        {
            DxfBlockReference insert = Inserted(out DxfDatabase db);
            insert.ClipTo(new[] { new GeoPoint2(220, 20), new GeoPoint2(260, 50) }, GeoTransform3.Identity);
            insert.SpatialFilter.IsInverted = true;

            // Tamper with COMPARE so it no longer matches the SPATIAL_FILTER points, as an older editor would leave it.
            string text = db.ToText();
            int idx = text.IndexOf("ACAD_INVERTEDCLIP_ROUNDTRIP_COMPARE", StringComparison.Ordinal);
            Assert.True(idx > 0);
            string tampered = text.Substring(0, idx) + text.Substring(idx).Replace("220", "221");

            DxfSpatialFilter filter = DxfDatabase
                .Parse(tampered)
                .ModelSpace.OfType<DxfBlockReference>()
                .Single()
                .SpatialFilter;
            Assert.False(filter.IsInverted);
            Assert.Equal(2, filter.Points.Count);
            Assert.Equal(220.0, filter.Points[0].X, 9);
        }

        [Fact]
        public void ForeignGroup290InDxf_IsReadAsInverted_AndPreservedThroughWrite()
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

            // Toggling IsEnabled preserves IsInverted and migrates to ACAD_XREC_ROUNDTRIP without emitting 290.
            filter.IsEnabled = false;
            Assert.True(filter.IsInverted);
            Assert.DoesNotContain(parsed.File.GroupsOf(filter.Item), g => g.TypeCode == 290);

            DxfSpatialFilter back = RoundTripDxf(parsed, "AC1032")
                .ModelSpace.OfType<DxfBlockReference>()
                .Single()
                .SpatialFilter;
            Assert.True(back.IsInverted);
            Assert.False(back.IsEnabled);
        }

        [Fact]
        public void NormalClip_IsNotInverted_AndSettingFalseChangesNoBytes()
        {
            DxfBlockReference insert = Inserted(out DxfDatabase db);
            insert.ClipTo(new[] { new GeoPoint2(220, 20), new GeoPoint2(260, 50) }, GeoTransform3.Identity);
            string before = db.ToText();

            DxfSpatialFilter filter = insert.SpatialFilter;
            Assert.False(filter.IsInverted);
            filter.IsInverted = false;
            Assert.Equal(before, db.ToText());
        }
    }
}
