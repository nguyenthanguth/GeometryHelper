using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The follow-ups of the audit of 2026-12-13 left by ghm5: a heavy polyline's elevation as AutoCAD 2021 takes it, handles
    /// written with leading zeros met in the places that still compared them as text, the second entity of a DIMASSOC
    /// intersection reached through nested blocks, and what <c>Audit(true)</c> says it fixed.
    /// </summary>
    public class DxfAuditGhm6Tests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        // ----- 1. The elevation of a heavy polyline -------------------------------------------------------------------

        // The header of a POLYLINE with the point (10, 20) and the group 30 given or not, and two vertices at a height of 25.
        private static string HeavyPolyline(string header30) =>
            "0\nSECTION\n2\nENTITIES\n"
            + "0\nPOLYLINE\n8\n0\n66\n1\n10\n0.0\n20\n0.0\n"
            + header30
            + "70\n0\n"
            + "0\nVERTEX\n8\n0\n10\n0.0\n20\n0.0\n30\n25.0\n"
            + "0\nVERTEX\n8\n0\n10\n100.0\n20\n0.0\n30\n25.0\n"
            + "0\nSEQEND\n8\n0\n"
            + "0\nENDSEC\n0\nEOF\n";

        [Fact]
        public void AHeavyPolylineWhoseHeaderHasNoGroup30_IsAtElevationNought_WhateverItsVerticesSay()
        {
            DxfDatabase db = DxfDatabase.Parse(HeavyPolyline(string.Empty));
            DxfPolyline2d polyline = Assert.Single(db.ModelSpace.OfType<DxfPolyline2d>());

            Assert.Equal(0.0, polyline.Elevation, 6);
            Assert.All(polyline.OfType<DxfVertex2d>(), v => Assert.Equal(0.0, v.Position.Z, 6));
            GeoAabb3 extents = polyline.GeometricExtents;
            Assert.Equal(0.0, extents.Min.Z, 6);
            Assert.Equal(0.0, extents.Max.Z, 6);
        }

        [Fact]
        public void AHeavyPolylineWhoseHeaderHasGroup30_IsAtThatElevation_WhateverItsVerticesSay()
        {
            DxfDatabase db = DxfDatabase.Parse(HeavyPolyline("30\n7.0\n"));
            DxfPolyline2d polyline = Assert.Single(db.ModelSpace.OfType<DxfPolyline2d>());

            Assert.Equal(7.0, polyline.Elevation, 6);
            Assert.Equal(7.0, polyline.GeometricExtents.Min.Z, 6);
            Assert.Equal(7.0, polyline.GeometricExtents.Max.Z, 6);
        }

        [Fact]
        public void AHeavyPolylineWhoseHeaderHasNoGroup30_IsMovedAlongXAtElevationNought_AndSavedSo()
        {
            DxfDatabase db = DxfDatabase.Parse(HeavyPolyline(string.Empty));
            DxfPolyline2d polyline = Assert.Single(db.ModelSpace.OfType<DxfPolyline2d>());

            polyline.TransformBy(GeoTransform3.Translation(new GeoVector3(10, 0, 0)));

            Assert.Equal(0.0, polyline.Elevation, 6);
            DxfPolyline2d again = Assert.Single(DxfDatabase.Parse(db.ToText()).ModelSpace.OfType<DxfPolyline2d>());
            Assert.Equal(0.0, again.Elevation, 6);
            GeoAabb3 extents = again.GeometricExtents;
            Assert.Equal(0.0, extents.Min.Z, 6);
            Assert.Equal(10.0, extents.Min.X, 6);
            Assert.Equal(110.0, extents.Max.X, 6);
        }

        [Fact]
        public void AHeavyPolylineWhoseHeaderHasNoGroup30_GivenAnElevation_KeepsIt_AndGivenNoughtAgainIsFlat()
        {
            DxfDatabase db = DxfDatabase.Parse(HeavyPolyline(string.Empty));
            DxfPolyline2d polyline = Assert.Single(db.ModelSpace.OfType<DxfPolyline2d>());

            polyline.Elevation = 12.0;

            Assert.Equal(12.0, polyline.Elevation, 6);
            DxfPolyline2d raised = Assert.Single(DxfDatabase.Parse(db.ToText()).ModelSpace.OfType<DxfPolyline2d>());
            Assert.Equal(12.0, raised.Elevation, 6);
            Assert.Equal(12.0, raised.GeometricExtents.Min.Z, 6);

            polyline.Elevation = 0.0;

            Assert.Equal(0.0, polyline.Elevation, 6);
            DxfPolyline2d flat = Assert.Single(DxfDatabase.Parse(db.ToText()).ModelSpace.OfType<DxfPolyline2d>());
            Assert.Equal(0.0, flat.Elevation, 6);
        }

        [Fact]
        public void TheReader_PutsAHeavyPolylineWhoseHeaderHasNoGroup30_AtHeightNought()
        {
            string text = HeavyPolyline(string.Empty);
            DxfDocument document = DxfReader.Parse(text, new DxfReadOptions { Tolerance = Tol });

            var chain = Assert.IsType<GeoPolyline3>(Assert.Single(document.Shapes).Shape);

            Assert.All(chain.Vertices, v => Assert.Equal(0.0, v.Z, 6));

            DxfDocument given = DxfReader.Parse(HeavyPolyline("30\n7.0\n"), new DxfReadOptions { Tolerance = Tol });
            Assert.All(Assert.IsType<GeoPolyline3>(Assert.Single(given.Shapes).Shape).Vertices, v =>
                Assert.Equal(7.0, v.Z, 6)
            );
        }

        [Theory]
        [InlineData("", 0.0)]
        [InlineData("30\n7.0\n", 7.0)]
        public void AHeavyPolyline_KeepsItsElevationThroughDwg(string header30, double elevation)
        {
            DxfDatabase db = DxfDatabase.Parse(HeavyPolyline(header30));

            byte[] dwg = DwgWriter.ToDwg(db.ToText(), "AC1032", out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);
            byte[] dxf = DwgReader.ToDxf(dwg);
            DxfDatabase again = DxfDatabase.Open(dxf, dxf.Length);

            DxfPolyline2d polyline = Assert.Single(again.ModelSpace.OfType<DxfPolyline2d>());
            Assert.Equal(elevation, polyline.Elevation, 6);
            Assert.Equal(elevation, polyline.GeometricExtents.Min.Z, 6);
        }

        // ----- 2. Handles written with leading zeros -------------------------------------------------------------------

        [Fact]
        public void ADrawOrderThatNamesAnEntityWithLeadingZeros_OrdersIt()
        {
            var db = new DxfDatabase("AC1032");
            var lines = Enumerable
                .Range(0, 3)
                .Select(i => new DxfLine(new GeoPoint3(0, i, 0), new GeoPoint3(10, i, 0)))
                .ToArray();

            foreach (DxfLine line in lines)
            {
                db.ModelSpace.AppendEntity(line);
            }

            string a = lines[0].Handle,
                b = lines[1].Handle,
                c = lines[2].Handle;
            db.ModelSpace.CreateDrawOrderTable().MoveToBottom(new[] { lines[2] });
            string text = db.ToText().Replace("\r\n", "\n");
            string padded = text.Replace("331\n" + c + "\n  5\n", "331\n000" + c + "\n  5\n");
            Assert.NotEqual(text, padded);

            DxfDatabase again = DxfDatabase.Parse(padded);

            Assert.Equal(
                new[] { c, a, b },
                again.ModelSpace.DrawOrderTable.GetFullDrawOrder().Select(e => e.Handle).ToArray()
            );
        }

        [Fact]
        public void ADrawOrderOfEntitiesWhoseOwnHandlesHaveLeadingZeros_IsReorderedAsTheirHandlesSay()
        {
            var db = new DxfDatabase("AC1032");
            var lines = Enumerable
                .Range(0, 3)
                .Select(i => new DxfLine(new GeoPoint3(0, i, 0), new GeoPoint3(10, i, 0)))
                .ToArray();

            foreach (DxfLine line in lines)
            {
                db.ModelSpace.AppendEntity(line);
            }

            string a = lines[0].Handle,
                b = lines[1].Handle,
                c = lines[2].Handle;
            db.ModelSpace.CreateDrawOrderTable().MoveToBottom(new[] { lines[2] });
            string text = db.ToText().Replace("\r\n", "\n");

            // The records of the lines write their own handles with leading zeros; the table names them as it did.
            string padded = text.Replace("  5\n" + a + "\n330\n", "  5\n00" + a + "\n330\n")
                .Replace("  5\n" + b + "\n330\n", "  5\n00" + b + "\n330\n")
                .Replace("  5\n" + c + "\n330\n", "  5\n00" + c + "\n330\n");
            Assert.NotEqual(text, padded);
            DxfDatabase again = DxfDatabase.Parse(padded);
            DxfDrawOrderTable table = again.ModelSpace.DrawOrderTable;
            DxfEntity[] entities = again.ModelSpace.ToArray();

            Assert.Equal(new[] { entities[2], entities[0], entities[1] }, table.GetFullDrawOrder().ToArray());

            table.MoveToTop(new[] { entities[2] });

            Assert.Equal(new[] { entities[0], entities[1], entities[2] }, table.GetFullDrawOrder().ToArray());
        }

        [Fact]
        public void ADimStyleThatNamesItsArrowBlockWithLeadingZeros_FindsTheBlock()
        {
            var db = new DxfDatabase("AC1032");
            var arrow = new DxfBlockTableRecord { Name = "ARROW" };
            db.BlockTable.Add(arrow);
            DxfDimStyleTableRecord style = db.DimStyleTable["Standard"];
            style.Dimblk = arrow;
            string text = db.ToText().Replace("\r\n", "\n");
            string record = Records(text)
                .Single(r =>
                    r.StartsWith("  0\nDIMSTYLE\n", StringComparison.Ordinal) && r.Contains("\n  2\nStandard\n")
                );
            string reference = "\n342\n" + arrow.Handle + "\n";
            Assert.Contains(reference, record, StringComparison.Ordinal);
            string padded = text.Replace(record, record.Replace(reference, "\n342\n000" + arrow.Handle + "\n"));

            DxfDatabase again = DxfDatabase.Parse(padded);

            DxfBlockTableRecord block = again.DimStyleTable["Standard"].Dimblk;
            Assert.NotNull(block);
            Assert.Equal("ARROW", block.Name);
        }

        [Fact]
        public void ADimStyleThatNamesItsLinetypeWithLeadingZeros_FindsTheLinetype()
        {
            var db = new DxfDatabase("AC1032");
            DxfLinetypeTableRecord dashed = db.LinetypeTable.Cast<DxfLinetypeTableRecord>().First(l => l.Name != null);
            DxfDimStyleTableRecord style = db.DimStyleTable["Standard"];
            style.Dimltex1 = dashed;
            string text = db.ToText().Replace("\r\n", "\n");
            string record = Records(text)
                .Single(r =>
                    r.StartsWith("  0\nDIMSTYLE\n", StringComparison.Ordinal) && r.Contains("\n  2\nStandard\n")
                );
            string reference = "\n346\n" + dashed.Handle + "\n";
            Assert.Contains(reference, record, StringComparison.Ordinal);
            string padded = text.Replace(record, record.Replace(reference, "\n346\n000" + dashed.Handle + "\n"));

            DxfDatabase again = DxfDatabase.Parse(padded);

            DxfLinetypeTableRecord found = again.DimStyleTable["Standard"].Dimltex1;
            Assert.NotNull(found);
            Assert.Equal(dashed.Name, found.Name);
        }

        [Fact]
        public void ADictionaryTakenOut_ErasesTheEntriesWhoseOwnerIsWrittenWithLeadingZeros()
        {
            var db = new DxfDatabase("AC1032");
            var sub = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("GH6_TEST", sub);
            var group = new DxfGroup("pair", true);
            sub.SetAt("PAIR", group);
            string text = db.ToText().Replace("\r\n", "\n");
            string record = Records(text).Single(r => HandleOf(r) == group.Handle);
            string owner = "\n330\n" + sub.Handle + "\n";
            Assert.Contains(owner, record, StringComparison.Ordinal);
            string padded = text.Replace(record, record.Replace(owner, "\n330\n000" + sub.Handle + "\n"));
            DxfDatabase again = DxfDatabase.Parse(padded);
            Assert.True(again.TryGetObject(group.Handle, out _));

            again.NamedObjectsDictionary.Remove("GH6_TEST");

            Assert.False(again.TryGetObject(group.Handle, out _));
            Assert.False(again.TryGetObject(sub.Handle, out _));
        }

        private static DxfBlockTableRecord PanelWithPaddedOwners(out DxfDatabase again)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "PANEL", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);

            foreach (
                DxfLine line in new[]
                {
                    new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0)),
                    new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)),
                    new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(100, 50, 0)),
                }
            )
            {
                block.AppendEntity(line);
            }

            string text = db.ToText().Replace("\r\n", "\n");
            string owner = "\n330\n" + block.Handle + "\n";
            string padded = text.Replace(owner, "\n330\n000" + block.Handle + "\n");
            Assert.NotEqual(text, padded);
            again = DxfDatabase.Parse(padded);
            return again.BlockTable["PANEL"];
        }

        [Fact]
        public void AStretchActionOverEntitiesWhoseOwnerIsWrittenWithLeadingZeros_TakesThemAsOfTheBlock()
        {
            DxfBlockTableRecord block = PanelWithPaddedOwners(out _);
            Assert.Equal(3, block.OfType<DxfLine>().Count());
            Assert.All(block.OfType<DxfLine>(), l => Assert.StartsWith("000", l.OwnerHandle, StringComparison.Ordinal));
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "Overall width",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                DxfBlockParameterValueSet.Increments(50, 300, 10)
            );

            block.AddStretchAction(
                width,
                new GeoPoint2(90, -10),
                new GeoPoint2(110, 60),
                block.OfType<DxfLine>().ToArray()
            );

            Assert.Equal(1, DxfBlockAuthoring.Elements(block).Count(e => e.Kind == DxfBlockElementKind.Stretch));
        }

        [Fact]
        public void AVisibilityStateOverEntitiesWhoseOwnerIsWrittenWithLeadingZeros_TakesThemAsOfTheBlock()
        {
            DxfBlockTableRecord block = PanelWithPaddedOwners(out _);
            DxfLine[] lines = block.OfType<DxfLine>().ToArray();

            block.AddVisibilityParameter(
                "Visibility",
                "Which sides",
                new GeoPoint3(0, -20, 0),
                new[] { new DxfBlockVisibilityState("Two", lines.Take(2)), new DxfBlockVisibilityState("Three", lines) }
            );

            Assert.Equal(1, DxfBlockAuthoring.Elements(block).Count(e => e.Kind == DxfBlockElementKind.Visibility));
        }

        [Fact]
        public void TheLastActiveViewportErased_WhenTheLayoutWritesItsHandleWithLeadingZeros_IsForgottenAsWhenWithout()
        {
            string text = DxfObjectsEzdxfDrawings.R2018.Replace("330\n3B\n331\n3F\n", "330\n3B\n331\n0040\n");
            DxfDatabase db = DxfDatabase.Parse(text);

            ByHandle<DxfViewport>(db, "40").Erase();

            string layout = Records(db.ToText()).Single(r => HandleOf(r) == "3E");
            Assert.Contains("\n330\n3B\n331\n3F\n", layout, StringComparison.Ordinal);
        }

        [Fact]
        public void ADimensionTiedAgainToTheSameObjectsAsItsDimAssocWritesThemWithLeadingZeros_KeepsTheReactorsInPlace()
        {
            var db = new DxfDatabase("AC1027");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            db.ModelSpace.AppendEntity(line);
            DxfRotatedDimension first = Dimension(db);
            DxfRotatedDimension second = Dimension(db);
            first.SetDimAssoc(new[] { StartOf(line) });
            second.SetDimAssoc(new[] { StartOf(line) });
            string text = db.ToText().Replace("\r\n", "\n");
            string reference = "\n331\n" + line.Handle + "\n";
            Assert.Contains(reference, text, StringComparison.Ordinal);
            DxfDatabase again = DxfDatabase.Parse(text.Replace(reference, "\n331\n000" + line.Handle + "\n"));
            var dimension = (DxfRotatedDimension)again.GetObject(first.Handle);
            DxfLine same = again.ModelSpace.OfType<DxfLine>().Single();
            string[] before = same.GetPersistentReactorIds().ToArray();
            Assert.Equal(2, before.Length);

            dimension.SetDimAssoc(new[] { StartOf(same) });

            Assert.Equal(before, same.GetPersistentReactorIds().ToArray());
        }

        private static DxfRotatedDimension Dimension(DxfDatabase db)
        {
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(50, 10, 0),
                string.Empty,
                null
            );
            var block = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(block);
            dimension.DimBlock = block;
            db.ModelSpace.AppendEntity(dimension);
            return dimension;
        }

        private static DxfOsnapPointRef StartOf(DxfLine line) =>
            new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, line.Handle, 0, 0.0, line.StartPoint, null);

        // ----- 3. The second entity of an intersection, reached through nested blocks ----------------------------------

        private static List<DxfTypedValue> Intersection(string[] first, string[] second)
        {
            var groups = new List<DxfTypedValue>
            {
                new DxfTypedValue(1, "AcDbOsnapPointRef"),
                new DxfTypedValue(72, "6"),
            };
            groups.AddRange(first.Select(h => new DxfTypedValue(331, h)));
            groups.Add(new DxfTypedValue(73, "2"));
            groups.Add(new DxfTypedValue(91, "0"));
            groups.Add(new DxfTypedValue(40, "0"));
            groups.Add(new DxfTypedValue(10, "1"));
            groups.Add(new DxfTypedValue(20, "2"));
            groups.Add(new DxfTypedValue(30, "3"));
            groups.AddRange(second.Select(h => new DxfTypedValue(332, h)));
            groups.Add(new DxfTypedValue(74, "2"));
            groups.Add(new DxfTypedValue(92, "0"));
            groups.Add(new DxfTypedValue(75, "0"));
            return groups;
        }

        [Fact]
        public void AnIntersectionWhoseSecondEntityIsInNestedBlocks_KeepsEveryHandleOfItsPathWhenWrittenAgain()
        {
            List<DxfTypedValue> groups = Intersection(new[] { "10", "20" }, new[] { "40", "50", "60" });

            DxfOsnapPointRef reference = Assert.Single(DxfOsnapPointRef.Read(groups, 0, 1, false));
            var written = new List<KeyValuePair<int, string>>();
            reference.Write(written);

            Assert.Equal("20", reference.ObjectHandle);
            Assert.Equal("60", reference.IntersectionObjectHandle);
            Assert.Equal(new[] { "10", "20" }, written.Where(g => g.Key == 331).Select(g => g.Value));
            Assert.Equal(new[] { "40", "50", "60" }, written.Where(g => g.Key == 332).Select(g => g.Value));
        }

        [Fact]
        public void AnIntersectionThroughAViewportAndNestedBlocks_KeepsTheViewportFirstAndThePathAfterIt()
        {
            List<DxfTypedValue> groups = Intersection(new[] { "VP", "20" }, new[] { "VP", "50", "60" });

            DxfOsnapPointRef reference = Assert.Single(DxfOsnapPointRef.Read(groups, 0, 1, true));
            var written = new List<KeyValuePair<int, string>>();
            reference.Write(written);

            Assert.Equal("VP", reference.ViewportHandle);
            Assert.Equal("60", reference.IntersectionObjectHandle);
            Assert.Equal(new[] { "VP", "20" }, written.Where(g => g.Key == 331).Select(g => g.Value));
            Assert.Equal(new[] { "VP", "50", "60" }, written.Where(g => g.Key == 332).Select(g => g.Value));
        }

        [Fact]
        public void AnIntersectionInTheSpaceItself_StillWritesOneHandleAfterTheViewportOrAlone()
        {
            List<DxfTypedValue> groups = Intersection(new[] { "10" }, new[] { "40" });

            DxfOsnapPointRef reference = Assert.Single(DxfOsnapPointRef.Read(groups, 0, 1, false));
            var written = new List<KeyValuePair<int, string>>();
            reference.Write(written);

            Assert.Equal(new[] { "40" }, written.Where(g => g.Key == 332).Select(g => g.Value));
        }

        [Fact]
        public void AnIntersectionWithNestedBlocksInTransSpaceButNoViewport_KeepsTheFirstHandleOfItsPath()
        {
            List<DxfTypedValue> groups = Intersection(new[] { "20" }, new[] { "50", "60" });

            DxfOsnapPointRef reference = Assert.Single(DxfOsnapPointRef.Read(groups, 0, 1, true));
            var written = new List<KeyValuePair<int, string>>();
            reference.Write(written);

            Assert.Null(reference.ViewportHandle);
            Assert.Equal("60", reference.IntersectionObjectHandle);
            Assert.Equal(new[] { "50", "60" }, written.Where(g => g.Key == 332).Select(g => g.Value));
        }

        // ----- 4. More handles written with leading zeros ---------------------------------------------------------------

        [Fact]
        public void AFieldWhoseOwnerIsWrittenWithLeadingZeros_IsErasedWithItsOwner()
        {
            DxfDatabase made = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            DxfField top = ByHandle<DxfMText>(made, "73").SetField(new DxfField("x %<\\AcExpr (1)>% y", true));
            DxfField child = top.GetChildren()[0];
            string text = made.ToText().Replace("\r\n", "\n");
            string record = Records(text).Single(r => HandleOf(r) == child.Handle);
            string owner = "\n330\n" + top.Handle + "\n";
            Assert.Contains(owner, record, StringComparison.Ordinal);
            DxfDatabase again = DxfDatabase.Parse(
                text.Replace(record, record.Replace(owner, "\n330\n000" + top.Handle + "\n"))
            );
            Assert.True(again.TryGetObject(child.Handle, out _));

            ByHandle<DxfMText>(again, "73").RemoveField();

            Assert.False(again.TryGetObject(child.Handle, out _));
        }

        [Fact]
        public void AnImageWhoseDefinitionIsNamedWithLeadingZeros_IsErasedWithTheDefinition()
        {
            var db = new DxfDatabase("AC1032");
            var definition = new DxfRasterImageDef(@"C:\pictures\px43.png", new GeoVector2(4, 3));
            DxfRasterImageDef.CreateImageDictionary(db).SetAt("px43", definition);
            var image = new DxfRasterImage(definition);
            db.ModelSpace.AppendEntity(image);
            string text = db.ToText().Replace("\r\n", "\n");
            string record = Records(text).Single(r => HandleOf(r) == image.Handle);
            string reference = "\n340\n" + definition.Handle + "\n";
            Assert.Contains(reference, record, StringComparison.Ordinal);
            DxfDatabase again = DxfDatabase.Parse(
                text.Replace(record, record.Replace(reference, "\n340\n000" + definition.Handle + "\n"))
            );
            Assert.Single(again.ModelSpace.OfType<DxfRasterImage>());

            ((DxfRasterImageDef)DxfRasterImageDef.GetImageDictionary(again).GetAt("px43")).Erase();

            Assert.Empty(again.ModelSpace.OfType<DxfRasterImage>());
        }

        [Fact]
        public void AnAnnotativeTextWhoseContextNamesItsScaleWithLeadingZeros_IsShownAtThatScale()
        {
            string scaleList = "  0\nDICTIONARY\n  5\n14\n330\nA\n100\nAcDbDictionary\n281\n1\n";
            string text = DxfFileEzdxfDrawings.R2018;
            Assert.Contains(scaleList, text, StringComparison.Ordinal);
            string scale =
                "  0\nSCALE\n  5\nF1\n102\n{ACAD_REACTORS\n330\n14\n102\n}\n330\n14\n100\nAcDbScale\n 70\n0\n300\n1:50\n140\n1\n141\n50\n290\n0\n";
            int end = text.LastIndexOf("  0\nENDSEC\n", StringComparison.Ordinal);
            text = (text.Substring(0, end) + scale + text.Substring(end)).Replace(
                scaleList,
                scaleList + "  3\nA1\n350\nF1\n"
            );
            DxfDatabase db = DxfDatabase.Parse(text);
            db.Cannoscale = "1:50";
            var shown = new DxfDBText
            {
                Position = new GeoPoint3(10, 10, 0),
                TextString = "ABC",
                Height = 2.5,
            };
            db.ModelSpace.AppendEntity(shown);
            shown.Annotative = DxfAnnotativeStates.True;
            string saved = db.ToText().Replace("\r\n", "\n");
            string padded = saved.Replace("\n340\nF1\n", "\n340\n00F1\n");
            Assert.NotEqual(saved, padded);

            DxfDatabase again = DxfDatabase.Parse(padded);

            DxfAnnotationScale at = (DxfAnnotationScale)
                again.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES").GetContext("1:50");
            Assert.True(ByHandle<DxfDBText>(again, shown.Handle).HasContext(at));
        }

        // ----- 5. What Audit(true) says it fixed ----------------------------------------------------------------------

        private const string NoTables =
            "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1015\n9\n$HANDSEED\n5\n100\n0\nENDSEC\n"
            + "0\nSECTION\n2\nENTITIES\n"
            + "0\nLINE\n5\n50\n330\n1F\n100\nAcDbEntity\n8\n0\n100\nAcDbLine\n10\n0.0\n20\n0.0\n11\n10.0\n21\n0.0\n"
            + "0\nENDSEC\n0\nEOF\n";

        [Fact]
        public void AHandleGivenToARecordOfASectionTheFileAsReadLacks_IsNotReportedAsFixed()
        {
            DxfDatabase db = DxfDatabase.Parse(NoTables);
            string saved =
                "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1015\n9\n$HANDSEED\n5\n100\n0\nENDSEC\n"
                + "0\nSECTION\n2\nTABLES\n"
                + "0\nTABLE\n2\nVPORT\n5\n20\n100\nAcDbSymbolTable\n70\n2\n"
                + "0\nVPORT\n5\n21\n330\n20\n100\nAcDbSymbolTableRecord\n100\nAcDbViewportTableRecord\n2\n*Active\n70\n0\n"
                + "0\nVPORT\n5\n21\n330\n20\n100\nAcDbSymbolTableRecord\n100\nAcDbViewportTableRecord\n2\n*Other\n70\n0\n"
                + "0\nENDTAB\n0\nENDSEC\n"
                + "0\nSECTION\n2\nENTITIES\n"
                + "0\nLINE\n5\n50\n330\n1F\n100\nAcDbEntity\n8\n0\n100\nAcDbLine\n10\n0.0\n20\n0.0\n11\n10.0\n21\n0.0\n"
                + "0\nENDSEC\n0\nEOF\n";
            byte[] bytes = Encoding.UTF8.GetBytes(saved);
            var repairs = new List<DxfRepair>();
            DxfRecovery recovery = DxfRecovery.RunAudit(bytes, bytes.Length, true, repairs);
            Assert.True(Assert.Single(repairs, r => r.Kind == DxfRepairKind.DuplicateHandle).IsFixed);
            DxfRecovery.RecordEdit edit = Assert.Single(recovery.RecordEdits);
            Assert.Equal("TABLES", edit.SectionName);

            List<DxfRecovery.RecordEdit> skipped = db.File.ApplyAuditRepairs(
                recovery.RecordEdits,
                recovery.NewHandseed,
                recovery.MaxHandle
            );
            recovery.NotFixed(skipped);

            Assert.Same(edit, Assert.Single(skipped));
            DxfRepair duplicate = Assert.Single(repairs, r => r.Kind == DxfRepairKind.DuplicateHandle);
            Assert.False(duplicate.IsFixed);
            Assert.Equal(DxfRepairAction.Reported, duplicate.Action);
            Assert.Null(duplicate.TargetHandle);
            Assert.Contains("is that of a record before it", duplicate.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("was given", duplicate.Message, StringComparison.Ordinal);
            Assert.Equal(new DxfRepairReport(repairs).FixedCount, repairs.Count(r => r.IsFixed));
        }

        [Fact]
        public void AHandleGivenToARecordTheFileAsReadHolds_IsReportedAsFixed()
        {
            string dxf =
                "0\nSECTION\n2\nENTITIES\n"
                + "0\nLINE\n5\n100\n8\n0\n10\n0.0\n20\n0.0\n11\n10.0\n21\n0.0\n"
                + "0\nLINE\n5\n100\n8\n0\n10\n0.0\n20\n5.0\n11\n10.0\n21\n5.0\n"
                + "0\nENDSEC\n0\nEOF\n";
            DxfDatabase db = DxfDatabase.Parse(dxf);

            DxfRepairReport report = db.Audit(true);

            DxfRepair duplicate = Assert.Single(report.Repairs, r => r.Kind == DxfRepairKind.DuplicateHandle);
            Assert.True(duplicate.IsFixed);
            Assert.Contains("it was given the handle", duplicate.Message, StringComparison.Ordinal);
            Assert.NotNull(duplicate.TargetHandle);
        }
    }
}
