using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <see cref="DxfOle2Frame.SetEmbeddedDocument"/>: the workbook an application edited is put back into the object. The
    /// objects are built in code by <see cref="DxfOle2FrameDrawings"/>, as Excel 2021's are: a root of the class of a sheet of
    /// Excel 2007, behind AutoCAD's head, its streams <c>\1Ole</c>, <c>\1CompObj</c>, <c>Package</c>, the presentation
    /// <c>\2OlePres000</c> and <c>\3ObjInfo</c>.
    /// </summary>
    public class DxfOle2FrameSetDocumentTests
    {
        private static readonly Guid ExcelSheet12 = new Guid("00020830-0000-0000-C000-000000000046");
        private static readonly Guid ExcelSheet8 = new Guid("00020820-0000-0000-C000-000000000046");
        private static readonly Guid Inner = new Guid("A1B2C3D4-0000-0000-C000-000000000046");

        private const string PresentationName = "\u0002OlePres000";

        /// <summary>The bytes of a zip's beginning, then a pattern of the length asked: the same length gives the same bytes.</summary>
        private static byte[] Zip(int length, byte seed)
        {
            var bytes = new byte[length];
            bytes[0] = (byte)'P';
            bytes[1] = (byte)'K';
            bytes[2] = 3;
            bytes[3] = 4;

            for (int i = 4; i < length; i++)
            {
                bytes[i] = (byte)(seed + i * 7);
            }

            return bytes;
        }

        private static byte[] Presentation() => Enumerable.Range(0, 70).Select(i => (byte)(i * 3 + 1)).ToArray();

        private static List<KeyValuePair<string, byte[]>> ExcelStreams(byte[] package, string progId = "Excel.Sheet.12")
        {
            return new List<KeyValuePair<string, byte[]>>
            {
                DxfOle2FrameDrawings.Stream("\u0001Ole", DxfOle2FrameDrawings.OleStream()),
                DxfOle2FrameDrawings.Stream(
                    "\u0001CompObj",
                    DxfOle2FrameDrawings.CompObj("Microsoft Excel Worksheet", 0, progId)
                ),
                DxfOle2FrameDrawings.Stream("Package", package),
                DxfOle2FrameDrawings.Stream(PresentationName, Presentation()),
                DxfOle2FrameDrawings.Stream("\u0003ObjInfo", new byte[] { 0, 0, 3, 0, 3, 0 }),
            };
        }

        private static readonly ConditionalWeakTable<DxfOle2Frame, DxfDatabase> Drawings =
            new ConditionalWeakTable<DxfOle2Frame, DxfDatabase>();

        private static DxfDatabase DatabaseOf(DxfOle2Frame frame) =>
            Drawings.TryGetValue(frame, out DxfDatabase db) ? db : null;

        /// <summary>A frame of one object with the compound file given, 71 of 2, read from a drawing.</summary>
        private static DxfOle2Frame Frame(byte[] compound, int type = 2, string userType = "Microsoft Excel Worksheet")
        {
            var b = new StringBuilder();
            DxfOle2FrameDrawings.Frame(
                b,
                "E10",
                false,
                userType,
                type,
                DxfOle2FrameDrawings.Head(DxfOle2FrameDrawings.Square(0, 0, 40, 30), 0x80, compound),
                true
            );
            DxfDatabase db = DxfDatabase.Parse(DxfOle2FrameDrawings.With(DxfFileEzdxfDrawings.R2018, b.ToString()));
            DxfOle2Frame frame = ByHandle<DxfOle2Frame>(db, "E10");
            Drawings.Add(frame, db);
            return frame;
        }

        private static DxfOle2Frame Embedded(byte[] package) =>
            Frame(DxfOle2FrameDrawings.Compound(ExcelSheet12, 9, ExcelStreams(package).ToArray()));

        private static DxfCompoundFile Read(DxfOle2Frame frame)
        {
            DxfCompoundFile file = DxfCompoundFile.Read(
                frame.GetCompoundDocument(),
                0,
                frame.GetCompoundDocument().Length,
                out string why
            );
            Assert.True(file != null, why);
            return file;
        }

        /// <summary>The entries of a tree as lines, each with its path, kind, class, state, times, length and bytes.</summary>
        private static List<string> Described(DxfCompoundNode node, string path = "")
        {
            var lines = new List<string>();
            string here = path + "/" + node.Name;
            lines.Add(
                here
                    + "|"
                    + node.IsStorage
                    + "|"
                    + node.ClassId
                    + "|"
                    + node.StateBits
                    + "|"
                    + node.Created
                    + "|"
                    + node.Modified
                    + "|"
                    + node.Data.Length
                    + "|"
                    + BitConverter.ToString(node.Data)
            );

            foreach (DxfCompoundNode child in node.Children.OrderBy(c => c.Name, StringComparer.Ordinal))
            {
                lines.AddRange(Described(child, here));
            }

            return lines;
        }

        private static DxfCompoundNode Tree(DxfOle2Frame frame)
        {
            DxfCompoundNode tree = Read(frame).ReadTree(out string why);
            Assert.True(tree != null, why);
            return tree;
        }

        [Fact]
        public void APackageSet_IsGivenBack_AndThePictureTheClassAndTheCornersStayAsTheyWere()
        {
            DxfOle2Frame frame = Embedded(Zip(5000, 1));
            byte[] picture = frame.GetPresentationData(out DxfOlePictureFormat format);
            DxfRectangle3d place = frame.Position3d;
            byte[] edited = Zip(7000, 9);

            frame.SetEmbeddedDocument(edited);

            Assert.Equal(edited, frame.GetEmbeddedDocument(out string extension));
            Assert.Equal(".xlsx", extension);
            Assert.Equal(DxfOle2FrameItemType.Embedded, frame.Type);
            Assert.Equal("Microsoft Excel Worksheet", frame.UserType);
            Assert.Equal(picture, frame.GetPresentationData(out DxfOlePictureFormat after));
            Assert.Equal(format, after);
            Assert.Equal(40.0, frame.WcsWidth, 9);
            Assert.True(frame.Position3d.UpperLeft.IsEqualTo(place.UpperLeft, Tolerance.Default));
            Assert.Equal(ExcelSheet12, Read(frame).RootClassId);
        }

        [Theory]
        [InlineData(100)]
        [InlineData(3000)]
        [InlineData(4095)]
        [InlineData(4096)]
        [InlineData(5000)]
        [InlineData(9000)]
        [InlineData(70000)]
        public void APackageShorterOrLongerThanTheOldOne_IsGivenBack_AndEveryOtherStreamIsTheSame(int length)
        {
            DxfOle2Frame frame = Embedded(Zip(5000, 1));
            List<string> others = Described(Tree(frame)).Where(l => !l.StartsWith("/Root Entry/Package|")).ToList();
            byte[] edited = Zip(length, 5);

            frame.SetEmbeddedDocument(edited);

            Assert.Equal(edited, frame.GetEmbeddedDocument(out _));
            Assert.Equal(others, Described(Tree(frame)).Where(l => !l.StartsWith("/Root Entry/Package|")).ToList());
            byte[] binary = Binary(Saved(DatabaseOf(frame)), "E10");
            Assert.Equal((uint)frame.GetCompoundDocument().Length, BitConverter.ToUInt32(binary, 124));
            Assert.Equal(128 + frame.GetCompoundDocument().Length, binary.Length);
        }

        /// <summary>The bytes of the group 310 lines of the record of a handle in a saved drawing.</summary>
        private static byte[] Binary(byte[] saved, string handle)
        {
            string[] lines = TextOf(saved).Replace("\r\n", "\n").Split('\n');
            var bytes = new List<byte>();
            int at = Array.IndexOf(lines, handle);
            Assert.True(at > 0);

            for (int i = at - 1; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0" && i > at - 1)
                {
                    break;
                }

                if (lines[i].Trim() == "310")
                {
                    for (int k = 0; k + 1 < lines[i + 1].Length; k += 2)
                    {
                        bytes.Add(Convert.ToByte(lines[i + 1].Substring(k, 2), 16));
                    }
                }
            }

            return bytes.ToArray();
        }

        [Fact]
        public void ADrawingSavedAndOpenedAgain_HoldsTheNewPackage_WithItsLengthGroupAndHeadInStep()
        {
            DxfOle2Frame frame = Embedded(Zip(5000, 1));
            byte[] edited = Zip(12345, 3);

            frame.SetEmbeddedDocument(edited);
            byte[] saved = Saved(DatabaseOf(frame));
            DxfOle2Frame back = ByHandle<DxfOle2Frame>(Opened(saved), "E10");

            Assert.Equal(edited, back.GetEmbeddedDocument(out _));
            byte[] binary = Binary(saved, "E10");
            Assert.Equal(128 + back.GetCompoundDocument().Length, binary.Length);
            Assert.Equal((uint)back.GetCompoundDocument().Length, BitConverter.ToUInt32(binary, 124));
            Assert.Contains("\n 90\n" + binary.Length + "\n", TextOf(saved).Replace("\r\n", "\n"));
            Assert.Equal(frame.Position3d.UpperLeft.X, back.Position3d.UpperLeft.X, 9);
            Assert.Equal(frame.GetPresentationData(out _), back.GetPresentationData(out _));
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1032")]
        public void ADrawingWrittenAsDwg_HoldsTheNewPackage(string version)
        {
            DxfOle2Frame frame = Embedded(Zip(5000, 1));
            byte[] edited = Zip(9000, 4);
            frame.SetEmbeddedDocument(edited);

            DxfDatabase back;

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(DatabaseOf(frame), stream, version);
                back = DwgReader.Open(new MemoryStream(stream.ToArray(), false));
            }

            DxfOle2Frame read = Assert.Single(back.ModelSpace.OfType<DxfOle2Frame>());
            Assert.Equal(edited, read.GetEmbeddedDocument(out string extension));
            Assert.Equal(".xlsx", extension);
            Assert.Equal(frame.GetPresentationData(out _), read.GetPresentationData(out _));
        }

        [Fact]
        public void ASubStorageAndItsStreams_SurviveWithTheirClassesStateAndTimes()
        {
            var tree = new DxfCompoundNode
            {
                Name = "Root Entry",
                IsStorage = true,
                ClassId = ExcelSheet12,
            };

            foreach (KeyValuePair<string, byte[]> stream in ExcelStreams(Zip(5000, 1)))
            {
                tree.Children.Add(
                    new DxfCompoundNode
                    {
                        Name = stream.Key,
                        Data = stream.Value,
                        StateBits = 7,
                    }
                );
            }

            var store = new DxfCompoundNode
            {
                Name = "MsoDataStore",
                IsStorage = true,
                ClassId = Inner,
                StateBits = 0x1234,
                Created = 0x01D0000000000001UL,
                Modified = 0x01D0000000000002UL,
            };
            store.Children.Add(new DxfCompoundNode { Name = "Item1", Data = new byte[] { 1, 2, 3 } });
            store.Children.Add(
                new DxfCompoundNode
                {
                    Name = "Item2",
                    Data = Zip(6000, 2),
                    ClassId = Inner,
                }
            );
            var nested = new DxfCompoundNode
            {
                Name = "Nested",
                IsStorage = true,
                ClassId = ExcelSheet8,
            };
            nested.Children.Add(new DxfCompoundNode { Name = "Leaf", Data = new byte[] { 9 } });
            store.Children.Add(nested);
            tree.Children.Add(store);
            DxfOle2Frame frame = Frame(DxfCompoundFileWriter.Write(tree));
            List<string> before = Described(Tree(frame));
            Assert.Contains(before, l => l.StartsWith("/Root Entry/MsoDataStore/Nested/Leaf|"));

            frame.SetEmbeddedDocument(Zip(300, 8));

            List<string> after = Described(Tree(frame));
            Assert.Equal(
                before.Where(l => !l.StartsWith("/Root Entry/Package|")).ToList(),
                after.Where(l => !l.StartsWith("/Root Entry/Package|")).ToList()
            );
            Assert.Equal(Zip(300, 8), frame.GetEmbeddedDocument(out _));
        }

        [Fact]
        public void ATreeWithManyStoragesAndStreams_IsWrittenAndReadBackWhole()
        {
            var root = new DxfCompoundNode
            {
                Name = "Root Entry",
                IsStorage = true,
                ClassId = Inner,
            };

            for (int s = 0; s < 6; s++)
            {
                var storage = new DxfCompoundNode
                {
                    Name = "Storage" + s,
                    IsStorage = true,
                    ClassId = Guid.NewGuid(),
                };

                for (int k = 0; k < 9; k++)
                {
                    storage.Children.Add(
                        new DxfCompoundNode { Name = "S" + s + "K" + k, Data = Zip(10 + 900 * k, (byte)s) }
                    );
                }

                root.Children.Add(storage);
                root.Children.Add(new DxfCompoundNode { Name = "Stream" + s, Data = Zip(40 + 700 * s, 3) });
            }

            byte[] bytes = DxfCompoundFileWriter.Write(root);
            DxfCompoundFile file = DxfCompoundFile.Read(bytes, 0, bytes.Length, out string why);
            Assert.True(file != null, why);
            DxfCompoundNode back = file.ReadTree(out why);
            Assert.True(back != null, why);

            Assert.Equal(
                Described(root).OrderBy(l => l, StringComparer.Ordinal),
                Described(back).OrderBy(l => l, StringComparer.Ordinal)
            );
            Assert.Equal(Zip(40 + 700 * 2, 3), file.Stream("Stream2", out _));
        }

        [Fact]
        public void AnOlderWorkbook_IsReplacedByTheCompoundFileGiven_AndKeepsItsPicture()
        {
            var old = new List<KeyValuePair<string, byte[]>>
            {
                DxfOle2FrameDrawings.Stream("\u0001Ole", DxfOle2FrameDrawings.OleStream()),
                DxfOle2FrameDrawings.Stream(
                    "\u0001CompObj",
                    DxfOle2FrameDrawings.CompObj("Microsoft Excel 97-2003 Worksheet", 0, "Excel.Sheet.8")
                ),
                DxfOle2FrameDrawings.Stream("Workbook", Zip(6000, 1)),
                DxfOle2FrameDrawings.Stream(PresentationName, Presentation()),
            };
            DxfOle2Frame frame = Frame(DxfOle2FrameDrawings.Compound(ExcelSheet8, 9, old.ToArray()));
            Assert.Equal(".xls", Extension(frame));
            byte[] workbook = Zip(8000, 6);
            byte[] document = DxfOle2FrameDrawings.Compound(
                ExcelSheet8,
                9,
                DxfOle2FrameDrawings.Stream("Workbook", workbook),
                DxfOle2FrameDrawings.Stream("\u0005SummaryInformation", new byte[] { 1, 2 })
            );

            frame.SetEmbeddedDocument(document);

            DxfCompoundFile file = Read(frame);
            Assert.Equal(workbook, file.Stream("Workbook", out _));
            Assert.Equal(new byte[] { 1, 2 }, file.Stream("\u0005SummaryInformation", out _));
            Assert.True(file.HasStream("\u0001Ole"));
            Assert.Equal(Presentation(), file.Stream(PresentationName, out _));
            Assert.Equal(".xls", Extension(frame));
            Assert.Equal(DxfOle2FrameItemType.Embedded, frame.Type);
        }

        private static string Extension(DxfOle2Frame frame)
        {
            frame.GetEmbeddedDocument(out string extension);
            return extension;
        }

        [Fact]
        public void ANullDocument_IsRefused()
        {
            Assert.Throws<ArgumentNullException>(() => Embedded(Zip(5000, 1)).SetEmbeddedDocument(null));
        }

        [Fact]
        public void BytesThatAreNoZip_AreRefused_AndTheFrameIsNotChanged()
        {
            DxfOle2Frame frame = Embedded(Zip(5000, 1));
            byte[] before = frame.GetCompoundDocument();

            Assert.Throws<ArgumentException>(() => frame.SetEmbeddedDocument(new byte[] { 1, 2, 3, 4, 5 }));
            Assert.Throws<ArgumentException>(() => frame.SetEmbeddedDocument(new byte[0]));

            Assert.Equal(before, frame.GetCompoundDocument());
        }

        [Fact]
        public void AZipGivenToAnOlderWorkbook_IsRefused()
        {
            DxfOle2Frame frame = Frame(
                DxfOle2FrameDrawings.Compound(
                    ExcelSheet8,
                    9,
                    DxfOle2FrameDrawings.Stream("\u0001Ole", DxfOle2FrameDrawings.OleStream()),
                    DxfOle2FrameDrawings.Stream("Workbook", Zip(6000, 1))
                )
            );

            byte[] before = frame.GetCompoundDocument();

            Assert.Throws<ArgumentException>(() => frame.SetEmbeddedDocument(Zip(100, 1)));

            Assert.Equal(before, frame.GetCompoundDocument());
        }

        /// <summary>A zip holding only the content types of a kind of file: the part names the main document, as Office writes it.</summary>
        private static byte[] ZipOf(string contentType)
        {
            using (var stream = new MemoryStream())
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
                using (var writer = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))
                {
                    writer.Write(
                        "<Types><Override PartName=\"/x\" ContentType=\"application/vnd."
                            + contentType
                            + "+xml\"/></Types>"
                    );
                }

                return stream.ToArray();
            }
        }

        [Fact]
        public void AZipOfAnotherApplication_IsRefused_ButOfTheSameApplicationOrOfNoneIsTaken()
        {
            DxfOle2Frame frame = Embedded(Zip(5000, 1));
            byte[] before = frame.GetCompoundDocument();

            Assert.Throws<ArgumentException>(() =>
                frame.SetEmbeddedDocument(ZipOf("openxmlformats-officedocument.wordprocessingml.document.main"))
            );
            Assert.Throws<ArgumentException>(() =>
                frame.SetEmbeddedDocument(ZipOf("openxmlformats-officedocument.presentationml.presentation.main"))
            );
            Assert.Equal(before, frame.GetCompoundDocument());

            byte[] macro = ZipOf("ms-excel.sheet.macroEnabled.main");
            frame.SetEmbeddedDocument(macro);
            Assert.Equal(macro, frame.GetEmbeddedDocument(out _));
            byte[] plain = ZipOf("openxmlformats-officedocument.spreadsheetml.sheet.main");
            frame.SetEmbeddedDocument(plain);
            Assert.Equal(plain, frame.GetEmbeddedDocument(out _));
        }

        [Fact]
        public void AnObjectWhoseCompoundFileCannotBeReadWhole_ThrowsInvalidOperation_AndIsLeftAlone()
        {
            byte[] compound = DxfOle2FrameDrawings.Compound(ExcelSheet12, 9, ExcelStreams(Zip(5000, 1)).ToArray());
            byte[] name = Encoding.Unicode.GetBytes("\u0003ObjInfo");
            int at = -1;

            for (int i = 0; at < 0 && i + name.Length <= compound.Length; i++)
            {
                at = name.Where((b, k) => compound[i + k] == b).Count() == name.Length ? i : -1;
            }

            Assert.True(at >= 0);
            BitConverter.GetBytes(100000u).CopyTo(compound, at + 120);
            DxfOle2Frame frame = Frame(compound);
            Assert.Equal(Zip(5000, 1), frame.GetEmbeddedDocument(out _));
            byte[] before = frame.GetCompoundDocument();

            Assert.Throws<InvalidOperationException>(() => frame.SetEmbeddedDocument(Zip(100, 2)));

            Assert.Equal(before, frame.GetCompoundDocument());
        }

        [Fact]
        public void TheWriterGivenOnlyStreams_WritesTheBytesItAlwaysWrote()
        {
            // Hashes taken of the writer at 5e308e24, before it carried a tree of storages.
            var streams = new List<KeyValuePair<string, byte[]>>();

            foreach (int length in new[] { 0, 10, 4095, 4096, 9000, 300000 })
            {
                streams.Add(
                    new KeyValuePair<string, byte[]>(
                        "S" + length,
                        Enumerable.Range(0, length).Select(k => (byte)(k * 31 + length)).ToArray()
                    )
                );
            }

            byte[] written = DxfCompoundFileWriter.Write(ExcelSheet12, streams);

            Assert.Equal(322560, written.Length);
            Assert.Equal(
                "C96B89687E6197E4AC5C97D576076E1A4A96EA004ADEE15B1296C7B674723B37",
                BitConverter.ToString(SHA256.Create().ComputeHash(written)).Replace("-", string.Empty)
            );
        }

        [Fact]
        public void AStaticPicture_ALink_AndAnObjectOfNoOffice_AreRefused()
        {
            var staticPicture = new DxfOle2Frame(DxfOle2FrameDrawings.Bitmap());
            DxfOle2Frame link = Frame(DxfOle2FrameDrawings.LinkCompound(), 1, "Microsoft Excel Worksheet");
            DxfOle2Frame packed = Frame(DxfOle2FrameDrawings.PackageCompound(), 2, "OLE Package");

            Assert.Throws<InvalidOperationException>(() => staticPicture.SetEmbeddedDocument(Zip(100, 1)));
            Assert.Throws<InvalidOperationException>(() => link.SetEmbeddedDocument(Zip(100, 1)));
            Assert.Throws<InvalidOperationException>(() => packed.SetEmbeddedDocument(Zip(100, 1)));
        }
    }
}
