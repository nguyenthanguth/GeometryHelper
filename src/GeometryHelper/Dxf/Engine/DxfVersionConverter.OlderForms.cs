using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfVersionConverter
    {
        #region The version of a multileader

        private const string MLeaderApplication = "ACAD_MLEADERVER";

        /// <summary>
        /// Gives each multileader and each multileader style of a drawing saved before R2010 the extended data of the application
        /// <c>ACAD_MLEADERVER</c> (the version 2) that AutoCAD keeps on it in such a file, and registers the application at the end of
        /// the APPID table with the next handle of the drawing, as AutoCAD does. One that has the data already is left as it is, and
        /// so is a drawing with no APPID table or no handle to give (nothing is written that names no application).
        /// </summary>
        private void MLeadersVersion()
        {
            if (_target >= 1024)
            {
                return;
            }

            var lacking = new List<Record>();

            foreach (string name in new[] { "BLOCKS", "ENTITIES", "OBJECTS" })
            {
                Section section = Find(name);

                if (section == null)
                {
                    continue;
                }

                foreach (Record record in section.Records)
                {
                    if (
                        !record.Dropped
                        && (record.Type == "MULTILEADER" || record.Type == "MLEADERSTYLE")
                        && !record.Groups.Exists(g =>
                            g.Code == 1001
                            && string.Equals(g.Value.Trim(), MLeaderApplication, StringComparison.Ordinal)
                        )
                    )
                    {
                        lacking.Add(record);
                    }
                }
            }

            if (lacking.Count == 0 || !RegisterApplication(MLeaderApplication))
            {
                return;
            }

            foreach (Record record in lacking)
            {
                record.Groups.Add(new Group(1001, MLeaderApplication));
                record.Groups.Add(Whole(1070, 2));
            }
        }

        /// <summary>
        /// Puts the application <paramref name="name"/> at the end of the APPID table, its count one more, with the next handle of the
        /// drawing and the table as its owner. True where the table has the application already or it was put there; false where the
        /// drawing has no APPID table, or has handles and no seed to take one from.
        /// </summary>
        private bool RegisterApplication(string name)
        {
            Section tables = Find("TABLES");

            if (tables == null)
            {
                return false;
            }

            int head = tables.Records.FindIndex(r => r.Type == "TABLE" && TableName(r) == "APPID");

            if (head < 0)
            {
                return false;
            }

            int end = head + 1;

            while (
                end < tables.Records.Count
                && tables.Records[end].Type != "ENDTAB"
                && tables.Records[end].Type != "TABLE"
            )
            {
                if (
                    tables.Records[end].Type == "APPID"
                    && string.Equals(
                        tables.Records[end].Groups.Find(g => g.Code == 2).Value?.Trim(),
                        name,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    return true;
                }

                end++;
            }

            string table = HandleOf(tables.Records[head]);
            string handle = table == null ? null : HandleAfterTheLast();

            var application = new Record();
            application.Groups.Add(new Group(0, "APPID"));

            if (handle != null)
            {
                application.Groups.Add(new Group(5, handle));
                application.Groups.Add(new Group(330, table));
            }

            application.Groups.Add(new Group(100, "AcDbSymbolTableRecord"));
            application.Groups.Add(new Group(100, "AcDbRegAppTableRecord"));
            application.Groups.Add(new Group(2, name));
            application.Groups.Add(Whole(70, 0));
            tables.Records.Insert(end, application);

            List<Group> groups = tables.Records[head].Groups;
            int count = groups.FindIndex(g => g.Code == 70);

            if (count >= 0 && Number(groups[count].Value, out int entries))
            {
                groups[count] = Whole(70, entries + 1);
            }

            return true;
        }

        /// <summary>
        /// The handle after the highest of the records the file keeps (tables, blocks, entities and objects), as hexadecimal; the seed
        /// of the drawing (<c>$HANDSEED</c>) moves past it where it is not past it already, so that a seed that lags behind (a file of
        /// another maker's) does not hand it out twice.
        /// </summary>
        private string HandleAfterTheLast()
        {
            ulong highest = NextFreeHandle();
            _nextHandle = highest < ulong.MaxValue ? highest + 1 : ulong.MaxValue;
            Record seed = _seed
                ?? (_seed = Find("HEADER")?.Records.Find(r => r.Groups[0].Value == "$HANDSEED" && r.Groups.Count > 1));

            if (
                seed != null
                && ulong.TryParse(
                    seed.Groups[1].Value.Trim(),
                    NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture,
                    out ulong next
                )
                && next <= highest
            )
            {
                seed.Groups[1] = new Group(
                    seed.Groups[1].Code,
                    _nextHandle.Value.ToString("X", CultureInfo.InvariantCulture)
                );
            }

            return highest.ToString("X", CultureInfo.InvariantCulture);
        }

        /// <summary>The name of the table a TABLE record opens (its group 2); null where it has none.</summary>
        private static string TableName(Record head)
        {
            int at = head.Groups.FindIndex(g => g.Code == 2);
            return at < 0 ? null : head.Groups[at].Value.Trim();
        }

        #endregion

        #region The letters of an escape

        /// <summary>
        /// Puts the letters of a drawing of R2004 or before in place of their escapes where it is saved as R2007 or later. A DXF of
        /// R2004 and before holds a letter beyond its code page as <c>\U+1EDB</c> and a letter of a multibyte code page as
        /// <c>\M+182A0</c> (the Shift-JIS a); a DXF of R2007 and later holds the letters themselves, and AutoCAD finds a layer's name
        /// that still has the escape "Un-normalized" (AUDIT). An escape typed in the text of a drawing of R2007 or later is the text,
        /// and is left.
        /// </summary>
        private void Letters()
        {
            if (_source >= 1021 || _target < 1021)
            {
                return;
            }

            foreach (Section section in _sections)
            {
                foreach (Record record in section.Records)
                {
                    if (record.Dropped)
                    {
                        continue;
                    }

                    List<Group> groups = record.Groups;

                    for (int i = 0; i < groups.Count; i++)
                    {
                        string value = groups[i].Value;

                        if (value.IndexOf('\\') < 0)
                        {
                            continue;
                        }

                        string letters = DecodeForUtf8(value);

                        if (!string.Equals(letters, value, StringComparison.Ordinal))
                        {
                            groups[i] = new Group(groups[i].Code, letters);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Decodes DXF <c>\U+XXXX</c> / <c>\M+nXXXX</c> escapes for R2007+ while keeping <c>\U+005E</c> (<c>^</c>) and
        /// <c>\U+0000</c> (NUL) escaped so literal carets cannot turn into caret control codes like <c>^J</c> and no raw NUL
        /// byte is emitted.
        /// </summary>
        private static string DecodeForUtf8(string value)
        {
            var result = new System.Text.StringBuilder(value.Length);
            int start = 0;

            for (int i = 0; i + 7 <= value.Length; i++)
            {
                if (
                    value[i] == '\\'
                    && (value[i + 1] == 'U' || value[i + 1] == 'u')
                    && value[i + 2] == '+'
                    && (
                        string.Compare(value, i + 3, "005E", 0, 4, StringComparison.OrdinalIgnoreCase) == 0
                        || string.Compare(value, i + 3, "0000", 0, 4, StringComparison.Ordinal) == 0
                    )
                )
                {
                    if (i > start)
                    {
                        result.Append(SafeDecoded(DxfReader.Decode(value.Substring(start, i - start))));
                    }

                    result.Append(value, i, 7);
                    i += 6;
                    start = i + 1;
                }
            }

            if (start == 0)
            {
                return SafeDecoded(DxfReader.Decode(value));
            }

            if (start < value.Length)
            {
                result.Append(SafeDecoded(DxfReader.Decode(value.Substring(start))));
            }

            return result.ToString();
        }

        /// <summary>
        /// Keeps decoded escape values valid for DXF R2007+ ASCII/UTF-8 text: line breaks become caret codes
        /// (<c>^J</c>/<c>^M</c>, as AutoCAD 2021 writes them), NUL stays escaped as <c>\U+0000</c>, and UTF-16 surrogates
        /// stay escaped as <c>\U+XXXX</c> rather than emitting raw 4-byte UTF-8.
        /// </summary>
        private static string SafeDecoded(string text)
        {
            int dirty = -1;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (c == '\n' || c == '\r' || c == '\0' || char.IsSurrogate(c))
                {
                    dirty = i;
                    break;
                }
            }

            if (dirty < 0)
            {
                return text;
            }

            var made = new System.Text.StringBuilder(text.Length + 8);
            made.Append(text, 0, dirty);

            for (int i = dirty; i < text.Length; i++)
            {
                char c = text[i];

                if (c == '\n')
                {
                    made.Append("^J");
                }
                else if (c == '\r')
                {
                    made.Append("^M");
                }
                else if (c == '\0' || char.IsSurrogate(c))
                {
                    made.Append("\\U+").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                }
                else
                {
                    made.Append(c);
                }
            }

            return made.ToString();
        }

        #endregion
    }
}
