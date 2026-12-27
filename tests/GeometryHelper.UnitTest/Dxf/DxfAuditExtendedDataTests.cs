using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A handle of extended data that names nothing stays in a drawing that is opened, as in ten of AutoCAD 2021's own sample
    /// drawings, where its AUDIT says "XData Handle Unknown" and fixed sets it to nought; so does <c>Audit(fix)</c>.
    /// </summary>
    public class DxfAuditExtendedDataTests
    {
        private static DxfDatabase Lost()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.XData = new[]
            {
                new DxfTypedValue(1001, "AcDbBlockRepETag"),
                new DxfTypedValue(1070, "1"),
                new DxfTypedValue(1005, "17B1"),
                new DxfTypedValue(1005, line.Handle),
            };
            var stream = new MemoryStream();
            db.Save(stream);
            stream.Position = 0;
            return DxfDatabase.Open(stream);
        }

        private static string Saved(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.Save(stream);
            return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
        }

        [Fact]
        public void Audit_SaysAHandleOfExtendedDataThatNamesNothing_AndFixedSetsItToNought()
        {
            DxfDatabase db = Lost();
            DxfRepair found = Assert.Single(db.Audit(false).Repairs);
            Assert.Equal(DxfRepairKind.BrokenExtendedDataHandle, found.Kind);
            Assert.Contains("\n1005\n17B1\n", Saved(db));

            Assert.Single(db.Audit(true).Repairs);

            var line = db.ModelSpace.OfType<DxfLine>().Single();
            Assert.Equal("0", line.XData[2].Value);
            Assert.Equal(line.Handle, line.XData[3].Value);
            Assert.DoesNotContain("17B1", Saved(db));
            Assert.Empty(db.Audit(false).Repairs);
        }
    }
}
