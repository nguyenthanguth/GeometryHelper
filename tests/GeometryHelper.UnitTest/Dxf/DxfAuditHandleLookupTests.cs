using System.Collections.Generic;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A drawing whose handles <see cref="DxfDatabase.Audit"/> repairs finds its objects by the new handles, as one read afresh
    /// does, and no longer by the old.
    /// </summary>
    public class DxfAuditHandleLookupTests
    {
        /// <summary>A drawing of R2018 of two lines, the second given the first's handle, opened as it is.</summary>
        private static DxfDatabase TwoLinesOfOneHandle(out string first)
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 5, 0), new GeoPoint3(10, 5, 0)));
            string[] handles = db.ModelSpace.Cast<DxfEntity>().Select(e => e.Handle).ToArray();
            first = handles[0];
            List<string> records = Records(db.ToText());
            int at = records.FindLastIndex(r => r.StartsWith("  0\nLINE\n"));
            records[at] = records[at].Replace("\n  5\n" + handles[1] + "\n", "\n  5\n" + first + "\n");
            return Opened(Encoding.UTF8.GetBytes(string.Concat(records)));
        }

        [Fact]
        public void AfterAnAuditThatGivesADuplicateHandleANewOne_TheNewHandleIsFoundOnTheLiveDrawing()
        {
            DxfDatabase db = TwoLinesOfOneHandle(out string first);
            Assert.True(db.TryGetObject(first, out _));
            Assert.Equal(2, db.ModelSpace.Cast<DxfEntity>().Count());

            DxfRepairReport report = db.Audit(true);

            DxfRepair repair = Assert.Single(report.Repairs, r => r.Kind == DxfRepairKind.DuplicateHandle);
            string given = repair.TargetHandle;
            Assert.NotEqual(first, given);
            Assert.True(db.TryGetObject(given, out DxfDBObject found), "the live drawing does not find " + given);
            Assert.Equal(given, found.Handle);
            Assert.True(db.TryGetObject(first, out DxfDBObject kept));
            Assert.Equal(first, kept.Handle);
            Assert.NotSame(found, kept);
        }
    }
}
