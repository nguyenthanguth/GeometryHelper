using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regression tests for audit14 LOW (size S) findings whose primary file is under <c>Database/</c>:
    /// rows #98, #99 and #100 (row #101 verified NOT REAL).
    /// </summary>
    public class DxfDatabaseAudit14LowTests
    {
        [Fact]
        public void Row98_DictionarySetNameTrimsSpaces_AndRemoveUpdatesDefaultInDictionaryWithDefault()
        {
            var db = new DxfDatabase("AC1032");
            var group = new DxfGroup("anon", true);
            db.GroupDictionary.SetAt("*", group);
            Assert.True(group.IsAnonymous);

            // Leading/trailing space around "*A2" must be trimmed so the group stays anonymous and has no leading space.
            db.GroupDictionary.SetName("*A1", " *A2 ");
            Assert.True(db.GroupDictionary.Contains("*A2"));
            Assert.Equal("*A2", db.GroupDictionary.NameAt(group));
            Assert.True(group.IsAnonymous);

            // Removing the default entry from ACDBDICTIONARYWDFLT (ACAD_PLOTSTYLENAME) must not leave 340 pointing to an erased handle.
            DxfDBDictionary plotStyles = db.PlotStyleNameDictionary;
            string removedHandle = plotStyles.GetAt("Normal").Handle;
            plotStyles.Remove("Normal");
            string dictRec = Records(db.ToText()).Single(r => HandleOf(r) == plotStyles.Handle);
            Assert.DoesNotContain("\n340\n" + removedHandle + "\n", dictRec, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Row99_IntMinValueColorCodes_DoNotThrowOverflowException()
        {
            Assert.Equal(DxfColor.ByLayer, DxfColor.OfIndex(int.MinValue));
            DxfColor rgb = DxfColor.OfRgb(0xFF0000, null, int.MinValue);
            Assert.Equal(DxfColorMethod.ByColor, rgb.ColorMethod);

            var db = new DxfDatabase("AC1032");
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "GH_OVERFLOW" });
            string dxf = db.ToText().Replace("\r\n", "\n");
            string layerRec = Records(dxf).Single(r => r.Contains("\nGH_OVERFLOW\n"));
            string brokenLayer = layerRec.Replace(" 62\n7\n", " 62\n-2147483648\n");
            DxfDatabase loaded = DxfDatabase.Parse(dxf.Replace(layerRec, brokenLayer));
            Assert.Equal(7, loaded.LayerTable["GH_OVERFLOW"].ColorIndex);

            // Dimension color header variable with int.MinValue must not throw OverflowException.
            string withMinClrd = dxf.Replace("  9\n$HANDSEED\n", "  9\n$DIMCLRD\n 70\n-2147483648\n  9\n$HANDSEED\n");
            DxfDatabase dimDb = DxfDatabase.Parse(withMinClrd);
            Assert.Equal(DxfColor.ByLayer, dimDb.Dimclrd);
        }

        [Fact]
        public void Row100_TableStyleAndMLeaderStyleLineWeights_RejectNonAutoCadValues()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            var ts = new DxfTableStyle();
            db.TableStyleDictionary.SetAt("TS1", ts);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                ts.SetGridLineWeight((DxfLineWeight)24, DxfGridLineType.HorizontalTop, DxfRowType.DataRow)
            );

            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            var mls = new DxfMLeaderStyle();
            db.MLeaderStyleDictionary.SetAt("MLS1", mls);
            Assert.Throws<ArgumentOutOfRangeException>(() => mls.LeaderLineWeight = (DxfLineWeight)24);
        }
    }
}
