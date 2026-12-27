using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfVersionConverter
    {
        #region Header variables a version has no place for

        private const string VariableDictionaryName = "AcDbVariableDictionary";

        // Whether a DICTIONARYVAR was made of a header variable, which the CLASSES section then lists.
        private bool _keptVariables;

        /// <summary>The dictionary AutoCAD keeps the dimension variables of R2007 in, saved to R2000 or R2004.</summary>
        private const string RoundTripVariables = "ACAD_2007HEADERVARS_RT";

        // How a header variable is kept in a version that has no place for it in the header, measured by SAVEAS of one drawing to
        // each version: a DICTIONARYVAR of AcDbVariableDictionary, or an XRECORD of ACAD_2007HEADERVARS_RT.
        internal sealed class KeptVariable
        {
            internal KeptVariable(string name, int code, string unsaid = null, int xrecordCode = 0, string entry = null)
            {
                Name = name;
                Code = code;
                Unsaid = unsaid;
                XrecordCode = xrecordCode;
                Entry = entry ?? name;
            }

            /// <summary>The header variable, without its <c>$</c>.</summary>
            internal string Name { get; }

            /// <summary>The group code of the header.</summary>
            internal int Code { get; }

            /// <summary>The value AutoCAD writes no record for, since it reads it where there is none; null where it always writes one.</summary>
            internal string Unsaid { get; }

            /// <summary>The group of the XRECORD; nought for a DICTIONARYVAR.</summary>
            internal int XrecordCode { get; }

            internal string Entry { get; }
        }

        internal static readonly KeptVariable[] Kept =
        {
            new KeptVariable("SORTENTS", 280),
            new KeptVariable("INDEXCTL", 280),
            new KeptVariable("HIDETEXT", 280, "0"),
            new KeptVariable("XCLIPFRAME", 280),
            new KeptVariable("HALOGAP", 280, "0"),
            new KeptVariable("OBSCOLOR", 70, "257"),
            new KeptVariable("OBSLTYPE", 280, "0"),
            new KeptVariable("INTERSECTIONDISPLAY", 280, "0"),
            new KeptVariable("INTERSECTIONCOLOR", 70, "257"),
            new KeptVariable("DIMASSOC", 280),
            new KeptVariable("PROJECTNAME", 1, string.Empty),
            new KeptVariable("CAMERADISPLAY", 290, "0"),
            new KeptVariable("LENSLENGTH", 40, "50"),
            new KeptVariable("CAMERAHEIGHT", 40, "0"),
            new KeptVariable("STEPSPERSEC", 40, "2"),
            new KeptVariable("STEPSIZE", 40, "6"),
            new KeptVariable("PSOLWIDTH", 40, "0.25"),
            new KeptVariable("PSOLHEIGHT", 40, "4"),
            new KeptVariable("LOFTANG1", 40, "1.570796"),
            new KeptVariable("LOFTANG2", 40, "1.570796"),
            new KeptVariable("LOFTMAG1", 40, "0"),
            new KeptVariable("LOFTMAG2", 40, "0"),
            new KeptVariable("LOFTPARAM", 70, "7"),
            new KeptVariable("LOFTNORMALS", 280, "1"),
            new KeptVariable("LATITUDE", 40, "37.795"),
            new KeptVariable("LONGITUDE", 40, "-122.394"),
            new KeptVariable("NORTHDIRECTION", 40, "0"),
            new KeptVariable("TIMEZONE", 70, "-8000"),
            new KeptVariable("LIGHTGLYPHDISPLAY", 280, "1"),
            new KeptVariable("SOLIDHIST", 280, "0"),
            new KeptVariable("SHOWHIST", 280, "1"),
            new KeptVariable("DWFFRAME", 280, "2"),
            new KeptVariable("DGNFRAME", 280, "0"),
            new KeptVariable("CSHADOW", 280, "0"),
            new KeptVariable("SHADOWPLANELOCATION", 40, "0"),
            new KeptVariable("CMATERIAL", 347, "ByLayer", 340),
            new KeptVariable("DIMARCSYM", 70, "0", 70),
            new KeptVariable("DIMFXL", 40, "1", 40),
            new KeptVariable("DIMFXLON", 70, "0", 290),
            new KeptVariable("DIMJOGANG", 40, "0.785398", 40),
            new KeptVariable("DIMLTEX1", 6, string.Empty, 340),
            new KeptVariable("DIMLTEX2", 6, string.Empty, 340),
            new KeptVariable("DIMLTYPE", 6, string.Empty, 340),
            new KeptVariable("DIMTXTDIRECTION", 70, "0", 290, "DIMTEXTDIRECTION"),
            new KeptVariable("DIMTFILL", 70, "0", 70),
            new KeptVariable("DIMTFILLCLR", 70, "0", 1004),
            new KeptVariable("INTERFERECOLOR", 62, "1", 1004),
            new KeptVariable("INTERFEREOBJVS", 345, "Realistic", 340),
            new KeptVariable("INTERFEREVPVS", 346, "Wireframe", 340),
            new KeptVariable("REALWORLDSCALE", 290, "1", 290),
        };

        /// <summary>
        /// Going to a version that has no place in the header for a variable the drawing gives, keeps it where AutoCAD 2021 does:
        /// in a DICTIONARYVAR, or, for the dimension variables, materials and visual styles R2007 brought, in an XRECORD of
        /// <c>ACAD_2007HEADERVARS_RT</c>. A DICTIONARYVAR the drawing holds for it already takes the header's value. The variable
        /// AutoCAD writes no record for, where it has the value read without one, gets none. A variable the header does not
        /// give is read as AutoCAD 2021 reads it there, whatever a record of the drawing says: the record is taken away, but
        /// hidden texts and associative dimensions, which the earlier version reads otherwise, are written as the later one
        /// reads them (1 and 2).
        /// </summary>
        private void KeepVariablesGoingDown(Section header)
        {
            if (_target >= _source)
            {
                return;
            }

            Record root = RootDictionary();

            if (root == null)
            {
                return;
            }

            foreach (KeptVariable variable in Kept)
            {
                int since = DxfVersions.SinceOfVariable("$" + variable.Name);

                if (since <= _target || since > _source)
                {
                    continue;
                }

                Record said = header.Records.Find(r => r.Groups[0].Value == "$" + variable.Name && r.Groups.Count > 1);

                string value = said?.Groups[1].Value.Trim() ?? Unsaid(header, variable.Name, "1", "2");

                if (variable.XrecordCode == 0)
                {
                    if (value != null)
                    {
                        KeepInDictionaryVariable(root, variable, value);
                    }
                    else
                    {
                        DropEntry(EntryOf(root, VariableDictionaryName), variable.Entry);
                    }
                }
                else if (_target < 1021)
                {
                    // A record left of an earlier way down (a DWG written in a later version keeps them) is not the header's.
                    DropEntry(EntryOf(root, RoundTripVariables), variable.Entry);

                    if (value != null)
                    {
                        KeepInRoundTrip(root, variable, value);
                    }
                }
            }
        }

        // What a version reads for hidden texts and associative dimensions where the drawing says nothing of them, which is
        // not the same before R2004 and from it on; null for the other variables, and for DIMASSOC where DIMASO says it.
        private static string Unsaid(Section header, string name, string hideText, string dimAssoc) =>
            name == "HIDETEXT" ? hideText
            : name == "DIMASSOC" && !header.Records.Exists(r => r.Groups[0].Value == "$DIMASO") ? dimAssoc
            : null;

        /// <summary>Takes the object a dictionary holds under a name, and its entry, out of the drawing.</summary>
        private void DropEntry(Record dictionary, string name)
        {
            int entry = dictionary == null ? -1 : FindDictionaryEntry(dictionary.Groups, name, true);

            if (entry < 0)
            {
                return;
            }

            if (ObjectsByHandle().TryGetValue(dictionary.Groups[entry + 1].Value.Trim(), out Record record))
            {
                record.Dropped = true;
            }

            dictionary.Groups.RemoveRange(entry, 2);
        }

        private void KeepInDictionaryVariable(Record root, KeptVariable variable, string value)
        {
            string text = VariableText(variable, value);
            Record variables = EntryOf(root, VariableDictionaryName);
            Record kept = variables == null ? null : EntryOf(variables, variable.Entry);

            if (kept != null)
            {
                int at = kept.Groups.FindIndex(g => g.Code == 1);

                if (at >= 0)
                {
                    kept.Groups[at] = new Group(1, text);
                }

                return;
            }

            if (IsUnsaid(variable, value))
            {
                return;
            }

            variables = variables ?? AddDictionary(root, VariableDictionaryName);
            _keptVariables = true;
            AddObject(
                variables,
                variable.Entry,
                "DICTIONARYVAR",
                new[] { new Group(100, "DictionaryVariables"), Whole(280, 0), new Group(1, text) }
            );
        }

        private void KeepInRoundTrip(Record root, KeptVariable variable, string value)
        {
            if (IsUnsaid(variable, value))
            {
                return;
            }

            Group data;

            if (variable.Code == 6)
            {
                string handle = HandleOfLinetype(value);

                if (handle == null)
                {
                    return;
                }

                data = new Group(340, handle);
            }
            else if (variable.XrecordCode == 1004)
            {
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
                {
                    return;
                }

                data = new Group(1004, ColorBytes(index));
            }
            else if (variable.XrecordCode == 340)
            {
                data = new Group(340, value);
            }
            else if (variable.Code == 290 || variable.XrecordCode == 290)
            {
                data = Whole(290, value == "0" ? 0 : 1);
            }
            else if (variable.XrecordCode == 40)
            {
                data = new Group(40, value);
            }
            else if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int whole))
            {
                data = Whole(variable.XrecordCode, whole);
            }
            else
            {
                return;
            }

            Record variables = EntryOf(root, RoundTripVariables) ?? AddDictionary(root, RoundTripVariables);
            AddObject(
                variables,
                variable.Entry,
                "XRECORD",
                new[] { new Group(100, "AcDbXrecord"), Whole(280, 1), data }
            );
        }

        /// <summary>
        /// Going to a version that has a place in the header for a variable the drawing keeps elsewhere, gives the header the
        /// value of its DICTIONARYVAR or XRECORD; the dictionary <c>ACAD_2007HEADERVARS_RT</c> is taken away from R2007 on, as
        /// AutoCAD does, the DICTIONARYVARs stay. A drawing from before R2004 that says nothing of hidden texts or of
        /// associative dimensions gets what was read of it (0 and 1), which a later version does not read by itself.
        /// </summary>
        private void BringVariablesBack(Section header)
        {
            if (_target <= _source)
            {
                return;
            }

            Record root = RootDictionary();

            if (root == null)
            {
                return;
            }

            Record variables = EntryOf(root, VariableDictionaryName);
            Record roundTrip = _target >= 1021 ? EntryOf(root, RoundTripVariables) : null;

            foreach (KeptVariable variable in Kept)
            {
                int since = DxfVersions.SinceOfVariable("$" + variable.Name);

                if (since <= _source || since > _target)
                {
                    continue;
                }

                string value = null;

                if (variable.XrecordCode == 0)
                {
                    Record kept = variables == null ? null : EntryOf(variables, variable.Entry);
                    int at = kept?.Groups.FindIndex(g => g.Code == 1) ?? -1;
                    value = at < 0 ? null : HeaderText(variable, kept.Groups[at].Value.Trim());
                }
                else if (roundTrip != null && EntryOf(roundTrip, variable.Entry) is Record record)
                {
                    value = FromRoundTrip(variable, record);
                }

                value = value ?? Unsaid(header, variable.Name, "0", "1");

                if (value == null || header.Records.Exists(r => r.Groups[0].Value == "$" + variable.Name))
                {
                    continue;
                }

                var made = new Record();
                made.Groups.Add(new Group(9, "$" + variable.Name));
                int code = variable.Name == "XCLIPFRAME" && _target < 1024 ? 290 : variable.Code;
                made.Groups.Add(new Group(code, value));
                header.Records.Add(made);
            }

            if (roundTrip != null)
            {
                foreach (Group group in roundTrip.Groups.Where(g => g.Code == 350 || g.Code == 360))
                {
                    if (ObjectsByHandle().TryGetValue(group.Value.Trim(), out Record record))
                    {
                        record.Dropped = true;
                    }
                }

                DropEntry(root, RoundTripVariables);
            }
        }

        private string FromRoundTrip(KeptVariable variable, Record record)
        {
            if (!Subclass(record.Groups, "AcDbXrecord", out int marker, out int end))
            {
                return null;
            }

            for (int i = marker + 1; i < end; i++)
            {
                Group group = record.Groups[i];

                if (group.Code != variable.XrecordCode)
                {
                    continue;
                }

                string value = group.Value.Trim();

                if (variable.Code == 6)
                {
                    return ObjectName("TABLES", value);
                }

                if (variable.XrecordCode == 1004)
                {
                    return ColorIndex(value) is int index ? Whole(variable.Code, index).Value : null;
                }

                if (variable.XrecordCode == 40)
                {
                    return value;
                }

                if (variable.XrecordCode == 340)
                {
                    return value;
                }

                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int whole)
                    ? Whole(variable.Code, whole).Value
                    : null;
            }

            return null;
        }

        // The text of a DICTIONARYVAR: a whole number as it is, a real with six places, as AutoCAD writes them.
        private static string VariableText(KeptVariable variable, string value) =>
            variable.Code == 40 && Numbers.TryRead(value, out double real)
                ? real.ToString("0.000000", CultureInfo.InvariantCulture)
                : value;

        // The header's text of a DICTIONARYVAR's value; null where it is no number of a variable that is one.
        private string HeaderText(KeptVariable variable, string value)
        {
            if (variable.Code == 1)
            {
                return value;
            }

            if (variable.Code == 40)
            {
                return Numbers.TryRead(value, out double real) ? Plain(real) : null;
            }

            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int whole))
            {
                return null;
            }

            // Before R2010 the frame of an xref clip is a flag.
            if (variable.Name == "XCLIPFRAME" && _target < 1024)
            {
                whole = whole == 1 ? 1 : 0;
            }

            return Whole(variable.Code, whole).Value;
        }

        private bool IsUnsaid(KeptVariable variable, string value)
        {
            if (variable.Unsaid == null)
            {
                return false;
            }

            if (variable.Code == 347)
            {
                return ObjectName("ACAD_MATERIAL", value) is string material
                    && string.Equals(material, variable.Unsaid, StringComparison.OrdinalIgnoreCase);
            }

            if (variable.Code == 345 || variable.Code == 346)
            {
                return ObjectName("ACAD_VISUALSTYLE", value) is string style
                    && string.Equals(style, variable.Unsaid, StringComparison.OrdinalIgnoreCase);
            }

            if (variable.Code == 40)
            {
                return Numbers.TryRead(value, out double real)
                    && Numbers.TryRead(variable.Unsaid, out double unsaid)
                    && Math.Abs(real - unsaid) < 1e-6;
            }

            return value == variable.Unsaid;
        }

        // The colour of an XRECORD of the round trip: the length of the data, its kind, and the colour as a whole number, its
        // highest byte how it is given (C0 by layer, C1 by block, C2 true colour, C3 by index), lowest first.
        private static string ColorBytes(int index)
        {
            uint color =
                index == 256 ? 0xC0000000u
                : index == 0 ? 0xC1000000u
                : 0xC3000000u | (uint)(index & 0xFF);
            var bytes = new byte[24];
            BitConverter.GetBytes(24).CopyTo(bytes, 0);
            BitConverter.GetBytes(1).CopyTo(bytes, 4);
            BitConverter.GetBytes(color).CopyTo(bytes, 8);
            return string.Concat(bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
        }

        internal static int? ColorIndex(string hex)
        {
            if (hex.Length < 24)
            {
                return null;
            }

            uint color = 0;

            for (int i = 0; i < 4; i++)
            {
                if (
                    !byte.TryParse(
                        hex.Substring(16 + i * 2, 2),
                        NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture,
                        out byte part
                    )
                )
                {
                    return null;
                }

                color |= (uint)part << (8 * i);
            }

            switch (color >> 24)
            {
                case 0xC0:
                    return 256;
                case 0xC1:
                    return 0;
                case 0xC3:
                    return (int)(color & 0xFF);
                default:
                    return null;
            }
        }

        private Record RootDictionary() =>
            Find("OBJECTS")?.Records.Find(r => !r.Dropped && r.Type == "DICTIONARY" && OwnerOf(r) == "0");

        /// <summary>The object a dictionary holds under a name; null where it holds none.</summary>
        private Record EntryOf(Record dictionary, string name)
        {
            int entry = FindDictionaryEntry(dictionary.Groups, name, true);

            return
                entry >= 0
                && ObjectsByHandle().TryGetValue(dictionary.Groups[entry + 1].Value.Trim(), out Record record)
                && !record.Dropped
                ? record
                : null;
        }

        private Record AddDictionary(Record owner, string name) =>
            AddObject(owner, name, "DICTIONARY", new[] { new Group(100, "AcDbDictionary"), Whole(281, 1) });

        /// <summary>Makes an object of the drawing owned by a dictionary, under a name; null where the header has no seed.</summary>
        private Record AddObject(Record owner, string name, string type, IEnumerable<Group> body)
        {
            string ownerHandle = owner == null ? null : HandleOf(owner);
            string handle = ownerHandle == null ? null : NewHandle();

            if (handle == null)
            {
                return null;
            }

            int at = owner.Groups.FindIndex(g => g.Code == 1001);
            owner.Groups.InsertRange(
                at < 0 ? owner.Groups.Count : at,
                new[] { new Group(3, name), new Group(350, handle) }
            );

            var groups = new List<Group>
            {
                new Group(0, type),
                new Group(5, handle),
                new Group(102, "{ACAD_REACTORS"),
                new Group(330, ownerHandle),
                new Group(102, "}"),
                new Group(330, ownerHandle),
            };
            groups.AddRange(body);
            var made = new Record { Groups = groups };
            _added.Add(made);
            ObjectsByHandle()[handle] = made;
            return made;
        }

        private string HandleOfLinetype(string name) =>
            Find("TABLES")
                ?.Records.Where(r => r.Type == "LTYPE")
                .Where(r =>
                    r.Groups.Exists(g =>
                        g.Code == 2 && string.Equals(g.Value, name, StringComparison.OrdinalIgnoreCase)
                    )
                )
                .Select(HandleOf)
                .FirstOrDefault();

        // The name of the linetype of a handle (TABLES), or the name a dictionary of the root keeps the object of the handle under.
        private string ObjectName(string where, string handle)
        {
            if (where == "TABLES")
            {
                Record type = Find("TABLES")
                    ?.Records.Find(r =>
                        r.Type == "LTYPE" && string.Equals(HandleOf(r), handle, StringComparison.OrdinalIgnoreCase)
                    );
                int at = type?.Groups.FindIndex(g => g.Code == 2) ?? -1;
                return at < 0 ? null : type.Groups[at].Value;
            }

            Record root = RootDictionary();
            Record dictionary = root == null ? null : EntryOf(root, where);

            if (dictionary == null)
            {
                return null;
            }

            for (int i = 0; i + 1 < dictionary.Groups.Count; i++)
            {
                if (
                    dictionary.Groups[i].Code == 3
                    && string.Equals(dictionary.Groups[i + 1].Value.Trim(), handle, StringComparison.OrdinalIgnoreCase)
                )
                {
                    return dictionary.Groups[i].Value;
                }
            }

            return null;
        }

        #endregion
    }
}
