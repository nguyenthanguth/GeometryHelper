using System;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The data of a dictionary a damaged DWG has lost is left out by the recovery, as AutoCAD 2021 leaves out an object whose
    /// owner is not in the file: kept, each record names an owner no record has, which Audit counts.
    /// </summary>
    public class DwgReaderRecoverOrphanTests
    {
        [Fact]
        public void TheDataOfALostDictionary_IsLeftOutAndNamed()
        {
            var database = new DxfDatabase("AC1015");
            var data = new DxfDBDictionary();
            database.NamedObjectsDictionary.SetAt("G24DATA", data);
            var below = new DxfDBDictionary();
            data.SetAt("BELOW", below);
            below.SetAt("ONE", new DxfXrecord { Data = new[] { new DxfTypedValue(1, "one") } });
            data.SetAt("TWO", new DxfXrecord { Data = new[] { new DxfTypedValue(1, "two") } });
            byte[] file = DwgWriter.ToDwg(database, "AC1015");

            long at = DwgContainer
                .Read(file)
                .ObjectMap.First(entry => entry.Key == Convert.ToUInt64(data.Handle, 16))
                .Value;
            file[at + 6] ^= 0x5A;
            DxfDatabase recovered = DwgReader.Recover(new MemoryStream(file), out DxfRepairReport report);

            string text;

            using (var memory = new MemoryStream())
            {
                recovered.Save(memory);
                text = Encoding.UTF8.GetString(memory.ToArray());
            }

            string said = string.Join(
                "; ",
                report.Repairs.Select(r => r.ObjectType + " " + r.Handle + " " + r.Message)
            );
            Assert.True(!text.Contains("\ntwo"), said);
            Assert.DoesNotContain("\none", text);
            Assert.Equal(0, DxfDatabase.Parse(text).Audit(false).CountOf(DxfRepairKind.BadOwner));
            Assert.Equal(
                3,
                report.Repairs.Count(r =>
                    r.ObjectType == "XRECORD" || r.ObjectType == "DICTIONARY" && r.Handle == below.Handle
                )
            );
        }
    }
}
