using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Export;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// The section <c>AcDb:SummaryInfo</c> of a DWG of R2004 or later, where AutoCAD keeps the properties of the drawing that
    /// DWGPROPS shows, as AutoCAD 2021 writes it (read from the files it saved of R2004, R2007, R2010, R2013 and R2018, the same
    /// in all but the letters). Eight texts, each a count of characters with the end mark, then the characters and the end
    /// mark: UTF-16 in R2007 and later, the bytes of the drawing's code page in R2004. They are the title, subject, author,
    /// keywords, comments, who saved it last, the revision and the base of the hyperlinks. Then the time spent editing as two
    /// whole numbers (days, milliseconds), the date it was made and the date it was saved, each a Julian day number and the
    /// milliseconds of that day in universal time, a count of custom properties (16 bits), each a name and a value as texts,
    /// and two whole numbers of nought. A drawing of R2000 has no such section: its properties are the DWGPROPS record among
    /// its objects.
    /// </summary>
    internal static class DwgSummaryInfo
    {
        /// <summary>The names of the header variables the eight texts are of, in the order of the section.</summary>
        private static readonly string[] TextVariables =
        {
            "TITLE",
            "SUBJECT",
            "AUTHOR",
            "KEYWORDS",
            "COMMENTS",
            "LASTSAVEDBY",
            "REVISIONNUMBER",
            "HYPERLINKBASE",
        };

        /// <summary>What a section holds, its texts as the bytes the DXF of the drawing writes them in (UTF-8 from R2007, the code page's before).</summary>
        internal sealed class Fields
        {
            /// <summary>The eight texts: title, subject, author, keywords, comments, last saved by, revision, base of the hyperlinks.</summary>
            public readonly List<byte[]> Texts = new List<byte[]>();

            /// <summary>The custom properties, each its name and its value.</summary>
            public readonly List<KeyValuePair<byte[], byte[]>> Custom = new List<KeyValuePair<byte[], byte[]>>();
        }

        /// <summary>
        /// Reads a section; null where it is cut short, as a file with a broken section is still a drawing.
        /// </summary>
        /// <param name="data">The data of the section.</param>
        /// <param name="unicode">Whether the strings are UTF-16 (R2007 and later) rather than the bytes of the code page.</param>
        public static Fields Read(byte[] data, bool unicode)
        {
            if (data == null)
            {
                return null;
            }

            try
            {
                var fields = new Fields();
                int at = 0;

                for (int i = 0; i < TextVariables.Length; i++)
                {
                    fields.Texts.Add(Text(data, ref at, unicode));
                }

                // The time spent, the dates it was made and saved: two whole numbers each.
                at += 6 * 4;
                int count = Whole16(data, ref at);

                for (int i = 0; i < count; i++)
                {
                    byte[] name = Text(data, ref at, unicode);
                    byte[] value = Text(data, ref at, unicode);
                    fields.Custom.Add(new KeyValuePair<byte[], byte[]>(name, value));
                }

                return fields;
            }
            catch (IndexOutOfRangeException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// Writes the section of a drawing from its header: the texts of <c>$TITLE</c>, <c>$SUBJECT</c>, <c>$AUTHOR</c>,
        /// <c>$KEYWORDS</c>, <c>$COMMENTS</c>, <c>$LASTSAVEDBY</c>, <c>$REVISIONNUMBER</c> and <c>$HYPERLINKBASE</c>, the time
        /// spent from <c>$TDINDWG</c>, the dates from <c>$TDUCREATE</c> and <c>$TDUUPDATE</c> (the local ones where those are
        /// not in the header), and the custom properties. When the header holds no property variables and the named object
        /// dictionary carries an R2000 <c>DWGPROPS</c> XRECORD, reads the properties from that XRECORD instead.
        /// </summary>
        /// <param name="drawing">The drawing.</param>
        /// <param name="unicode">Whether the strings are written as UTF-16 (R2007 and later) rather than in the code page.</param>
        public static byte[] Write(DwgDrawing drawing, bool unicode)
        {
            var section = new MemoryStream();
            DxfDatabaseSummaryInfo dwgProps = HasHeaderPropertyVariables(drawing) ? null : ReadDwgProps(drawing);

            if (dwgProps != null)
            {
                string headerBase = DxfReader.Carets(drawing.HeaderText("HYPERLINKBASE", string.Empty));
                string[] texts =
                {
                    dwgProps.Title,
                    dwgProps.Subject,
                    dwgProps.Author,
                    dwgProps.Keywords,
                    dwgProps.Comments,
                    dwgProps.LastSavedBy,
                    dwgProps.RevisionNumber,
                    headerBase.Length > 0 ? headerBase : dwgProps.HyperlinkBase,
                };

                foreach (string value in texts)
                {
                    Text(section, drawing, value, unicode);
                }
            }
            else
            {
                foreach (string variable in TextVariables)
                {
                    Text(section, drawing, DxfReader.Carets(drawing.HeaderText(variable, string.Empty)), unicode);
                }
            }

            DwgFileWriter.Julian(drawing.HeaderText("TDINDWG", "0"), out int days, out int milliseconds);
            Whole32(section, days);
            Whole32(section, milliseconds);
            Date(section, drawing.Header("TDUCREATE") != null ? "TDUCREATE" : "TDCREATE", drawing);
            Date(section, drawing.Header("TDUUPDATE") != null ? "TDUUPDATE" : "TDUPDATE", drawing);

            if (dwgProps != null)
            {
                IReadOnlyList<KeyValuePair<string, string>> custom = dwgProps.CustomProperties;
                Whole16(section, Math.Min(ushort.MaxValue, custom.Count));

                for (int i = 0; i < custom.Count && i < ushort.MaxValue; i++)
                {
                    Text(section, drawing, custom[i].Key, unicode);
                    Text(section, drawing, custom[i].Value, unicode);
                }
            }
            else
            {
                Whole16(section, Math.Min(ushort.MaxValue, drawing.CustomProperties.Count));

                for (int i = 0; i < drawing.CustomProperties.Count && i < ushort.MaxValue; i++)
                {
                    Text(section, drawing, DxfReader.Carets(drawing.CustomProperties[i].Key), unicode);
                    Text(section, drawing, DxfReader.Carets(drawing.CustomProperties[i].Value), unicode);
                }
            }

            Whole32(section, 0);
            Whole32(section, 0);
            return section.ToArray();
        }

        /// <summary>
        /// Reads the drawing properties held in the named object dictionary's <c>DWGPROPS</c> XRECORD, if present; null otherwise.
        /// </summary>
        internal static DxfDatabaseSummaryInfo ReadDwgProps(DwgDrawing drawing)
        {
            DwgRecord root = drawing.Objects.Find(r => r.Type == "DICTIONARY" && r.Owner == 0);

            if (root == null)
            {
                return null;
            }

            ulong handle = 0;
            string key = null;

            foreach (KeyValuePair<int, string> group in root.Body)
            {
                if (group.Key == 3)
                {
                    key = group.Value;
                }
                else if ((group.Key == 350 || group.Key == 360) && key != null)
                {
                    if (string.Equals(key.Trim(), "DWGPROPS", StringComparison.OrdinalIgnoreCase))
                    {
                        handle = DwgRecord.Hex(group.Value);
                        break;
                    }

                    key = null;
                }
            }

            DwgRecord xrecord = handle == 0 ? null : drawing.Find(handle);

            if (xrecord == null || xrecord.Type != "XRECORD")
            {
                return null;
            }

            List<KeyValuePair<int, string>> body = xrecord.Body;
            int start = body.FindIndex(g => g.Key == 100 && g.Value.Trim() == "AcDbXrecord");

            if (start < 0)
            {
                return null;
            }

            start++;

            if (start < body.Count && body[start].Key == 280)
            {
                start++;
            }

            var data = new List<DxfTypedValue>(body.Count - start);

            for (int i = start; i < body.Count; i++)
            {
                data.Add(DxfTypedValue.Read(body[i].Key, body[i].Value));
            }

            return DxfDatabaseSummaryInfo.Read(data);
        }

        private static bool HasHeaderPropertyVariables(DwgDrawing drawing)
        {
            if (drawing.CustomProperties.Count > 0)
            {
                return true;
            }

            // Standard header summary variables (excluding HYPERLINKBASE, which R2000 also carries alongside DWGPROPS,
            // and excluding LASTSAVEDBY alone when a legacy R2018 DXF still holds DWGPROPS).
            for (int i = 0; i < 7; i++)
            {
                if (i != 5 && drawing.Header(TextVariables[i]) != null)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The page size AutoCAD gives the section: its length up to the next 128 bytes.</summary>
        public static int PageSize(byte[] section) => Math.Max(0x80, (section.Length + 0x7F) & ~0x7F);

        private static byte[] Text(byte[] data, ref int at, bool unicode)
        {
            int length = Whole16(data, ref at);

            if (length == 0)
            {
                return new byte[0];
            }

            int size = length * (unicode ? 2 : 1);

            if (at + size > data.Length)
            {
                throw new IndexOutOfRangeException();
            }

            // The count normally includes a trailing NUL; keep all units if a writer omitted it.
            int unit = unicode ? 2 : 1;
            bool hasTerminator = unicode
                ? data[at + size - 2] == 0 && data[at + size - 1] == 0
                : data[at + size - 1] == 0;
            int body = hasTerminator ? size - unit : size;
            byte[] text = unicode ? Encoding.UTF8.GetBytes(Encoding.Unicode.GetString(data, at, body)) : new byte[body];

            if (!unicode)
            {
                Buffer.BlockCopy(data, at, text, 0, body);
            }

            at += size;
            return text;
        }

        private static void Text(Stream section, DwgDrawing drawing, string text, bool unicode)
        {
            byte[] bytes = unicode ? Encoding.Unicode.GetBytes(text ?? string.Empty) : drawing.PageBytes(text);
            int unit = unicode ? 2 : 1;
            // AutoCAD 2021 reads the 16-bit character count (including the NUL terminator) as signed, refusing AC1032
            // (ErrorStatus=53) and crashing on AC1018 (c00000fdh) at count >= 32 768, so at most 32 766 units fit safely.
            int maxBody = (short.MaxValue - 1) * unit;
            int written = Math.Min(bytes.Length, maxBody);

            if (
                unicode
                && written == maxBody
                && written >= 2
                && char.IsHighSurrogate((char)(bytes[written - 2] | (bytes[written - 1] << 8)))
            )
            {
                written -= 2;
            }

            Whole16(section, written / unit + 1);
            section.Write(bytes, 0, written);
            section.Write(new byte[unit], 0, unit);
        }

        private static void Date(Stream section, string variable, DwgDrawing drawing)
        {
            DwgFileWriter.Julian(drawing.HeaderText(variable, "0"), out int day, out int milliseconds);
            Whole32(section, day);
            Whole32(section, milliseconds);
        }

        private static int Whole16(byte[] data, ref int at)
        {
            if (at + 2 > data.Length)
            {
                throw new IndexOutOfRangeException();
            }

            int value = data[at] | (data[at + 1] << 8);
            at += 2;
            return value;
        }

        private static void Whole16(Stream section, int value)
        {
            section.WriteByte((byte)value);
            section.WriteByte((byte)(value >> 8));
        }

        private static void Whole32(Stream section, int value)
        {
            for (int i = 0; i < 4; i++)
            {
                section.WriteByte((byte)(value >> (8 * i)));
            }
        }
    }
}
