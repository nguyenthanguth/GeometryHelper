using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Display factor and picture fallback for annotative objects viewed at a scale they do not support, matching AutoCAD 2021
    /// (measured headless in accoreconsole on TEXT, MTEXT and DIMENSION with scales 1:50 and 1:1 at CANNOSCALE 1:2): when
    /// ANNOALLVISIBLE is on, the default representation (290 = 1) is shown even when the library reads the entity's properties
    /// at its 1:1 context; when ANNOALLVISIBLE is off, the object is hidden.
    /// </summary>
    public sealed class DxfAnnotativeDefaultFallbackTests
    {
        private const string ScaleList = "  0\nDICTIONARY\n  5\n14\n330\nA\n100\nAcDbDictionary\n281\n1\n";

        private static string ScaleRecord(string handle, string name, string paper, string drawing, string unit) =>
            "  0\nSCALE\n  5\n"
            + handle
            + "\n102\n{ACAD_REACTORS\n330\n14\n102\n}\n330\n14\n100\nAcDbScale\n 70\n0\n300\n"
            + name
            + "\n140\n"
            + paper
            + "\n141\n"
            + drawing
            + "\n290\n"
            + unit
            + "\n";

        private static DxfDatabase Scaled()
        {
            string text = DxfFileEzdxfDrawings.R2018;
            Assert.Contains(ScaleList, text, StringComparison.Ordinal);
            string scales =
                ScaleRecord("F0", "1:1", "1", "1", "1")
                + ScaleRecord("F1", "1:2", "1", "2", "0")
                + ScaleRecord("F2", "1:50", "1", "50", "0");
            int end = text.LastIndexOf("  0\nENDSEC\n", StringComparison.Ordinal);
            text = (text.Substring(0, end) + scales + text.Substring(end)).Replace(
                ScaleList,
                ScaleList + "  3\nA0\n350\nF0\n  3\nA1\n350\nF1\n  3\nA2\n350\nF2\n"
            );
            return DxfDatabase.Parse(text);
        }

        private static DxfAnnotationScale Scale(DxfDatabase db, string name) =>
            (DxfAnnotationScale)db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES").GetContext(name);

        [Fact]
        public void AnnotativeTextWithDefault1To50And1To1_AtUnsupported1To2_UsesDefaultFactorWhenAllVisible()
        {
            DxfDatabase db = Scaled();
            db.Cannoscale = "1:50";
            var text = new DxfDBText
            {
                Position = new GeoPoint3(0, 0, 0),
                TextString = "ABC",
                Height = 125.0,
            };
            db.ModelSpace.AppendEntity(text);
            text.Annotative = DxfAnnotativeStates.True;
            text.AddContext(Scale(db, "1:1"));

            // GeometryHelper reads Height at 1:1 (2.5) while the default context is 1:50 (125.0).
            Assert.Equal(2.5, text.Height, 9);

            Assert.True(text.TryFactorAt(Scale(db, "1:50"), true, out double at50));
            Assert.Equal(50.0, at50, 9);
            Assert.Equal(125.0, text.Height * at50, 9);

            Assert.True(text.TryFactorAt(Scale(db, "1:1"), true, out double at1));
            Assert.Equal(1.0, at1, 9);
            Assert.Equal(2.5, text.Height * at1, 9);

            Assert.True(text.TryFactorAt(Scale(db, "1:2"), true, out double at2));
            Assert.Equal(50.0, at2, 9);
            Assert.Equal(125.0, text.Height * at2, 9);

            Assert.False(text.TryFactorAt(Scale(db, "1:2"), false, out _));
        }

        [Fact]
        public void AnnotativeText_DefaultPromotedAfterRemoving1To1AndReadding1To1_UsesNewDefaultAtUnsupportedScale()
        {
            DxfDatabase db = Scaled();
            db.Cannoscale = "1:1";
            var text = new DxfDBText
            {
                Position = new GeoPoint3(0, 0, 0),
                TextString = "ABC",
                Height = 2.5,
            };
            db.ModelSpace.AppendEntity(text);
            text.Annotative = DxfAnnotativeStates.True;
            text.AddContext(Scale(db, "1:50"));

            // With 1:1 default and 1:50 added later, 1:2 falls back to default 1:1 (2.5).
            Assert.True(text.TryFactorAt(Scale(db, "1:2"), true, out double before));
            Assert.Equal(1.0, before, 9);
            Assert.Equal(2.5, text.Height * before, 9);

            // Remove 1:1 so 1:50 becomes default, then re-add 1:1: 1:2 now falls back to 1:50 (125.0).
            text.RemoveContext(Scale(db, "1:1"));
            text.AddContext(Scale(db, "1:1"));

            Assert.Equal(2.5, text.Height, 9);
            Assert.True(text.TryFactorAt(Scale(db, "1:2"), true, out double after));
            Assert.Equal(50.0, after, 9);
            Assert.Equal(125.0, text.Height * after, 9);
            Assert.False(text.TryFactorAt(Scale(db, "1:2"), false, out _));
        }

        [Fact]
        public void AnnotativeTextWithDefaultContextSecondInDictionary_AtUnsupported1To2_UsesDefaultFactor()
        {
            DxfDatabase db = Scaled();
            db.Cannoscale = "1:50";
            var text = new DxfDBText
            {
                Position = new GeoPoint3(0, 0, 0),
                TextString = "ABC",
                Height = 125.0,
            };
            db.ModelSpace.AppendEntity(text);
            text.Annotative = DxfAnnotativeStates.True;
            text.AddContext(Scale(db, "1:1"));

            // Swap the dictionary entry order so *A1 points to 1:1 (290 = 0) and *A2 points to 1:50 (290 = 1).
            var manager = (DxfDBDictionary)text.ExtensionDictionary.GetAt("AcDbContextDataManager");
            var scales = (DxfDBDictionary)manager.GetAt("ACDB_ANNOTATIONSCALES");
            string h50 = scales.GetAt("*A1").Handle;
            string h1 = scales.GetAt("*A2").Handle;
            string dxf = db.ToText();
            string dictRecord = Records(dxf).Single(r => HandleOf(r) == scales.Handle);
            string swapped = dictRecord.Replace(
                "  3\n*A1\n350\n" + h50 + "\n  3\n*A2\n350\n" + h1 + "\n",
                "  3\n*A1\n350\n" + h1 + "\n  3\n*A2\n350\n" + h50 + "\n"
            );
            Assert.NotEqual(dictRecord, swapped);
            DxfDatabase reopened = DxfDatabase.Parse(dxf.Replace(dictRecord, swapped));
            DxfDBText loaded = ByHandle<DxfDBText>(reopened, text.Handle);

            Assert.Equal(new[] { "1:1", "1:50" }, loaded.GetContexts().Select(c => c.Name));
            Assert.Equal(2.5, loaded.Height, 9);
            Assert.True(loaded.TryFactorAt(Scale(reopened, "1:2"), true, out double at2));
            Assert.Equal(50.0, at2, 9);
            Assert.Equal(125.0, loaded.Height * at2, 9);
            Assert.False(loaded.TryFactorAt(Scale(reopened, "1:2"), false, out _));
        }

        [Fact]
        public void AnnotativeMTextAndAttdefWithDefault1To50And1To1_AtUnsupported1To2_UseDefaultFactor()
        {
            DxfDatabase db = Scaled();
            db.Cannoscale = "1:50";

            var mtext = new DxfMText
            {
                Location = new GeoPoint3(0, 0, 0),
                Contents = "ABC",
                TextHeight = 125.0,
                Width = 1000.0,
            };
            db.ModelSpace.AppendEntity(mtext);
            mtext.Annotative = DxfAnnotativeStates.True;
            mtext.AddContext(Scale(db, "1:1"));

            Assert.Equal(2.5, mtext.TextHeight, 9);
            Assert.True(mtext.TryFactorAt(Scale(db, "1:2"), true, out double mAt2));
            Assert.Equal(50.0, mAt2, 9);
            Assert.Equal(125.0, mtext.TextHeight * mAt2, 9);
            Assert.Equal(1000.0, mtext.Width * mAt2, 9);
            Assert.False(mtext.TryFactorAt(Scale(db, "1:2"), false, out _));

            var attdef = new DxfAttributeDefinition
            {
                Position = new GeoPoint3(0, 20, 0),
                Tag = "CODE",
                Prompt = "Code",
                TextString = "A1",
                Height = 125.0,
            };
            db.ModelSpace.AppendEntity(attdef);
            attdef.Annotative = DxfAnnotativeStates.True;
            attdef.AddContext(Scale(db, "1:1"));

            Assert.Equal(2.5, attdef.Height, 9);
            Assert.True(attdef.TryFactorAt(Scale(db, "1:2"), true, out double aAt2));
            Assert.Equal(50.0, aAt2, 9);
            Assert.Equal(125.0, attdef.Height * aAt2, 9);
            Assert.False(attdef.TryFactorAt(Scale(db, "1:2"), false, out _));
        }

        [Fact]
        public void AnnotativeHatchWithDefault1To50And1To1_AtUnsupported1To2_KeepsDefaultFactor()
        {
            DxfDatabase db = Scaled();
            db.Cannoscale = "1:50";
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            hatch.AppendLoop(
                DxfHatchLoopTypes.External,
                new GeoPoint2[]
                {
                    new GeoPoint2(0, 0),
                    new GeoPoint2(100, 0),
                    new GeoPoint2(100, 100),
                    new GeoPoint2(0, 100),
                },
                new double[4]
            );
            db.ModelSpace.AppendEntity(hatch);
            hatch.Annotative = DxfAnnotativeStates.True;
            hatch.AddContext(Scale(db, "1:1"));

            Assert.True(hatch.TryFactorAt(Scale(db, "1:50"), true, out double at50));
            Assert.Equal(1.0, at50, 9);
            Assert.True(hatch.TryFactorAt(Scale(db, "1:1"), true, out double at1));
            Assert.Equal(0.02, at1, 9);
            Assert.True(hatch.TryFactorAt(Scale(db, "1:2"), true, out double at2));
            Assert.Equal(1.0, at2, 9);
            Assert.False(hatch.TryFactorAt(Scale(db, "1:2"), false, out _));
        }

        [Fact]
        public void AnnotativeInsertWithDefault1To50And1To1_At1To50AndUnsupported1To2_UsesDefaultFactor()
        {
            DxfDatabase db = Scaled();
            db.Cannoscale = "1:50";
            var block = new DxfBlockTableRecord { Name = "ANBLK" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            block.Annotative = DxfAnnotativeStates.True;

            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            insert.AddContext(Scale(db, "1:50"));
            insert.AddContext(Scale(db, "1:1"));

            // ScaleFactors reads at 1:1 (1.0) while default is 1:50 (50.0).
            Assert.Equal(1.0, insert.ScaleFactors.X, 9);

            Assert.True(insert.TryInsertFactorAt(Scale(db, "1:50"), true, out double at50));
            Assert.Equal(50.0, at50, 9);

            Assert.True(insert.TryInsertFactorAt(Scale(db, "1:1"), true, out double at1));
            Assert.Equal(1.0, at1, 9);

            Assert.True(insert.TryInsertFactorAt(Scale(db, "1:2"), true, out double at2));
            Assert.Equal(50.0, at2, 9);

            Assert.False(insert.TryInsertFactorAt(Scale(db, "1:2"), false, out _));
        }

        [Fact]
        public void AnnotativeDimensionWithDefault1To50And1To1_AtUnsupported1To2_UsesDefaultPictureBlock()
        {
            DxfDatabase db = Scaled();
            db.Cannoscale = "1:50";
            var b50 = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(b50);
            b50.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1250, 0, 0)));

            var b1 = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(b1);
            b1.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1000, 0, 0)));

            var dim = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(1000, 0, 0),
                new GeoPoint3(500, 300, 0),
                string.Empty,
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = b50,
            };
            db.ModelSpace.AppendEntity(dim);
            dim.MakeDimensionAnnotative(Scale(db, "1:50"));
            dim.AddDimensionContext(Scale(db, "1:1"), b1, new GeoPoint3(500, 301, 0));

            Assert.True(dim.TryPictureAt(Scale(db, "1:50"), true, out DxfBlockTableRecord p50));
            Assert.Equal(b50.Name, p50.Name);

            Assert.True(dim.TryPictureAt(Scale(db, "1:1"), true, out DxfBlockTableRecord p1));
            Assert.Equal(b1.Name, p1.Name);

            Assert.True(dim.TryPictureAt(Scale(db, "1:2"), true, out DxfBlockTableRecord p2));
            Assert.Equal(b50.Name, p2.Name);

            Assert.False(dim.TryPictureAt(Scale(db, "1:2"), false, out _));
        }
    }
}
