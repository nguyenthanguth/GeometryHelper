using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The decoding of the hexadecimal lines of an OLE frame (<see cref="DxfOleData.Binary"/>), done in one pass with a table of
    /// the sixteen digits where it tested each character three times: the same bytes as the decoder gave before, on every frame
    /// of the fixtures and on lines of odd length, of mixed case, with stray characters, empty, very long, and read only as far
    /// as a head. The speed is held to the old decoder run beside it, which does not vary with the machine as a time does.
    /// </summary>
    public class DxfOleDataBinaryTests
    {
        /// <summary>The decoder as it was before the table: the oracle.</summary>
        private static byte[] Was(IReadOnlyList<DxfTypedValue> groups, int limit)
        {
            long letters = 0;

            foreach (DxfTypedValue group in groups)
            {
                letters += group.TypeCode == 310 ? group.Value?.Length ?? 0 : 0;
            }

            var bytes = new byte[limit >= 0 ? Math.Min(limit, letters / 2) : letters / 2];
            int at = 0;

            foreach (DxfTypedValue group in groups)
            {
                if (at >= bytes.Length)
                {
                    break;
                }

                if (group.TypeCode != 310)
                {
                    continue;
                }

                int high = -1;

                foreach (char c in group.Value ?? string.Empty)
                {
                    int digit =
                        c >= '0' && c <= '9' ? c - '0'
                        : c >= 'A' && c <= 'F' ? c - 'A' + 10
                        : c >= 'a' && c <= 'f' ? c - 'a' + 10
                        : -1;

                    if (digit < 0)
                    {
                        continue;
                    }

                    if (high < 0)
                    {
                        high = digit;
                    }
                    else if (at < bytes.Length)
                    {
                        bytes[at++] = (byte)((high << 4) | digit);
                        high = -1;
                    }
                }
            }

            if (at < bytes.Length)
            {
                Array.Resize(ref bytes, at);
            }

            return bytes;
        }

        private static void GivesWhatItGave(IReadOnlyList<DxfTypedValue> groups, int limit)
        {
            int before = DxfOleData.BinaryReads;
            byte[] now = DxfOleData.Binary(groups, limit);

            Assert.Equal(1, DxfOleData.BinaryReads - before);
            Assert.Equal(Was(groups, limit), now);
        }

        /// <summary>The frames of the drawing of the tests and of a drawing with a compound file of each kind.</summary>
        private static IEnumerable<DxfOle2Frame> Frames()
        {
            var b = new StringBuilder();
            byte[][] compounds =
            {
                DxfOle2FrameDrawings.DibCompound(),
                DxfOle2FrameDrawings.DibCompound(12),
                DxfOle2FrameDrawings.MetafileCompound(),
                DxfOle2FrameDrawings.EnhancedMetafileCompound(),
                DxfOle2FrameDrawings.PackageCompound(),
                DxfOle2FrameDrawings.LinkCompound(),
                DxfOle2FrameDrawings.LinkCompound(true),
                new byte[0],
                new byte[3],
            };

            for (int i = 0; i < compounds.Length; i++)
            {
                DxfOle2FrameDrawings.Frame(
                    b,
                    "E" + (10 + i),
                    false,
                    "Microsoft Excel Worksheet",
                    2,
                    DxfOle2FrameDrawings.Head(DxfOle2FrameDrawings.Square(0, 0, 40, 30), 0x80, compounds[i]),
                    true
                );
            }

            foreach (
                string text in new[]
                {
                    DxfOle2FrameDrawings.R2018,
                    DxfOle2FrameDrawings.With(DxfFileEzdxfDrawings.R2018, b.ToString()),
                }
            )
            {
                foreach (DxfOle2Frame frame in Everything(DxfDatabase.Parse(text)).OfType<DxfOle2Frame>())
                {
                    yield return frame;
                }
            }
        }

        [Fact]
        public void EveryFrameOfTheFixtures_GivesTheBytesTheOldDecoderGave()
        {
            int frames = 0;

            foreach (DxfOle2Frame frame in Frames())
            {
                IReadOnlyList<DxfTypedValue> own = frame.Item.File.OwnGroupsOf(frame.Item, 0);

                foreach (int limit in new[] { -1, 0, 1, DxfOleData.CornersEnd, DxfOleData.HeadSize, 129, 1000000 })
                {
                    GivesWhatItGave(own, limit);
                }

                Assert.Equal(Was(own, -1), DxfOleData.Binary(own, -1));
                frames++;
            }

            Assert.True(frames >= 18, frames + " frames");
            Assert.Contains(Frames().Select(f => DxfOleData.Binary(f.Item.File.OwnGroupsOf(f.Item, 0), -1)), bytes =>
                bytes.Length > DxfOleData.HeadSize
            );
        }

        [Fact]
        public void LinesOfOddLengthMixedCaseStrayCharactersOrNone_GiveTheBytesTheOldDecoderGave()
        {
            string[] lines =
            {
                string.Empty,
                "A",
                "aB",
                "aBc",
                "0123456789abcdefABCDEF",
                "0g12",
                "01 23 45",
                "0-1",
                "12\t34",
                "g",
                "zz",
                "1",
                "AB\u00C9CD",
                "\u0130\u0661\uFF11\uFF21",
                "/:@`G",
                "ABCD EF",
                "00 ",
                " 00",
                "0\0 1",
            };

            for (int first = 0; first < lines.Length; first++)
            {
                for (int second = 0; second < lines.Length; second++)
                {
                    var groups = new[]
                    {
                        new DxfTypedValue(90, "12"),
                        new DxfTypedValue(310, lines[first]),
                        new DxfTypedValue(1, "AB"),
                        new DxfTypedValue(310, lines[second]),
                        default(DxfTypedValue),
                        new DxfTypedValue(310, lines[first]),
                    };

                    foreach (int limit in new[] { -1, 0, 1, 2, 3, 4, 7, 100 })
                    {
                        GivesWhatItGave(groups, limit);
                    }
                }
            }

            GivesWhatItGave(new DxfTypedValue[0], -1);
            GivesWhatItGave(new DxfTypedValue[0], 5);
        }

        [Fact]
        public void FuzzedLines_GiveTheBytesTheOldDecoderGave()
        {
            const string digits = "0123456789abcdefABCDEF";
            const string strays = " -g\tZ/:@`G\u00C9\u00FF\u0100\u0130\uFF11\u0661\0";
            var random = new Random(20261217);

            for (int round = 0; round < 3000; round++)
            {
                var groups = new List<DxfTypedValue>();
                int count = random.Next(0, 12);
                double strayRate = random.Next(0, 4) == 0 ? 0 : random.NextDouble() * 0.2;

                for (int g = 0; g < count; g++)
                {
                    if (random.Next(0, 6) == 0)
                    {
                        groups.Add(new DxfTypedValue(random.Next(0, 3) == 0 ? 90 : 1, "AB12"));
                        continue;
                    }

                    int length = random.Next(0, 8) == 0 ? random.Next(2000, 9000) : random.Next(0, 80);
                    var line = new StringBuilder(length);

                    for (int i = 0; i < length; i++)
                    {
                        line.Append(
                            random.NextDouble() < strayRate
                                ? strays[random.Next(strays.Length)]
                                : digits[random.Next(digits.Length)]
                        );
                    }

                    groups.Add(new DxfTypedValue(310, line.ToString()));
                }

                int[] limits = { -1, 0, 1, 2, 5, 31, 98, 128, random.Next(0, 3000), int.MaxValue };

                foreach (int limit in limits)
                {
                    GivesWhatItGave(groups, limit);
                }
            }
        }

        [Fact]
        public void LongLinesOfDigits_AreDecodedInPairsWithinTheirLineAlone()
        {
            var groups = new[]
            {
                new DxfTypedValue(310, new string('F', 4001)),
                new DxfTypedValue(310, new string('0', 4001)),
                new DxfTypedValue(310, "ab"),
            };

            byte[] bytes = DxfOleData.Binary(groups, -1);

            Assert.Equal(2000 + 2000 + 1, bytes.Length);
            Assert.All(bytes.Take(2000), x => Assert.Equal(255, x));
            Assert.All(bytes.Skip(2000).Take(2000), x => Assert.Equal(0, x));
            Assert.Equal(0xAB, bytes[4000]);
            GivesWhatItGave(groups, -1);
            GivesWhatItGave(groups, 2500);
        }

        [Fact]
        public void TheLinesOfManyFrames_AreDecodedInHalfTheTimeTheOldDecoderTook()
        {
            // 400 lines of 100 000 digits, a few of them with a stray character: the work of 20 000 000 bytes a run.
            var random = new Random(7);
            var text = new StringBuilder(100000);

            for (int i = 0; i < 100000; i++)
            {
                text.Append("0123456789ABCDEF"[random.Next(16)]);
            }

            string clean = text.ToString();
            string stray = clean.Insert(50000, " ");
            var groups = new DxfTypedValue[400];

            for (int i = 0; i < groups.Length; i++)
            {
                groups[i] = new DxfTypedValue(310, i % 20 == 19 ? stray : clean);
            }

            Assert.Equal(Was(groups, -1), DxfOleData.Binary(groups, -1));

            var was = new List<double>();
            var now = new List<double>();

            for (int run = 0; run < 3; run++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                var watch = Stopwatch.StartNew();
                _ = Was(groups, -1);
                was.Add(watch.Elapsed.TotalMilliseconds);
                watch.Restart();
                _ = DxfOleData.Binary(groups, -1);
                now.Add(watch.Elapsed.TotalMilliseconds);
            }

            Assert.True(
                now.Min() < was.Min() / 2,
                "Took "
                    + SpeedGuard.Describe(now)
                    + " where the old decoder took "
                    + SpeedGuard.Describe(was)
                    + "; the new one is to take less than half."
            );
        }
    }
}
