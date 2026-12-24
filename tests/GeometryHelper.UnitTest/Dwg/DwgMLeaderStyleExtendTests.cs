using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Whether a leader runs on to the words (298 of a multileader style) before R2013, which has no group for it: AutoCAD 2021
    /// keeps a 298 of 1 in a round trip record of the style's extension dictionary (ACAD_ROUNDTRIP_2012_MLEADER_STYLE), and
    /// reads 0 from a drawing without it; its own DXF of R2018 holds the record and no 298 in the style.
    /// </summary>
    public class DwgMLeaderStyleExtendTests
    {
        private const string Mark = "ACAD_ROUNDTRIP_2012_MLEADER_STYLE";

        private static (DxfDatabase Database, string Handle) Drawing(bool extend)
        {
            var db = new DxfDatabase("AC1032");

            if (db.MLeaderStyleDictionary == null)
            {
                db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            }

            db.MLeaderStyleDictionary.SetAt("Reach", new DxfMLeaderStyle { ExtendLeaderToText = extend });
            return (db, db.MLeaderStyleDictionary.GetAt("Reach").Handle);
        }

        private static byte[] SavedAs(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream, version);
                return stream.ToArray();
            }
        }

        // The 298 of the style itself and that of its round trip record, null where it holds none.
        private static (string Style, string Kept) Extend(byte[] dxf, string handle)
        {
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(dxf);
            DwgAnswerKey.Record style = records.Single(r =>
                r.Type == "MLEADERSTYLE" && r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == handle)
            );
            DwgAnswerKey.Record dictionary = Named(style.Groups.FirstOrDefault(g => g.Key == 360).Value);
            DwgAnswerKey.Record kept =
                dictionary == null ? null : Named(dictionary.Groups.FirstOrDefault(g => g.Key == 360).Value);

            return (
                Value(style),
                kept != null && kept.Groups.Any(g => g.Key == 102 && g.Value.Trim() == Mark) ? Value(kept) : null
            );

            DwgAnswerKey.Record Named(string named) =>
                named == null
                    ? null
                    : records.FirstOrDefault(r => r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == named.Trim()));

            string Value(DwgAnswerKey.Record record) =>
                record.Groups.Where(g => g.Key == 298).Select(g => g.Value.Trim()).FirstOrDefault();
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        public void AStyleThatExtendsItsLeaders_KeepsItInARoundTripRecordBeforeR2013(string version)
        {
            (DxfDatabase db, string handle) = Drawing(true);
            byte[] dxf = SavedAs(db, version);

            Assert.Equal((null, "1"), Extend(dxf, handle));
            Assert.Equal(
                (null, "1"),
                Extend(
                    DwgReader.ToDxf(DwgWriter.ToDwg(Encoding.UTF8.GetString(SavedAs(db, "AC1032")), version)),
                    handle
                )
            );

            // Saved in R2018 again, the record is still there, and a DWG of R2018 has the value in the style.
            string up = Encoding.UTF8.GetString(SavedAs(DxfDatabase.Open(new MemoryStream(dxf)), "AC1032"));
            Assert.Equal("1", Extend(DwgReader.ToDxf(DwgWriter.ToDwg(up, "AC1032")), handle).Style);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1024")]
        public void AStyleThatDoesNotExtendItsLeaders_IsGivenNoRecord(string version)
        {
            (DxfDatabase db, string handle) = Drawing(false);

            Assert.Equal((null, null), Extend(SavedAs(db, version), handle));
        }

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void FromR2013_TheStyleHoldsItItself(string version)
        {
            (DxfDatabase db, string handle) = Drawing(true);

            Assert.Equal("1", Extend(SavedAs(db, version), handle).Style);
        }
    }
}
