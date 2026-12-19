using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The attribute <c>vertedge-sys-attrib</c> that AutoCAD 2021 gives a vertex where a solid touches itself at a point (two
    /// spheres side by side, a sphere resting on a box), which no grammar of the SAT placed: a 3DSOLID read from R2000 (ACIS
    /// 4.00) and saved as R2018 was left out of the file. AutoCAD keeps the attribute in every version: pointers alone in
    /// R2000 and R2004 (the vertex, the count of edges, then one pointer for each), and from R2007 a whole number after each
    /// pointer, the end of that edge the vertex stands at (0 or 1; 2 for no edge, and for every edge where the data comes
    /// from ACIS 4.00, which does not tell it). The bodies are AutoCAD 2021's own DXF of two spheres of radius 50 whose
    /// centres are 100 apart, united, saved as R2000, and read from R2000 and saved as R2004, R2007, R2010 and R2018.
    /// </summary>
    public class DwgSatVertexEdgeTests
    {
        private const string Attribute400 = "vertedge-sys-attrib $-1 $-1 $-1 $16 4 $15 $14 $-1 $-1 #";
        private const string Attribute208 = "vertedge-sys-attrib $-1 -1 $-1 $-1 $17 4 $16 $15 $-1 $-1 #";
        private const string Attribute215 = "vertedge-sys-attrib $-1 -1 $-1 $-1 $17 4 $16 2 $15 2 $-1 2 $-1 2 #";

        private static string Joined(IEnumerable<string> lines) => string.Join("\n", lines) + "\n";

        private static byte[] Bytes(string[] hex)
        {
            string all = string.Concat(hex);
            var bytes = new byte[all.Length / 2];

            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = byte.Parse(all.Substring(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }

            return bytes;
        }

        [Theory]
        [InlineData("AC1018", 208)]
        [InlineData("AC1021", 212)]
        [InlineData("AC1024", 215)]
        public void TwoSpheresTouching_ReadFromR2000AndTurnedIntoR2004ToR2010_AreTheSatAutoCadWritesOfThem(
            string version,
            int answer
        )
        {
            string[] key =
                answer == 208 ? TwoSpheres208
                : answer == 212 ? TwoSpheres212
                : TwoSpheres215;

            Assert.Equal(Joined(key), DwgSat.ToSat(TwoSpheres400, AcisFormat.For(version)));
        }

        [Fact]
        public void TwoSpheresTouching_ReadFromR2000AndTurnedIntoR2018_AreTheSabAutoCadWritesOfThem()
        {
            byte[] sab = DwgSat.ToSab(TwoSpheres400, AcisFormat.For("AC1032"), "Sat Dec 19 22:06:00 2026");

            Assert.NotNull(sab);
            Assert.Equal(Bytes(TwoSpheresSab), sab);
        }

        [Fact]
        public void TwoSpheresTouching_ReadFromR2000AndTurnedIntoR2013_KeepTheirAttributeInTheSab()
        {
            byte[] sab = DwgSat.ToSab(TwoSpheres400, AcisFormat.For("AC1027"), string.Empty);

            Assert.NotNull(sab);
            Assert.Contains("vertedge-sys-attrib", DwgSat.ToSat(sab, AcisFormat.For("AC1024")));
        }

        [Fact]
        public void TheSabOfR2018_OfTwoSpheresTouching_IsReadIntoTheSatOfR2010()
        {
            string sat = DwgSat.ToSat(Bytes(TwoSpheresSab), AcisFormat.For("AC1024"));

            Assert.NotNull(sat);
            Assert.Equal(Joined(TwoSpheres215), sat);
        }

        [Theory]
        [InlineData(208)]
        [InlineData(212)]
        [InlineData(215)]
        public void TwoSpheresTouching_OfEveryVersion_TurnedIntoR2000_AreTheSatAutoCadWritesOfThem(int version)
        {
            string[] from =
                version == 208 ? TwoSpheres208
                : version == 212 ? TwoSpheres212
                : TwoSpheres215;

            Assert.Equal(Joined(TwoSpheres400), DwgSat.ToSat(from, AcisFormat.For("AC1015")));
        }

        [Fact]
        public void TwoSpheresTouching_GoingToR2018AndBackToR2000_AreTheSatTheyHad()
        {
            byte[] sab = DwgSat.ToSab(TwoSpheres400, AcisFormat.For("AC1032"), string.Empty);

            Assert.Equal(Joined(TwoSpheres400), DwgSat.ToSat(sab, AcisFormat.For("AC1015")));
        }

        [Fact]
        public void ABodyWithoutTheAttribute_IsTurnedAsBefore()
        {
            string[] plain = TwoSpheres400
                .Where(line => !line.StartsWith("vertedge", StringComparison.Ordinal))
                .ToArray();
            plain[0] = "400 18 1 0          ";
            // The vertex names the attribute as its first pointer; with none it names no attribute.
            plain[Array.FindIndex(plain, line => line.StartsWith("vertex ", StringComparison.Ordinal))] =
                "vertex $-1 $-1 $17 #";

            string made = DwgSat.ToSat(plain, AcisFormat.For("AC1024"));

            Assert.NotNull(made);
            Assert.DoesNotContain("vertedge", made);
            Assert.Contains("vertex $-1 -1 $-1 $-1 2 $18 #", made);
        }

        [Theory]
        [InlineData("AC1021", 212)]
        [InlineData("AC1024", 215)]
        public void TwoSpheresTouching_OfR2004_GoingUp_AreTheSatAutoCadWritesOfThem(string version, int answer)
        {
            // The keys equal AutoCAD's native R2004, R2007 and R2010 files of the drawing once the attribute's ends are edited
            // to 0: the vertex that names no edge is 2, and each end of the attribute is that of the edge, 0 where it opens.
            string[] key = answer == 212 ? TwoSpheres212 : TwoSpheres215;
            string native = Joined(key).Replace("$16 2 $15 2 $-1 2 $-1 2", "$16 0 $15 0 $-1 2 $-1 2");

            Assert.Contains("$16 0 $15 0", native);
            Assert.Equal(native, DwgSat.ToSat(TwoSpheres208, AcisFormat.For(version)));
        }

        [Fact]
        public void TheEndsOfTheEdgesAtAVertex_GoingUpToR2007_AreTheEndTheVertexStandsAt()
        {
            // The numbers AutoCAD 2021 gives of two boxes touching at a corner: an edge that opens at the vertex 0, one that
            // closes there 1, and a pointer to no edge 2. The body is the least that holds an edge, its two vertices and the
            // attribute; the grammar places no more.
            string[] r2004 =
            {
                "20800 6 2 0          ",
                "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
                "25.39999999999999858 9.999999999999999547e-07 1.000000000000000036e-10 ",
                "asmheader $-1 -1 @13 226.0.0.65535 #",
                "edge $-1 -1 $-1 $2 -50 $3 50 $-1 $-1 forward @7 unknown #",
                "vertex $4 -1 $-1 $1 $5 #",
                "vertex $-1 -1 $-1 $1 $5 #",
                "vertedge-sys-attrib $-1 -1 $-1 $-1 $2 4 $1 $1 $-1 $-1 #",
                "point $-1 -1 $-1 1 2 3 #",
            };

            string opening = DwgSat.ToSat(r2004, AcisFormat.For("AC1024"));

            Assert.NotNull(opening);
            Assert.Contains("vertedge-sys-attrib $-1 -1 $-1 $-1 $2 4 $1 0 $1 0 $-1 2 $-1 2 #", opening);

            string[] closing = (string[])r2004.Clone();
            closing[5] = "vertex $-1 -1 $-1 $1 $5 #";
            closing[6] = "vertex $4 -1 $-1 $1 $5 #";
            closing[7] = "vertedge-sys-attrib $-1 -1 $-1 $-1 $3 4 $1 $1 $-1 $-1 #";
            string closed = DwgSat.ToSat(closing, AcisFormat.For("AC1024"));

            Assert.NotNull(closed);
            Assert.Contains("vertedge-sys-attrib $-1 -1 $-1 $-1 $3 4 $1 1 $1 1 $-1 2 $-1 2 #", closed);
        }

        [Theory]
        [InlineData("vertedge-sys-attrib $-1 $-1 $-1 $16 4 $15 $14 $-1 #")]
        [InlineData("vertedge-sys-attrib $-1 $-1 $-1 $16 4 $15 $14 $-1 $-1 $-1 #")]
        [InlineData("vertedge-sys-attrib $-1 $-1 $-1 $16 -1 #")]
        [InlineData("vertedge-sys-attrib $-1 $-1 $-1 16 4 $15 $14 $-1 $-1 #")]
        [InlineData("vertedge-sys-attrib $-1 $-1 $-1 $16 4 $15 7 $-1 $-1 #")]
        public void TheAttributeWhoseCountOfEdgesIsNotThePointersItHolds_RefusesTheData(string attribute)
        {
            string[] lines = TwoSpheres400.Select(line => line == Attribute400 ? attribute : line).ToArray();

            Assert.Null(DwgSat.ToSat(lines, AcisFormat.For("AC1024")));
        }

        /// <summary>The DXF of R2000 of a box and a region, the SAT of the box that of two spheres touching.</summary>
        private static string DxfWithTwoSpheres()
        {
            string[] text = DxfDatabase
                .Open(new System.IO.MemoryStream(DwgAnswerKey.Key("solids_AC1015"), false))
                .ToText()
                .Replace("\r", string.Empty)
                .Split('\n');
            int solid = Array.FindIndex(text, line => line.Trim() == "3DSOLID");
            int at = Array.FindIndex(text, solid, line => line.Trim() == "AcDbModelerGeometry");
            // The group 70 that follows holds the version of the data; the lines of the SAT come after it.
            int start = text[at + 1].Trim() == "70" ? at + 3 : at + 1;
            int end = start;

            while (text[end].Trim() == "1" || text[end].Trim() == "3")
            {
                end += 2;
            }

            var lines = new List<string>(text.Take(start));

            foreach (string line in TwoSpheres400)
            {
                lines.Add("  1");
                lines.Add(DxfUnknownEntity.Cipher(line));
            }

            lines.AddRange(text.Skip(end));
            return string.Join("\n", lines);
        }

        [Fact]
        public void ASolidOfR2000WithTheAttribute_IsWrittenAsR2018_AndReadBackAsTheSameSat()
        {
            byte[] dwg = DwgWriter.ToDwg(DxfWithTwoSpheres(), "AC1032", out IDictionary<string, int> leftOut);

            Assert.DoesNotContain("3DSOLID", leftOut.Keys);

            byte[] back = DwgReader.ToDxf(dwg);
            List<DwgAnswerKey.Record> solids = DwgAnswerKey
                .Parse(back)
                .Where(r => r.Section == "ENTITIES" && r.Type == "3DSOLID")
                .ToList();
            Assert.Single(solids);

            string handle = solids[0].Groups.First(g => g.Key == 5).Value.Trim();
            DwgAnswerKey.Record data = DwgAnswerKey
                .Parse(back)
                .Single(r =>
                    r.Section == "ACDSDATA"
                    && r.Type == "ACDSRECORD"
                    && r.Groups.Any(g => g.Key == 320 && g.Value.Trim() == handle)
                );
            string hex = string.Concat(data.Groups.Where(g => g.Key == 310).Select(g => g.Value.Trim()));
            var sab = new byte[
                int.Parse(data.Groups.First(g => g.Key == 94).Value.Trim(), CultureInfo.InvariantCulture)
            ];

            for (int i = 0; i < sab.Length; i++)
            {
                sab[i] = byte.Parse(hex.Substring(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }

            Assert.Equal(Joined(TwoSpheres215), DwgSat.ToSat(sab, AcisFormat.For("AC1024")));
        }

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ASolidOfR2000WithTheAttribute_SavedAsADxfOfR2013OrR2018_IsKept(string version)
        {
            DxfDatabase db = DxfDatabase.Open(new System.IO.MemoryStream(Encoding.UTF8.GetBytes(DxfWithTwoSpheres())));

            using (var stream = new System.IO.MemoryStream())
            {
                IReadOnlyList<string> said = db.Save(stream, version);
                string saved = Encoding.UTF8.GetString(stream.ToArray());

                Assert.Empty(said);
                Assert.Contains("3DSOLID", saved);
                Assert.Contains("ACDSDATA", saved);
            }
        }

        [Fact]
        public void TheAttributesOfTheKeys_AreTheOnesTheseTestsRestOn()
        {
            Assert.Contains(Attribute400, TwoSpheres400);
            Assert.Contains(Attribute208, TwoSpheres208);
            Assert.Contains(Attribute215, TwoSpheres215);
        }

        #region AutoCAD's own data

        private static readonly string[] TwoSpheres400 =
        {
            "400 19 1 0          ",
            "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
            "25.39999999999999858 9.999999999999999547e-07 1.000000000000000036e-10 ",
            "body $-1 $1 $-1 $2 #",
            "lump $-1 $-1 $3 $0 #",
            "transform $-1 1 0 0 0 1 0 0 0 1 100 0 0 1 no_rotate no_reflect no_shear #",
            "shell $-1 $-1 $-1 $4 $-1 $1 #",
            "face $5 $6 $7 $3 $-1 $8 forward single #",
            "persubent-acadSolidHistory-attrib $-1 $-1 $-1 $4 1 1 1 0 #",
            "face $9 $-1 $10 $3 $-1 $11 forward single #",
            "loop $-1 $-1 $12 $4 #",
            "sphere-surface $-1 -100 0 0 50 1 0 0 0 0 1 forward_v I I I I #",
            "persubent-acadSolidHistory-attrib $-1 $-1 $-1 $6 1 2 1 0 #",
            "loop $-1 $-1 $13 $6 #",
            "sphere-surface $-1 0 0 0 50 1 0 0 0 0 1 forward_v I I I I #",
            "coedge $-1 $12 $12 $-1 $14 forward $7 $-1 #",
            "coedge $-1 $13 $13 $-1 $15 forward $10 $-1 #",
            "edge $-1 $16 $16 $12 $-1 forward #",
            "edge $-1 $16 $16 $13 $-1 forward #",
            "vertex $17 $-1 $18 #",
            "vertedge-sys-attrib $-1 $-1 $-1 $16 4 $15 $14 $-1 $-1 #",
            "point $-1 -50 0 0 #",
        };

        private static readonly string[] TwoSpheres208 =
        {
            "20800 20 2 0          ",
            "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
            "25.39999999999999858 9.999999999999999547e-07 1.000000000000000036e-10 ",
            "asmheader $-1 -1 @13 226.0.0.65535 #",
            "body $-1 -1 $-1 $2 $-1 $3 #",
            "lump $-1 -1 $-1 $-1 $4 $1 #",
            "transform $-1 -1 1 0 0 0 1 0 0 0 1 100 0 0 1 no_rotate no_reflect no_shear #",
            "shell $-1 -1 $-1 $-1 $-1 $5 $-1 $2 #",
            "face $6 -1 $-1 $7 $8 $4 $-1 $9 forward single #",
            "persubent-acadSolidHistory-attrib $-1 -1 $-1 $-1 $5 1 1 1 0 #",
            "face $10 -1 $-1 $-1 $11 $4 $-1 $12 forward single #",
            "loop $-1 -1 $-1 $-1 $13 $5 #",
            "sphere-surface $-1 -1 $-1 -100 0 0 50 1 0 0 0 0 1 forward_v I I I I #",
            "persubent-acadSolidHistory-attrib $-1 -1 $-1 $-1 $7 1 2 1 0 #",
            "loop $-1 -1 $-1 $-1 $14 $7 #",
            "sphere-surface $-1 -1 $-1 0 0 0 50 1 0 0 0 0 1 forward_v I I I I #",
            "coedge $-1 -1 $-1 $13 $13 $-1 $15 forward $8 $-1 #",
            "coedge $-1 -1 $-1 $14 $14 $-1 $16 forward $11 $-1 #",
            "edge $-1 -1 $-1 $17 1 $17 0 $13 $-1 forward @7 unknown #",
            "edge $-1 -1 $-1 $17 1 $17 0 $14 $-1 forward @7 unknown #",
            "vertex $18 -1 $-1 $-1 $19 #",
            "vertedge-sys-attrib $-1 -1 $-1 $-1 $17 4 $16 $15 $-1 $-1 #",
            "point $-1 -1 $-1 -50 0 0 #",
        };

        private static readonly string[] TwoSpheres212 =
        {
            "21200 20 2 26          ",
            "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
            "25.39999999999999858 9.999999999999999547e-07 1.000000000000000036e-10 ",
            "asmheader $-1 -1 @13 226.0.0.65535 #",
            "body $-1 -1 $-1 $2 $-1 $3 #",
            "lump $-1 -1 $-1 $-1 $4 $1 #",
            "transform $-1 -1 1 0 0 0 1 0 0 0 1 100 0 0 1 no_rotate no_reflect no_shear #",
            "shell $-1 -1 $-1 $-1 $-1 $5 $-1 $2 #",
            "face $6 -1 $-1 $7 $8 $4 $-1 $9 forward single #",
            "persubent-acadSolidHistory-attrib $-1 -1 $-1 $-1 $5 1 1 1 0 #",
            "face $10 -1 $-1 $-1 $11 $4 $-1 $12 forward single #",
            "loop $-1 -1 $-1 $-1 $13 $5 #",
            "sphere-surface $-1 -1 $-1 -100 0 0 50 1 0 0 0 0 1 forward_v I I I I #",
            "persubent-acadSolidHistory-attrib $-1 -1 $-1 $-1 $7 1 2 1 0 #",
            "loop $-1 -1 $-1 $-1 $14 $7 #",
            "sphere-surface $-1 -1 $-1 0 0 0 50 1 0 0 0 0 1 forward_v I I I I #",
            "coedge $-1 -1 $-1 $13 $13 $-1 $15 forward $8 $-1 #",
            "coedge $-1 -1 $-1 $14 $14 $-1 $16 forward $11 $-1 #",
            "edge $-1 -1 $-1 $17 1 $17 0 $13 $-1 forward @7 unknown #",
            "edge $-1 -1 $-1 $17 1 $17 0 $14 $-1 forward @7 unknown #",
            "vertex $18 -1 $-1 $-1 2 $19 #",
            "vertedge-sys-attrib $-1 -1 $-1 $-1 $17 4 $16 2 $15 2 $-1 2 $-1 2 #",
            "point $-1 -1 $-1 -50 0 0 #",
        };

        private static readonly string[] TwoSpheres215 =
        {
            "21500 20 2 24          ",
            "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
            "25.39999999999999858 9.999999999999999547e-07 1.000000000000000036e-10 ",
            "asmheader $-1 -1 @13 226.0.0.65535 #",
            "body $-1 -1 $-1 $2 $-1 $3 #",
            "lump $-1 -1 $-1 $-1 $4 $1 #",
            "transform $-1 -1 1 0 0 0 1 0 0 0 1 100 0 0 1 no_rotate no_reflect no_shear #",
            "shell $-1 -1 $-1 $-1 $-1 $5 $-1 $2 #",
            "face $6 -1 $-1 $7 $8 $4 $-1 $9 forward single #",
            "persubent-acadSolidHistory-attrib $-1 -1 $-1 $-1 $5 1 1 1 0 #",
            "face $10 -1 $-1 $-1 $11 $4 $-1 $12 forward single #",
            "loop $-1 -1 $-1 $-1 $13 $5 #",
            "sphere-surface $-1 -1 $-1 -100 0 0 50 1 0 0 0 0 1 forward_v I I I I #",
            "persubent-acadSolidHistory-attrib $-1 -1 $-1 $-1 $7 1 2 1 0 #",
            "loop $-1 -1 $-1 $-1 $14 $7 #",
            "sphere-surface $-1 -1 $-1 0 0 0 50 1 0 0 0 0 1 forward_v I I I I #",
            "coedge $-1 -1 $-1 $13 $13 $-1 $15 forward $8 $-1 #",
            "coedge $-1 -1 $-1 $14 $14 $-1 $16 forward $11 $-1 #",
            "edge $-1 -1 $-1 $17 1 $17 0 $13 $-1 forward @7 unknown #",
            "edge $-1 -1 $-1 $17 1 $17 0 $14 $-1 forward @7 unknown #",
            "vertex $18 -1 $-1 $-1 2 $19 #",
            "vertedge-sys-attrib $-1 -1 $-1 $-1 $17 4 $16 2 $15 2 $-1 2 $-1 2 #",
            "point $-1 -1 $-1 -50 0 0 #",
        };

        private static readonly string[] TwoSpheresSab =
        {
            "41534d2042696e61727946696c65341c57000000000000020000000400000007104175746f6465736b204175746f434144071441534d203232362e30",
            "2e302e3635353335204e540718536174204465632031392032323a30363a30302032303236066666666666663940068dedb5a0f7c6b03e06bbbdd7d9",
            "df7cdb3d0d0961736d6865616465720cffffffff04ffffffff070d3232362e302e302e3635353335110d04626f64790cffffffff04ffffffff0cffff",
            "ffff0c020000000cffffffff0c03000000110d046c756d700cffffffff04ffffffff0cffffffff0cffffffff0c040000000c01000000110d09747261",
            "6e73666f726d0cffffffff04ffffffff14000000000000f03f00000000000000000000000000000000140000000000000000000000000000f03f0000",
            "0000000000001400000000000000000000000000000000000000000000f03f1400000000000059400000000000000000000000000000000006000000",
            "000000f03f0b0b0b110d057368656c6c0cffffffff04ffffffff0cffffffff0cffffffff0cffffffff0c050000000cffffffff0c02000000110d0466",
            "6163650c0600000004ffffffff0cffffffff0c070000000c080000000c040000000cffffffff0c090000000b0b110e09706572737562656e740e1061",
            "636164536f6c6964486973746f72790d066174747269620cffffffff04ffffffff0cffffffff0cffffffff0c05000000040100000004010000000401",
            "0000000400000000110d04666163650c0a00000004ffffffff0cffffffff0cffffffff0c0b0000000c040000000cffffffff0c0c0000000b0b110d04",
            "6c6f6f700cffffffff04ffffffff0cffffffff0cffffffff0c0d0000000c05000000110e067370686572650d07737572666163650cffffffff04ffff",
            "ffff0cffffffff1300000000000059c00000000000000000000000000000000006000000000000494014000000000000f03f00000000000000000000",
            "0000000000001400000000000000000000000000000000000000000000f03f0b0b0b0b0b110e09706572737562656e740e1061636164536f6c696448",
            "6973746f72790d066174747269620cffffffff04ffffffff0cffffffff0cffffffff0c07000000040100000004020000000401000000040000000011",
            "0d046c6f6f700cffffffff04ffffffff0cffffffff0cffffffff0c0e0000000c07000000110e067370686572650d07737572666163650cffffffff04",
            "ffffffff0cffffffff1300000000000000000000000000000000000000000000000006000000000000494014000000000000f03f0000000000000000",
            "00000000000000001400000000000000000000000000000000000000000000f03f0b0b0b0b0b110d06636f656467650cffffffff04ffffffff0cffff",
            "ffff0c0d0000000c0d0000000cffffffff0c0f0000000b0c0800000004000000000cffffffff110d06636f656467650cffffffff04ffffffff0cffff",
            "ffff0c0e0000000c0e0000000cffffffff0c100000000b0c0b00000004000000000cffffffff110d04656467650cffffffff04ffffffff0cffffffff",
            "0c1100000006000000000000f03f0c110000000600000000000000000c0d0000000cffffffff0b0707756e6b6e6f776e110d04656467650cffffffff",
            "04ffffffff0cffffffff0c1100000006000000000000f03f0c110000000600000000000000000c0e0000000cffffffff0b0707756e6b6e6f776e110d",
            "067665727465780c1200000004ffffffff0cffffffff0cffffffff04020000000c13000000110e0876657274656467650e037379730d066174747269",
            "620cffffffff04ffffffff0cffffffff0cffffffff0c1100000004040000000c1000000004020000000c0f00000004020000000cffffffff04020000",
            "000cffffffff0402000000110d05706f696e740cffffffff04ffffffff0cffffffff1300000000000049c00000000000000000000000000000000011",
            "0e03456e640e026f660e0341534d0d0464617461",
        };

        #endregion
    }
}
