using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An attribute of several lines whose words change slant (<c>\Q</c>), saved to R2000: the fonts measure its lines, each
    /// run of one slant a text of its own with that slant (51), as AutoCAD 2021 saves one.
    /// </summary>
    public class DxfMTextAttributeSlantTests
    {
        [Fact]
        public void ItsLinesAreMeasuredAndTheSlantedRunKeepsItsSlant()
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-slant-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "gh.ttf"), TrueTypeFile.Font(TrueTypeFile.Letters()));
                var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
                db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "GH", FileName = "gh.ttf" });
                var definition = new DxfAttributeDefinition
                {
                    Tag = "SLANT",
                    Height = 7.0,
                    TextStyleName = "GH",
                };
                db.ModelSpace.AppendEntity(definition);
                definition.IsMTextAttributeDefinition = true;
                definition.MTextAttributeDefinition = new DxfMText
                {
                    Contents = "A\\PA{\\Q15;A}",
                    TextHeight = 7.0,
                    TextStyleName = "GH",
                    Attachment = DxfAttachmentPoint.TopCenter,
                };
                definition.UpdateMTextAttributeDefinition();

                var stream = new MemoryStream();
                IReadOnlyList<string> said = db.Save(stream, "AC1015");
                string text = Encoding.UTF8.GetString(stream.ToArray());

                Assert.DoesNotContain(said, line => line.Contains("no font"));
                Assert.Contains("SLANT_003", text);
                // The one group 51 of fifteen degrees: that of the slanted run's text.
                Assert.Single(Regex.Matches(text, @"\n 51\r?\n([^\r\n]+)").Cast<Match>(), m =>
                    Math.Abs(double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) - 15.0)
                    < 1E-9
                );
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
