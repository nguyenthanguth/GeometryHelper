using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The variables of images made for a drawing with none, as AutoCAD 2021 makes them when IMAGEFRAME is first changed,
    /// when an image is attached, or when an image is brought from another drawing (measured in headless accoreconsole):
    /// frames shown (70 of 1), pictures finely (71 of 1), and the unit of the drawing as RASTERVARIABLES numbers it in its
    /// 72: 0 for undefined (INSUNITS 0), 5 inches (1), 6 feet (2), 8 miles (3), 1 millimetres (4), 2 centimetres (5),
    /// 3 metres (6), 4 kilometres (7), 9 microinches (8), 10 mils (9), 7 yards (10), 11..20 angstroms to parsecs (11..20),
    /// and 0 for US survey units (21..24, which have no RASTERVARIABLES unit).
    /// </summary>
    public class DxfRasterVariablesMadeTests
    {
        private const string Picture = @"C:\pictures\px43.png";

        private static DxfDatabase DrawingWithImage(DxfUnits units)
        {
            var db = new DxfDatabase("AC1032") { Insunits = units };
            DxfDBDictionary images = DxfRasterImageDef.CreateImageDictionary(db);
            var definition = new DxfRasterImageDef(Picture, new GeoVector2(4, 3));
            images.SetAt("px43", definition);
            var image = new DxfRasterImage(definition);
            image.SetOrientation(new GeoPoint3(0, 0, 0), new GeoVector3(40, 0, 0), new GeoVector3(0, 30, 0));
            db.ModelSpace.AppendEntity(image);
            return db;
        }

        private static DxfDatabase RoundTripDwg(DxfDatabase db)
        {
            byte[] bytes;

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(db, stream);
                bytes = stream.ToArray();
            }

            return DwgReader.Open(new MemoryStream(bytes, false));
        }

        [Fact]
        public void TheVariablesOfImages_AreMadeOnce_TakingTheUnitOfTheDrawing_AsAutoCadNumbersItThere()
        {
            var meters = new DxfDatabase("AC1032") { Insunits = DxfUnits.Meters };
            Assert.False(meters.NamedObjectsDictionary.Contains("ACAD_IMAGE_VARS"));

            DxfRasterVariables variables = DxfRasterVariables.GetRasterVariables(meters);

            Assert.Equal(DxfFrameSetting.ImageFrameAbove, variables.ImageFrame);
            Assert.Equal(DxfImageQuality.High, variables.ImageQuality);
            Assert.Equal(DxfUnit.Meter, variables.UserScale);
            string saved = meters.ToText();
            Assert.Contains(" 90\n0\n 70\n1\n 71\n1\n 72\n3\n", saved, StringComparison.Ordinal);
            Assert.Contains("  1\nRASTERVARIABLES\n  2\nAcDbRasterVariables\n", saved, StringComparison.Ordinal);
            Assert.Same(variables, DxfRasterVariables.GetRasterVariables(meters));
            Assert.Equal(saved, meters.ToText());

            Assert.Equal(
                DxfUnit.Millimeter,
                DxfRasterVariables
                    .GetRasterVariables(new DxfDatabase("AC1032") { Insunits = DxfUnits.Millimeters })
                    .UserScale
            );
            Assert.Equal(
                DxfUnit.Inch,
                DxfRasterVariables
                    .GetRasterVariables(new DxfDatabase("AC1032") { Insunits = DxfUnits.Inches })
                    .UserScale
            );
            Assert.Equal(
                DxfUnit.None,
                DxfRasterVariables
                    .GetRasterVariables(new DxfDatabase("AC1032") { Insunits = DxfUnits.Undefined })
                    .UserScale
            );
            Assert.Throws<ArgumentNullException>(() => DxfRasterVariables.GetRasterVariables(null));
        }

        [Theory]
        // Measured in AutoCAD 2021 headless accoreconsole (fresh-drawing -IMAGE Attach + full INSUNITS 0..24 sweep):
        // 0->0, 1->5, 2->6, 3->8, 4->1, 5->2, 6->3, 7->4, 8->9, 9->10, 10->7, 11..20->11..20, 21->0.
        // GeometryHelper also writes 0 for 22..24 (where AutoCAD 2021 writes out-of-range 68, 110, 109).
        [InlineData(DxfUnits.Undefined, DxfUnit.None, 0)]
        [InlineData(DxfUnits.Inches, DxfUnit.Inch, 5)]
        [InlineData(DxfUnits.Feet, DxfUnit.Foot, 6)]
        [InlineData(DxfUnits.Miles, DxfUnit.Mile, 8)]
        [InlineData(DxfUnits.Millimeters, DxfUnit.Millimeter, 1)]
        [InlineData(DxfUnits.Centimeters, DxfUnit.Centimeter, 2)]
        [InlineData(DxfUnits.Meters, DxfUnit.Meter, 3)]
        [InlineData(DxfUnits.Kilometers, DxfUnit.Kilometer, 4)]
        [InlineData(DxfUnits.MicroInches, DxfUnit.Microinches, 9)]
        [InlineData(DxfUnits.Mils, DxfUnit.Mils, 10)]
        [InlineData(DxfUnits.Yards, DxfUnit.Yard, 7)]
        [InlineData(DxfUnits.Angstroms, DxfUnit.Angstroms, 11)]
        [InlineData(DxfUnits.Nanometers, DxfUnit.Nanometers, 12)]
        [InlineData(DxfUnits.Microns, DxfUnit.Microns, 13)]
        [InlineData(DxfUnits.Decimeters, DxfUnit.Decimeters, 14)]
        [InlineData(DxfUnits.Dekameters, DxfUnit.Dekameters, 15)]
        [InlineData(DxfUnits.Hectometers, DxfUnit.Hectometers, 16)]
        [InlineData(DxfUnits.Gigameters, DxfUnit.GigaMeters, 17)]
        [InlineData(DxfUnits.Astronomical, DxfUnit.Astronomical, 18)]
        [InlineData(DxfUnits.LightYears, DxfUnit.LightYears, 19)]
        [InlineData(DxfUnits.Parsecs, DxfUnit.Parsecs, 20)]
        [InlineData(DxfUnits.USSurveyFeet, DxfUnit.None, 0)]
        [InlineData(DxfUnits.USSurveyInch, DxfUnit.None, 0)]
        [InlineData(DxfUnits.USSurveyYard, DxfUnit.None, 0)]
        [InlineData(DxfUnits.USSurveyMile, DxfUnit.None, 0)]
        public void ImageDefWrittenAndGetRasterVariables_SetGroup72FromDrawingInsunits(
            DxfUnits insunits,
            DxfUnit expectedUnit,
            int expectedCode
        )
        {
            // 1. GetRasterVariables (IMAGEFRAME path in AutoCAD 2021).
            var forVars = new DxfDatabase("AC1032") { Insunits = insunits };
            DxfRasterVariables direct = DxfRasterVariables.GetRasterVariables(forVars);
            Assert.Equal(expectedUnit, direct.UserScale);
            Assert.Equal(expectedCode, (int)direct.UserScale);

            // 2. IMAGEDEF written in code (DxfDBDictionary.SetAt -> ImageDefWritten).
            var forDef = new DxfDatabase("AC1032") { Insunits = insunits };
            DxfDBDictionary images = DxfRasterImageDef.CreateImageDictionary(forDef);
            images.SetAt("px43", new DxfRasterImageDef(Picture, new GeoVector2(4, 3)));
            var made = Assert.IsType<DxfRasterVariables>(forDef.NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS"));
            Assert.Equal(DxfFrameSetting.ImageFrameAbove, made.ImageFrame);
            Assert.Equal(DxfImageQuality.High, made.ImageQuality);
            Assert.Equal(expectedUnit, made.UserScale);
            Assert.Contains(
                " 90\n0\n 70\n1\n 71\n1\n 72\n" + expectedCode + "\n",
                forDef.ToText(),
                StringComparison.Ordinal
            );
        }

        [Fact]
        public void ImageDefBrought_ByCloneWblockCloneAndInsert_SetsGroup72FromTargetInsunits_AndRoundTripsDxfAndDwg()
        {
            // Source drawing in millimetres (INSUNITS 4 -> 72 = 1).
            DxfDatabase source = DrawingWithImage(DxfUnits.Millimeters);
            var sourceVars = Assert.IsType<DxfRasterVariables>(source.NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS"));
            Assert.Equal(DxfUnit.Millimeter, sourceVars.UserScale);
            DxfRasterImage sourceImage = source.ModelSpace.OfType<DxfRasterImage>().Single();

            // AutoCAD 2021 (-INSERT of wb4.dwg [INSUNITS 4, 72 = 1] into fresh INSUNITS 1 target -> 72 = 5).
            // 1. WblockCloneObjects (PASTECLIP / WBLOCK / DesignCenter path) into an inches drawing with no images.
            var wblockTarget = new DxfDatabase("AC1032") { Insunits = DxfUnits.Inches };
            Assert.False(wblockTarget.NamedObjectsDictionary.Contains("ACAD_IMAGE_VARS"));
            source.WblockCloneObjects(new DxfEntity[] { sourceImage }, wblockTarget.ModelSpace);
            var wblockVars = Assert.IsType<DxfRasterVariables>(
                wblockTarget.NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS")
            );
            Assert.Equal(DxfUnit.Inch, wblockVars.UserScale);

            // DXF and DWG round-trip of the WblockCloneObjects target.
            DxfDatabase fromDxf = DxfDatabase.Parse(wblockTarget.ToText());
            Assert.Equal(
                DxfUnit.Inch,
                ((DxfRasterVariables)fromDxf.NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS")).UserScale
            );
            DxfDatabase fromDwg = RoundTripDwg(wblockTarget);
            Assert.Equal(
                DxfUnit.Inch,
                ((DxfRasterVariables)fromDwg.NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS")).UserScale
            );

            // 2. AppendEntity(clone) into a decimetres drawing (INSUNITS 14 -> 72 = 14) with DXF + DWG round-trip.
            var cloneTarget = new DxfDatabase("AC1032") { Insunits = DxfUnits.Decimeters };
            cloneTarget.ModelSpace.AppendEntity(sourceImage.Clone());
            Assert.Equal(
                DxfUnit.Decimeters,
                ((DxfRasterVariables)cloneTarget.NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS")).UserScale
            );
            Assert.Equal(
                DxfUnit.Decimeters,
                (
                    (DxfRasterVariables)
                        DxfDatabase.Parse(cloneTarget.ToText()).NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS")
                ).UserScale
            );
            Assert.Equal(
                DxfUnit.Decimeters,
                (
                    (DxfRasterVariables)RoundTripDwg(cloneTarget).NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS")
                ).UserScale
            );

            // 3. Insert(transform, source, true) into a centimetres drawing (INSUNITS 5 -> 72 = 2).
            var insertTarget = new DxfDatabase("AC1032") { Insunits = DxfUnits.Centimeters };
            insertTarget.Insert(GeoTransform3.Identity, source, true);
            Assert.Equal(
                DxfUnit.Centimeter,
                ((DxfRasterVariables)insertTarget.NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS")).UserScale
            );

            // 4. WBLOCK export to a fresh drawing keeping source units
            //    (AutoCAD WBLOCK from INSUNITS 4 -> 72 = 1; from 1 -> 72 = 5).
            var wblockSame = new DxfDatabase("AC1032") { Insunits = source.Insunits };
            source.WblockCloneObjects(new DxfEntity[] { sourceImage }, wblockSame.ModelSpace);
            Assert.Equal(
                DxfUnit.Millimeter,
                ((DxfRasterVariables)wblockSame.NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS")).UserScale
            );

            DxfDatabase inchSource = DrawingWithImage(DxfUnits.Inches);
            DxfRasterImage inchImage = inchSource.ModelSpace.OfType<DxfRasterImage>().Single();
            var wblockInch = new DxfDatabase("AC1032") { Insunits = inchSource.Insunits };
            inchSource.WblockCloneObjects(new DxfEntity[] { inchImage }, wblockInch.ModelSpace);
            Assert.Equal(
                DxfUnit.Inch,
                ((DxfRasterVariables)wblockInch.NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS")).UserScale
            );
        }

        [Fact]
        public void ExistingRasterVariables_AreLeftUntouched_WhenAddingOrBringingImageDefs_AndUntouchedFilesKeepExactBytes()
        {
            // AutoCAD 2021 (-INSERT of wb4.dwg [INSUNITS 4, 70=1, 71=1, 72=1] into INSUNITS 1 target with existing 70=0, 71=0, 72=5):
            // existing ACAD_IMAGE_VARS keeps (70 . 0), (71 . 0), (72 . 5).
            DxfDatabase source = DrawingWithImage(DxfUnits.Millimeters);
            DxfRasterImage sourceImage = source.ModelSpace.OfType<DxfRasterImage>().Single();

            var target = new DxfDatabase("AC1032") { Insunits = DxfUnits.Inches };
            DxfRasterVariables existing = DxfRasterVariables.GetRasterVariables(target);
            existing.ImageFrame = DxfFrameSetting.ImageFrameOff;
            existing.ImageQuality = DxfImageQuality.Draft;
            existing.UserScale = DxfUnit.Meter;
            string existingHandle = existing.Handle;

            // Adding an IMAGEDEF in code keeps existing ACAD_IMAGE_VARS unchanged.
            DxfDBDictionary images = DxfRasterImageDef.CreateImageDictionary(target);
            images.SetAt("own", new DxfRasterImageDef(@"C:\pictures\own.png", new GeoVector2(4, 3)));
            var afterSetAt = (DxfRasterVariables)target.NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS");
            Assert.Equal(existingHandle, afterSetAt.Handle);
            Assert.Equal(DxfFrameSetting.ImageFrameOff, afterSetAt.ImageFrame);
            Assert.Equal(DxfImageQuality.Draft, afterSetAt.ImageQuality);
            Assert.Equal(DxfUnit.Meter, afterSetAt.UserScale);

            // Bringing an image from another drawing keeps existing ACAD_IMAGE_VARS unchanged.
            source.WblockCloneObjects(new DxfEntity[] { sourceImage }, target.ModelSpace);
            var afterBring = (DxfRasterVariables)target.NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS");
            Assert.Equal(existingHandle, afterBring.Handle);
            Assert.Equal(DxfFrameSetting.ImageFrameOff, afterBring.ImageFrame);
            Assert.Equal(DxfImageQuality.Draft, afterBring.ImageQuality);
            Assert.Equal(DxfUnit.Meter, afterBring.UserScale);

            // Untouched files (including legacy INSUNITS 4 with 72 = 0) keep identical bytes on Parse -> ToText.
            var legacy = new DxfDatabase("AC1032") { Insunits = DxfUnits.Millimeters };
            DxfRasterVariables legacyVars = DxfRasterVariables.GetRasterVariables(legacy);
            legacyVars.UserScale = DxfUnit.None;
            string legacyText = legacy.ToText();
            Assert.Equal(legacyText, DxfDatabase.Parse(legacyText).ToText());
            Assert.Equal(DxfRasterImageDrawings.R2018, DxfDatabase.Parse(DxfRasterImageDrawings.R2018).ToText());
        }
    }
}
