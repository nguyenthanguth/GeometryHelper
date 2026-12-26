using System.IO;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An associative network in the form of R2013 (at the version 2) in a drawing of R2010 takes the form of its version when
    /// it is saved, as AutoCAD 2021 writes it (version 1, without the four numbers the version 2 adds; check g10).
    /// </summary>
    public class DxfAssocNetworkOfBefore2013Tests
    {
        [Fact]
        public void ANetworkOfR2013_InADrawingOfR2010_IsSavedInItsForm()
        {
            var db = new DxfDatabase("AC1024");
            db.NamedObjectsDictionary.Add("NET", "ACDBASSOCNETWORK", b =>
            {
                b.Group(100, "AcDbAssocAction");
                b.Group(90, "2");
                b.Group(90, "0");
                b.Group(330, "0");
                b.Group(360, "0");
                b.Group(90, "0");

                for (int i = 0; i < 6; i++)
                {
                    b.Group(90, "0");
                }

                b.Group(100, "AcDbAssocNetwork");

                for (int i = 0; i < 4; i++)
                {
                    b.Group(90, "0");
                }
            });
            string saved;

            using (var stream = new MemoryStream())
            {
                db.Save(stream, "AC1024");
                saved = System.Text.Encoding.UTF8.GetString(stream.ToArray()).Replace("\r", string.Empty);
            }

            string record = saved.Substring(
                saved.IndexOf("\nACDBASSOCNETWORK\n", saved.IndexOf("\nOBJECTS\n"), System.StringComparison.Ordinal)
            );
            record = record.Substring(0, record.IndexOf("\n  0\n", 1, System.StringComparison.Ordinal));
            string own = record.Substring(record.IndexOf("AcDbAssocAction", System.StringComparison.Ordinal));
            own = own.Substring(0, own.IndexOf("AcDbAssocNetwork", System.StringComparison.Ordinal));

            Assert.Matches(new Regex(@"^AcDbAssocAction\n 90\n +1\n"), own);
            Assert.Equal(5, Regex.Matches(own, @"\n 90\n").Count);
        }
    }
}
