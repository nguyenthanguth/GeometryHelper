using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The picture a frame is drawn as, read in one pass (<see cref="DxfOle2Frame.GetPictureOrPresentationData"/>): the same bytes
    /// and kind as <see cref="DxfOle2Frame.GetPictureData"/> and, where that gives none, <see cref="DxfOle2Frame.GetPresentationData"/>
    /// give, with the binary of the record decoded from its hex lines once and its compound file parsed once.
    /// </summary>
    public class DxfOle2FrameOnePassTests
    {
        private static readonly Guid ExcelSheet12 = new Guid("00020830-0000-0000-C000-000000000046");

        private static byte[] U32(uint value) => BitConverter.GetBytes(value);

        /// <summary>A presentation stream of a clipboard format, a size and its data, as MS-OLEDS lays it out.</summary>
        private static byte[] Presentation(uint format, byte[] data, uint width, uint height)
        {
            var b = new List<byte>();
            b.AddRange(U32(0xFFFFFFFF));
            b.AddRange(U32(format));
            b.AddRange(U32(4));
            b.AddRange(U32(1));
            b.AddRange(U32(0xFFFFFFFF));
            b.AddRange(U32(0));
            b.AddRange(U32(0));
            b.AddRange(U32(width));
            b.AddRange(U32(height));
            b.AddRange(U32((uint)data.Length));
            b.AddRange(data);
            b.AddRange(new byte[18]);
            return b.ToArray();
        }

        /// <summary>The frames of the drawing of the tests, every kind of them: static, packed, linked, damaged, short, in paper space.</summary>
        private static IEnumerable<DxfOle2Frame> Fixture()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfOle2FrameDrawings.R2018);

            foreach (
                string handle in new[] { "D10", "D11", "D12", "D13", "D14", "D15", "D16", "D17", "D18", "D19", "D1A" }
            )
            {
                yield return ByHandle<DxfOle2Frame>(db, handle);
            }
        }

        /// <summary>Objects embedded and linked with a presentation of each kind, and with none, one empty or one damaged.</summary>
        private static IEnumerable<DxfOle2Frame> Presented()
        {
            var b = new StringBuilder();
            byte[] ole = DxfOle2FrameDrawings.OleStream();
            byte[] linked = ole.Select((x, i) => i == 4 ? (byte)1 : x).ToArray();
            byte[] compObj = DxfOle2FrameDrawings.CompObj("Microsoft Excel Worksheet", 0, "Excel.Sheet.12");
            byte[] bitmap = DxfOle2FrameDrawings.Bitmap();
            byte[] emf = DxfOle2FrameDrawings.EnhancedMetafile();
            byte[] standard = new byte[] { 1, 0, 9, 0, 0, 3, 12, 0, 0, 0, 0, 0, 3, 0, 0, 0, 0, 0, 3, 0, 0, 0, 0, 0 };
            byte[][] compounds =
            {
                Embedded(Presentation(14, standard, 16193, 503)),
                Embedded(Presentation(14, emf, 7937, 5291)),
                Embedded(Presentation(8, bitmap.Skip(14).ToArray(), 79, 52)),
                Embedded(Presentation(14, new byte[0], 0, 0), Presentation(14, emf, 7937, 5291)),
                Embedded(Presentation(14, Encoding.ASCII.GetBytes("not a picture"), 10, 10)),
                Embedded(),
                DxfOle2FrameDrawings.Compound(
                    DxfOle2FrameDrawings.StdOleLink,
                    9,
                    DxfOle2FrameDrawings.Stream("\u0001Ole", linked),
                    DxfOle2FrameDrawings.Stream("\u0002OlePres000", Presentation(14, emf, 7937, 5291))
                ),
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

            DxfDatabase db = DxfDatabase.Parse(DxfOle2FrameDrawings.With(DxfFileEzdxfDrawings.R2018, b.ToString()));

            for (int i = 0; i < compounds.Length; i++)
            {
                yield return ByHandle<DxfOle2Frame>(db, "E" + (10 + i));
            }

            byte[] Embedded(params byte[][] presentations)
            {
                var streams = new List<KeyValuePair<string, byte[]>>
                {
                    DxfOle2FrameDrawings.Stream("\u0001Ole", ole),
                    DxfOle2FrameDrawings.Stream("\u0001CompObj", compObj),
                };

                for (int n = 0; n < presentations.Length; n++)
                {
                    streams.Add(DxfOle2FrameDrawings.Stream("\u0002OlePres00" + n, presentations[n]));
                }

                return DxfOle2FrameDrawings.Compound(ExcelSheet12, 9, streams.ToArray());
            }
        }

        private static void GivesWhatTheTwoGive(DxfOle2Frame frame)
        {
            byte[] expected = frame.GetPictureData(out DxfOlePictureFormat expectedFormat);

            if (expected == null)
            {
                expected = frame.GetPresentationData(out expectedFormat);
            }

            byte[] actual = frame.GetPictureOrPresentationData(out DxfOlePictureFormat format);

            Assert.Equal(expected, actual);
            Assert.Equal(expectedFormat, format);
        }

        [Fact]
        public void EveryFrameOfTheDrawingOfTheTests_GivesTheBytesAndKindThePictureAndThePresentationGive()
        {
            DxfOle2Frame[] frames = Fixture().ToArray();

            Assert.Equal(11, frames.Length);
            Assert.Contains(frames, f => f.GetPictureData(out _) != null);
            Assert.Contains(frames, f => f.GetPictureData(out _) == null);

            foreach (DxfOle2Frame frame in frames)
            {
                GivesWhatTheTwoGive(frame);
            }
        }

        [Fact]
        public void AnObjectEmbeddedOrLinkedWithAPresentationOfEachKindOrNone_GivesWhatThePresentationGives()
        {
            DxfOle2Frame[] frames = Presented().ToArray();

            Assert.Equal(7, frames.Length);
            Assert.Equal(5, frames.Count(f => f.GetPresentationData(out _) != null));

            foreach (DxfOle2Frame frame in frames)
            {
                GivesWhatTheTwoGive(frame);
            }
        }

        [Fact]
        public void TheBinaryOfAFrameIsDecodedOnce_WhereThePictureAndThePresentationDecodeItTwice()
        {
            foreach (DxfOle2Frame frame in Fixture().Concat(Presented()))
            {
                int before = DxfOleData.BinaryReads;
                _ = frame.GetPictureOrPresentationData(out _);
                Assert.Equal(1, DxfOleData.BinaryReads - before);

                before = DxfOleData.BinaryReads;
                byte[] picture = frame.GetPictureData(out _);
                _ = picture ?? frame.GetPresentationData(out _);
                Assert.Equal(picture == null ? 2 : 1, DxfOleData.BinaryReads - before);
            }
        }
    }
}
