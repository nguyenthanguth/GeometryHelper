using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfVersionConverter
    {
        internal const string MTextAttributeEntry = "ACAD_MLATT";
        internal const string RoundTripXrecordEntry = "ACAD_XREC_ROUNDTRIP";
        internal const string MTextAttributeHeightMarker = "ACAD_MATT_HEIGHT";
        internal const string AttributeXDataApp = "AcDbAttr";
        internal const int EmbeddedMTextGroupCode = 101;

        /// <summary>Whether <paramref name="entityType"/> is an attribute entity (<c>ATTDEF</c> or <c>ATTRIB</c>) that can hold an inline embedded MTEXT.</summary>
        internal static bool IsMTextAttributeEntity(string entityType) =>
            entityType == "ATTDEF" || entityType == "ATTRIB";

        /// <summary>
        /// Whether any record in <paramref name="records"/> is an <c>ATTDEF</c> or <c>ATTRIB</c> carrying an inline
        /// embedded MTEXT (group code 101). Used by <see cref="Dwg.DwgWriter"/>; <see cref="DxfFile"/> scans its section
        /// slots directly using <see cref="IsMTextAttributeEntity"/> and <see cref="EmbeddedMTextGroupCode"/> to avoid
        /// allocating a record list on save.
        /// </summary>
        internal static bool HasEmbeddedMTextAttribute<TRecord>(
            IEnumerable<TRecord> records,
            Func<TRecord, string> typeOf,
            Func<TRecord, int, bool> hasGroupCode
        )
        {
            foreach (TRecord record in records)
            {
                if (IsMTextAttributeEntity(typeOf(record)) && hasGroupCode(record, EmbeddedMTextGroupCode))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Removes every <c>102 ACAD_MATT_HEIGHT</c> marker (and its immediately following <c>140</c> value, if present)
        /// from an <c>ACAD_XREC_ROUNDTRIP</c> XRECORD's data range [<paramref name="start"/>, <paramref name="end"/>),
        /// returning whether any marker was removed and setting <paramref name="hasOtherData"/> to whether any other
        /// data groups remain in that range. Shared by <see cref="DxfDatabase"/> and <see cref="DxfVersionConverter"/>.
        /// </summary>
        internal static bool StripRoundTripHeight<T>(
            IList<T> groups,
            int start,
            int end,
            Func<T, int> codeOf,
            Func<T, string> valueOf,
            out bool hasOtherData
        )
        {
            bool removed = false;
            int i = start;

            while (i < end)
            {
                if (codeOf(groups[i]) == 102 && valueOf(groups[i]) == MTextAttributeHeightMarker)
                {
                    int removeCount = i + 1 < end && codeOf(groups[i + 1]) == 140 ? 2 : 1;

                    for (int k = 0; k < removeCount; k++)
                    {
                        groups.RemoveAt(i);
                    }

                    end -= removeCount;
                    removed = true;
                    continue;
                }

                i++;
            }

            hasOtherData = end > start;
            return removed;
        }

        /// <summary>
        /// Reassembles one <c>ACAD_MLATT</c> multiline attribute in canonical order: parses the XRECORD, erases each
        /// split <c>_002</c>+ helper entity, removes <c>ACAD_MLATT</c>, strips <c>ACAD_MATT_HEIGHT</c> from
        /// <c>ACAD_XREC_ROUNDTRIP</c>, releases the owner's extension dictionary when empty, and restores the inline
        /// embedded MTEXT on the owner. Shared by <see cref="DxfDatabase"/> and <see cref="DxfVersionConverter"/>.
        /// </summary>
        internal static bool ReassembleOneMTextAttribute(
            IReadOnlyList<DxfTypedValue> mlattGroups,
            Action<string> removeExtraEntity,
            Action removeMlattEntry,
            Action stripRoundTripHeight,
            Action releaseDictionaryIfEmpty,
            Action<int, int, string, List<DxfTypedValue>> restoreOwner
        )
        {
            if (
                !ParseAcadMlatt(
                    mlattGroups,
                    out int attrType,
                    out int reallyLocked,
                    out List<string> extraHandles,
                    out string originalTag,
                    out List<DxfTypedValue> mtextGroups
                )
            )
            {
                return false;
            }

            foreach (string extraHandle in extraHandles)
            {
                removeExtraEntity(extraHandle);
            }

            removeMlattEntry();
            stripRoundTripHeight();
            releaseDictionaryIfEmpty();

            // Embedded as R2018 keeps it: AutoCAD 2021 discards the drawing with flag 16 of a frame alone and no 63 and 45.
            mtextGroups = FillForm(new[] { new DxfTypedValue(100, "AcDbMText") }.Concat(mtextGroups), 1032)
                .Skip(1)
                .ToList();
            restoreOwner(attrType, reallyLocked, originalTag, mtextGroups);
            return true;
        }

        /// <summary>
        /// Parses an <c>ACAD_MLATT</c> XRECORD's groups as AutoCAD 2021 writes them for R2000 (AC1015) to R2013 (AC1027):
        /// attribute type (4 for ATTDEF, 2 for ATTRIB), lock flag, count and soft-pointer handles (340) of the split helper
        /// entities, original tag (2), literal <c>1 Embedded Object</c> marker, and the embedded MTEXT groups after it.
        /// Shared by both <see cref="DxfVersionConverter"/> and <see cref="DxfDatabase"/>.
        /// </summary>
        internal static bool ParseAcadMlatt(
            IReadOnlyList<DxfTypedValue> groups,
            out int attrType,
            out int reallyLocked,
            out List<string> extraHandles,
            out string originalTag,
            out List<DxfTypedValue> mtextGroups
        )
        {
            attrType = 0;
            reallyLocked = 0;
            extraHandles = new List<string>();
            originalTag = null;
            mtextGroups = new List<DxfTypedValue>();

            if (groups == null || groups.Count == 0)
            {
                return false;
            }

            int start = 0;

            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i].TypeCode == 100 && groups[i].Value.Trim() == "AcDbXrecord")
                {
                    start = i + 1;
                    break;
                }
            }

            int headerInts = 0;
            int expectedExtras = 0;
            bool inEmbedded = false;

            for (int i = start; i < groups.Count; i++)
            {
                DxfTypedValue group = groups[i];
                int code = group.TypeCode;

                if (code == 1001)
                {
                    break;
                }

                if (inEmbedded)
                {
                    mtextGroups.Add(group);
                    continue;
                }

                if (code == 280 && headerInts == 0)
                {
                    continue;
                }

                if (code == 70 && headerInts < 3)
                {
                    int.TryParse(
                        group.Value.Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int parsed
                    );

                    if (headerInts == 0)
                    {
                        attrType = parsed;
                    }
                    else if (headerInts == 1)
                    {
                        reallyLocked = parsed;
                    }
                    else
                    {
                        expectedExtras = parsed;
                    }

                    headerInts++;
                    continue;
                }

                if (code == 340 && extraHandles.Count < expectedExtras)
                {
                    string handle = group.Value.Trim();

                    if (handle.Length > 0)
                    {
                        extraHandles.Add(handle);
                    }

                    continue;
                }

                if (code == 2 && originalTag == null)
                {
                    originalTag = group.Value;
                    continue;
                }

                if (code == 1 && string.Equals(group.Value, "Embedded Object", StringComparison.Ordinal))
                {
                    inEmbedded = true;
                }
            }

            return inEmbedded && mtextGroups.Count > 0;
        }

        /// <summary>
        /// Converts multiline attributes between AutoCAD 2018's inline embedded MTEXT (<c>101 Embedded Object</c>) and
        /// AutoCAD 2008-2017's <c>ACAD_MLATT</c> round-trip representation (split single-line <c>_001</c>/<c>_002</c>/...
        /// entities with <c>ACAD_MLATT</c> and <c>ACAD_XREC_ROUNDTRIP</c> in the first entity's extension dictionary), which
        /// AutoCAD 2021 writes and reassembles across R2000 (AC1015) through R2013 (AC1027).
        /// </summary>
        private void MTextAttributes()
        {
            if (_source < 1024 && _target >= 1021)
            {
                AttributeGroups();
            }

            if (_target >= 1032)
            {
                ReassembleMTextAttributes();
            }
            else if (_target >= 1015)
            {
                DecomposeMTextAttributes();
            }
        }

        /// <summary>
        /// Gives each attribute of an older drawing the groups 280 a later version writes, as AutoCAD 2021 does when it
        /// saves one: from R2007 the lock of its position after its tag, and from R2010 its version before it. A drawing
        /// older than R2007 keeps both in the extended data of <c>AcDbAttr</c>, which is taken out, and nothing at all for
        /// an attribute of version 0 whose position is free.
        /// </summary>
        private void AttributeGroups()
        {
            foreach (
                Record record in new[] { "BLOCKS", "ENTITIES" }.SelectMany(n => Find(n)?.Records ?? new List<Record>())
            )
            {
                string subclass = record.Type == "ATTDEF" ? "AcDbAttributeDefinition" : "AcDbAttribute";

                if (
                    !IsMTextAttributeEntity(record.Type)
                    || !Subclass(record.Groups, subclass, out int start, out int end)
                )
                {
                    continue;
                }

                int version = 0;
                int locked = 0;

                if (_source < 1021)
                {
                    TryConsumeAcDbAttrLock(record.Groups, out version, out locked);
                    Subclass(record.Groups, subclass, out start, out end);
                }

                // Before an MTEXT embedded, whose groups are its own.
                int embedded = record.Groups.FindIndex(start, end - start, g => g.Code == EmbeddedMTextGroupCode);
                int stop = embedded < 0 ? end : embedded;
                int tag = record.Groups.FindIndex(start, stop - start, g => g.Code == 2);

                if (tag < 0)
                {
                    continue;
                }

                if (record.Groups.FindIndex(tag, stop - tag, g => g.Code == 280) < 0)
                {
                    // After the last of the tag, flags, field length and vertical mode.
                    int last = record.Groups.FindLastIndex(stop - 1, stop - start, g =>
                        g.Code == 2 || g.Code == 70 || g.Code == 73 || g.Code == 74
                    );
                    record.Groups.Insert(last + 1, Whole(280, locked));
                }

                if (_target >= 1024 && record.Groups.FindIndex(start, tag - start, g => g.Code == 280) < 0)
                {
                    record.Groups.Insert(start + 1, Whole(280, version));
                }
            }
        }

        // The drawing whose fonts the words of a multiline attribute are measured in; null where there is none.
        private Func<DxfDatabase> _measure;

        // The attributes of several lines written by their middle or right, no font measuring them, by type.
        private readonly SortedDictionary<string, int> _unmeasured = new SortedDictionary<string, int>(
            StringComparer.Ordinal
        );

        private string UnmeasuredSaid() =>
            "Attributes of several lines, centred or right, whose words no font of FontSearchPath measured, and which AutoCAD may read off by up to their width: "
            + string.Join(", ", Counted(_unmeasured))
            + ".";

        private void DecomposeMTextAttributes()
        {
            if (Find("OBJECTS") == null)
            {
                return;
            }

            foreach (string sectionName in new[] { "BLOCKS", "ENTITIES" })
            {
                Section section = Find(sectionName);

                if (section == null)
                {
                    continue;
                }

                List<Record> records = section.Records;

                for (int i = 0; i < records.Count; i++)
                {
                    Record record = records[i];

                    if (record.Dropped || !IsMTextAttributeEntity(record.Type))
                    {
                        continue;
                    }

                    int added = DecomposeOneMTextAttribute(records, i);
                    i += added;
                }
            }

            if (_unmeasured.Count > 0)
            {
                GeometryHelperLog.Warn("DxfDatabase: " + UnmeasuredSaid());
            }
        }

        private int DecomposeOneMTextAttribute(List<Record> records, int index)
        {
            Record record = records[index];
            List<Group> groups = record.Groups;
            bool isAttdef = record.Type == "ATTDEF";
            string subclass = isAttdef ? "AcDbAttributeDefinition" : "AcDbAttribute";

            if (!Subclass(groups, subclass, out int attrStart, out int attrEnd))
            {
                return 0;
            }

            int embedded = groups.FindIndex(attrStart, attrEnd - attrStart, g => g.Code == EmbeddedMTextGroupCode);

            if (embedded < 0)
            {
                // An attribute of one line keeps the lock of its position before R2007 as AutoCAD 2021 writes it, in the
                // extended data of AcDbAttr.
                int tagAt = groups.FindIndex(attrStart, attrEnd - attrStart, g => g.Code == 2);

                if (
                    _target < 1021
                    && tagAt >= 0
                    && groups.FindIndex(tagAt, attrEnd - tagAt, g => g.Code == 280 && g.Value.Trim() == "1") >= 0
                )
                {
                    EnsureAcDbAttrXData(groups, 1);
                }

                return 0;
            }

            string entityHandle = HandleOf(record);

            if (entityHandle == null || !Subclass(groups, "AcDbText", out int textStart, out int textEnd))
            {
                return 0;
            }

            int attrType = isAttdef ? 4 : 2;
            int reallyLocked = 0;
            string originalTag = string.Empty;
            string prompt = string.Empty;
            string attrFlags = "0";
            string fieldLength = null;
            int lockValue = 0;
            bool hasLock = false;
            bool seenTag = false;

            for (int i = attrStart + 1; i < embedded; i++)
            {
                Group g = groups[i];

                switch (g.Code)
                {
                    case 2:
                        originalTag = g.Value;
                        seenTag = true;
                        break;
                    case 3:
                        prompt = g.Value;
                        break;
                    case 70:
                        attrFlags = g.Value.Trim();
                        break;
                    case 73:
                        fieldLength = g.Value.Trim();
                        break;
                    case 280 when seenTag:
                        Number(g.Value, out lockValue);
                        hasLock = true;
                        break;
                    case 71:
                        if (Number(g.Value, out int parsedType) && (parsedType == 2 || parsedType == 4))
                        {
                            attrType = parsedType;
                        }

                        break;
                    case 72:
                        Number(g.Value, out reallyLocked);
                        break;
                }
            }

            List<Group> mtextRaw = groups.GetRange(embedded + 1, attrEnd - embedded - 1);
            var typedMText = new List<DxfTypedValue>(mtextRaw.Count);

            foreach (Group g in mtextRaw)
            {
                typedMText.Add(DxfTypedValue.Read(g.Code, g.Value));
            }

            DxfMText mtext = DxfMText.OfEmbedded(typedMText);

            // Where the drawing's fonts measure the words, each line is a text left on its baseline where its letters stand,
            // as AutoCAD 2021 saves one: read from texts held by their middle, AutoCAD moved the attribute by half their width.
            mtext.MeasuredIn = _measure?.Invoke();
            mtext.LaySlants = true;
            double height = mtext.TextHeight;
            List<DxfDBText> lines = mtext.R12Texts(null).OfType<DxfDBText>().ToList();
            List<Group> xdata =
                attrEnd < groups.Count ? groups.GetRange(attrEnd, groups.Count - attrEnd) : new List<Group>();

            // Read from a file older than R2007, the attribute has its lock in its extended data; each of its lines has it.
            if (!hasLock && TryConsumeAcDbAttrLock(new List<Group>(xdata), out _, out int kept))
            {
                lockValue = kept;
                hasLock = true;
            }

            string ownerHandle = OwnerHandleOf(groups);
            List<Group> entityProps = EntityPropertyGroups(groups);
            var extraHandles = new List<string>();

            if (lines.Count == 0)
            {
                // Empty multiline attribute: keep original tag, strip inline 71/72/11/101..end of subclass.
                int trimAt = groups.FindIndex(attrStart, embedded - attrStart, g => g.Code == 71);
                int removeFrom = trimAt >= 0 ? trimAt : embedded;
                groups.RemoveRange(removeFrom, attrEnd - removeFrom);

                if (_target < 1021 && hasLock && lockValue != 0)
                {
                    EnsureAcDbAttrXData(groups, lockValue);
                }
            }
            else
            {
                // Rewrite the first entity with line 0 and tag "_001".
                List<Group> prefix = groups.GetRange(0, textStart);
                var rebuilt = new List<Group>(prefix.Count + 24);
                rebuilt.AddRange(prefix);
                rebuilt.Add(new Group(100, "AcDbText"));

                if (lines[0].HorizontalMode != DxfTextHorizontalMode.TextLeft)
                {
                    _unmeasured[record.Type] = _unmeasured.TryGetValue(record.Type, out int count) ? count + 1 : 1;
                }

                // AutoCAD 2021 takes the width factor of the whole from the first line, and the \W the words open with away
                // where that has none; laid out with no font it has none.
                if (lines[0].WidthFactor == 1.0 && mtext.OpeningWidthFactor != 1.0)
                {
                    lines[0].WidthFactor = mtext.OpeningWidthFactor;
                }

                AppendTextGroups(rebuilt, lines[0]);
                AppendAttributeSubclass(
                    rebuilt,
                    isAttdef,
                    prompt,
                    originalTag + "_001",
                    attrFlags,
                    fieldLength,
                    hasLock,
                    lockValue
                );
                rebuilt.AddRange(xdata);

                if (_target < 1021 && hasLock && lockValue != 0)
                {
                    EnsureAcDbAttrXData(rebuilt, lockValue);
                }

                record.Groups = rebuilt;

                // Insert one extra single-line ATTDEF/ATTRIB for each remaining line.
                for (int k = 1; k < lines.Count; k++)
                {
                    string extraHandle = NewHandle();

                    if (extraHandle == null)
                    {
                        break;
                    }

                    var extraGroups = new List<Group>(32) { new Group(0, record.Type), new Group(5, extraHandle) };

                    if (ownerHandle != null)
                    {
                        extraGroups.Add(new Group(330, ownerHandle));
                    }

                    extraGroups.Add(new Group(100, "AcDbEntity"));
                    extraGroups.AddRange(entityProps);
                    extraGroups.Add(new Group(100, "AcDbText"));
                    AppendTextGroups(extraGroups, lines[k]);
                    AppendAttributeSubclass(
                        extraGroups,
                        isAttdef,
                        prompt,
                        originalTag + "_" + (k + 1).ToString("D3", CultureInfo.InvariantCulture),
                        attrFlags,
                        fieldLength,
                        hasLock,
                        lockValue
                    );

                    if (_target < 1021 && hasLock && lockValue != 0)
                    {
                        EnsureAcDbAttrXData(extraGroups, lockValue);
                    }

                    records.Insert(index + k, new Record { Groups = extraGroups });
                    extraHandles.Add(extraHandle);
                }
            }

            // Build ACAD_MLATT and ACAD_XREC_ROUNDTRIP xrecords in the first entity's extension dictionary.
            var mlattData = new List<Group>(mtextRaw.Count + extraHandles.Count + 8)
            {
                Whole(70, attrType),
                Whole(70, reallyLocked),
                Whole(70, extraHandles.Count),
            };

            foreach (string extraHandle in extraHandles)
            {
                mlattData.Add(new Group(340, extraHandle));
            }

            mlattData.Add(new Group(40, "1.0"));
            mlattData.Add(new Group(2, originalTag));
            mlattData.Add(new Group(1, "Embedded Object"));

            // AutoCAD 2021 keeps of a frame alone the flag alone in the XRECORD, and not the colour and scale R2018 wants with it.
            bool frameAlone = mtextRaw.Exists(g => g.Code == 90 && (WholeValue(g.Value) & 17) == 16);

            foreach (Group g in mtextRaw)
            {
                if (frameAlone && IsBackgroundCode(g.Code))
                {
                    continue;
                }

                if (
                    _target < 1018
                    && (g.Code == 1 || g.Code == 3)
                    && g.Value.IndexOf("^J", StringComparison.Ordinal) >= 0
                )
                {
                    mlattData.Add(new Group(g.Code, g.Value.Replace("^J", "\\P")));
                }
                else
                {
                    mlattData.Add(g);
                }
            }

            PutExtensionXrecord(record, MTextAttributeEntry, mlattData);
            PutRoundTripHeight(record, height);
            return extraHandles.Count;
        }

        private void ReassembleMTextAttributes()
        {
            Dictionary<string, Record> objects = ObjectsByHandle();

            if (objects.Count == 0)
            {
                return;
            }

            Dictionary<string, Record> entitiesByHandle = null;

            foreach (string sectionName in new[] { "BLOCKS", "ENTITIES" })
            {
                Section section = Find(sectionName);

                if (section == null)
                {
                    continue;
                }

                foreach (Record record in section.Records)
                {
                    if (record.Dropped || !IsMTextAttributeEntity(record.Type))
                    {
                        continue;
                    }

                    int xdAt = record.Groups.FindIndex(g => g.Code == 102 && g.Value == "{ACAD_XDICTIONARY");

                    if (
                        xdAt < 0
                        || xdAt + 1 >= record.Groups.Count
                        || record.Groups[xdAt + 1].Code != 360
                        || !objects.TryGetValue(record.Groups[xdAt + 1].Value.Trim(), out Record dictionary)
                        || dictionary.Dropped
                    )
                    {
                        continue;
                    }

                    int entryAt = FindDictionaryEntry(dictionary.Groups, MTextAttributeEntry);

                    if (
                        entryAt < 0
                        || entryAt + 1 >= dictionary.Groups.Count
                        || !objects.TryGetValue(dictionary.Groups[entryAt + 1].Value.Trim(), out Record xrecord)
                        || xrecord.Dropped
                        || xrecord.Type != "XRECORD"
                    )
                    {
                        continue;
                    }

                    var xrecTyped = new List<DxfTypedValue>(xrecord.Groups.Count);

                    foreach (Group g in xrecord.Groups)
                    {
                        xrecTyped.Add(DxfTypedValue.Read(g.Code, g.Value));
                    }

                    ReassembleOneMTextAttribute(
                        xrecTyped,
                        extraHandle =>
                        {
                            if (entitiesByHandle == null)
                            {
                                entitiesByHandle = IndexEntitiesByHandle();
                            }

                            if (entitiesByHandle.TryGetValue(extraHandle, out Record extra) && !extra.Dropped)
                            {
                                DropEmptyExtensionDictionary(extra, objects);
                                extra.Dropped = true;
                            }
                        },
                        () =>
                        {
                            dictionary.Groups.RemoveRange(entryAt, 2);
                            xrecord.Dropped = true;
                        },
                        () => RemoveRoundTripHeight(dictionary, objects),
                        () =>
                        {
                            if (!dictionary.Groups.Exists(g => g.Code == 3))
                            {
                                dictionary.Dropped = true;
                                RemoveExtensionDictionaryPointer(record.Groups);
                            }
                        },
                        (attrType, reallyLocked, originalTag, mtextGroups) =>
                            RebuildInlineMTextAttribute(record, attrType, reallyLocked, originalTag, mtextGroups)
                    );
                }
            }
        }

        private void RebuildInlineMTextAttribute(
            Record record,
            int attrType,
            int reallyLocked,
            string originalTag,
            List<DxfTypedValue> mtextGroups
        )
        {
            List<Group> groups = record.Groups;
            bool isAttdef = record.Type == "ATTDEF";
            string subclass = isAttdef ? "AcDbAttributeDefinition" : "AcDbAttribute";

            if (
                !Subclass(groups, "AcDbText", out int textStart, out int textEnd)
                || !Subclass(groups, subclass, out int attrStart, out int attrEnd)
            )
            {
                return;
            }

            DxfMText mtext = DxfMText.OfEmbedded(mtextGroups);
            GeoVector3 normal = mtext.Normal;
            GeoPoint3 ocsLoc = DxfEntity.WorldToOcs(normal, mtext.Location);
            GeoPoint3 ocsDir = DxfEntity.WorldToOcs(
                normal,
                new GeoPoint3(mtext.ReadingDirection.X, mtext.ReadingDirection.Y, mtext.ReadingDirection.Z)
            );
            double degrees = Math.Atan2(ocsDir.Y, ocsDir.X) * (180.0 / Math.PI) + 0.0;
            int attachment = (int)mtext.Attachment;
            int horizontal = attachment >= 1 && attachment <= 9 ? (attachment - 1) % 3 : 0;
            int vertical = attachment >= 1 && attachment <= 9 ? 3 - (attachment - 1) / 3 : 3;
            string style = DxfMText.StyleOf(mtext);
            string textValue = isAttdef ? mtext.Written : DxfReader.InCaretForm(mtext.Text.Replace('\n', ' '));

            // Preserve existing prompt, flags, field length, and lock (including AcDbAttr XDATA from AC1015/AC1018).
            string prompt = string.Empty;
            string attrFlags = "0";
            string fieldLength = null;
            int lockValue = 0;
            bool hasLock = false;
            bool seenTag = false;

            for (int i = attrStart + 1; i < attrEnd; i++)
            {
                Group g = groups[i];

                switch (g.Code)
                {
                    case 2:
                        seenTag = true;
                        break;
                    case 3:
                        prompt = g.Value;
                        break;
                    case 70:
                        attrFlags = g.Value.Trim();
                        break;
                    case 73:
                        fieldLength = g.Value.Trim();
                        break;
                    case 280 when seenTag:
                        Number(g.Value, out lockValue);
                        hasLock = true;
                        break;
                }
            }

            List<Group> xdata =
                attrEnd < groups.Count ? groups.GetRange(attrEnd, groups.Count - attrEnd) : new List<Group>();

            if (!hasLock && TryConsumeAcDbAttrLock(xdata, out _, out int xdataLock))
            {
                lockValue = xdataLock;
                hasLock = true;
            }

            List<Group> prefix = groups.GetRange(0, textStart);
            var rebuilt = new List<Group>(prefix.Count + mtextGroups.Count + 32);
            rebuilt.AddRange(prefix);

            // AcDbText
            rebuilt.Add(new Group(100, "AcDbText"));
            rebuilt.Add(new Group(10, Numbers.Exact(ocsLoc.X + 0.0)));
            rebuilt.Add(new Group(20, Numbers.Exact(ocsLoc.Y + 0.0)));
            rebuilt.Add(new Group(30, Numbers.Exact(ocsLoc.Z + 0.0)));
            rebuilt.Add(new Group(40, Numbers.Exact(mtext.TextHeight + 0.0)));
            rebuilt.Add(new Group(1, textValue));

            if (Math.Abs(degrees) > 1E-12)
            {
                rebuilt.Add(new Group(50, Numbers.Exact(degrees + 0.0)));
            }

            double width = mtext.OpeningWidthFactor;

            if (width != 1.0)
            {
                rebuilt.Add(new Group(41, Numbers.Exact(width)));
            }

            if (!string.IsNullOrEmpty(style) && !string.Equals(style, "Standard", StringComparison.OrdinalIgnoreCase))
            {
                rebuilt.Add(new Group(7, style));
            }

            if (horizontal != 0)
            {
                rebuilt.Add(Whole(72, horizontal));
            }

            rebuilt.Add(new Group(11, Numbers.Exact(ocsLoc.X + 0.0)));
            rebuilt.Add(new Group(21, Numbers.Exact(ocsLoc.Y + 0.0)));
            rebuilt.Add(new Group(31, Numbers.Exact(ocsLoc.Z + 0.0)));

            if (Math.Abs(normal.X) > 1E-12 || Math.Abs(normal.Y) > 1E-12 || Math.Abs(normal.Z - 1.0) > 1E-12)
            {
                rebuilt.Add(new Group(210, Numbers.Exact(normal.X + 0.0)));
                rebuilt.Add(new Group(220, Numbers.Exact(normal.Y + 0.0)));
                rebuilt.Add(new Group(230, Numbers.Exact(normal.Z + 0.0)));
            }

            // AcDbAttributeDefinition / AcDbAttribute
            rebuilt.Add(new Group(100, subclass));
            rebuilt.Add(Whole(280, 0));

            if (isAttdef)
            {
                rebuilt.Add(new Group(3, prompt));
            }

            rebuilt.Add(new Group(2, originalTag ?? string.Empty));
            rebuilt.Add(new Group(70, PadWhole(70, attrFlags)));

            if (!string.IsNullOrEmpty(fieldLength) && fieldLength != "0")
            {
                rebuilt.Add(new Group(73, PadWhole(73, fieldLength)));
            }

            if (vertical != 0)
            {
                rebuilt.Add(Whole(74, vertical));
            }

            rebuilt.Add(Whole(280, hasLock ? lockValue : 0));
            rebuilt.Add(Whole(71, attrType == 2 || attrType == 4 ? attrType : (isAttdef ? 4 : 2)));
            rebuilt.Add(Whole(72, reallyLocked));
            rebuilt.Add(new Group(11, Numbers.Exact(mtext.Location.X + 0.0)));
            rebuilt.Add(new Group(21, Numbers.Exact(mtext.Location.Y + 0.0)));
            rebuilt.Add(new Group(31, Numbers.Exact(mtext.Location.Z + 0.0)));
            rebuilt.Add(new Group(101, "Embedded Object"));

            foreach (DxfTypedValue mg in mtextGroups)
            {
                rebuilt.Add(new Group(mg.TypeCode, mg.Value));
            }

            rebuilt.AddRange(xdata);
            record.Groups = rebuilt;
        }

        private void AppendTextGroups(List<Group> target, DxfDBText line)
        {
            IReadOnlyList<DxfTypedValue> own = line.Item.File.OwnGroupsOf(line.Item, 0);
            int seenMarkers = 0;
            bool skipNormal =
                Math.Abs(line.Normal.X) <= 1E-12
                && Math.Abs(line.Normal.Y) <= 1E-12
                && Math.Abs(line.Normal.Z - 1.0) <= 1E-12;

            foreach (DxfTypedValue g in own)
            {
                if (g.TypeCode == 100)
                {
                    seenMarkers++;

                    if (seenMarkers >= 2)
                    {
                        break;
                    }

                    continue;
                }

                if (seenMarkers == 0)
                {
                    continue;
                }

                if (skipNormal && (g.TypeCode == 210 || g.TypeCode == 220 || g.TypeCode == 230))
                {
                    continue;
                }

                if (g.TypeCode == 50 && Numbers.TryRead(g.Value.Trim(), out double rot) && Math.Abs(rot) <= 1E-12)
                {
                    continue;
                }

                target.Add(new Group(g.TypeCode, g.Value));
            }
        }

        private void AppendAttributeSubclass(
            List<Group> target,
            bool isAttdef,
            string prompt,
            string tag,
            string attrFlags,
            string fieldLength,
            bool hasLock,
            int lockValue
        )
        {
            target.Add(new Group(100, isAttdef ? "AcDbAttributeDefinition" : "AcDbAttribute"));

            if (_target >= 1024)
            {
                target.Add(Whole(280, 0));
            }

            if (isAttdef)
            {
                target.Add(new Group(3, prompt));
            }

            target.Add(new Group(2, tag));
            target.Add(new Group(70, PadWhole(70, attrFlags)));

            if (!string.IsNullOrEmpty(fieldLength) && fieldLength != "0")
            {
                target.Add(new Group(73, PadWhole(73, fieldLength)));
            }

            if (_target >= 1021 && hasLock)
            {
                target.Add(Whole(280, lockValue));
            }
        }

        private string PadWhole(int code, string numberText) =>
            Number(numberText, out int n) ? Whole(code, n).Value : numberText;

        private static string OwnerHandleOf(List<Group> groups)
        {
            bool inBrace = false;

            for (int i = 1; i < groups.Count; i++)
            {
                Group g = groups[i];

                if (g.Code == 100)
                {
                    break;
                }

                if (g.Code == 102)
                {
                    inBrace = g.Value != "}";
                    continue;
                }

                if (!inBrace && g.Code == 330)
                {
                    return g.Value.Trim();
                }
            }

            return null;
        }

        private static List<Group> EntityPropertyGroups(List<Group> groups)
        {
            var result = new List<Group>();

            if (!Subclass(groups, "AcDbEntity", out int start, out int end))
            {
                return result;
            }

            for (int i = start + 1; i < end; i++)
            {
                result.Add(groups[i]);
            }

            return result;
        }

        private void EnsureAcDbAttrXData(List<Group> groups, int lockValue)
        {
            if (
                groups.Exists(g => g.Code == 1001 && g.Value == AttributeXDataApp)
                || !RegisterApplication(AttributeXDataApp)
            )
            {
                return;
            }

            groups.Add(new Group(1001, AttributeXDataApp));
            groups.Add(Whole(1070, 0));
            groups.Add(Whole(1070, lockValue));
        }

        private static bool TryConsumeAcDbAttrLock(List<Group> xdata, out int version, out int lockValue)
        {
            version = 0;
            lockValue = 0;
            int at = xdata.FindIndex(g => g.Code == 1001 && g.Value == AttributeXDataApp);

            if (at < 0)
            {
                return false;
            }

            int end = xdata.FindIndex(at + 1, g => g.Code == 1001);

            if (end < 0)
            {
                end = xdata.Count;
            }

            int seen = 0;

            for (int i = at + 1; i < end; i++)
            {
                if (xdata[i].Code == 1070)
                {
                    seen++;

                    if (seen == 1 && Number(xdata[i].Value, out int first))
                    {
                        version = first;
                    }

                    if (seen == 2 && Number(xdata[i].Value, out int parsed))
                    {
                        lockValue = parsed;
                    }
                }
            }

            xdata.RemoveRange(at, end - at);
            return seen >= 2;
        }

        private Record EnsureExtensionDictionary(Record entity)
        {
            string owner = HandleOf(entity);

            if (owner == null)
            {
                return null;
            }

            Dictionary<string, Record> objects = ObjectsByHandle();
            int at = entity.Groups.FindIndex(g => g.Code == 102 && g.Value == "{ACAD_XDICTIONARY");

            if (at >= 0 && at + 1 < entity.Groups.Count && entity.Groups[at + 1].Code == 360)
            {
                if (objects.TryGetValue(entity.Groups[at + 1].Value.Trim(), out Record existing) && !existing.Dropped)
                {
                    return existing;
                }
            }

            string dictionaryHandle = NewHandle();

            if (dictionaryHandle == null)
            {
                return null;
            }

            var made = new Record();
            made.Groups.AddRange(
                new[]
                {
                    new Group(0, "DICTIONARY"),
                    new Group(5, dictionaryHandle),
                    new Group(330, owner),
                    new Group(100, "AcDbDictionary"),
                    Whole(280, 1),
                    Whole(281, 1),
                }
            );
            _added.Add(made);
            objects[dictionaryHandle] = made;
            AttachExtensionDictionary(entity, dictionaryHandle);
            return made;
        }

        private void PutExtensionXrecord(Record entity, string entryName, List<Group> data)
        {
            Record dictionary = EnsureExtensionDictionary(entity);

            if (dictionary == null || FindDictionaryEntry(dictionary.Groups, entryName) >= 0)
            {
                return;
            }

            string dictionaryHandle = HandleOf(dictionary);
            string xrecordHandle = dictionaryHandle == null ? null : NewHandle();

            if (xrecordHandle == null)
            {
                return;
            }

            var body = new List<Group>(data.Count + 8)
            {
                new Group(0, "XRECORD"),
                new Group(5, xrecordHandle),
                new Group(102, "{ACAD_REACTORS"),
                new Group(330, dictionaryHandle),
                new Group(102, "}"),
                new Group(330, dictionaryHandle),
                new Group(100, "AcDbXrecord"),
                Whole(280, 1),
            };
            body.AddRange(data);
            var xrecord = new Record { Groups = body };
            _added.Add(xrecord);
            ObjectsByHandle()[xrecordHandle] = xrecord;
            dictionary.Groups.Add(new Group(3, entryName));
            dictionary.Groups.Add(new Group(360, xrecordHandle));
        }

        private void PutRoundTripHeight(Record entity, double height)
        {
            Record dictionary = EnsureExtensionDictionary(entity);

            if (dictionary == null)
            {
                return;
            }

            int existing = FindDictionaryEntry(dictionary.Groups, RoundTripXrecordEntry);

            if (
                existing >= 0
                && existing + 1 < dictionary.Groups.Count
                && ObjectsByHandle().TryGetValue(dictionary.Groups[existing + 1].Value.Trim(), out Record xrecord)
                && xrecord.Type == "XRECORD"
            )
            {
                int insertAt = xrecord.Groups.Count;

                if (Subclass(xrecord.Groups, "AcDbXrecord", out int start, out int end))
                {
                    int dataStart = start + 1;

                    if (dataStart < end && xrecord.Groups[dataStart].Code == 280)
                    {
                        dataStart++;
                    }

                    int beforeCount = xrecord.Groups.Count;
                    StripRoundTripHeight(xrecord.Groups, dataStart, end, g => g.Code, g => g.Value, out _);
                    insertAt = end - (beforeCount - xrecord.Groups.Count);
                }

                xrecord.Groups.Insert(insertAt, new Group(102, MTextAttributeHeightMarker));
                xrecord.Groups.Insert(insertAt + 1, new Group(140, Numbers.Exact(height + 0.0)));
                return;
            }

            PutExtensionXrecord(
                entity,
                RoundTripXrecordEntry,
                new List<Group>
                {
                    new Group(102, MTextAttributeHeightMarker),
                    new Group(140, Numbers.Exact(height + 0.0)),
                }
            );
        }

        private static int FindDictionaryEntry(List<Group> groups, string name, bool lenient = false)
        {
            for (int i = 0; i < groups.Count - 1; i++)
            {
                // Exact for the MTEXT entries; lenient (trimmed, any case, a soft-owner 350 too) for DWGPROPS.
                bool named = lenient
                    ? groups[i].Code == 3
                        && string.Equals(groups[i].Value.Trim(), name, StringComparison.OrdinalIgnoreCase)
                    : groups[i].Code == 3 && groups[i].Value == name;

                if (named && (groups[i + 1].Code == 360 || (lenient && groups[i + 1].Code == 350)))
                {
                    return i;
                }
            }

            return -1;
        }

        private static void RemoveRoundTripHeight(Record dictionary, Dictionary<string, Record> objects)
        {
            int entry = FindDictionaryEntry(dictionary.Groups, RoundTripXrecordEntry);

            if (
                entry < 0
                || !objects.TryGetValue(dictionary.Groups[entry + 1].Value.Trim(), out Record xrecord)
                || xrecord.Dropped
                || xrecord.Type != "XRECORD"
                || !Subclass(xrecord.Groups, "AcDbXrecord", out int start, out int end)
            )
            {
                return;
            }

            int dataStart = start + 1;

            if (dataStart < end && xrecord.Groups[dataStart].Code == 280)
            {
                dataStart++;
            }

            if (
                StripRoundTripHeight(xrecord.Groups, dataStart, end, g => g.Code, g => g.Value, out bool hasOtherData)
                && !hasOtherData
            )
            {
                dictionary.Groups.RemoveRange(entry, 2);
                xrecord.Dropped = true;
            }
        }

        private static void DropEmptyExtensionDictionary(Record entity, Dictionary<string, Record> objects)
        {
            int xdAt = entity.Groups.FindIndex(g => g.Code == 102 && g.Value == "{ACAD_XDICTIONARY");

            if (
                xdAt >= 0
                && xdAt + 1 < entity.Groups.Count
                && entity.Groups[xdAt + 1].Code == 360
                && objects.TryGetValue(entity.Groups[xdAt + 1].Value.Trim(), out Record dict)
                && !dict.Dropped
                && !dict.Groups.Exists(g => g.Code == 3)
            )
            {
                dict.Dropped = true;
            }
        }

        private static void RemoveExtensionDictionaryPointer(List<Group> groups)
        {
            int xdAt = groups.FindIndex(g => g.Code == 102 && g.Value == "{ACAD_XDICTIONARY");

            if (xdAt < 0)
            {
                return;
            }

            int end = groups.FindIndex(xdAt + 1, g => g.Code == 102 && g.Value == "}");
            groups.RemoveRange(xdAt, end >= 0 ? end - xdAt + 1 : Math.Min(3, groups.Count - xdAt));
        }

        private Dictionary<string, Record> IndexEntitiesByHandle()
        {
            var map = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);

            foreach (string sectionName in new[] { "BLOCKS", "ENTITIES" })
            {
                Section section = Find(sectionName);

                if (section == null)
                {
                    continue;
                }

                foreach (Record record in section.Records)
                {
                    string handle = HandleOf(record);

                    if (handle != null && !map.ContainsKey(handle))
                    {
                        map[handle] = record;
                    }
                }
            }

            return map;
        }
    }
}
