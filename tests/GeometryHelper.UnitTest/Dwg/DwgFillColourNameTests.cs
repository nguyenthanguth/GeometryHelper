using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The name of a colour of a book of the background of an MTEXT and of a colour of a hatch's gradient, 431 after its true
    /// colour (421) as AutoCAD 2021 writes it. A DWG lost it, and one of AutoCAD's gave it in 430, the entity's own colour's.
    /// </summary>
    public class DwgFillColourNameTests
    {
        private const string Name = "RAL CLASSIC$RAL 1018";

        private static string Drawing()
        {
            var db = new DxfDatabase("AC1032");
            var text = new DxfMText
            {
                Location = new GeoPoint3(10, 20, 0),
                TextHeight = 2.5,
                Contents = "words",
                BackgroundFill = true,
                BackgroundFillColor = DxfColor.FromRgb(249, 168, 0),
            };
            db.ModelSpace.AppendEntity(text);
            var hatch = new DxfHatch();
            hatch.AppendLoop(
                DxfHatchLoopTypes.Polyline,
                new[] { new GeoPoint2(0, 0), new GeoPoint2(50, 0), new GeoPoint2(50, 30), new GeoPoint2(0, 30) },
                new double[4]
            );
            db.ModelSpace.AppendEntity(hatch);
            hatch.SetGradient(DxfGradientPatternType.PreDefinedGradient, "LINEAR");
            hatch.SetGradientColors(
                new[]
                {
                    new DxfGradientColor(DxfColor.FromRgb(249, 168, 0), 0f),
                    new DxfGradientColor(DxfColor.FromRgb(20, 30, 40), 1f),
                }
            );

            string[] lines = db.ToText().Replace("\r\n", "\n").Split('\n');
            var made = new StringBuilder();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                made.Append(lines[i]).Append('\n').Append(lines[i + 1]).Append('\n');

                if (lines[i].Trim() == "421" && lines[i + 1].Trim() == "16361472")
                {
                    made.Append("431\n").Append(Name).Append('\n');
                }
            }

            return made.ToString();
        }

        private static List<string> Names(string dxf) =>
            DwgAnswerKey
                .Parse(Encoding.UTF8.GetBytes(dxf))
                .Where(r => r.Type == "MTEXT" || r.Type == "HATCH")
                .SelectMany(r =>
                    r.Groups.Where(g => g.Key == 430 || g.Key == 431).Select(g => r.Type + g.Key + g.Value)
                )
                .ToList();

        [Fact]
        public void TheNameOfAFillColour_IsKeptByADwgOfR2004OrLater()
        {
            string text = Drawing();
            var both = new[] { "MTEXT431" + Name, "HATCH431" + Name };
            Assert.Equal(both, Names(text));

            foreach (string version in new[] { "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" })
            {
                byte[] dwg = DwgWriter.ToDwg(text, version);
                Assert.Equal(both, Names(Encoding.UTF8.GetString(DwgReader.ToDxf(dwg))));
            }
        }

        [Fact]
        public void ADxfOfR2000_HasNoneOfThem()
        {
            using (var stream = new MemoryStream())
            {
                DxfDatabase.Parse(Drawing()).Save(stream, "AC1015");
                string old = Encoding.UTF8.GetString(stream.ToArray());
                Assert.Empty(Names(old));

                // An MTEXT keeps the name in its extended data there, in two, and has it again from R2004 on.
                Assert.Contains("RAL 1018", old);

                using (var later = new MemoryStream())
                {
                    DxfDatabase.Parse(old).Save(later, "AC1032");
                    Assert.Equal(new[] { "MTEXT431" + Name }, Names(Encoding.UTF8.GetString(later.ToArray())));
                }
            }
        }
    }
}
