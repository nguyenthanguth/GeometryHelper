using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The picture an OLE object embedded or linked keeps beside it (<c>\2OlePres000</c>, MS-OLEDS) and the document it carries
    /// (the stream <c>Package</c> of Office 2007 and later, the compound file itself of the older kind), as
    /// <see cref="DxfOle2Frame.GetPresentationData"/> and <see cref="DxfOle2Frame.GetEmbeddedDocument"/> give them. The objects
    /// are built in code by <see cref="DxfOle2FrameDrawings"/>, apart from the library's reader.
    /// </summary>
    public class DxfOle2FramePresentationTests
    {
        private static readonly Guid ExcelSheet12 = new Guid("00020830-0000-0000-C000-000000000046");
        private static readonly Guid ExcelSheet8 = new Guid("00020820-0000-0000-C000-000000000046");
        private static readonly Guid Unknown = new Guid("12345678-0000-0000-C000-000000000046");

        private const string PresentationName = "\u0002OlePres000";

        /// <summary>A frame of one object, built as AutoCAD 2021 writes one, read back from a drawing.</summary>
        private static DxfOle2Frame Frame(string userType, int type, byte[] compound)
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
            return ByHandle<DxfOle2Frame>(db, "E10");
        }

        /// <summary>An object embedded of a class and the streams given, behind the \1Ole and \1CompObj of an Excel sheet.</summary>
        private static DxfOle2Frame Embedded(Guid root, string progId, params KeyValuePair<string, byte[]>[] streams)
        {
            var all = new List<KeyValuePair<string, byte[]>>
            {
                DxfOle2FrameDrawings.Stream("\u0001Ole", DxfOle2FrameDrawings.OleStream()),
                DxfOle2FrameDrawings.Stream(
                    "\u0001CompObj",
                    DxfOle2FrameDrawings.CompObj("Microsoft Excel Worksheet", 0, progId)
                ),
            };
            all.AddRange(streams);
            return Frame("Microsoft Excel Worksheet", 2, DxfOle2FrameDrawings.Compound(root, 9, all.ToArray()));
        }

        private static KeyValuePair<string, byte[]> Stream(string name, byte[] data) =>
            DxfOle2FrameDrawings.Stream(name, data);

        private static byte[] U32(uint value) => BitConverter.GetBytes(value);

        /// <summary>
        /// A presentation stream as MS-OLEDS lays it out: the clipboard format (a marker of 0xFFFFFFFF and the number, or none
        /// where 0), no target device (4), the aspect 1, the index -1, the advise flags, the reserved, the size in hundredths of a
        /// millimetre, the size of the data, the data, then the 18 reserved bytes some writers leave after it.
        /// </summary>
        private static byte[] Presentation(uint format, byte[] data, uint width, uint height)
        {
            var b = new List<byte>();

            if (format == 0)
            {
                b.AddRange(U32(0));
            }
            else
            {
                b.AddRange(U32(0xFFFFFFFF));
                b.AddRange(U32(format));
            }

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

        /// <summary>A Windows metafile of the standard form, with no placeable header: its header of 9 words and its end record, 24 bytes.</summary>
        private static byte[] StandardMetafile()
        {
            var b = new List<byte>();
            b.AddRange(new byte[] { 1, 0, 9, 0, 0, 3 });
            b.AddRange(U32(12));
            b.AddRange(new byte[] { 0, 0 });
            b.AddRange(U32(3));
            b.AddRange(new byte[] { 0, 0 });
            b.AddRange(U32(3));
            b.AddRange(new byte[] { 0, 0 });
            return b.ToArray();
        }

        /// <summary>The header of a placeable metafile as (left, top, right, bottom, units a inch) and whether its checksum is right.</summary>
        private static int[] Placeable(byte[] wmf, out bool checksum)
        {
            ushort sum = 0;

            for (int i = 0; i < 20; i += 2)
            {
                sum ^= BitConverter.ToUInt16(wmf, i);
            }

            checksum = sum == BitConverter.ToUInt16(wmf, 20);
            return new[]
            {
                (int)BitConverter.ToInt16(wmf, 6),
                BitConverter.ToInt16(wmf, 8),
                BitConverter.ToInt16(wmf, 10),
                BitConverter.ToInt16(wmf, 12),
                BitConverter.ToUInt16(wmf, 14),
            };
        }

        [Fact]
        public void AnEmbeddedObjectWithAMetafilePresentation_GivesAPlaceableMetafileOfItsSize()
        {
            // The sheet of Excel seen in a drawing: 16 193 by 503 hundredths of a millimetre, clipboard format 14 (CF_ENHMETAFILE)
            // named, though the data is a metafile of the standard form.
            byte[] wmf = StandardMetafile();
            DxfOle2Frame frame = Embedded(
                ExcelSheet12,
                "Excel.Sheet.12",
                Stream(PresentationName, Presentation(14, wmf, 16193, 503))
            );

            byte[] picture = frame.GetPresentationData(out DxfOlePictureFormat format);

            Assert.Equal(DxfOlePictureFormat.Metafile, format);
            Assert.Equal(22 + wmf.Length, picture.Length);
            Assert.Equal(0x9AC6CDD7u, BitConverter.ToUInt32(picture, 0));
            Assert.Equal(new[] { 0, 0, 16193, 503, 2540 }, Placeable(picture, out bool checksum));
            Assert.True(checksum);
            Assert.Equal(wmf, picture.Skip(22).ToArray());
        }

        [Fact]
        public void AMetafilePresentationOfMoreThan32767Units_IsDividedToFitTheHeaderOfSixteenBits()
        {
            DxfOle2Frame frame = Embedded(
                ExcelSheet12,
                "Excel.Sheet.12",
                Stream(PresentationName, Presentation(3, StandardMetafile(), 70000, 1000))
            );

            byte[] picture = frame.GetPresentationData(out DxfOlePictureFormat format);

            Assert.Equal(DxfOlePictureFormat.Metafile, format);
            Assert.Equal(new[] { 0, 0, 23333, 333, 846 }, Placeable(picture, out bool checksum));
            Assert.True(checksum);
        }

        [Fact]
        public void APlaceableMetafileInThePresentation_IsGivenAsItIs()
        {
            byte[] placeable = DxfOle2FrameDrawings.PlaceableMetafile();
            DxfOle2Frame frame = Embedded(
                ExcelSheet12,
                "Excel.Sheet.12",
                Stream(PresentationName, Presentation(3, placeable, 300, 200))
            );

            Assert.Equal(placeable, frame.GetPresentationData(out DxfOlePictureFormat format));
            Assert.Equal(DxfOlePictureFormat.Metafile, format);
        }

        [Fact]
        public void AnEnhancedMetafilePresentation_IsGivenAsTheEmf()
        {
            byte[] emf = DxfOle2FrameDrawings.EnhancedMetafile();
            DxfOle2Frame frame = Embedded(
                ExcelSheet12,
                "Excel.Sheet.12",
                Stream(PresentationName, Presentation(14, emf, 7937, 5291))
            );

            Assert.Equal(emf, frame.GetPresentationData(out DxfOlePictureFormat format));
            Assert.Equal(DxfOlePictureFormat.EnhancedMetafile, format);
        }

        [Fact]
        public void ABitmapPresentationOfADibWithNoFileHeader_IsGivenAsABmp()
        {
            byte[] bmp = DxfOle2FrameDrawings.Bitmap();
            DxfOle2Frame frame = Embedded(
                ExcelSheet12,
                "Excel.Sheet.12",
                Stream(PresentationName, Presentation(8, bmp.Skip(14).ToArray(), 79, 52))
            );

            Assert.Equal(bmp, frame.GetPresentationData(out DxfOlePictureFormat format));
            Assert.Equal(DxfOlePictureFormat.Dib, format);
        }

        [Fact]
        public void ABitmapPresentationWithItsFileHeader_IsGivenAsItIs()
        {
            byte[] bmp = DxfOle2FrameDrawings.Bitmap();
            DxfOle2Frame frame = Embedded(
                ExcelSheet12,
                "Excel.Sheet.12",
                Stream(PresentationName, Presentation(0, bmp, 79, 52))
            );

            Assert.Equal(bmp, frame.GetPresentationData(out DxfOlePictureFormat format));
            Assert.Equal(DxfOlePictureFormat.Dib, format);
        }

        [Fact]
        public void APresentationOfNoPicture_LeavesTheNextOneToGiveIt()
        {
            byte[] emf = DxfOle2FrameDrawings.EnhancedMetafile();
            DxfOle2Frame frame = Embedded(
                ExcelSheet12,
                "Excel.Sheet.12",
                Stream(PresentationName, Presentation(0, new byte[0], 0, 0)),
                Stream("\u0002OlePres001", Presentation(14, emf, 7937, 5291))
            );

            Assert.Equal(emf, frame.GetPresentationData(out DxfOlePictureFormat format));
            Assert.Equal(DxfOlePictureFormat.EnhancedMetafile, format);
        }

        [Fact]
        public void ALinkedObjectWithAPresentation_GivesItToo()
        {
            byte[] emf = DxfOle2FrameDrawings.EnhancedMetafile();
            byte[] withPicture = DxfOle2FrameDrawings.Compound(
                DxfOle2FrameDrawings.StdOleLink,
                9,
                Stream("\u0001Ole", DxfOle2FrameDrawings.OleStream().Select((x, i) => i == 4 ? (byte)1 : x).ToArray()),
                Stream(PresentationName, Presentation(14, emf, 7937, 5291))
            );

            DxfOle2Frame frame = Frame("Microsoft Excel Worksheet", 1, withPicture);

            Assert.Equal(emf, frame.GetPresentationData(out DxfOlePictureFormat format));
            Assert.Equal(DxfOlePictureFormat.EnhancedMetafile, format);
        }

        [Fact]
        public void AnObjectWithNoPresentation_GivesNone_AsAStaticOneDoes()
        {
            DxfOle2Frame embedded = Embedded(ExcelSheet12, "Excel.Sheet.12");
            Assert.Null(embedded.GetPresentationData(out DxfOlePictureFormat none));
            Assert.Equal(DxfOlePictureFormat.None, none);

            DxfDatabase db = DxfDatabase.Parse(DxfOle2FrameDrawings.R2018);
            DxfOle2Frame picture = ByHandle<DxfOle2Frame>(db, "D10");
            Assert.Null(picture.GetPresentationData(out DxfOlePictureFormat format));
            Assert.Equal(DxfOlePictureFormat.None, format);
            Assert.Equal(DxfOle2FrameDrawings.Bitmap(), picture.GetPictureData(out _));
        }

        [Fact]
        public void APresentationDamagedOrOfNoKnownKind_GivesNone()
        {
            byte[] wmf = StandardMetafile();
            byte[] stream = Presentation(14, wmf, 16193, 503);
            Array.Copy(U32(100000), 0, stream, 8 + 4 + 24, 4);
            DxfOle2Frame past = Embedded(ExcelSheet12, "Excel.Sheet.12", Stream(PresentationName, stream));
            Assert.Null(past.GetPresentationData(out DxfOlePictureFormat format));
            Assert.Equal(DxfOlePictureFormat.None, format);

            // Data that is none of the three kinds, and a metafile of no size to place.
            DxfOle2Frame other = Embedded(
                ExcelSheet12,
                "Excel.Sheet.12",
                Stream(PresentationName, Presentation(14, Encoding.ASCII.GetBytes("not a picture at all"), 10, 10))
            );
            Assert.Null(other.GetPresentationData(out _));

            DxfOle2Frame flat = Embedded(
                ExcelSheet12,
                "Excel.Sheet.12",
                Stream(PresentationName, Presentation(14, wmf, 0, 503))
            );
            Assert.Null(flat.GetPresentationData(out _));

            // A size of 0x80000000 is negative as a signed number and has no absolute value: damage, not an exception.
            foreach (uint size in new[] { 0x80000000u, 0xFFFFFFFFu })
            {
                DxfOle2Frame negative = Embedded(
                    ExcelSheet12,
                    "Excel.Sheet.12",
                    Stream(PresentationName, Presentation(14, wmf, size, 503))
                );
                Assert.Null(negative.GetPresentationData(out DxfOlePictureFormat none));
                Assert.Equal(DxfOlePictureFormat.None, none);
            }

            DxfOle2Frame truncated = Embedded(
                ExcelSheet12,
                "Excel.Sheet.12",
                Stream(PresentationName, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 14 })
            );
            Assert.Null(truncated.GetPresentationData(out _));
        }

        /// <summary>A zip of the entries given (name, text), as an Office file is stored.</summary>
        private static byte[] Zip(params string[][] entries)
        {
            using (var stream = new MemoryStream())
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
                {
                    foreach (string[] entry in entries)
                    {
                        using (var writer = new StreamWriter(zip.CreateEntry(entry[0]).Open(), new UTF8Encoding(false)))
                        {
                            writer.Write(entry[1]);
                        }
                    }
                }

                return stream.ToArray();
            }
        }

        private static string[] ContentTypes(string main) =>
            new[]
            {
                "[Content_Types].xml",
                "<Types><Override PartName=\"/x/main.xml\" ContentType=\"application/vnd.openxmlformats-officedocument."
                    + main
                    + "\"/></Types>",
            };

        [Fact]
        public void AnExcelSheetOfOffice2007_GivesItsPackageAsAnXlsx()
        {
            byte[] xlsx = Zip(ContentTypes("spreadsheetml.sheet.main+xml"), new[] { "xl/workbook.xml", "<workbook/>" });
            DxfOle2Frame frame = Embedded(ExcelSheet12, "Excel.Sheet.12", Stream("Package", xlsx));

            Assert.Equal(xlsx, frame.GetEmbeddedDocument(out string extension));
            Assert.Equal(".xlsx", extension);
        }

        [Fact]
        public void APackageOfAnUnnamedClass_IsNamedByItsContentTypes()
        {
            byte[] xlsm = Zip(ContentTypes("spreadsheetml.sheet.macroEnabled.main+xml"));
            byte[] docx = Zip(ContentTypes("wordprocessingml.document.main+xml"));
            byte[] pptx = Zip(ContentTypes("presentationml.presentation.main+xml"));

            Assert.Equal(xlsm, Embedded(Unknown, null, Stream("Package", xlsm)).GetEmbeddedDocument(out string a));
            Assert.Equal(".xlsm", a);
            Assert.Equal(docx, Embedded(Unknown, null, Stream("Package", docx)).GetEmbeddedDocument(out string b));
            Assert.Equal(".docx", b);
            Assert.Equal(pptx, Embedded(Unknown, null, Stream("Package", pptx)).GetEmbeddedDocument(out string c));
            Assert.Equal(".pptx", c);
        }

        [Fact]
        public void APackageNamedByItsProgId_IsNamedBeforeItsContentTypesAreRead()
        {
            // A zip whose content types say nothing: the ProgID of Word names it.
            byte[] zip = Zip(new[] { "word/document.xml", "<w/>" });
            DxfOle2Frame frame = Embedded(Unknown, "Word.Document.12", Stream("Package", zip));

            Assert.Equal(zip, frame.GetEmbeddedDocument(out string extension));
            Assert.Equal(".docx", extension);
        }

        [Fact]
        public void APackageOfAClassOfOffice_IsNamedByItsClass_WhenItsCompObjGivesNoProgId()
        {
            byte[] zip = Zip(new[] { "a.txt", "hello" });
            DxfOle2Frame sheet = Embedded(ExcelSheet12, null, Stream("Package", zip));
            Assert.Equal(zip, sheet.GetEmbeddedDocument(out string xlsx));
            Assert.Equal(".xlsx", xlsx);

            DxfOle2Frame word = Embedded(
                new Guid("F4754C9B-64F5-4B40-8AF4-679732AC0607"),
                null,
                Stream("Package", zip)
            );
            Assert.Equal(zip, word.GetEmbeddedDocument(out string docx));
            Assert.Equal(".docx", docx);
        }

        [Fact]
        public void AContentTypesPartOfMoreThanOneMegabyte_NamesNothing_ForAnyDeclaredLength()
        {
            string filler = new string(' ', (1 << 20) + 10);
            byte[] zip = Zip(
                new[]
                {
                    "[Content_Types].xml",
                    filler + "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml",
                }
            );

            Assert.Null(Embedded(Unknown, null, Stream("Package", zip)).GetEmbeddedDocument(out string extension));
            Assert.Equal(string.Empty, extension);
        }

        [Fact]
        public void APackageThatIsNotAZipOfOffice_GivesNoDocument()
        {
            DxfOle2Frame notZip = Embedded(
                Unknown,
                null,
                Stream("Package", Encoding.ASCII.GetBytes("plain text, not a zip"))
            );
            Assert.Null(notZip.GetEmbeddedDocument(out string extension));
            Assert.Equal(string.Empty, extension);

            DxfOle2Frame other = Embedded(Unknown, null, Stream("Package", Zip(new[] { "a.txt", "hello" })));
            Assert.Null(other.GetEmbeddedDocument(out _));
        }

        [Fact]
        public void AnExcelSheetOfTheOlderKind_GivesItsCompoundFileAsAnXls_AndAWordDocumentAsADoc()
        {
            DxfOle2Frame sheet = Embedded(ExcelSheet8, "Excel.Sheet.8", Stream("Workbook", new byte[600]));
            Assert.Equal(sheet.GetCompoundDocument(), sheet.GetEmbeddedDocument(out string xls));
            Assert.Equal(".xls", xls);

            DxfOle2Frame document = Embedded(Unknown, "Word.Document.8", Stream("WordDocument", new byte[600]));
            Assert.Equal(document.GetCompoundDocument(), document.GetEmbeddedDocument(out string doc));
            Assert.Equal(".doc", doc);

            DxfOle2Frame slides = Embedded(Unknown, "PowerPoint.Show.8", Stream("PowerPoint Document", new byte[600]));
            Assert.Equal(slides.GetCompoundDocument(), slides.GetEmbeddedDocument(out string ppt));
            Assert.Equal(".ppt", ppt);
        }

        [Fact]
        public void AStaticPicture_ALink_AFilePackedAndADamagedObject_GiveNoDocument()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfOle2FrameDrawings.R2018);

            foreach (string handle in new[] { "D10", "D11", "D12", "D13", "D14", "D15", "D18" })
            {
                Assert.Null(ByHandle<DxfOle2Frame>(db, handle).GetEmbeddedDocument(out string extension));
                Assert.Equal(string.Empty, extension);
            }
        }
    }
}
