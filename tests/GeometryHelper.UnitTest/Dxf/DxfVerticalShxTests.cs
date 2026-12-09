using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Vertical SHX text styles (<see cref="DxfTextStyleTableRecord.IsVertical"/>, group 70 bit 4): SHX opcode 14
    /// (vertical-only command flag), 2D vertical pen advance, text extents, alignment (<c>Realign</c> / <c>Align</c>),
    /// mirror readability, TrueType refusal, and byte-identical horizontal layout. All expected numbers were measured in
    /// AutoCAD 2021 headless <c>accoreconsole.exe</c>.
    /// </summary>
    public class DxfVerticalShxTests
    {
        private const double Near = 1E-6;
        private static readonly Tolerance Close = new Tolerance(1E-6, 1E-6);

        // Synthetic txt.shx-equivalent glyphs (above=6, below=2, modes=2):
        // Horizontal: 'A'/'B'/'H' ink [0..4] x [0..6] advance (6,0); '1' ink [0..2] x [0..6] advance (4,0);
        // 'g' ink [0..4] x [-2..4] advance (6,0); ' ' advance (6,0).
        // Vertical (opcode 14 applied): 'A' pointed apex (0,0) and shoulders (+-2,-4) ink [-2..2] x [-6..0] advance (0,-9);
        // 'B' and 'H' ink [-2..2] x [-6..0] advance (0,-9); '1' apex (0,0) and base [-1..1] at y=-6 advance (0,-9);
        // 'g' ink [-2..2] x [-6..0] advance (0,-9); ' ' advance (0,-8).
        private static Dictionary<int, byte[]> TxtDualLetters() =>
            new Dictionary<int, byte[]>
            {
                { ' ', new byte[] { 2, 0x60, 14, 8, 0xFA, 0xF8, 0 } },
                { '?', new byte[] { 2, 14, 8, 0xFE, 0xFA, 1, 0x64, 0x30, 2, 0x6C, 0x20, 14, 8, 0xFD, 0xFD, 0 } },
                {
                    '1',
                    new byte[]
                    {
                        2,
                        14,
                        8,
                        0xFF,
                        0xFA,
                        8,
                        1,
                        0,
                        1,
                        8,
                        0,
                        6,
                        2,
                        8,
                        0xFF,
                        0xFA,
                        1,
                        8,
                        2,
                        0,
                        2,
                        8,
                        2,
                        0,
                        14,
                        8,
                        0xFD,
                        0xFD,
                        0,
                    }
                },
                {
                    'A',
                    new byte[]
                    {
                        2,
                        14,
                        8,
                        0xFE,
                        0xFA,
                        1,
                        8,
                        0,
                        2,
                        8,
                        2,
                        4,
                        8,
                        2,
                        0xFC,
                        8,
                        0,
                        0xFE,
                        2,
                        8,
                        2,
                        0,
                        14,
                        8,
                        0xFC,
                        0xFD,
                        0,
                    }
                },
                { 'B', new byte[] { 2, 14, 8, 0xFE, 0xFA, 1, 0x64, 0x40, 2, 0x6C, 0x20, 14, 8, 0xFC, 0xFD, 0 } },
                {
                    'H',
                    new byte[]
                    {
                        2,
                        14,
                        8,
                        0xFE,
                        0xFA,
                        1,
                        8,
                        0,
                        6,
                        2,
                        8,
                        4,
                        0,
                        1,
                        8,
                        0,
                        0xFA,
                        2,
                        8,
                        2,
                        0,
                        14,
                        8,
                        0xFC,
                        0xFD,
                        0,
                    }
                },
                { 'g', new byte[] { 2, 14, 8, 0xFE, 0xFC, 1, 0x2C, 0x40, 0x64, 2, 0x4C, 0x20, 14, 8, 0xFC, 0xFB, 0 } },
            };

        // Same txt.shx-equivalent glyphs without any opcode 14 commands, for horizontal byte-identity checks.
        private static Dictionary<int, byte[]> TxtHorizontalOnlyLetters() =>
            new Dictionary<int, byte[]>
            {
                { ' ', new byte[] { 2, 0x60, 0 } },
                { '?', new byte[] { 2, 1, 0x64, 0x30, 2, 0x6C, 0x20, 0 } },
                { '1', new byte[] { 2, 8, 1, 0, 1, 8, 0, 6, 2, 8, 0xFF, 0xFA, 1, 8, 2, 0, 2, 8, 2, 0, 0 } },
                { 'A', new byte[] { 2, 1, 8, 0, 2, 8, 2, 4, 8, 2, 0xFC, 8, 0, 0xFE, 2, 8, 2, 0, 0 } },
                { 'B', new byte[] { 2, 1, 0x64, 0x40, 2, 0x6C, 0x20, 0 } },
                { 'H', new byte[] { 2, 1, 8, 0, 6, 2, 8, 4, 0, 1, 8, 0, 0xFA, 2, 8, 2, 0, 0 } },
                { 'g', new byte[] { 2, 1, 0x2C, 0x40, 0x64, 2, 0x4C, 0x20, 0 } },
            };

        // Synthetic romans.shx-equivalent glyphs (above=21, below=7, modes=2):
        // Vertical (opcode 14 applied, including push 5 / pop 6 / scale 3,4):
        // 'A': ink [-8..8] x [-21..0], advance (0,-30);
        // 'B': ink [-6.5..7.5] x [-21..0], advance (0,-30);
        // 'W': top-right (10,0), ink [-10..10] x [-21..0], advance (0,-30);
        // '1': asymmetric ink [-4..1] x [-21..0], advance (0,-30);
        // 'j': descender bottom-left (-4,-28), ink [-4..2] x [-28..0], advance (0,-36);
        // ' ': advance (0,-30).
        private static Dictionary<int, byte[]> RomansDualLetters() =>
            new Dictionary<int, byte[]>
            {
                { ' ', new byte[] { 2, 8, 21, 0, 14, 8, 0xEB, 0xE2, 0 } },
                {
                    'A',
                    new byte[]
                    {
                        2,
                        14,
                        8,
                        0xF7,
                        0xEB,
                        14,
                        5,
                        8,
                        1,
                        0,
                        1,
                        8,
                        16,
                        21,
                        2,
                        8,
                        1,
                        0xEB,
                        14,
                        6,
                        14,
                        8,
                        9,
                        0xF7,
                        0,
                    }
                },
                {
                    'B',
                    new byte[]
                    {
                        2,
                        14,
                        3,
                        2,
                        14,
                        8,
                        0xEB,
                        0xD6,
                        14,
                        4,
                        2,
                        14,
                        5,
                        8,
                        4,
                        0,
                        1,
                        8,
                        14,
                        21,
                        2,
                        8,
                        3,
                        0xEB,
                        14,
                        6,
                        14,
                        3,
                        2,
                        14,
                        8,
                        21,
                        0xEE,
                        14,
                        4,
                        2,
                        0,
                    }
                },
                {
                    'W',
                    new byte[]
                    {
                        2,
                        14,
                        8,
                        0xF4,
                        0xEB,
                        14,
                        5,
                        8,
                        2,
                        21,
                        1,
                        8,
                        5,
                        0xEB,
                        8,
                        5,
                        21,
                        8,
                        5,
                        0xEB,
                        8,
                        5,
                        21,
                        2,
                        8,
                        2,
                        0xEB,
                        14,
                        6,
                        14,
                        8,
                        12,
                        0xF7,
                        0,
                    }
                },
                {
                    '1',
                    new byte[]
                    {
                        2,
                        14,
                        8,
                        0xF6,
                        0xEB,
                        14,
                        5,
                        8,
                        6,
                        0,
                        1,
                        8,
                        5,
                        21,
                        2,
                        8,
                        9,
                        0xEB,
                        14,
                        6,
                        14,
                        8,
                        10,
                        0xF7,
                        0,
                    }
                },
                {
                    'j',
                    new byte[]
                    {
                        2,
                        14,
                        8,
                        0xFB,
                        0xEB,
                        14,
                        5,
                        8,
                        7,
                        21,
                        1,
                        8,
                        0,
                        0xE4,
                        8,
                        0xFA,
                        0,
                        2,
                        8,
                        8,
                        7,
                        14,
                        6,
                        14,
                        8,
                        5,
                        0xF1,
                        0,
                    }
                },
            };

        private static byte[] Unifont(int above, int below, IDictionary<int, byte[]> letters, byte modes = 2)
        {
            var bytes = new List<byte>(Encoding.ASCII.GetBytes("AutoCAD-86 unifont 1.0\r\n\u001A"));
            byte[] header = Encoding
                .ASCII.GetBytes("GH VERT")
                .Concat(new byte[] { 0, (byte)above, (byte)below, modes, 0, 0, 0 })
                .ToArray();
            bytes.AddRange(BitConverter.GetBytes((uint)(letters.Count + 1)));
            bytes.AddRange(BitConverter.GetBytes((ushort)header.Length));
            bytes.AddRange(header);

            foreach (KeyValuePair<int, byte[]> letter in letters.OrderBy(l => l.Key))
            {
                byte[] record = new byte[] { 0 }
                    .Concat(letter.Value)
                    .ToArray();
                bytes.AddRange(BitConverter.GetBytes((ushort)letter.Key));
                bytes.AddRange(BitConverter.GetBytes((ushort)record.Length));
                bytes.AddRange(record);
            }

            return bytes.ToArray();
        }

        private static byte[] BigFont(int above, int below, int leadFrom, int leadTo, IDictionary<int, byte[]> letters)
        {
            var bytes = new List<byte>(Encoding.ASCII.GetBytes("AutoCAD-86 bigfont 1.0\r\n\u001A"));
            var records = new List<KeyValuePair<int, byte[]>>
            {
                new KeyValuePair<int, byte[]>(
                    0,
                    Encoding.ASCII.GetBytes("GH BIG").Concat(new byte[] { 0, (byte)above, (byte)below, 2, 0 }).ToArray()
                ),
            };
            records.AddRange(
                letters
                    .OrderBy(l => l.Key)
                    .Select(l => new KeyValuePair<int, byte[]>(
                        l.Key,
                        new byte[] { 0 }
                            .Concat(l.Value)
                            .ToArray()
                    ))
            );

            // Entry length 8, count, 1 range.
            bytes.AddRange(BitConverter.GetBytes((ushort)8));
            bytes.AddRange(BitConverter.GetBytes((ushort)records.Count));
            bytes.AddRange(BitConverter.GetBytes((ushort)1));
            bytes.AddRange(BitConverter.GetBytes((ushort)leadFrom));
            bytes.AddRange(BitConverter.GetBytes((ushort)leadTo));

            int dataOffset = bytes.Count + (records.Count * 8);

            foreach (KeyValuePair<int, byte[]> record in records)
            {
                bytes.AddRange(BitConverter.GetBytes((ushort)record.Key));
                bytes.AddRange(BitConverter.GetBytes((ushort)record.Value.Length));
                bytes.AddRange(BitConverter.GetBytes((uint)dataOffset));
                dataOffset += record.Value.Length;
            }

            foreach (KeyValuePair<int, byte[]> record in records)
            {
                bytes.AddRange(record.Value);
            }

            return bytes.ToArray();
        }

        private static void InFolder(Action<string> test, params KeyValuePair<string, byte[]>[] files)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-vert-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "txt.shx"), Unifont(6, 2, TxtDualLetters()));
                File.WriteAllBytes(Path.Combine(folder, "romans.shx"), Unifont(21, 7, RomansDualLetters()));

                foreach (KeyValuePair<string, byte[]> file in files)
                {
                    File.WriteAllBytes(Path.Combine(folder, file.Key), file.Value);
                }

                test(folder);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static KeyValuePair<string, byte[]> F(string name, byte[] bytes) =>
            new KeyValuePair<string, byte[]>(name, bytes);

        private static DxfDatabase DrawingWithVerticalStyles(string folder)
        {
            var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
            db.TextStyleTable.Add(
                new DxfTextStyleTableRecord
                {
                    Name = "SV_TXT",
                    FileName = "txt.shx",
                    IsVertical = true,
                }
            );
            db.TextStyleTable.Add(
                new DxfTextStyleTableRecord
                {
                    Name = "SV_ROM",
                    FileName = "romans.shx",
                    IsVertical = true,
                }
            );
            return db;
        }

        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0.0);

        private static void Is(GeoPoint3 expected, GeoPoint3 actual) =>
            Assert.True(expected.IsEqualTo(actual, Close), "expected " + expected + ", got " + actual);

        private static void Is(double expected, double actual) =>
            Assert.True(
                Math.Abs(expected - actual) <= Near,
                "expected "
                    + expected.ToString("R", CultureInfo.InvariantCulture)
                    + ", got "
                    + actual.ToString("R", CultureInfo.InvariantCulture)
            );

        private static DxfDBText AddText(
            DxfDatabase db,
            string style,
            string words,
            double height = 10.0,
            int horizontal = 0,
            int vertical = 0,
            GeoPoint3? second = null,
            double rotation = 0.0,
            double widthFactor = 1.0,
            double oblique = 0.0
        )
        {
            var text = new DxfDBText
            {
                TextStyleName = style,
                TextString = words,
                Height = height,
                WidthFactor = widthFactor,
                Rotation = rotation,
                Oblique = oblique,
                HorizontalMode = (DxfTextHorizontalMode)horizontal,
                VerticalMode = (DxfTextVerticalMode)vertical,
            };

            if (horizontal != 0 || vertical != 0)
            {
                text.AlignmentPoint = second ?? P(0, 0);
            }
            else if (second.HasValue)
            {
                text.Position = second.Value;
            }

            db.ModelSpace.AppendEntity(text);
            return text;
        }

        [Fact]
        public void Opcode14_IsAppliedForVerticalGlyph_AndSkippedForHorizontalGlyph()
        {
            DxfShxFont txt = DxfShxFont.Read(Unifont(6, 2, TxtDualLetters()));
            DxfShxFont.Glyph hA = txt.GlyphOf('A', false);
            DxfShxFont.Glyph vA = txt.GlyphOf('A', true);

            // Horizontal 'A': ink [0..4] x [0..6], advance (6, 0).
            Is(0.0, hA.Xs.Min());
            Is(4.0, hA.Xs.Max());
            Is(0.0, hA.Ys.Min());
            Is(6.0, hA.Ys.Max());
            Is(6.0, hA.Advance);
            Is(0.0, hA.AdvanceY);

            // Vertical 'A': opcode 14 applied -> ink [-2..2] x [-6..0], advance (0, -9).
            Is(-2.0, vA.Xs.Min());
            Is(2.0, vA.Xs.Max());
            Is(-6.0, vA.Ys.Min());
            Is(0.0, vA.Ys.Max());
            Is(0.0, vA.Advance);
            Is(-9.0, vA.AdvanceY);

            // Subshape (opcode 7) inherits vertical flag and executes opcode 14 inside the subshape.
            Dictionary<int, byte[]> withSub = TxtDualLetters();
            withSub['X'] = new byte[] { 7, 0, (byte)'A', 0 };
            DxfShxFont subFont = DxfShxFont.Read(Unifont(6, 2, withSub));
            DxfShxFont.Glyph vSub = subFont.GlyphOf('X', true);
            Is(-2.0, vSub.Xs.Min());
            Is(2.0, vSub.Xs.Max());
            Is(-6.0, vSub.Ys.Min());
            Is(0.0, vSub.Ys.Max());
            Is(0.0, vSub.Advance);
            Is(-9.0, vSub.AdvanceY);
        }

        [Fact]
        public void VerticalTxtShxText_StacksDownwards_AndComputesGeometricExtentsAsAutoCad()
        {
            InFolder(folder =>
            {
                DxfDatabase db = DrawingWithVerticalStyles(folder);

                // AutoCAD 2021 probe1 TXT_AB1_DEFROT / TXT_AB1_ROT270 (group 50 = 0):
                // TB = ((-3.33333333, -40.0), (3.33333333, 0.0)).
                GeoAabb3 ab1 = AddText(db, "SV_TXT", "AB1").GeometricExtents;
                Is(P(-10.0 / 3.0, -40.0), ab1.Min);
                Is(P(10.0 / 3.0, 0.0), ab1.Max);

                // AutoCAD 2021 probe1 TXT_A, TXT_1, TXT_g, TXT_AB:
                GeoAabb3 a = AddText(db, "SV_TXT", "A").GeometricExtents;
                Is(P(-10.0 / 3.0, -10.0), a.Min);
                Is(P(10.0 / 3.0, 0.0), a.Max);

                GeoAabb3 one = AddText(db, "SV_TXT", "1").GeometricExtents;
                Is(P(-5.0 / 3.0, -10.0), one.Min);
                Is(P(5.0 / 3.0, 0.0), one.Max);

                GeoAabb3 g = AddText(db, "SV_TXT", "g").GeometricExtents;
                Is(P(-10.0 / 3.0, -10.0), g.Min);
                Is(P(10.0 / 3.0, 0.0), g.Max);

                GeoAabb3 ab = AddText(db, "SV_TXT", "AB").GeometricExtents;
                Is(P(-10.0 / 3.0, -25.0), ab.Min);
                Is(P(10.0 / 3.0, 0.0), ab.Max);

                // AutoCAD 2021 probe1 TXT_AB1_ROT0 (-TEXT angle 0 -> group 50 = pi/2):
                // Rotates local (-3.33333333, -40)..(3.33333333, 0) by +90 deg to (0, -3.33333333)..(40, 3.33333333).
                GeoAabb3 rot90 = AddText(db, "SV_TXT", "AB1", rotation: Math.PI / 2.0).GeometricExtents;
                Is(P(0.0, -10.0 / 3.0), rot90.Min);
                Is(P(40.0, 10.0 / 3.0), rot90.Max);

                // AutoCAD 2021 probe2 WF15_TXT_AB1 & WF05_TXT_AB1: WidthFactor scales X only, not vertical advance.
                GeoAabb3 wf15 = AddText(db, "SV_TXT", "AB1", widthFactor: 1.5).GeometricExtents;
                Is(P(-5.0, -40.0), wf15.Min);
                Is(P(5.0, 0.0), wf15.Max);

                GeoAabb3 wf05 = AddText(db, "SV_TXT", "AB1", widthFactor: 0.5).GeometricExtents;
                Is(P(-5.0 / 3.0, -40.0), wf05.Min);
                Is(P(5.0 / 3.0, 0.0), wf05.Max);

                // AutoCAD 2021 probe2 SP_MID_L ("A B") and SP_LEAD_L (" A"):
                GeoAabb3 midSp = AddText(db, "SV_TXT", "A B").GeometricExtents;
                Is(P(-10.0 / 3.0, -115.0 / 3.0), midSp.Min);
                Is(P(10.0 / 3.0, 0.0), midSp.Max);

                GeoAabb3 leadSp = AddText(db, "SV_TXT", " A").GeometricExtents;
                Is(P(-10.0 / 3.0, -70.0 / 3.0), leadSp.Min);
                Is(P(10.0 / 3.0, -40.0 / 3.0), leadSp.Max);
            });
        }

        [Fact]
        public void VerticalObliqueText_SlantsInkPointsItself_AsAutoCadDoes()
        {
            InFolder(folder =>
            {
                DxfDatabase db = DrawingWithVerticalStyles(folder);
                double obl15 = Math.PI / 12.0;

                // AutoCAD 2021 rv20 p4/p5: vertical text slants each ink point by y * tan(oblique) about the insertion point,
                // rather than slanting the four corners of the upright box (horizontal text keeps box-corner slanting).
                // txt.shx "AB1" height 10, oblique 15 deg, Left at (0,0): (-12.384634, -40) .. (1.547005, 0).
                GeoAabb3 ab1 = AddText(db, "SV_TXT", "AB1", oblique: obl15).GeometricExtents;
                Is(P(-12.384634363911576, -40.0), ab1.Min);
                Is(P(1.5470053837925157, 0.0), ab1.Max);

                // txt.shx "AB1" height 10, oblique 15 deg, Center at (100,50): 10 = (100, 70), EXT = (87.615366, 30) .. (101.547005, 70).
                DxfDBText ab1Center = AddText(db, "SV_TXT", "AB1", 10.0, 1, 0, P(100, 50), oblique: obl15);
                Is(P(100.0, 70.0), ab1Center.Position);
                Is(P(87.615365636088424, 30.0), ab1Center.GeometricExtents.Min);
                Is(P(101.54700538379252, 70.0), ab1Center.GeometricExtents.Max);

                // txt.shx "A" height 10, oblique 15 deg: (-6.012825, -10) .. (1.547005, 0).
                GeoAabb3 a = AddText(db, "SV_TXT", "A", oblique: obl15).GeometricExtents;
                Is(P(-6.012825257244909, -10.0), a.Min);
                Is(P(1.5470053837925157, 0.0), a.Max);

                // txt.shx "H" height 10, oblique 15 deg: (-6.012825, -10) .. (3.333333, 0).
                GeoAabb3 h = AddText(db, "SV_TXT", "H", oblique: obl15).GeometricExtents;
                Is(P(-6.012825257244909, -10.0), h.Min);
                Is(P(10.0 / 3.0, 0.0), h.Max);

                // romans.shx "W1j" height 10, Right at (100, 50), width factor 1.5, oblique 15 deg (rv20 p4 OBL15WF15_ROM_R):
                // 10 = (100, 91.904762), local TB = (-14.085490, -41.904762) .. (7.142857, 0),
                // world EXT = (85.914510, 50) .. (107.142857, 91.904762).
                DxfDBText w1j = AddText(db, "SV_ROM", "W1j", 10.0, 2, 0, P(100, 50), widthFactor: 1.5, oblique: obl15);
                Is(P(100.0, 50.0 + (880.0 / 21.0)), w1j.Position);
                Is(P(100.0 - 14.08548996844348, 50.0), w1j.GeometricExtents.Min);
                Is(P(100.0 + (150.0 / 21.0), 50.0 + (880.0 / 21.0)), w1j.GeometricExtents.Max);
            });
        }

        [Fact]
        public void VerticalRomansShxText_StacksDownwards_AndAlignsAsymmetricGlyphsAsAutoCad()
        {
            InFolder(folder =>
            {
                DxfDatabase db = DrawingWithVerticalStyles(folder);

                // AutoCAD 2021 probe1 ROM_AB1_ROT270: TB = ((-3.80952381, -38.57142857), (3.80952381, 0.0)).
                GeoAabb3 ab1 = AddText(db, "SV_ROM", "AB1").GeometricExtents;
                Is(P(-80.0 / 21.0, -810.0 / 21.0), ab1.Min);
                Is(P(80.0 / 21.0, 0.0), ab1.Max);

                // AutoCAD 2021 probe1 ROM_B & ROM_1:
                GeoAabb3 b = AddText(db, "SV_ROM", "B").GeometricExtents;
                Is(P(-65.0 / 21.0, -10.0), b.Min);
                Is(P(75.0 / 21.0, 0.0), b.Max);

                GeoAabb3 one = AddText(db, "SV_ROM", "1").GeometricExtents;
                Is(P(-40.0 / 21.0, -10.0), one.Min);
                Is(P(10.0 / 21.0, 0.0), one.Max);

                // AutoCAD 2021 probe2 J_ROM1_*: X stays at AlignmentPoint.X (100), group 73 is ignored,
                // and group 72 shifts along local Y: 0 -> +0, 1/4 -> +5, 2 -> +10.
                Is(P(100.0, 55.0), AddText(db, "SV_ROM", "1", 10.0, 1, 0, P(100, 50)).Position);
                Is(P(100.0, 60.0), AddText(db, "SV_ROM", "1", 10.0, 2, 0, P(100, 50)).Position);
                Is(P(100.0, 55.0), AddText(db, "SV_ROM", "1", 10.0, 4, 0, P(100, 50)).Position);
                Is(P(100.0, 50.0), AddText(db, "SV_ROM", "1", 10.0, 0, 1, P(100, 50)).Position);
                Is(P(100.0, 55.0), AddText(db, "SV_ROM", "1", 10.0, 1, 2, P(100, 50)).Position);
                Is(P(100.0, 60.0), AddText(db, "SV_ROM", "1", 10.0, 2, 3, P(100, 50)).Position);
                Is(P(100.0, 50.0), AddText(db, "SV_ROM", "1", 10.0, 0, 3, P(100, 50)).Position);
                Is(P(100.0, 60.0), AddText(db, "SV_ROM", "1", 10.0, 2, 2, P(100, 50)).Position);
                Is(P(100.0, 50.0), AddText(db, "SV_ROM", "1", 10.0, 0, 2, P(100, 50)).Position);
                Is(P(100.0, 60.0), AddText(db, "SV_ROM", "1", 10.0, 2, 1, P(100, 50)).Position);

                // AutoCAD 2021 probe1 ROM_C_ROT270, ROM_R_ROT270, ROM_M_ROT270 at (0, 0):
                Is(P(0.0, 405.0 / 21.0), AddText(db, "SV_ROM", "AB1", 10.0, 1, 0, P(0, 0)).Position);
                Is(P(0.0, 810.0 / 21.0), AddText(db, "SV_ROM", "AB1", 10.0, 2, 0, P(0, 0)).Position);
                Is(P(0.0, 405.0 / 21.0), AddText(db, "SV_ROM", "AB1", 10.0, 4, 0, P(0, 0)).Position);
            });
        }

        [Fact]
        public void VerticalTextJustifications_SpacesRotationAndAlign_MatchAutoCad()
        {
            InFolder(folder =>
            {
                DxfDatabase db = DrawingWithVerticalStyles(folder);

                // AutoCAD 2021 probe2 J_TXT_* on "AB1" height 10 about (100, 50):
                int[][] modes =
                {
                    new[] { 1, 0, 70 },
                    new[] { 2, 0, 90 },
                    new[] { 4, 0, 70 },
                    new[] { 0, 1, 50 },
                    new[] { 1, 1, 70 },
                    new[] { 2, 1, 90 },
                    new[] { 0, 2, 50 },
                    new[] { 1, 2, 70 },
                    new[] { 2, 2, 90 },
                    new[] { 0, 3, 50 },
                    new[] { 1, 3, 70 },
                    new[] { 2, 3, 90 },
                };

                foreach (int[] mode in modes)
                {
                    DxfDBText placed = AddText(db, "SV_TXT", "AB1", 10.0, mode[0], mode[1], P(100, 50));
                    Is(P(100.0, mode[2]), placed.Position);
                }

                // AutoCAD 2021 probe2 ROT30_TXT_C & ROT30_TXT_R (group 50 = 30 deg):
                double deg30 = Math.PI / 6.0;
                Is(
                    P(90.0, 50.0 + (20.0 * Math.Cos(deg30))),
                    AddText(db, "SV_TXT", "AB1", 10.0, 1, 0, P(100, 50), deg30).Position
                );
                Is(
                    P(80.0, 50.0 + (40.0 * Math.Cos(deg30))),
                    AddText(db, "SV_TXT", "AB1", 10.0, 2, 0, P(100, 50), deg30).Position
                );

                // AutoCAD 2021 probe2 & probe4 space justifications:
                // " " C -> (100, 56.666667); "A " C -> (100, 64.166667); "A " R -> (100, 78.333333);
                // " A" C -> (100, 68.333333); " A" R -> (100, 73.333333);
                // " A " C -> (100, 70.833333); " A " R -> (100, 91.666667); " A " M -> (100, 70.833333).
                Is(P(100.0, 50.0 + (20.0 / 3.0)), AddText(db, "SV_TXT", " ", 10.0, 1, 0, P(100, 50)).Position);
                Is(P(100.0, 50.0 + (85.0 / 6.0)), AddText(db, "SV_TXT", "A ", 10.0, 1, 0, P(100, 50)).Position);
                Is(P(100.0, 50.0 + (85.0 / 3.0)), AddText(db, "SV_TXT", "A ", 10.0, 2, 0, P(100, 50)).Position);
                Is(P(100.0, 50.0 + (55.0 / 3.0)), AddText(db, "SV_TXT", " A", 10.0, 1, 0, P(100, 50)).Position);
                Is(P(100.0, 50.0 + (70.0 / 3.0)), AddText(db, "SV_TXT", " A", 10.0, 2, 0, P(100, 50)).Position);
                Is(P(100.0, 50.0 + (125.0 / 6.0)), AddText(db, "SV_TXT", " A ", 10.0, 1, 0, P(100, 50)).Position);
                Is(P(100.0, 50.0 + (125.0 / 3.0)), AddText(db, "SV_TXT", " A ", 10.0, 2, 0, P(100, 50)).Position);
                Is(P(100.0, 50.0 + (125.0 / 6.0)), AddText(db, "SV_TXT", " A ", 10.0, 4, 0, P(100, 50)).Position);

                // AutoCAD 2021 probe2 SP_ROM_TRAIL_C & probe4 SP_ROM_BOTH_C & SP_ROM_LEAD_C:
                Is(P(100.0, 50.0 + (300.0 / 21.0)), AddText(db, "SV_ROM", "A ", 10.0, 1, 0, P(100, 50)).Position);
                Is(P(100.0, 50.0 + (450.0 / 21.0)), AddText(db, "SV_ROM", " A ", 10.0, 1, 0, P(100, 50)).Position);
                Is(P(100.0, 50.0 + (405.0 / 21.0)), AddText(db, "SV_ROM", " A", 10.0, 1, 0, P(100, 50)).Position);

                // AutoCAD 2021 probe2 ALIGN_VERT_60, ALIGN_DIAG_50 & probe4 ALIGN_TRAIL_SP, ALIGN_LEAD_SP:
                DxfDBText Aligned(string words, GeoPoint3 first, GeoPoint3 second)
                {
                    var text = new DxfDBText
                    {
                        TextStyleName = "SV_TXT",
                        TextString = words,
                        Height = 10.0,
                        HorizontalMode = DxfTextHorizontalMode.TextAlign,
                        Position = first,
                        AlignmentPoint = second,
                    };
                    db.ModelSpace.AppendEntity(text);
                    return text;
                }

                Is(15.0, Aligned("AB1", P(10, 50), P(10, -10)).Height);
                Is(12.5, Aligned("AB1", P(10, 50), P(40, 10)).Height);
                Is(360.0 / 17.0, Aligned("A ", P(10, 50), P(10, -10)).Height);
                Is(360.0 / 14.0, Aligned(" A", P(10, 50), P(10, -10)).Height);

                // Left as given; AutoCAD 2021 multiplies group 41 by (apart / -bottom)^2 on each fit
                // ("AB1": 2.25, 0.5625 and 9 at 60, 30 and 120 apart; "A" at 60: 36; "AB" at 60: 5.76).
                var fit = new DxfDBText
                {
                    TextStyleName = "SV_TXT",
                    TextString = "AB1",
                    Height = 10.0,
                    WidthFactor = 1.0,
                    HorizontalMode = DxfTextHorizontalMode.TextFit,
                    Position = P(10, 50),
                    AlignmentPoint = P(10, -10),
                };
                db.ModelSpace.AppendEntity(fit);
                Is(1.0, fit.WidthFactor);
            });
        }

        [Fact]
        public void VerticalTextMirror_StaysReadableAsAutoCad()
        {
            InFolder(folder =>
            {
                DxfDatabase db = DrawingWithVerticalStyles(folder);
                GeoTransform3 mirrorX40 = GeoTransform3.Mirror(new GeoPlane3(P(40, 0), new GeoVector3(1, 0, 0)));
                GeoTransform3 mirrorY30 = GeoTransform3.Mirror(new GeoPlane3(P(0, 30), new GeoVector3(0, 1, 0)));

                // AutoCAD 2021 probe4 M_ROM1_L / C / R / M mirrored across x = 40 and y = 30 (MIRRTEXT = 0):
                DxfDBText leftX = AddText(db, "SV_ROM", "1", 10.0, 0, 0, P(20, 40));
                leftX.TransformBy(mirrorX40);
                Is(P(60.0, 40.0), leftX.Position);

                DxfDBText leftY = AddText(db, "SV_ROM", "1", 10.0, 0, 0, P(20, 40));
                leftY.TransformBy(mirrorY30);
                Is(P(20.0, 30.0), leftY.Position);

                DxfDBText centerX = AddText(db, "SV_ROM", "1", 10.0, 1, 0, P(20, 40));
                centerX.TransformBy(mirrorX40);
                Is(P(60.0, 45.0), centerX.Position);
                Is(P(60.0, 40.0), centerX.AlignmentPoint);

                DxfDBText centerY = AddText(db, "SV_ROM", "1", 10.0, 1, 0, P(20, 40));
                centerY.TransformBy(mirrorY30);
                Is(P(20.0, 25.0), centerY.Position);
                Is(P(20.0, 20.0), centerY.AlignmentPoint);

                DxfDBText rightX = AddText(db, "SV_ROM", "1", 10.0, 2, 0, P(20, 40));
                rightX.TransformBy(mirrorX40);
                Is(P(60.0, 50.0), rightX.Position);
                Is(P(60.0, 40.0), rightX.AlignmentPoint);

                DxfDBText rightY = AddText(db, "SV_ROM", "1", 10.0, 2, 0, P(20, 40));
                rightY.TransformBy(mirrorY30);
                Is(P(20.0, 20.0), rightY.Position);
                Is(P(20.0, 10.0), rightY.AlignmentPoint);

                // AutoCAD 2021 probe3 MIRR_X40_L & MIRR_Y30_L on SV_TXT "AB1":
                DxfDBText ab1Y = AddText(db, "SV_TXT", "AB1", 10.0, 0, 0, P(20, 40));
                ab1Y.TransformBy(mirrorY30);
                Is(P(20.0, 60.0), ab1Y.Position);
            });
        }

        [Fact]
        public void VerticalShxModesZero_StillAppliesOpcode14_AndBigFontVerticalStacksDownwards()
        {
            // AutoCAD 2021 probe5 M0_AA_L / M0_AA_C: even when SHX header modes == 0, a style with 70 bit 4 applies opcode 14.
            byte[] modesZero = Unifont(6, 2, TxtDualLetters(), modes: 0);

            // Synthetic big font (above=15, below=0, extfont-like): shape 0x9286 ('中' in Shift-JIS) has vertical ink
            // [-6..6] x [-15..0] and vertical advance (0,-18), matching AutoCAD probe3 EXT_ZH_L/C (-4..4, -37..0).
            byte[] extBig = BigFont(
                15,
                0,
                0x81,
                0x9F,
                new Dictionary<int, byte[]>
                {
                    { 0x9286, new byte[] { 2, 14, 8, 0xFA, 0xF1, 1, 8, 12, 15, 2, 8, 5, 0xF1, 14, 8, 0xF5, 0xFD, 0 } },
                }
            );

            InFolder(
                folder =>
                {
                    var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
                    db.TextStyleTable.Add(
                        new DxfTextStyleTableRecord
                        {
                            Name = "S_M0",
                            FileName = "m0.shx",
                            IsVertical = true,
                        }
                    );
                    db.TextStyleTable.Add(
                        new DxfTextStyleTableRecord
                        {
                            Name = "SV_EXT",
                            FileName = "txt.shx",
                            BigFontFileName = "extfont.shx",
                            IsVertical = true,
                        }
                    );

                    GeoAabb3 aa = AddText(db, "S_M0", "AA").GeometricExtents;
                    Is(P(-10.0 / 3.0, -25.0), aa.Min);
                    Is(P(10.0 / 3.0, 0.0), aa.Max);
                    Is(P(100.0, 62.5), AddText(db, "S_M0", "AA", 10.0, 1, 0, P(100, 50)).Position);

                    // AutoCAD 2021 probe3 EXT_ZH_L & EXT_ZH_C: "A中B" height 10 -> (-4, -37)..(4, 0), Center (100, 68.5).
                    GeoAabb3 zh = AddText(db, "SV_EXT", "A\u4E2DB").GeometricExtents;
                    Is(P(-4.0, -37.0), zh.Min);
                    Is(P(4.0, 0.0), zh.Max);
                    Is(P(100.0, 68.5), AddText(db, "SV_EXT", "A\u4E2DB", 10.0, 1, 0, P(100, 50)).Position);
                },
                F("m0.shx", modesZero),
                F("extfont.shx", extBig)
            );
        }

        [Fact]
        public void HorizontalText_WithOpcode14Font_IsByteIdenticalToFontWithoutOpcode14()
        {
            InFolder(
                folder =>
                {
                    var dualDb = new DxfDatabase("AC1032") { FontSearchPath = folder };
                    var horizDb = new DxfDatabase("AC1032") { FontSearchPath = folder };
                    dualDb.TextStyleTable["Standard"].FileName = "txt.shx";
                    horizDb.TextStyleTable["Standard"].FileName = "txt_h.shx";

                    DxfDBText dual = AddText(dualDb, "Standard", "AB1g", 10.0, 1, 0, P(100, 50));
                    DxfDBText horiz = AddText(horizDb, "Standard", "AB1g", 10.0, 1, 0, P(100, 50));

                    Assert.Equal(horiz.Position, dual.Position);
                    Assert.Equal(horiz.GeometricExtents.Min, dual.GeometricExtents.Min);
                    Assert.Equal(horiz.GeometricExtents.Max, dual.GeometricExtents.Max);

                    // Restore identical style FileName so DXF serialization is byte-for-byte identical.
                    dualDb.TextStyleTable["Standard"].FileName = "txt.shx";
                    horizDb.TextStyleTable["Standard"].FileName = "txt.shx";
                    Assert.Equal(horizDb.ToText(), dualDb.ToText());
                },
                F("txt_h.shx", Unifont(6, 2, TxtHorizontalOnlyLetters()))
            );
        }

        [Fact]
        public void VerticalTrueTypeStyle_IsLeftUnmeasuredAsKnownGap()
        {
            // Known gap: AutoCAD 2021's -STYLE does not offer Vertical for TrueType, and when forced to 70 = 4 AutoCAD draws
            // the letters horizontally and justifies by the vertical rule (Arial "AB1" centred on (100, 50) gives 10 = (100,
            // 44.979536)). The library leaves forced-vertical TrueType text unmeasured, as before; using the in-code TrueType
            // helper so the test runs deterministically without depending on system fonts.
            InFolder(
                folder =>
                {
                    var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
                    db.TextStyleTable.Add(
                        new DxfTextStyleTableRecord
                        {
                            Name = "SH_TTF",
                            FileName = "gh.ttf",
                            IsVertical = false,
                        }
                    );
                    db.TextStyleTable.Add(
                        new DxfTextStyleTableRecord
                        {
                            Name = "SV_TTF",
                            FileName = "gh.ttf",
                            IsVertical = true,
                        }
                    );
                    var noFonts = new DxfDatabase("AC1032");
                    noFonts.TextStyleTable.Add(
                        new DxfTextStyleTableRecord
                        {
                            Name = "SV_TTF",
                            FileName = "gh.ttf",
                            IsVertical = true,
                        }
                    );

                    // Confirm the same TrueType font IS measured horizontally, while forced-vertical stays unmeasured.
                    DxfDBText horizontal = AddText(db, "SH_TTF", "AVH", 10.0, 1, 0, P(100, 50));
                    Assert.NotEqual(0.0, horizontal.Position.X);

                    DxfDBText vertical = AddText(db, "SV_TTF", "AVH", 10.0, 1, 0, P(100, 50));
                    DxfDBText unmeasured = AddText(noFonts, "SV_TTF", "AVH", 10.0, 1, 0, P(100, 50));
                    Is(unmeasured.Position, vertical.Position);
                    Is(unmeasured.GeometricExtents.Min, vertical.GeometricExtents.Min);
                    Is(unmeasured.GeometricExtents.Max, vertical.GeometricExtents.Max);
                },
                F("gh.ttf", TrueTypeFile.Font(TrueTypeFile.Letters()))
            );
        }

        [Fact]
        public void VerticalEmptyText_AndVerticalMText_DoNotThrowOrCorruptLayout()
        {
            InFolder(folder =>
            {
                DxfDatabase db = DrawingWithVerticalStyles(folder);

                // AutoCAD 2021 probe3 VERT_EMPTY: empty vertical text has no ink and does not throw.
                DxfDBText empty = AddText(db, "SV_TXT", string.Empty, 10.0, 1, 0, P(100, 50));
                Is(empty.Position, empty.GeometricExtents.Min);
                Is(empty.Position, empty.GeometricExtents.Max);

                // Known gap: MTEXT with drawing direction 5 ("ByStyle") on a vertical style is laid out vertically by AutoCAD
                // (txt.shx "AB1" height 10 gives 42 = 6.666667 and 43 = 40; romans.shx gives 43 = 38.571429). The library leaves
                // vertical MTEXT unmeasured by DxfMTextLayout, as before.
                var mtext = new DxfMText
                {
                    TextStyleName = "SV_TXT",
                    Contents = "AB1",
                    TextHeight = 10.0,
                    Location = P(0, 0),
                };
                db.ModelSpace.AppendEntity(mtext);
                Assert.Equal(0.0, mtext.ActualWidth);
            });
        }

        [Theory]
        [InlineData(DxfTextHorizontalMode.TextFit, 50.0, 60.0)]
        [InlineData(DxfTextHorizontalMode.TextAlign, 50.0, 60.0)]
        [InlineData(DxfTextHorizontalMode.TextMid, 60.0, 50.0)]
        public void VerticalStyleWithoutFonts_MirrorAlignFitAndMiddle_UsesHorizontalShortcutAsBefore(
            DxfTextHorizontalMode mode,
            double expectedPosX,
            double expectedAlignX
        )
        {
            var db = new DxfDatabase("AC1032");
            db.TextStyleTable.Add(
                new DxfTextStyleTableRecord
                {
                    Name = "SV",
                    FileName = "txt.shx",
                    IsVertical = true,
                }
            );

            var text = new DxfDBText
            {
                TextStyleName = "SV",
                TextString = "AB",
                Height = 3.0,
                Position = P(20.0, 40.0),
                HorizontalMode = mode,
                AlignmentPoint = P(30.0, 40.0),
            };
            db.ModelSpace.AppendEntity(text);

            GeoTransform3 mirrorX40 = GeoTransform3.Mirror(new GeoPlane3(P(40.0, 0.0), new GeoVector3(1.0, 0.0, 0.0)));
            text.TransformBy(mirrorX40);

            Is(P(expectedPosX, 40.0), text.Position);
            Is(P(expectedAlignX, 40.0), text.AlignmentPoint);
            Assert.True(new GeoVector3(0.0, 0.0, 1.0).IsEqualTo(text.Normal, Close));
        }
    }
}
