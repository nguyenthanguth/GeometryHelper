using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The rows of audit71 about extended data and hyperlinks, each pinned to what AutoCAD 2021 gave (<c>accoreconsole</c>,
    /// R.47.0.0): the signs of a distance (1041) and a scale factor (1042) under a mirror, the extended data and hyperlinks a
    /// polyline keeps when it is exploded, the layers extended data names (1003) kept from a purge, the 16 383-unit limit of
    /// extended data, the groups a hyperlink keeps in its braces, and the text a hyperlink is shown by.
    /// </summary>
    public class DxfAudit71XDataHyperlinkTests
    {
        private static readonly GeoTransform3 MirrorAcrossXAxis = GeoTransform3.Mirror(
            new GeoPlane3(GeoPoint3.Origin, new GeoVector3(0, 1, 0))
        );

        private static readonly GeoTransform3 MirrorAcrossXIs10 = GeoTransform3.Mirror(
            new GeoPlane3(new GeoPoint3(10, 0, 0), new GeoVector3(1, 0, 0))
        );

        private static double Number(DxfDBObject entity, string application, int code) =>
            double.Parse(
                entity.GetXDataForApplication(application).Single(g => g.TypeCode == code).Value,
                CultureInfo.InvariantCulture
            );

        private static DxfLine LineWithDistances(DxfDatabase db)
        {
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.XData = new[]
            {
                new DxfTypedValue(1001, "XTEST"),
                new DxfTypedValue(1011, "1"),
                new DxfTypedValue(1021, "2"),
                new DxfTypedValue(1031, "3"),
                new DxfTypedValue(1040, "10"),
                new DxfTypedValue(1041, "10"),
                new DxfTypedValue(1042, "2"),
            };
            return line;
        }

        // Row 4. AutoCAD 2021, a LINE with (1011 1 2 3) (1040 10) (1041 10) (1042 2): MIRROR across the X axis gives
        // (1011 1 -2 3) (1040 10) (1041 -10) (1042 -2); MIRROR across x = 10 gives (1011 19 2 3), (1041 -10), (1042 -2).
        [Fact]
        public void AMirror_ChangesTheSignOfADistanceAndAScaleFactor_AsAutoCADDoes()
        {
            var db = new DxfDatabase("AC1032");
            DxfLine line = LineWithDistances(db);

            line.XDataTransformBy(MirrorAcrossXAxis);

            Assert.Equal(-2.0, Number(line, "XTEST", 1021), 9);
            Assert.Equal(10.0, Number(line, "XTEST", 1040), 9);
            Assert.Equal(-10.0, Number(line, "XTEST", 1041), 9);
            Assert.Equal(-2.0, Number(line, "XTEST", 1042), 9);

            DxfLine other = LineWithDistances(db);
            other.XDataTransformBy(MirrorAcrossXIs10);

            Assert.Equal(19.0, Number(other, "XTEST", 1011), 9);
            Assert.Equal(-10.0, Number(other, "XTEST", 1041), 9);
            Assert.Equal(-2.0, Number(other, "XTEST", 1042), 9);
        }

        [Fact]
        public void AMirrorTwice_GivesTheDistanceItsSignBack_AndAMirrorScaledByTwoDoublesItsMagnitude()
        {
            var db = new DxfDatabase("AC1032");
            DxfLine line = LineWithDistances(db);

            line.XDataTransformBy(MirrorAcrossXAxis);
            line.XDataTransformBy(MirrorAcrossXAxis);

            Assert.Equal(10.0, Number(line, "XTEST", 1041), 9);
            Assert.Equal(2.0, Number(line, "XTEST", 1042), 9);

            line.XDataTransformBy(MirrorAcrossXAxis * GeoTransform3.Scaling(2.0));

            Assert.Equal(-20.0, Number(line, "XTEST", 1041), 9);
            Assert.Equal(-4.0, Number(line, "XTEST", 1042), 9);
        }

        [Fact]
        public void AMirroredEntity_CarriesTheSignedDistanceInItsExtendedData_AndATurnOrAScaleKeepsItsSign()
        {
            var db = new DxfDatabase("AC1032");
            DxfLine mirrored = LineWithDistances(db);
            DxfLine turned = LineWithDistances(db);
            DxfLine scaled = LineWithDistances(db);

            mirrored.TransformBy(MirrorAcrossXAxis);
            turned.TransformBy(GeoTransform3.RotationZ(Math.PI / 2));
            scaled.TransformBy(GeoTransform3.Scaling(2.0));

            Assert.Equal(-10.0, Number(mirrored, "XTEST", 1041), 9);
            Assert.Equal(10.0, Number(turned, "XTEST", 1041), 9);
            Assert.Equal(20.0, Number(scaled, "XTEST", 1041), 9);
            Assert.Equal(4.0, Number(scaled, "XTEST", 1042), 9);
        }

        [Fact]
        public void AMirrorOfAThinScale_StillChangesTheSign_WhereTheDeterminantUnderflows()
        {
            var db = new DxfDatabase("AC1032");
            DxfLine line = LineWithDistances(db);

            line.XDataTransformBy(MirrorAcrossXAxis * GeoTransform3.Scaling(1E-120));

            Assert.True(Number(line, "XTEST", 1041) < 0.0);
        }

        private static readonly DxfTypedValue[] Linked =
        {
            new DxfTypedValue(1001, "PE_URL"),
            new DxfTypedValue(1000, "https://example.com/pl"),
            new DxfTypedValue(1002, "{"),
            new DxfTypedValue(1000, "PlDesc"),
            new DxfTypedValue(1002, "}"),
            new DxfTypedValue(1001, "XPL"),
            new DxfTypedValue(1000, "pldata"),
        };

        private static void AssertEveryPartCarries(DxfEntity polyline, int parts)
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(polyline);
            polyline.XData = Linked;

            IReadOnlyList<DxfEntity> exploded = polyline.Explode();
            Assert.Equal(parts, exploded.Count);

            foreach (DxfEntity part in exploded)
            {
                Assert.Equal(
                    Linked.Select(g => g.TypeCode + "=" + g.Value),
                    part.XData.Select(g => g.TypeCode + "=" + g.Value)
                );
                Assert.Equal("https://example.com/pl", part.Hyperlinks[0].Name);
                Assert.Equal("PlDesc", part.Hyperlinks[0].Description);
                db.ModelSpace.AppendEntity(part);
            }

            // Added to the drawing and written, the parts are read back with it.
            DxfDatabase read = DxfDatabase.Parse(db.ToText());

            foreach (
                DxfEntity part in read.ModelSpace.Where(e =>
                    !(e is DxfPolyline) && !(e is DxfPolyline2d) && !(e is DxfPolyline3d)
                )
            )
            {
                Assert.Equal("pldata", part.GetXDataForApplication("XPL")[1].Value);
                Assert.Equal("PlDesc", part.Hyperlinks[0].Description);
            }

            Assert.Equal(parts, read.ModelSpace.Count(e => e is DxfLine));
        }

        // Row 5. AutoCAD 2021, EXPLODE of a LWPOLYLINE of three vertices with PE_URL and XPL: each LINE it gives carries
        // (-3 ("PE_URL" (1000 . "https://example.com/pl") (1002 . "{") (1000 . "PlDesc") (1002 . "}")) ("XPL" (1000 . "pldata"))).
        [Fact]
        public void ALightweightPolylineExploded_GivesEachPartItsExtendedDataAndHyperlinks()
        {
            var poly = new DxfPolyline();
            poly.AddVertexAt(0, new GeoPoint2(0, 0), 0.0, 0.0, 0.0);
            poly.AddVertexAt(1, new GeoPoint2(10, 0), 0.0, 0.0, 0.0);
            poly.AddVertexAt(2, new GeoPoint2(10, 10), 0.0, 0.0, 0.0);

            AssertEveryPartCarries(poly, 2);
        }

        [Fact]
        public void A2dAndA3dPolylineExploded_GiveEachPartTheirExtendedDataAndHyperlinks()
        {
            var flat = new DxfPolyline2d(
                DxfPoly2dType.SimplePoly,
                new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0), new GeoPoint3(10, 10, 0) },
                0.0,
                false,
                0.0,
                0.0,
                null
            );
            var tall = new DxfPolyline3d(
                DxfPoly3dType.SimplePoly,
                new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0), new GeoPoint3(10, 10, 5) },
                false
            );

            AssertEveryPartCarries(flat, 2);
            AssertEveryPartCarries(tall, 2);
        }

        [Fact]
        public void APolylineWithNoExtendedData_ExplodesIntoPartsWithNone()
        {
            var db = new DxfDatabase("AC1032");
            var poly = new DxfPolyline();
            poly.AddVertexAt(0, new GeoPoint2(0, 0), 0.0, 0.0, 0.0);
            poly.AddVertexAt(1, new GeoPoint2(10, 0), 0.0, 0.0, 0.0);
            db.ModelSpace.AppendEntity(poly);

            Assert.All(poly.Explode(), part => Assert.Empty(part.XData));
        }

        private static DxfDatabase DatabaseWithLayerAndLine(out DxfLayerTableRecord layer, out DxfLine line)
        {
            var db = new DxfDatabase("AC1032");
            layer = new DxfLayerTableRecord { Name = "XLAY" };
            db.LayerTable.Add(layer);
            line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            return db;
        }

        // Row 6. AutoCAD 2021, -PURGE LAyers on a layer named by (1003 . "XLAY") in the extended data of a LINE on layer 0:
        // "No unreferenced layers found." and the layer stays.
        [Fact]
        public void ALayerNamedByExtendedData1003_IsKeptFromAPurge_ForAnyCaseOfItsName()
        {
            DxfDatabase db = DatabaseWithLayerAndLine(out DxfLayerTableRecord layer, out DxfLine line);
            Assert.Contains(layer, db.Purge(new DxfDBObject[] { layer }));

            line.XData = new[] { new DxfTypedValue(1001, "GHAPP"), new DxfTypedValue(1003, "xlay") };

            Assert.Empty(db.Purge(new DxfDBObject[] { layer }));
            var counts = new int[1];
            db.CountHardReferences(new DxfDBObject[] { layer }, counts);
            Assert.Equal(1, counts[0]);

            line.XData = new[] { new DxfTypedValue(1001, "GHAPP") };

            Assert.Contains(layer, db.Purge(new DxfDBObject[] { layer }));
        }

        private static List<DxfTypedValue> DataOfSize(long size)
        {
            // 1001 costs 3, a 1000 of n letters 3 + 2n, a 1070 3.
            var data = new List<DxfTypedValue> { new DxfTypedValue(1001, "GHAPP") };
            long used = 3;

            while (size - used >= 503)
            {
                data.Add(new DxfTypedValue(1000, new string('A', 250)));
                used += 503;
            }

            long rest = size - used;

            if (rest > 0 && rest % 2 == 0)
            {
                data.Add(new DxfTypedValue(1070, "1"));
                used += 3;
                rest -= 3;
            }

            if (rest > 0)
            {
                data.Add(new DxfTypedValue(1000, new string('B', (int)((rest - 3) / 2))));
                used += rest;
            }

            Assert.Equal(size, used);
            return data;
        }

        // Row 12. AutoCAD 2021: xdsize 16383 is taken (xdroom 0), 16384 gives "Too much extended object data - ignored".
        [Fact]
        public void ExtendedDataOf16383Units_IsSet_AndOf16384IsRefused()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);

            line.XData = DataOfSize(16383);
            Assert.NotNull(line.GetXDataForApplication("GHAPP"));

            line.XData = new[] { new DxfTypedValue(1001, "GHAPP") };
            ArgumentException refused = Assert.Throws<ArgumentException>(() => line.XData = DataOfSize(16384));
            Assert.Contains("16383", refused.Message, StringComparison.Ordinal);
            Assert.Null(line.GetXDataForApplication("GHAPP"));
        }

        // Row 12, round 2. AutoCAD 2021 checks the size of the data one entmod gives, not of what the object holds after it:
        // XLIM with 32 strings of 250 taken, then XLIM2 with 2 more in a second entmod also taken (17 108 units in the object).
        [Fact]
        public void ExtendedDataLimit_IsCheckedOnTheApplicationsOfOneSetting_NotOnTheDataTheObjectHoldsAfterIt()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);

            line.XData = StringsOf("XLIM", 32);
            line.XData = StringsOf("XLIM2", 2);

            Assert.Equal(33, line.GetXDataForApplication("XLIM").Count);
            Assert.Equal(3, line.GetXDataForApplication("XLIM2").Count);

            // Two applications in one call are one entmod: 3 + 32 * 503 and 3 + 2 * 503 together are over 16 383.
            var both = StringsOf("XA", 32).Concat(StringsOf("XB", 2)).ToList();
            Assert.Throws<ArgumentException>(() => line.XData = both);
            Assert.Null(line.GetXDataForApplication("XA"));
            Assert.Null(line.GetXDataForApplication("XB"));
            Assert.Equal(33, line.GetXDataForApplication("XLIM").Count);
            Assert.Equal(3, line.GetXDataForApplication("XLIM2").Count);
        }

        // An application twice in one call is one application of its last copy: XA of 32 strings then XA of 1 string, in one
        // call, is the 506 units of the last, not 16 099 + 506.
        [Fact]
        public void AnApplicationGivenTwiceInOneCall_CountsAsItsLastCopyOnly()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);

            line.XData = StringsOf("XA", 32).Concat(StringsOf("XA", 1)).ToList();

            Assert.Equal(2, line.GetXDataForApplication("XA").Count);
        }

        // The library's choice, not measured in AutoCAD 2021: an application given again with the data the object already has
        // is not counted, so XLIM (32 strings) and XLIM2 (2 strings) as they are, with a small XC, are taken.
        [Fact]
        public void ApplicationsGivenAgainWithTheirData_AreNotCounted_BesideASmallNewOne()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);

            line.XData = StringsOf("XLIM", 32);
            line.XData = StringsOf("XLIM2", 2);

            line.XData = line
                .XData.Concat(new[] { new DxfTypedValue(1001, "XC"), new DxfTypedValue(1000, "small") })
                .ToList();

            Assert.Equal(33, line.GetXDataForApplication("XLIM").Count);
            Assert.Equal(3, line.GetXDataForApplication("XLIM2").Count);
            Assert.Equal(2, line.GetXDataForApplication("XC").Count);
        }

        private static List<DxfTypedValue> StringsOf(string application, int count)
        {
            var data = new List<DxfTypedValue> { new DxfTypedValue(1001, application) };

            for (int i = 0; i < count; i++)
            {
                data.Add(new DxfTypedValue(1000, new string('A', 250)));
            }

            return data;
        }

        // Row 9, round 2. A hyperlink read with a "{" never closed keeps nothing after its address, and does not swallow the
        // link added after it.
        [Fact]
        public void AHyperlinkWithAnUnclosedBrace_IsWrittenAfresh_AndALinkAddedAfterItIsItsOwn()
        {
            // An unclosed brace comes only from a file (the setter refuses it), so the closing one is taken out of the text.
            var db = new DxfDatabase("AC1032");
            var made = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(made);
            made.XData = new[]
            {
                new DxfTypedValue(1001, "PE_URL"),
                new DxfTypedValue(1000, "https://example.com/a"),
                new DxfTypedValue(1002, "{"),
                new DxfTypedValue(1000, "DescA"),
                new DxfTypedValue(1002, "}"),
            };
            string text = db.ToText().Replace("\r\n", "\n").Replace("\n1002\n}\n", "\n");
            Assert.DoesNotContain("\n1002\n}\n", text, StringComparison.Ordinal);
            DxfLine line = DxfDatabase.Parse(text).ModelSpace.OfType<DxfLine>().Single();

            line.Hyperlinks.Add(new DxfHyperLink { Name = "https://example.com/b" });

            Assert.Equal(2, line.Hyperlinks.Count);
            Assert.Equal("https://example.com/a", line.Hyperlinks[0].Name);
            Assert.Equal("DescA", line.Hyperlinks[0].Description);
            Assert.Equal("https://example.com/b", line.Hyperlinks[1].Name);
            Assert.Equal(string.Empty, line.Hyperlinks[1].Description);
        }

        // Row 9, the part of the collection. A hyperlink read from a file with groups in its braces beyond its description and
        // sub-location keeps them when another hyperlink is added or taken out; one whose text was set is written afresh.
        [Fact]
        public void TheGroupsAHyperlinkKeepsInItsBraces_SurviveAnotherHyperlinkBeingAddedOrRemoved()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.XData = new[]
            {
                new DxfTypedValue(1001, "PE_URL"),
                new DxfTypedValue(1000, "https://example.com/a"),
                new DxfTypedValue(1002, "{"),
                new DxfTypedValue(1000, "DescA"),
                new DxfTypedValue(1000, "LocA"),
                new DxfTypedValue(1071, "4"),
                new DxfTypedValue(1002, "}"),
            };
            string before = string.Join("|", line.XData.Select(g => g.TypeCode + "=" + g.Value));

            line.Hyperlinks.Add(new DxfHyperLink { Name = "https://example.com/b" });
            line.Hyperlinks.RemoveAt(1);

            Assert.Equal(before, string.Join("|", line.XData.Select(g => g.TypeCode + "=" + g.Value)));

            DxfHyperLink changed = line.Hyperlinks[0];
            changed.Description = "Other";
            line.Hyperlinks[0] = changed;

            Assert.Equal("Other", line.Hyperlinks[0].Description);
            Assert.Equal("LocA", line.Hyperlinks[0].SubLocation);
            Assert.DoesNotContain(line.XData, g => g.TypeCode == 1071);
        }

        // Row 14. A "View of This Drawing" link has no address and no description, only the named location.
        [Fact]
        public void AHyperlinkOfAViewOfThisDrawing_IsShownByItsNamedLocation()
        {
            var link = new DxfHyperLink { SubLocation = "PlanView" };

            Assert.Equal("#PlanView", link.DisplayString);
            Assert.Equal("#PlanView", link.ToString());
            Assert.Equal("Plan", new DxfHyperLink { Description = "Plan", SubLocation = "PlanView" }.DisplayString);
            Assert.Equal("a.pdf", new DxfHyperLink { Name = "a.pdf", SubLocation = "P1" }.DisplayString);
            Assert.Equal(string.Empty, new DxfHyperLink().DisplayString);
        }
    }
}
