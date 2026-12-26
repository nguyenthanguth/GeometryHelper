using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Objects of a class the reader does not decode, such as the <c>VLO-VL_U</c> of <c>vlax-ldata-put</c>: a DWG read and
    /// saved as DWG holds them as the file held them.
    /// </summary>
    public class DwgKeptObjectsTests
    {
        private const ulong Kept = 0xFFF0;

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1027")]
        [InlineData("AC1024")]
        public void AnObjectNotRead_IsWrittenAgainBitForBit_InR2010AndLater(string version)
        {
            DxfDatabase database = WithKeptObject(out ulong root, out ulong application);

            DxfDatabase read = Reopened(database, version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            DwgRawObject raw = Assert.Single(read.File.RawObjects);
            DwgRawObject given = database.File.RawObjects[0];
            Assert.Equal("VLO-VL_U", raw.Name);
            Assert.Equal(Kept, raw.Handle);
            Assert.Equal(root, raw.Owner);
            Assert.Equal(new[] { root }, raw.Reactors);
            KeyValuePair<ulong, byte[]> data = Assert.Single(raw.ExtendedData);
            Assert.Equal(application, data.Key);
            Assert.Equal(given.ExtendedData[0].Value, data.Value);
            Assert.Equal(Bits(given, given.DataAt, given.DataBits), Bits(raw, raw.DataAt, raw.DataBits));
            Assert.Equal(Bits(given, given.StringsAt, given.StringBits), Bits(raw, raw.StringsAt, raw.StringBits));
            Assert.Equal(Bits(given, given.HandlesAt, given.HandleBits), Bits(raw, raw.HandlesAt, raw.HandleBits));

            // And once more from what was read.
            DwgRawObject again = Assert.Single(Reopened(read, version, out leftOut).File.RawObjects);
            Assert.Equal(Bits(raw, raw.DataAt, raw.DataBits), Bits(again, again.DataAt, again.DataBits));
            Assert.Equal(raw.HandleBits, again.HandleBits);
        }

        [Theory]
        [InlineData("AC1021")]
        [InlineData("AC1018")]
        [InlineData("AC1015")]
        public void AnObjectOfR2018_IsLeftOutOfAnEarlierFile_AndToldSo(string version)
        {
            DxfDatabase database = WithKeptObject(out _, out _);

            DxfDatabase read = Reopened(database, version, out IDictionary<string, int> leftOut);

            Assert.Null(read.File.RawObjects);
            Assert.Equal(1, leftOut["VLO-VL_U"]);
        }

        [Fact]
        public void AnObjectItsDictionaryNoLongerNames_IsNotWritten()
        {
            DxfDatabase database = WithKeptObject(out _, out _, named: false);

            DxfDatabase read = Reopened(database, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Null(read.File.RawObjects);
            Assert.Equal(1, leftOut["VLO-VL_U"]);
        }

        [Fact]
        public void ADictionaryThatDoesNotOwnIt_DoesNotNameIt()
        {
            DxfDatabase database = WithKeptObject(out _, out _, namedAlsoBy: "ACAD_GROUP");

            byte[] dwg = DwgWriter.ToDwg(database, "AC1032");

            string text = System.Text.Encoding.UTF8.GetString(DwgTranscoder.ToDxf(dwg));
            Assert.Equal(1, Count(text, "350\r\nFFF0\r\n") + Count(text, "350\nFFF0\n"));
        }

        [Fact]
        public void TheDxfOfSuchADrawing_HasNoEntryForTheObject()
        {
            DxfDatabase read = Reopened(WithKeptObject(out _, out _), "AC1032", out _);

            var saved = new MemoryStream();
            read.Save(saved);
            string text = System.Text.Encoding.UTF8.GetString(saved.ToArray());

            Assert.DoesNotContain("GB_LDATA", text);
        }

        [Theory]
        [InlineData("VLO-VL_U", 1032, "AC1024", true)]
        [InlineData("GB_OTHER", 1032, "AC1027", true)]
        [InlineData("GB_OTHER", 1027, "AC1032", true)]
        [InlineData("GB_OTHER", 1032, "AC1024", false)]
        [InlineData("GB_OTHER", 1024, "AC1032", false)]
        [InlineData("GB_OTHER", 1024, "AC1024", true)]
        public void TheBitsOfR2010_AreNotThoseOfLaterVersions_ButForTheRecordsOfLdata(
            string name,
            int from,
            string version,
            bool written
        )
        {
            DxfDatabase database = WithKeptObject(out _, out _, name: name);
            database.File.RawObjects[0].Version = from;

            DxfDatabase read = Reopened(database, version, out IDictionary<string, int> leftOut);

            Assert.Equal(written, read.File.RawObjects != null);
            Assert.Equal(written, leftOut.Count == 0);
        }

        [Theory]
        [InlineData((byte)0x31)]
        [InlineData((byte)0x51)]
        public void AnObjectThatHoldsOneNotWritten_ByAHardHandle_IsNotWritten(byte code)
        {
            DxfDatabase database = WithKeptObject(out _, out _, name: "GB_OTHER");
            DwgRawObject holder = database.File.RawObjects[0];

            // A handle of hard ownership or a hard pointer, to FFE0, which the drawing has nothing of.
            Array.Copy(new byte[] { (byte)(code + 1), 0xFF, 0xE0 }, 0, holder.Bytes, 9, 3);
            holder.HandlesAt = 72;
            holder.HandleBits = 24;

            DxfDatabase read = Reopened(database, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Null(read.File.RawObjects);
            Assert.Equal(1, leftOut["GB_OTHER"]);
        }

        [Theory]
        [InlineData("LAYER_INDEX")]
        [InlineData("SPATIAL_INDEX")]
        public void AnIndex_IsNotKept(string name)
        {
            DxfDatabase database = WithKeptObject(out _, out _, name: name);

            DxfDatabase read = Reopened(database, "AC1032", out _);

            Assert.Null(read.File.RawObjects);
        }

        [Fact]
        public void AStepOfAnUndoList_ReadBackAndGivenWhatWasNotRead_SavesTheObjectStill()
        {
            DxfDatabase database = Reopened(WithKeptObject(out _, out _), "AC1032", out _);
            var state = new MemoryStream();
            database.SaveState(state);
            DxfDatabase back = DxfDatabase.Open(new MemoryStream(state.ToArray()));

            back.CarryUnread(database);
            DxfDatabase read = Reopened(back, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            Assert.Equal(Kept, Assert.Single(read.File.RawObjects).Handle);
        }

        // AutoCAD's own answer: after LAYDEL or ERASE the record stays, its handle of what is gone dropped, the references
        // to the handles and reals left numbered anew and those to it written -1, which reads as nil.
        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1024")]
        public void ARecordOfLdata_NamingWhatIsErased_IsKept_ItsReferenceWrittenAsAutoCadWritesIt(string version)
        {
            DxfDatabase database = WithKeptObject(out ulong root, out _);
            database.LayerTable.Add(new DxfLayerTableRecord { Name = "L1" });
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            database.ModelSpace.AppendEntity(line);
            ulong layer = Convert.ToUInt64(database.LayerTable["L1"].Handle, 16);
            DwgRawObject raw = database.File.RawObjects[0];
            const string Text =
                "((&VLO-E . 0) &VLO-E . 1) \"a\\\"(&VLO-E . 0)\" (&VLO-R . 2) (&VLO-E . 3) (&VLO-E . 0) &VLO-E . -1";

            // The number of AutoCAD's records, the length of the text, the count of the values it takes from outside the
            // text, each of them as a byte of its kind (1 a handle, 2 a real and then the real), and the text.
            var data = new DwgBitWriter();
            data.BitLong(-64512);
            data.BitLong(Text.Length);
            data.BitLong(4);
            data.RawChar(1);
            data.RawChar(1);
            data.RawChar(2);
            data.BitDouble(2.5);
            data.RawChar(1);
            data.Bytes(System.Text.Encoding.ASCII.GetBytes(Text));
            int dataBits = (int)data.Position;
            data.PadToByte();
            byte[] head = data.ToArray();

            var handles = new DwgBitWriter();
            handles.Handle(5, Convert.ToUInt64(line.Handle, 16));
            handles.Handle(5, layer);
            handles.Handle(5, root);
            int handleBits = (int)handles.Position;
            handles.PadToByte();
            byte[] tail = handles.ToArray();

            var bytes = new byte[head.Length + tail.Length];
            head.CopyTo(bytes, 0);
            tail.CopyTo(bytes, head.Length);
            raw.Bytes = bytes;
            raw.DataBits = dataBits;
            raw.StringsAt = 0;
            raw.StringBits = 0;
            raw.HandlesAt = 8 * head.Length;
            raw.HandleBits = handleBits;

            line.Erase();
            database.LayerTable["L1"].EraseEmptied();
            DxfDatabase read = Reopened(database, version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            DwgRawObject kept = Assert.Single(read.File.RawObjects);
            var written = new DwgBitReader(kept.Bytes, kept.DataAt, kept.DataAt + kept.DataBits);
            const string Expected =
                "((&VLO-E . -1) &VLO-E . -1) \"a\\\"(&VLO-E . 0)\" (&VLO-R . 0) (&VLO-E . 1) (&VLO-E . -1) &VLO-E . -1";
            Assert.Equal(-64512, written.BitLong());
            Assert.Equal(Expected.Length, written.BitLong());
            Assert.Equal(2, written.BitLong());
            Assert.Equal(2, written.RawChar());
            Assert.Equal(2.5, written.BitDouble());
            Assert.Equal(1, written.RawChar());
            Assert.Equal(Expected, System.Text.Encoding.ASCII.GetString(written.Bytes(Expected.Length)));
            Assert.Equal(0, written.Remaining);
            var named = new DwgBitReader(kept.Bytes, kept.HandlesAt, kept.HandlesAt + kept.HandleBits);
            Assert.Equal(root, named.Handle(kept.Handle, out int code));
            Assert.Equal(5, code);
            Assert.Equal(0, named.Remaining);

            // What the drawing kept is not changed: the record of an undo step still names the line and the layer.
            Assert.Same(raw, database.File.RawObjects[0]);
            Assert.Equal(handleBits, raw.HandleBits);
        }

        [Fact]
        public void ARecordOfLdataNotLaidOutAsMeasured_AndNamingWhatIsGone_IsLeftOutByName()
        {
            DxfDatabase database = WithKeptObject(out _, out _);
            DwgRawObject holder = database.File.RawObjects[0];
            Array.Copy(new byte[] { 0x52, 0xFF, 0xE0 }, 0, holder.Bytes, 9, 3);
            holder.HandlesAt = 72;
            holder.HandleBits = 24;

            DxfDatabase read = Reopened(database, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Null(read.File.RawObjects);
            Assert.Equal(1, leftOut["VLO-VL_U"]);
        }

        private static int Count(string text, string part) =>
            (text.Length - text.Replace(part, "").Length) / part.Length;

        // The bits as a text of 0 and 1.
        private static string Bits(DwgRawObject raw, int at, int count)
        {
            var reader = new DwgBitReader(raw.Bytes, at, at + count);
            var bits = new char[count];

            for (int i = 0; i < count; i++)
            {
                bits[i] = reader.Bit() ? '1' : '0';
            }

            return new string(bits);
        }

        internal static DxfDatabase Reopened(DxfDatabase database, string version, out IDictionary<string, int> leftOut)
        {
            byte[] dwg = DwgWriter.ToDwg(database, version, out leftOut);

            using (var stream = new MemoryStream(dwg, false))
            {
                return DwgReader.Open(stream);
            }
        }

        // A new drawing whose named object dictionary holds, under GB_LDATA, an object of the class of vlax-ldata-put with
        // 36 bits of data, 32 of texts, one handle and extended data of ACAD.
        internal static DxfDatabase WithKeptObject(
            out ulong root,
            out ulong application,
            bool named = true,
            string namedAlsoBy = null,
            string name = "VLO-VL_U"
        )
        {
            var blank = new DxfDatabase("AC1032");
            DwgDrawing drawing = DwgDrawing.Parse(blank.ToText());
            DwgRecord dictionary = drawing.Objects.Find(r => r.Type == "DICTIONARY");
            root = dictionary.Handle;
            application = drawing.HandleOf("APPID", "ACAD");
            string rootHandle = root.ToString("X", CultureInfo.InvariantCulture);
            string[] lines = blank.ToText().Replace("\r\n", "\n").Split('\n');
            var text = new List<string>();
            bool inRoot = false;
            bool inOther = false;
            string other =
                namedAlsoBy == null
                    ? null
                    : dictionary.Body[dictionary.Body.FindIndex(g => g.Value.Trim() == namedAlsoBy) + 1].Value.Trim();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                string value = lines[i + 1].Trim();

                if (code == "0")
                {
                    inRoot = false;
                    inOther = false;
                }

                text.Add(lines[i]);
                text.Add(lines[i + 1]);

                if (code == "2" && value == "CLASSES")
                {
                    text.AddRange(new[] { "0", "CLASS", "1", name, "2", "vlo_VL_U", "3", "ObjectDBX Classes" });
                    text.AddRange(new[] { "90", "0", "91", "1", "280", "0", "281", "0" });
                }

                if (code == "5")
                {
                    inRoot = value == rootHandle;
                    inOther = value == other;
                }

                // Past the flags of the two dictionaries, their entries.
                if (code == "281" && ((inRoot && named) || inOther))
                {
                    text.AddRange(new[] { "3", "GB_LDATA", "350", "FFF0" });
                }
            }

            DxfDatabase database = DxfDatabase.Parse(string.Join("\r\n", text) + "\r\n");

            // 36 bits of data from bit 0, 32 of texts from bit 40, a soft pointer to the handle C from bit 80.
            database.File.RawObjects = new List<DwgRawObject>
            {
                new DwgRawObject
                {
                    Name = name,
                    Version = 1032,
                    Handle = Kept,
                    Owner = root,
                    Reactors = new List<ulong> { root },
                    ExtendedData = new List<KeyValuePair<ulong, byte[]>>
                    {
                        new KeyValuePair<ulong, byte[]>(application, new byte[] { 70, 7, 0 }),
                    },
                    Bytes = new byte[] { 0xA5, 0x3C, 0x0F, 0x91, 0xB0, 0x12, 0x34, 0x56, 0x78, 0, 0x41, 0x0C },
                    DataAt = 0,
                    DataBits = 36,
                    StringsAt = 40,
                    StringBits = 32,
                    HandlesAt = 80,
                    HandleBits = 16,
                },
            };

            return database;
        }
    }
}
