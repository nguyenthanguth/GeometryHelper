using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// An application that stands twice in the extended data of one object. AutoCAD 2021 refuses a DWG that holds it so
    /// (ErrorStatus=53); of a DXF that holds it so it takes the last copy, after the other applications, and none where the
    /// last is empty (read back from AutoCAD 2021 by accoreconsole).
    /// </summary>
    public class DwgXDataOfOneApplicationTests
    {
        /// <summary>A circle whose extended data is the groups given, written into the text of the DXF as a file may hold them.</summary>
        private static DxfDatabase Circle(params (int Code, string Value)[] data)
        {
            var database = new DxfDatabase("AC1032");
            var circle = new DxfCircle(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), 5);
            database.ModelSpace.AppendEntity(circle);
            circle.XData = new[] { new DxfTypedValue(1001, "MARK"), new DxfTypedValue(1000, "mark") };
            database.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0))
                {
                    XData = new[] { new DxfTypedValue(1001, "APP"), new DxfTypedValue(1000, "0") },
                }
            );
            string text = database.ToText().Replace("\r\n", "\n");
            const string Mark = "1001\nMARK\n1000\nmark\n";
            Assert.Contains(Mark, text);
            string written = string.Concat(data.Select(g => g.Code + "\n" + g.Value + "\n"));
            return DxfDatabase.Parse(text.Replace(Mark, written));
        }

        private static string[] Data(DxfDatabase database) =>
            database.ModelSpace.OfType<DxfCircle>().Single().XData.Select(g => g.TypeCode + "=" + g.Value).ToArray();

        /// <summary>A drawing of one solid HATCH whose extended data is the groups given, written into the text of the DXF.</summary>
        private static string HatchText(params (int Code, string Value)[] data)
        {
            var database = new DxfDatabase("AC1032");
            var hatch = new DxfHatch();
            database.ModelSpace.AppendEntity(hatch);
            hatch.AppendLoop(
                DxfHatchLoopTypes.External,
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(10, 10) },
                new[] { 0.0, 0.0, 0.0 }
            );
            hatch.XData = new[] { new DxfTypedValue(1001, "MARK"), new DxfTypedValue(1000, "mark") };

            // The applications named are listed in the drawing by an object that has them.
            database.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0))
                {
                    XData = new[] { new DxfTypedValue(1001, "APP"), new DxfTypedValue(1000, "0") },
                }
            );
            string text = database.ToText().Replace("\r\n", "\n");
            const string Mark = "1001\nMARK\n1000\nmark\n";
            Assert.Contains(Mark, text);
            return text.Replace(Mark, string.Concat(data.Select(g => g.Code + "\n" + g.Value + "\n")));
        }

        /// <summary>Data doubled as OpenCAD2D 3.0.0 to 4.1.0 left it after an edit: the new values first, the old after.</summary>
        private static readonly (int, string)[] Edited =
        {
            (1001, "APP"),
            (1000, "colour 2"),
            (1001, "ACAD"),
            (1010, "0.0"),
            (1020, "0.0"),
            (1030, "0.0"),
            (1001, "app"),
            (1000, "colour 3"),
            (1001, "ACAD"),
            (1010, "13.0"),
            (1020, "7.0"),
            (1030, "0.0"),
        };

        private static readonly string[] First =
        {
            "1001=APP",
            "1000=colour 2",
            "1001=ACAD",
            "1010=0.0",
            "1020=0.0",
            "1030=0.0",
        };

        private static string[] HatchData(DxfDatabase database) =>
            database.ModelSpace.OfType<DxfHatch>().Single().XData.Select(g => g.TypeCode + "=" + g.Value).ToArray();

        [Fact]
        public void AHatchHoldingAnApplicationTwice_IsReadWithTheFirstCopyAlone_AndSavedSoAsDxf()
        {
            DxfDatabase database = DxfDatabase.Parse(HatchText(Edited));

            Assert.Equal(First, HatchData(database));
            string saved = database.ToText();
            Assert.DoesNotContain("colour 3", saved);
            Assert.DoesNotContain("13.0", saved.Substring(saved.IndexOf("colour 2", StringComparison.Ordinal)));
            Assert.Equal(First, HatchData(DxfDatabase.Parse(saved)));
        }

        [Fact]
        public void AHatchHoldingAnApplicationTwice_GoesThroughADwgWithTheFirstCopy()
        {
            Assert.Equal(First, HatchData(ThroughDwg(DxfDatabase.Parse(HatchText(Edited)))));
        }

        [Fact]
        public void TheDwgWriter_WritesTheFirstCopyOfAHatchDoubledSinceItWasOpened()
        {
            DxfDatabase database = DxfDatabase.Parse(HatchText((1001, "APP"), (1000, "colour 3")));
            DxfHatch hatch = database.ModelSpace.OfType<DxfHatch>().Single();
            int before = database.File.GroupsOf(hatch.Item).TakeWhile(g => g.TypeCode != 1001).Count();

            // The new copy goes before the one the record has, which ReplaceTail keeps.
            database.File.ReplaceTail(
                hatch.Item,
                before,
                new[] { new KeyValuePair<int, string>(1001, "APP"), new KeyValuePair<int, string>(1000, "colour 2") }
            );
            Assert.Equal(4, hatch.XData.Count);

            Assert.Equal(new[] { "1001=APP", "1000=colour 2" }, HatchData(ThroughDwg(database)));
        }

        [Fact]
        public void ADrawingWithNothingDoubledOnAHatch_IsSavedByteForByte()
        {
            string once = HatchText((1001, "APP"), (1000, "a"), (1001, "ACAD"), (1000, "b"));
            string onTheCircle = Circle((1001, "APP"), (1000, "old"), (1001, "APP"), (1000, "new")).ToText();

            Assert.Equal(once, DxfDatabase.Parse(once).ToText());
            Assert.Equal(onTheCircle, DxfDatabase.Parse(onTheCircle).ToText());
        }

        [Fact]
        public void TheDwgWriter_KeepsTheLastCopyThatCanBeWritten()
        {
            var data = new List<(int, string)> { (1001, "APP"), (1000, "small"), (1001, "APP") };

            // 70 strings of 255 letters are over the 32 767 bytes a block of a DWG holds.
            data.AddRange(Enumerable.Repeat((1000, new string('x', 255)), 70));

            Assert.Equal(new[] { "1001=APP", "1000=small" }, Data(ThroughDwg(Circle(data.ToArray()))));
        }

        private static DxfDatabase ThroughDwg(DxfDatabase database)
        {
            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(database, stream);
                return DxfDatabase.Parse(System.Text.Encoding.UTF8.GetString(DwgReader.ToDxf(stream.ToArray())));
            }
        }

        [Theory]
        [InlineData("APP")]
        [InlineData("app")]
        public void TheDwgWriter_WritesAnApplicationGivenTwiceOnce_AsTheLastCopyAfterTheOthers(string again)
        {
            DxfDatabase database = Circle(
                (1001, "APP"),
                (1000, "old"),
                (1001, "ACAD"),
                (1000, "x"),
                (1001, again),
                (1000, "new")
            );

            Assert.Equal(new[] { "1001=ACAD", "1000=x", "1001=APP", "1000=new" }, Data(ThroughDwg(database)));
        }

        [Fact]
        public void TheDwgWriter_GivesNoDataOfAnApplicationWhoseLastCopyIsEmpty()
        {
            DxfDatabase database = Circle((1001, "APP"), (1000, "old"), (1001, "APP"));

            Assert.Empty(Data(ThroughDwg(database)));
        }

        [Fact]
        public void SettingAnApplication_TakesOutEveryOtherCopyOfIt()
        {
            DxfDatabase database = Circle(
                (1001, "APP"),
                (1000, "old"),
                (1001, "ACAD"),
                (1000, "x"),
                (1001, "APP"),
                (1000, "older")
            );
            DxfCircle circle = database.ModelSpace.OfType<DxfCircle>().Single();

            circle.XData = new[] { new DxfTypedValue(1001, "APP"), new DxfTypedValue(1000, "new") };

            Assert.Equal(new[] { "1001=APP", "1000=new", "1001=ACAD", "1000=x" }, Data(database));
        }

        [Fact]
        public void RemovingAnApplication_TakesOutEveryCopyOfIt()
        {
            DxfDatabase database = Circle(
                (1001, "APP"),
                (1000, "old"),
                (1001, "ACAD"),
                (1000, "x"),
                (1001, "APP"),
                (1000, "older")
            );
            DxfCircle circle = database.ModelSpace.OfType<DxfCircle>().Single();

            circle.XData = new[] { new DxfTypedValue(1001, "APP") };

            Assert.Equal(new[] { "1001=ACAD", "1000=x" }, Data(database));
        }
    }
}
