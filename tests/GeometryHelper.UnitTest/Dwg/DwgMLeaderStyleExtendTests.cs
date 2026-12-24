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

        /// <summary>
        /// A DXF of R2013 or later with no 298 is read by AutoCAD 2021 as 1, whatever the round trip record says: what an older
        /// drawing says, 0 with no record, has to be in the style itself.
        /// </summary>
        [Theory]
        [InlineData("AC1015", "AC1032", false)]
        [InlineData("AC1015", "AC1027", true)]
        [InlineData("AC1021", "AC1027", false)]
        [InlineData("AC1024", "AC1032", false)]
        [InlineData("AC1024", "AC1032", true)]
        public void AStyleOfAnOlderDrawing_SavedFromR2013_SaysInItselfWhetherItExtends(
            string older,
            string later,
            bool extend
        )
        {
            (DxfDatabase db, string handle) = Drawing(extend);
            byte[] old = SavedAs(db, older);
            string value = extend ? "1" : "0";

            Assert.Equal(value, Extend(SavedAs(DxfDatabase.Open(new MemoryStream(old)), later), handle).Style);
            Assert.Equal(
                value,
                Extend(DwgReader.ToDxf(DwgWriter.ToDwg(Encoding.UTF8.GetString(old), later)), handle).Style
            );
        }

        [Theory]
        [InlineData("AC1015", true)]
        [InlineData("AC1024", true)]
        [InlineData("AC1024", false)]
        [InlineData("AC1032", true)]
        [InlineData("AC1032", false)]
        public void TheProperty_SaysWhatTheDrawingKeeps(string version, bool extend)
        {
            (DxfDatabase db, string handle) = Drawing(extend);
            DxfDatabase read = DxfDatabase.Open(new MemoryStream(SavedAs(db, version)));

            Assert.Equal(extend, ((DxfMLeaderStyle)read.MLeaderStyleDictionary.GetAt("Reach")).ExtendLeaderToText);
        }

        [Fact]
        public void AStyleOfR2018WithNo298_ExtendsAsAutoCadReadsIt()
        {
            (DxfDatabase db, string handle) = Drawing(false);
            string text = Encoding.UTF8.GetString(SavedAs(db, "AC1032")).Replace("\r\n", "\n");
            string without = System.Text.RegularExpressions.Regex.Replace(text, "\n *298\n *0\n", "\n");
            Assert.NotEqual(text, without);
            DxfDatabase read = DxfDatabase.Open(new MemoryStream(Encoding.UTF8.GetBytes(without)));

            Assert.True(((DxfMLeaderStyle)read.MLeaderStyleDictionary.GetAt("Reach")).ExtendLeaderToText);
            Assert.Equal("1", Extend(DwgReader.ToDxf(DwgWriter.ToDwg(without, "AC1032")), handle).Style);
        }

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void FromR2013_TheStyleHoldsItItself(string version)
        {
            (DxfDatabase db, string handle) = Drawing(true);

            Assert.Equal("1", Extend(SavedAs(db, version), handle).Style);
        }

        // ---- the multileader itself, its last 295 -----------------------------------------------------------------------------------

        private const string OwnMark = "ACAD_ROUNDTRIP_2012_MLEADER";

        /// <summary>A drawing of R2018 with a multileader that does not run its leaders on to its words, then one that does.</summary>
        private static DxfDatabase Leaders()
        {
            DxfDatabase db = Drawing(false).Database;
            db.MLeaderStyleDictionary.SetAt("Standard", new DxfMLeaderStyle());

            foreach (bool extend in new[] { false, true })
            {
                var leader = new DxfMLeader();
                db.ModelSpace.AppendEntity(leader);
                leader.MText = new DxfMText { Contents = "ABC", TextHeight = 2.5 };
                leader.TextLocation = new GeometryHelper.Geometry.GeoPoint3(100, extend ? 50 : 0, 0);
                leader.ExtendLeaderToText = extend;
            }

            return db;
        }

        // What each multileader ends with after the attachment types of its text (273): its 295, null where it has none.
        private static string[] Own(byte[] dxf) =>
            DwgAnswerKey
                .Parse(dxf)
                .Where(r => r.Type == "MULTILEADER")
                .Select(r => r.Groups.SkipWhile(g => g.Key != 301 || g.Value.Trim() != "}").ToList())
                .Select(own => own.Where(g => g.Key == 295).Select(g => g.Value.Trim()).SingleOrDefault())
                .ToArray();

        private static bool[] Said(byte[] dxf) =>
            DxfDatabase
                .Open(new MemoryStream(dxf))
                .ModelSpace.OfType<DxfMLeader>()
                .Select(leader => leader.ExtendLeaderToText)
                .ToArray();

        /// <summary>
        /// AutoCAD 2021 keeps a 295 of 1 in ACAD_ROUNDTRIP_2012_MLEADER under the multileader in a drawing of R2010 or older,
        /// and reads 0 from one without it, but 1 from a multileader of R2013 or later with no 295.
        /// </summary>
        [Theory]
        [InlineData("AC1015", "AC1032")]
        [InlineData("AC1018", "AC1027")]
        [InlineData("AC1021", "AC1032")]
        [InlineData("AC1024", "AC1027")]
        [InlineData("AC1024", "AC1032")]
        public void AMultileader_KeepsWhetherItExtends_ThroughAnOlderVersion(string older, string later)
        {
            DxfDatabase db = Leaders();
            byte[] dxf = SavedAs(db, older);
            byte[] dwg = DwgReader.ToDxf(DwgWriter.ToDwg(Encoding.UTF8.GetString(SavedAs(db, "AC1032")), older));

            foreach (byte[] old in new[] { dxf, dwg })
            {
                Assert.Equal(new string[] { null, null }, Own(old));
                DwgAnswerKey.Record kept = Assert.Single(DwgAnswerKey.Parse(old), r =>
                    r.Type == "XRECORD" && r.Groups.Any(g => g.Key == 102 && g.Value.Trim() == OwnMark)
                );
                Assert.Equal("1", kept.Groups.Single(g => g.Key == 295).Value.Trim());
                Assert.Equal(new[] { false, true }, Said(old));

                string text = Encoding.UTF8.GetString(old);
                Assert.Equal(new[] { "0", "1" }, Own(SavedAs(DxfDatabase.Open(new MemoryStream(old)), later)));
                Assert.Equal(new[] { "0", "1" }, Own(DwgReader.ToDxf(DwgWriter.ToDwg(text, later))));
            }
        }

        [Fact]
        public void AMultileaderChangedSince_IsGivenWhatItSaysNow()
        {
            DxfDatabase db = DxfDatabase.Open(
                new MemoryStream(SavedAs(DxfDatabase.Open(new MemoryStream(SavedAs(Leaders(), "AC1024"))), "AC1032"))
            );
            db.ModelSpace.OfType<DxfMLeader>().Last().ExtendLeaderToText = false;

            Assert.Equal(new[] { false, false }, Said(SavedAs(db, "AC1024")));
        }
    }
}
