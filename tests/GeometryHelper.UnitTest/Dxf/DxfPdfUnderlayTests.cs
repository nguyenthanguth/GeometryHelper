using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// PDFDEFINITIONs and PDFUNDERLAYs made in code as AutoCAD 2021's API makes them, and read back from DXF and from DWG: the
    /// dictionary ACAD_PDFDEFINITIONS (legacy ACAD_PDFUNDERLAYS moved into it on read), the groups of the record in AutoCAD's order and
    /// their defaults, the clip boundary kept as AutoCAD keeps it, the classes listed, and the definitions erased with the
    /// underlays that show them.
    /// </summary>
    public class DxfPdfUnderlayTests
    {
        private const string Pdf = @"D:\plans\sample.pdf";

        private static DxfPdfDefinition Definition(DxfDatabase db, string page = "1")
        {
            DxfDBDictionary underlays = DxfPdfDefinition.CreatePdfDictionary(db);
            var definition = new DxfPdfDefinition(Pdf, page);
            underlays.SetAt(DxfPdfDefinition.SuggestName(underlays, Pdf, page), definition);
            return definition;
        }

        private static byte[] Written(DxfDatabase database)
        {
            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(database, stream);
                return stream.ToArray();
            }
        }

        private static void Near(GeoPoint3 expected, GeoPoint3 actual) =>
            Assert.True(expected.DistanceTo(actual) <= 1E-9, expected + " was " + actual);

        [Fact]
        public void ADefinitionMadeInCode_IsAddedUnderTheNameOfItsFileAndPage_InTheDictionaryMadeForIt()
        {
            var db = new DxfDatabase("AC1032");
            Assert.Null(DxfPdfDefinition.GetPdfDictionary(db));

            DxfDBDictionary underlays = DxfPdfDefinition.CreatePdfDictionary(db);
            Assert.Same(underlays, DxfPdfDefinition.CreatePdfDictionary(db));
            Assert.Equal("sample - Page_1", DxfPdfDefinition.SuggestName(underlays, Pdf, "1"));
            Assert.Equal("sheets - Page_12", DxfPdfDefinition.SuggestName(underlays, @"plans/sheets.PDF", "12"));

            DxfPdfDefinition definition = Definition(db);
            Assert.Equal("sample - Page_1_1", DxfPdfDefinition.SuggestName(underlays, Pdf, "1"));
            Assert.Equal("SAMPLE - Page_1_1", DxfPdfDefinition.SuggestName(underlays, "SAMPLE.pdf", "1"));
            Assert.Equal(Pdf, definition.SourceFileName);
            Assert.Equal("1", definition.ItemName);

            string text = db.ToText();
            Assert.Contains("ACAD_PDFDEFINITIONS", text);
            Assert.DoesNotContain("ACAD_PDFUNDERLAYS", text);
            Assert.Contains("AcDbUnderlayDefinition", text);
            Assert.Contains("\n  1\nPDFDEFINITION\n", text);
            Assert.Contains("\n  2\nAcDbPdfDefinition\n", text);

            DxfDatabase reopened = DxfDatabase.Parse(text);
            var read = (DxfPdfDefinition)DxfPdfDefinition.GetPdfDictionary(reopened).GetAt("sample - Page_1");
            Assert.Equal(Pdf, read.SourceFileName);
            Assert.Equal("1", read.ItemName);
        }

        [Fact]
        public void ADefinitionIsRefused_ByADrawingOlderThanR2010_AndAnEntryOfTheSameName()
        {
            var old = new DxfDatabase("AC1018");
            Assert.Throws<InvalidOperationException>(() => DxfPdfDefinition.CreatePdfDictionary(old));

            var db = new DxfDatabase("AC1032");
            DxfDBDictionary underlays = DxfPdfDefinition.CreatePdfDictionary(db);
            underlays.SetAt("sample - Page_1", new DxfPdfDefinition(Pdf, "1"));
            Assert.Throws<ArgumentException>(() => underlays.SetAt("sample - Page_1", new DxfPdfDefinition(Pdf, "1")));
        }

        [Fact]
        public void AnUnderlayMadeInCode_IsAsAutoCad2021MakesANewOne_AndListsItsClassesWhenAppended()
        {
            var db = new DxfDatabase("AC1032");
            DxfPdfDefinition definition = Definition(db);
            var underlay = new DxfPdfUnderlay(definition);

            Near(new GeoPoint3(0, 0, 0), underlay.Position);
            Assert.Equal(new GeoVector3(1, 1, 1), underlay.ScaleFactors);
            Assert.Equal(0.0, underlay.Rotation);
            Assert.Equal(new GeoVector3(0, 0, 1), underlay.Normal);
            Assert.True(underlay.IsOn);
            Assert.True(underlay.IsClipped);
            Assert.False(underlay.HasClipBoundary);
            Assert.False(underlay.IsClipInverted);
            Assert.False(underlay.Monochrome);
            Assert.True(underlay.AdjustColorForBackground);
            Assert.Equal(100, underlay.Contrast);
            Assert.Equal(0, underlay.Fade);
            Assert.Same(definition, underlay.Definition);

            db.ModelSpace.AppendEntity(underlay);
            Assert.Same(definition, underlay.Definition);
            Assert.Equal("sample - Page_1", underlay.Name);
            Assert.Equal(Pdf, underlay.Path);
            Assert.Equal("1", underlay.NameOfSheet);
            Assert.Equal(1, definition.GetEntityCount());

            string text = db.ToText();
            Assert.Contains("\n  1\nPDFUNDERLAY\n  2\nAcDbPdfReference\n", text.Replace("\r", string.Empty));
            Assert.Contains("\n  1\nPDFDEFINITION\n", text);
            Assert.Contains("AcDbUnderlayReference", text);
        }

        [Fact]
        public void AnUnderlayIsPlacedScaledTurnedAndFaded_AsItsRecordSaysAndTheFileReadsItBack()
        {
            var db = new DxfDatabase("AC1032");
            DxfPdfDefinition definition = Definition(db);
            var underlay = new DxfPdfUnderlay(definition);
            db.ModelSpace.AppendEntity(underlay);
            underlay.Position = new GeoPoint3(10, 20, 0);
            underlay.ScaleFactors = new GeoVector3(2, 2, 2);
            underlay.Rotation = 0.5;
            underlay.Fade = 40;
            underlay.Contrast = 70;
            underlay.Monochrome = true;
            underlay.IsOn = false;

            // AutoCAD 2021's record of the same underlay: the turn in degrees, the flags 1 (clip) + 4 (mono) + 8 (adjust) = 13.
            string[] lines = db.ToText().Split('\n').Select(l => l.Trim()).ToArray();
            int at = Array.IndexOf(lines, "AcDbUnderlayReference");
            Assert.True(at > 0);
            string own = string.Join(" ", lines.Skip(at).Take(30));
            Assert.Contains("10 10 20 20 30 0 41 2 42 2 43 2 50 28.64788975654", own);
            Assert.Contains("280 13 281 70 282 40", own);

            DxfDatabase reopened = DxfDatabase.Parse(db.ToText());
            var read = reopened.ModelSpace.OfType<DxfPdfUnderlay>().Single();
            Near(new GeoPoint3(10, 20, 0), read.Position);
            Assert.Equal(new GeoVector3(2, 2, 2), read.ScaleFactors);
            Assert.Equal(0.5, read.Rotation, 12);
            Assert.False(read.IsOn);
            Assert.True(read.Monochrome);
            Assert.Equal(40, read.Fade);
            Assert.Equal(70, read.Contrast);
            Assert.Equal("sample - Page_1", read.Name);

            Assert.Throws<ArgumentOutOfRangeException>(() => underlay.Fade = 101);
            Assert.Throws<ArgumentOutOfRangeException>(() => underlay.Contrast = -1);
            Assert.Throws<ArgumentOutOfRangeException>(() => underlay.ScaleFactors = new GeoVector3(0, 1, 1));
            Assert.Throws<ArgumentException>(() => underlay.Normal = new GeoVector3(0, 0, 0));
        }

        [Fact]
        public void TheTransformOfAnUnderlay_TakesThePagesInchesToTheWorld()
        {
            var db = new DxfDatabase("AC1032");
            var underlay = new DxfPdfUnderlay(Definition(db));
            db.ModelSpace.AppendEntity(underlay);
            underlay.Position = new GeoPoint3(10, 20, 0);
            underlay.ScaleFactors = new GeoVector3(2, 2, 2);
            Near(new GeoPoint3(12, 20, 0), underlay.Transform.Transform(new GeoPoint3(1, 0, 0)));
            Near(new GeoPoint3(10, 24, 0), underlay.Transform.Transform(new GeoPoint3(0, 2, 0)));

            underlay.Rotation = Math.PI / 2;
            Near(new GeoPoint3(10, 22, 0), underlay.Transform.Transform(new GeoPoint3(1, 0, 0)));
            Near(new GeoPoint3(6, 20, 0), underlay.Transform.Transform(new GeoPoint3(0, 2, 0)));

            // Laid in the plane xz, normal -y: the page's x runs along world x and its y up world z.
            underlay.Rotation = 0;
            underlay.Normal = new GeoVector3(0, -1, 0);
            Near(new GeoPoint3(12, 20, 0), underlay.Transform.Transform(new GeoPoint3(1, 0, 0)));
            Near(new GeoPoint3(10, 20, 4), underlay.Transform.Transform(new GeoPoint3(0, 2, 0)));
        }

        [Fact]
        public void TheClipBoundary_IsKeptAsAutoCadKeepsIt_ARectangleByItsUpperLeftAndLowerRight()
        {
            var db = new DxfDatabase("AC1032");
            var underlay = new DxfPdfUnderlay(Definition(db));
            db.ModelSpace.AppendEntity(underlay);
            underlay.Position = new GeoPoint3(10, 20, 0);
            underlay.ScaleFactors = new GeoVector3(2, 2, 2);

            underlay.SetClipBoundary(new[] { new GeoPoint2(1, 1), new GeoPoint2(2, 2) });
            Assert.True(underlay.HasClipBoundary);
            Assert.Equal(new[] { new GeoPoint2(1, 2), new GeoPoint2(2, 1) }, underlay.GetClipBoundary());
            Assert.Equal(4, underlay.GetClipFrame().Count);
            Near(new GeoPoint3(12, 22, 0), underlay.GetClipFrame()[0]);
            Near(new GeoPoint3(14, 24, 0), underlay.GetClipFrame()[2]);
            GeoAabb3 box = underlay.GeometricExtents;
            Near(new GeoPoint3(12, 22, 0), box.Min);
            Near(new GeoPoint3(14, 24, 0), box.Max);

            underlay.SetClipBoundary(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(30, 0), new GeoPoint2(30, 20), new GeoPoint2(10, 25) }
            );
            underlay.IsClipInverted = true;
            Assert.Equal(4, underlay.GetClipBoundary().Count);
            Assert.True(underlay.IsClipInverted);

            DxfDatabase reopened = DxfDatabase.Parse(db.ToText());
            var read = reopened.ModelSpace.OfType<DxfPdfUnderlay>().Single();
            Assert.Equal(4, read.GetClipBoundary().Count);
            Assert.Equal(new GeoPoint2(10, 25), read.GetClipBoundary()[3]);
            Assert.True(read.IsClipInverted);

            underlay.ClearClipBoundary();
            Assert.False(underlay.HasClipBoundary);
            Assert.False(underlay.IsClipInverted);
            Assert.Throws<ArgumentException>(() => underlay.SetClipBoundary(new[] { new GeoPoint2(1, 1) }));
        }

        [Fact]
        public void MovingAnUnderlay_MovesItsCorner_AndAScaleAndTurnAreTakenAsAutoCadTakesThem()
        {
            var db = new DxfDatabase("AC1032");
            var underlay = new DxfPdfUnderlay(Definition(db));
            db.ModelSpace.AppendEntity(underlay);
            underlay.Position = new GeoPoint3(10, 20, 0);

            underlay.TransformBy(GeoTransform3.Translation(new GeoVector3(5, 5, 0)));
            Near(new GeoPoint3(15, 25, 0), underlay.Position);

            underlay.TransformBy(GeoTransform3.Scaling(2.0));
            Near(new GeoPoint3(30, 50, 0), underlay.Position);
            Assert.Equal(2.0, underlay.ScaleFactors.X, 12);

            underlay.TransformBy(GeoTransform3.RotationZ(Math.PI / 2));
            Assert.Equal(Math.PI / 2, underlay.Rotation, 9);
            Assert.Equal(2.0, underlay.ScaleFactors.Y, 12);

            Assert.Throws<ArgumentException>(() => underlay.TransformBy(GeoTransform3.Scaling(-1.0, 1.0, 1.0)));
        }

        [Fact]
        public void ErasingADefinition_ErasesItsUnderlaysAndItsEntry()
        {
            var db = new DxfDatabase("AC1032");
            DxfPdfDefinition definition = Definition(db);
            var first = new DxfPdfUnderlay(definition);
            var second = new DxfPdfUnderlay(definition);
            db.ModelSpace.AppendEntity(first);
            db.ModelSpace.AppendEntity(second);
            Assert.Equal(2, definition.GetEntityCount());

            definition.Erase();
            Assert.True(first.IsErased);
            Assert.True(second.IsErased);
            Assert.False(DxfPdfDefinition.GetPdfDictionary(db).Contains("sample - Page_1"));
            Assert.DoesNotContain(db.ModelSpace.OfType<DxfPdfUnderlay>(), u => !u.IsErased);
        }

        [Fact]
        public void AnUnderlay_IsWrittenAsDwgAndReadBack_WithItsDefinitionAndItsClipBoundary()
        {
            var db = new DxfDatabase("AC1032");
            DxfPdfDefinition definition = Definition(db);
            var one = new DxfPdfUnderlay(definition);
            db.ModelSpace.AppendEntity(one);
            one.Position = new GeoPoint3(10, 20, 0);
            one.ScaleFactors = new GeoVector3(2, 2, 2);
            one.Rotation = 0.5;
            one.SetClipBoundary(new[] { new GeoPoint2(0, 0), new GeoPoint2(30, 20) });
            var two = new DxfPdfUnderlay(definition);
            db.ModelSpace.AppendEntity(two);
            two.Position = new GeoPoint3(100, 0, 0);
            two.Fade = 40;
            two.Contrast = 70;
            two.Monochrome = true;
            two.IsOn = false;
            two.SetClipBoundary(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(30, 0), new GeoPoint2(30, 20), new GeoPoint2(10, 25) }
            );
            two.IsClipInverted = true;

            DxfDatabase back = DwgReader.Open(new MemoryStream(Written(db), false));
            DxfPdfUnderlay[] read = back.ModelSpace.OfType<DxfPdfUnderlay>().OrderBy(u => u.Position.X).ToArray();
            Assert.Equal(2, read.Length);
            Near(new GeoPoint3(10, 20, 0), read[0].Position);
            Assert.Equal(new GeoVector3(2, 2, 2), read[0].ScaleFactors);
            Assert.Equal(0.5, read[0].Rotation, 12);
            Assert.Equal(new GeoPoint2(0, 20), read[0].GetClipBoundary()[0]);
            Assert.Equal(new GeoPoint2(30, 0), read[0].GetClipBoundary()[1]);
            Assert.True(read[0].IsOn);
            Assert.True(read[0].IsClipped);

            Assert.False(read[1].IsOn);
            Assert.True(read[1].Monochrome);
            Assert.True(read[1].IsClipInverted);
            Assert.Equal(40, read[1].Fade);
            Assert.Equal(70, read[1].Contrast);
            Assert.Equal(4, read[1].GetClipBoundary().Count);
            Assert.Equal("sample - Page_1", read[1].Name);
            Assert.Equal(Pdf, read[1].Path);
            Assert.Equal("1", read[1].NameOfSheet);
            Assert.Equal(2, read[0].Definition.GetEntityCount());
        }

        [Fact]
        public void AnUnderlayCannotBeAppended_ToADrawingOlderThanR2010_OrOfAnotherDefinitionsDrawing()
        {
            var db = new DxfDatabase("AC1032");
            DxfPdfDefinition definition = Definition(db);
            var other = new DxfDatabase("AC1032");
            Assert.Throws<ArgumentException>(() => other.ModelSpace.AppendEntity(new DxfPdfUnderlay(definition)));
            Assert.Throws<ArgumentException>(() => new DxfPdfUnderlay(new DxfPdfDefinition(Pdf, "1")));
        }

        [Fact]
        public void ADefinitionsIsLoaded_WritesAutoCadsNoLoadXData_SurvivesDxfAndDwg_AndPreservesOtherXData()
        {
            var db = new DxfDatabase("AC1032");
            DxfDBDictionary underlays = DxfPdfDefinition.CreatePdfDictionary(db);

            // Made in code, IsLoaded defaults to true and can be set false before SetAt.
            var definition = new DxfPdfDefinition(Pdf, "1");
            Assert.True(definition.IsLoaded);
            definition.IsLoaded = false;
            Assert.False(definition.IsLoaded);
            underlays.SetAt("sample - Page_1", definition);
            Assert.False(definition.IsLoaded);

            // AutoCAD 2021 writes 1001 ACAD / 1000 NOLOAD on an unloaded PDFDEFINITION.
            IReadOnlyList<DxfTypedValue> acad = definition.GetXDataForApplication("ACAD");
            Assert.NotNull(acad);
            Assert.Equal(2, acad.Count);
            Assert.Equal(new DxfTypedValue(1001, "ACAD"), acad[0]);
            Assert.Equal(new DxfTypedValue(1000, "NOLOAD"), acad[1]);

            string unloadedDxf = db.ToText();
            Assert.Contains("1001\nACAD\n1000\nNOLOAD\n", unloadedDxf.Replace("\r", string.Empty));

            // Setting the same value leaves the DXF bytes untouched.
            definition.IsLoaded = false;
            Assert.Equal(unloadedDxf, db.ToText());

            // DXF round-trip keeps IsLoaded false.
            DxfDatabase fromDxf = DxfDatabase.Parse(unloadedDxf);
            var readDxf = (DxfPdfDefinition)DxfPdfDefinition.GetPdfDictionary(fromDxf).GetAt("sample - Page_1");
            Assert.False(readDxf.IsLoaded);

            // DWG round-trip keeps IsLoaded false.
            DxfDatabase fromDwg = DwgReader.Open(new MemoryStream(Written(db), false));
            var readDwg = (DxfPdfDefinition)DxfPdfDefinition.GetPdfDictionary(fromDwg).GetAt("sample - Page_1");
            Assert.False(readDwg.IsLoaded);

            // Reloading removes the ACAD / NOLOAD XData completely when nothing else is in ACAD.
            definition.IsLoaded = true;
            Assert.True(definition.IsLoaded);
            Assert.Null(definition.GetXDataForApplication("ACAD"));
            Assert.Empty(definition.XData);
            Assert.True(
                (
                    (DxfPdfDefinition)
                        DxfPdfDefinition.GetPdfDictionary(DxfDatabase.Parse(db.ToText())).GetAt("sample - Page_1")
                ).IsLoaded
            );
            Assert.True(
                (
                    (DxfPdfDefinition)
                        DxfPdfDefinition
                            .GetPdfDictionary(DwgReader.Open(new MemoryStream(Written(db), false)))
                            .GetAt("sample - Page_1")
                ).IsLoaded
            );

            // Preserves unrelated ACAD XData and other applications' XData across unload and reload, as AutoCAD 2021 does.
            definition.XData = new[]
            {
                new DxfTypedValue(1001, "ACAD"),
                new DxfTypedValue(1000, "OTHER"),
                new DxfTypedValue(1001, "MYAPP"),
                new DxfTypedValue(1000, "KEEP"),
            };
            definition.IsLoaded = false;
            Assert.False(definition.IsLoaded);
            Assert.Equal(
                new[]
                {
                    new DxfTypedValue(1001, "ACAD"),
                    new DxfTypedValue(1000, "NOLOAD"),
                    new DxfTypedValue(1000, "OTHER"),
                },
                definition.GetXDataForApplication("ACAD")
            );
            Assert.Equal(
                new[] { new DxfTypedValue(1001, "MYAPP"), new DxfTypedValue(1000, "KEEP") },
                definition.GetXDataForApplication("MYAPP")
            );

            definition.IsLoaded = true;
            Assert.True(definition.IsLoaded);
            Assert.Equal(
                new[] { new DxfTypedValue(1001, "ACAD"), new DxfTypedValue(1000, "OTHER") },
                definition.GetXDataForApplication("ACAD")
            );
            Assert.Equal(
                new[] { new DxfTypedValue(1001, "MYAPP"), new DxfTypedValue(1000, "KEEP") },
                definition.GetXDataForApplication("MYAPP")
            );

            // Erased definitions refuse IsLoaded changes.
            definition.Erase();
            Assert.Throws<InvalidOperationException>(() => definition.IsLoaded = false);
            Assert.Throws<InvalidOperationException>(() => definition.IsLoaded = true);
        }

        [Fact]
        public void GetPdfDictionary_FindsAutoCadsAcadPdfDefinitionsWithUnloadedEntries_AndMovesLegacyAcadPdfUnderlaysIntoIt()
        {
            // A drawing written by AutoCAD 2021 stores PDFDEFINITIONs under ACAD_PDFDEFINITIONS.
            var acad = new DxfDatabase("AC1032");
            var acadDict = new DxfDBDictionary();
            acad.NamedObjectsDictionary.SetAt("ACAD_PDFDEFINITIONS", acadDict);
            var unloaded = new DxfPdfDefinition(Pdf, "1") { IsLoaded = false };
            acadDict.SetAt("sample - Page_1", unloaded);
            var underlay = new DxfPdfUnderlay(unloaded);
            acad.ModelSpace.AppendEntity(underlay);

            DxfDatabase acadFromDxf = DxfDatabase.Parse(acad.ToText());
            DxfDBDictionary foundDxf = DxfPdfDefinition.GetPdfDictionary(acadFromDxf);
            Assert.NotNull(foundDxf);
            Assert.True(foundDxf.Contains("sample - Page_1"));
            var readDxf = (DxfPdfDefinition)foundDxf.GetAt("sample - Page_1");
            Assert.False(readDxf.IsLoaded);
            Assert.Equal("sample - Page_1", acadFromDxf.ModelSpace.OfType<DxfPdfUnderlay>().Single().Name);

            DxfDatabase acadFromDwg = DwgReader.Open(new MemoryStream(Written(acad), false));
            DxfDBDictionary foundDwg = DxfPdfDefinition.GetPdfDictionary(acadFromDwg);
            Assert.NotNull(foundDwg);
            Assert.False(((DxfPdfDefinition)foundDwg.GetAt("sample - Page_1")).IsLoaded);
            Assert.Equal("sample - Page_1", acadFromDwg.ModelSpace.OfType<DxfPdfUnderlay>().Single().Name);

            // Older GeometryHelper and OpenCAD2D drawings stored them under ACAD_PDFUNDERLAYS; reading moves them into ACAD_PDFDEFINITIONS.
            var legacy = new DxfDatabase("AC1032");
            var legacyDict = new DxfDBDictionary();
            legacy.NamedObjectsDictionary.SetAt("ACAD_PDFUNDERLAYS", legacyDict);
            var legacyDef = new DxfPdfDefinition(Pdf, "2") { IsLoaded = false };
            legacyDict.SetAt("sample - Page_2", legacyDef);
            legacy.ModelSpace.AppendEntity(new DxfPdfUnderlay(legacyDef));

            DxfDatabase legacyFromDxf = DxfDatabase.Parse(legacy.ToText());
            DxfDBDictionary foundLegacy = DxfPdfDefinition.GetPdfDictionary(legacyFromDxf);
            Assert.NotNull(foundLegacy);
            Assert.Same(foundLegacy, DxfPdfDefinition.CreatePdfDictionary(legacyFromDxf));
            var readLegacy = (DxfPdfDefinition)foundLegacy.GetAt("sample - Page_2");
            Assert.False(readLegacy.IsLoaded);
            Assert.Equal("sample - Page_2", legacyFromDxf.ModelSpace.OfType<DxfPdfUnderlay>().Single().Name);
            Assert.True(legacyFromDxf.NamedObjectsDictionary.Contains("ACAD_PDFDEFINITIONS"));
            Assert.False(legacyFromDxf.NamedObjectsDictionary.Contains("ACAD_PDFUNDERLAYS"));
            Assert.DoesNotContain("ACAD_PDFUNDERLAYS", legacyFromDxf.ToText());
        }

        [Fact]
        public void ReadingADrawingWithBothLegacyAndCurrentPdfDictionaries_MigratesEntriesIntoAcadPdfDefinitions_InDxfAndDwg()
        {
            const string currentPdf = @"D:\plans\current.pdf";
            const string legacyPdf = @"D:\plans\legacy.pdf";
            const string extraPdf = @"D:\plans\extra.pdf";

            var source = new DxfDatabase("AC1032");
            var currentDict = new DxfDBDictionary();
            source.NamedObjectsDictionary.SetAt("ACAD_PDFDEFINITIONS", currentDict);
            var currentDef = new DxfPdfDefinition(currentPdf, "1");
            currentDict.SetAt("plan - Page_1", currentDef);
            var currentUnderlay = new DxfPdfUnderlay(currentDef) { Position = new GeoPoint3(10, 0, 0) };
            source.ModelSpace.AppendEntity(currentUnderlay);

            var legacyDict = new DxfDBDictionary();
            source.NamedObjectsDictionary.SetAt("ACAD_PDFUNDERLAYS", legacyDict);
            var legacyClashingDef = new DxfPdfDefinition(legacyPdf, "1") { IsLoaded = false };
            legacyDict.SetAt("plan - Page_1", legacyClashingDef);
            legacyClashingDef.XData = new[] { new DxfTypedValue(1001, "MYAPP"), new DxfTypedValue(1000, "KEEP") };
            var legacyUnderlay = new DxfPdfUnderlay(legacyClashingDef) { Position = new GeoPoint3(20, 0, 0) };
            source.ModelSpace.AppendEntity(legacyUnderlay);

            var block = new DxfBlockTableRecord { Name = "PDF_BLK" };
            source.BlockTable.Add(block);
            block.AppendEntity(new DxfPdfUnderlay(legacyClashingDef));

            var legacyExtraDef = new DxfPdfDefinition(extraPdf, "2");
            legacyDict.SetAt("extra - Page_2", legacyExtraDef);
            source.PaperSpace.AppendEntity(new DxfPdfUnderlay(legacyExtraDef));

            string rawDxf = source.ToText();
            Assert.Contains("ACAD_PDFDEFINITIONS", rawDxf);
            Assert.Contains("ACAD_PDFUNDERLAYS", rawDxf);
            byte[] rawDwg = Written(source);

            foreach (
                DxfDatabase reopened in new[]
                {
                    DxfDatabase.Parse(rawDxf),
                    DwgReader.Open(new MemoryStream(rawDwg, false)),
                }
            )
            {
                Assert.True(reopened.NamedObjectsDictionary.Contains("ACAD_PDFDEFINITIONS"));
                Assert.False(reopened.NamedObjectsDictionary.Contains("ACAD_PDFUNDERLAYS"));

                DxfDBDictionary dict = DxfPdfDefinition.GetPdfDictionary(reopened);
                Assert.NotNull(dict);
                Assert.Same(dict, DxfPdfDefinition.CreatePdfDictionary(reopened));
                Assert.Equal(3, dict.Count);

                var readCurrent = (DxfPdfDefinition)dict.GetAt("plan - Page_1");
                Assert.Equal(currentPdf, readCurrent.SourceFileName);
                Assert.Equal("1", readCurrent.ItemName);
                Assert.True(readCurrent.IsLoaded);
                Assert.Equal(1, readCurrent.GetEntityCount());

                var readLegacy = (DxfPdfDefinition)dict.GetAt("plan - Page_1_1");
                Assert.Equal(legacyPdf, readLegacy.SourceFileName);
                Assert.Equal("1", readLegacy.ItemName);
                Assert.False(readLegacy.IsLoaded);
                Assert.Equal(
                    new[] { new DxfTypedValue(1001, "MYAPP"), new DxfTypedValue(1000, "KEEP") },
                    readLegacy.GetXDataForApplication("MYAPP")
                );
                Assert.Equal(2, readLegacy.GetEntityCount());

                var readExtra = (DxfPdfDefinition)dict.GetAt("extra - Page_2");
                Assert.Equal(extraPdf, readExtra.SourceFileName);
                Assert.Equal("2", readExtra.ItemName);
                Assert.True(readExtra.IsLoaded);
                Assert.Equal(1, readExtra.GetEntityCount());

                DxfPdfUnderlay[] modelUnderlays = reopened
                    .ModelSpace.OfType<DxfPdfUnderlay>()
                    .OrderBy(u => u.Position.X)
                    .ToArray();
                Assert.Equal(2, modelUnderlays.Length);
                Assert.Equal("plan - Page_1", modelUnderlays[0].Name);
                Assert.Equal(currentPdf, modelUnderlays[0].Path);
                Assert.Equal("plan - Page_1_1", modelUnderlays[1].Name);
                Assert.Equal(legacyPdf, modelUnderlays[1].Path);

                DxfPdfUnderlay blockUnderlay = reopened.BlockTable["PDF_BLK"].OfType<DxfPdfUnderlay>().Single();
                Assert.Equal("plan - Page_1_1", blockUnderlay.Name);
                Assert.Equal(legacyPdf, blockUnderlay.Path);

                DxfPdfUnderlay paperUnderlay = reopened.PaperSpace.OfType<DxfPdfUnderlay>().Single();
                Assert.Equal("extra - Page_2", paperUnderlay.Name);
                Assert.Equal(extraPdf, paperUnderlay.Path);

                // Saved DXF holds only ACAD_PDFDEFINITIONS.
                string resavedDxf = reopened.ToText();
                Assert.Contains("ACAD_PDFDEFINITIONS", resavedDxf);
                Assert.DoesNotContain("ACAD_PDFUNDERLAYS", resavedDxf);

                // Saved DWG reopens with only ACAD_PDFDEFINITIONS and all three entries intact.
                DxfDatabase resavedDwg = DwgReader.Open(new MemoryStream(Written(reopened), false));
                Assert.True(resavedDwg.NamedObjectsDictionary.Contains("ACAD_PDFDEFINITIONS"));
                Assert.False(resavedDwg.NamedObjectsDictionary.Contains("ACAD_PDFUNDERLAYS"));
                DxfDBDictionary dwgDict = DxfPdfDefinition.GetPdfDictionary(resavedDwg);
                Assert.Equal(3, dwgDict.Count);
                Assert.False(((DxfPdfDefinition)dwgDict.GetAt("plan - Page_1_1")).IsLoaded);
                Assert.Equal(
                    new[] { "plan - Page_1", "plan - Page_1_1" },
                    resavedDwg
                        .ModelSpace.OfType<DxfPdfUnderlay>()
                        .OrderBy(u => u.Position.X)
                        .Select(u => u.Name)
                        .ToArray()
                );
            }
        }
    }
}
