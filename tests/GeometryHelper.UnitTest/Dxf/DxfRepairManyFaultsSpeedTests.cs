using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Many faults in one record, repaired in one writing of it: an audit that cannot be stopped there takes a second or two,
    /// not minutes. The limits here are many times what the repairs take, and a repair that wrote the record anew for each
    /// fault takes several times the limit.
    /// </summary>
    public class DxfRepairManyFaultsSpeedTests
    {
        private static void Group(StringBuilder text, int code, object value) =>
            text.Append(code).Append('\n').Append(value).Append('\n');

        // A drawing of one polyline and two dictionaries, the second (1A) with what is given, and the objects after it.
        private static byte[] Drawing(Action<StringBuilder> polyline, Action<StringBuilder> objects)
        {
            var text = new StringBuilder();
            Group(text, 0, "SECTION");
            Group(text, 2, "HEADER");
            Group(text, 9, "$ACADVER");
            Group(text, 1, "AC1032");
            Group(text, 9, "$HANDSEED");
            Group(text, 5, "FFFFFF");
            Group(text, 0, "ENDSEC");
            Group(text, 0, "SECTION");
            Group(text, 2, "ENTITIES");
            polyline?.Invoke(text);
            Group(text, 0, "ENDSEC");
            Group(text, 0, "SECTION");
            Group(text, 2, "OBJECTS");
            Group(text, 0, "DICTIONARY");
            Group(text, 5, "C");
            Group(text, 330, "0");
            Group(text, 100, "AcDbDictionary");
            Group(text, 3, "MINE");
            Group(text, 350, "1A");
            Group(text, 0, "DICTIONARY");
            Group(text, 5, "1A");
            Group(text, 330, "C");
            Group(text, 100, "AcDbDictionary");
            objects?.Invoke(text);
            Group(text, 0, "ENDSEC");
            Group(text, 0, "EOF");
            return Encoding.ASCII.GetBytes(text.ToString());
        }

        private static DxfRepairReport Audited(byte[] drawing, double seconds, out string saved)
        {
            DxfDatabase database = DxfDatabase.Open(new MemoryStream(drawing));
            var watch = Stopwatch.StartNew();
            DxfRepairReport report = database.Audit(true);
            Assert.True(watch.Elapsed.TotalSeconds < seconds, "The audit took " + watch.Elapsed);
            var stream = new MemoryStream();
            database.Save(stream);
            saved = Encoding.UTF8.GetString(stream.ToArray());
            return report;
        }

        [Fact]
        public void ThirtyThousandBrokenEntriesOfADictionary_AreTakenOutInOnePass()
        {
            byte[] drawing = Drawing(null, text =>
            {
                for (int i = 0; i < 30000; i++)
                {
                    Group(text, 3, "E" + i);

                    // Every third has no pointer, and one good entry stands among them.
                    if (i % 3 != 0)
                    {
                        Group(text, 350, (0x500000 + i).ToString("X"));
                    }
                }

                Group(text, 3, "GOOD");
                Group(text, 350, "C1");
                Group(text, 0, "DICTIONARY");
                Group(text, 5, "C1");
                Group(text, 330, "1A");
                Group(text, 100, "AcDbDictionary");
            });

            DxfRepairReport report = Audited(drawing, 20.0, out string saved);

            Assert.Equal(30000, report.Repairs.Count(r => r.Kind == DxfRepairKind.BrokenDictionaryEntry && r.IsFixed));
            Assert.DoesNotContain("\nE1\n", saved.Replace("\r", string.Empty));
            Assert.Contains("\nGOOD\n350\nC1\n", saved.Replace("\r", string.Empty).Replace(" ", string.Empty));
        }

        [Fact]
        public void ThirtyThousandBadNumbersOfARecord_AreSetInOnePass()
        {
            byte[] drawing = Drawing(
                text =>
                {
                    Group(text, 0, "LWPOLYLINE");
                    Group(text, 5, "100");
                    Group(text, 100, "AcDbEntity");
                    Group(text, 8, "0");
                    Group(text, 100, "AcDbPolyline");
                    Group(text, 90, 30000);
                    Group(text, 70, 0);

                    for (int i = 0; i < 30000; i++)
                    {
                        Group(text, 10, "abc");
                        Group(text, 20, i);
                    }
                },
                null
            );

            DxfRepairReport report = Audited(drawing, 20.0, out string saved);

            Assert.Equal(30000, report.Repairs.Count(r => r.Kind == DxfRepairKind.BadNumber && r.IsFixed));
            Assert.DoesNotContain("abc", saved);
        }

        [Fact]
        public void NinetyThousandRecordsOfNoOwner_AreRecoveredInOnePass()
        {
            byte[] drawing = Drawing(null, text =>
            {
                for (int i = 0; i < 90000; i++)
                {
                    Group(text, 0, "XRECORD");
                    Group(text, 5, (0x1000 + i).ToString("X"));
                    Group(text, 330, "FFFFF0");
                    Group(text, 100, "AcDbXrecord");
                    Group(text, 1, "x");
                }
            });

            var watch = Stopwatch.StartNew();
            DxfDatabase.Recover(new MemoryStream(drawing), out DxfRepairReport report);

            Assert.True(watch.Elapsed.TotalSeconds < 30.0, "The recovery took " + watch.Elapsed);
            Assert.Equal(90000, report.Repairs.Count(r => r.Kind == DxfRepairKind.BadOwner && r.IsFixed));
        }
    }
}
