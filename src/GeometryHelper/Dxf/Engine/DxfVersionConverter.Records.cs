using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfVersionConverter
    {
        #region One record

        /// <summary>
        /// Gives a record the form of the version: what the kind has in another form, its groups limited to those of the
        /// version, and what the version has and the record has not added where AutoCAD would write it.
        /// </summary>
        private void Reform(Record record)
        {
            string type = record.Type;

            switch (type)
            {
                case "HATCH":
                    if (_target < 1018)
                    {
                        Solid(record);
                    }

                    FitCounts(record);
                    break;
                case "ACAD_TABLE":
                    if (_target >= 1024)
                    {
                        TableVersion(record);
                    }

                    break;
                case "ACDBDATATABLE":
                case "DATATABLE":
                    DataTable(record);
                    break;
                case "TABLESTYLE":
                    if (_source >= 1021 && _target < 1021)
                    {
                        KeepStyle(record);
                    }
                    else if (_source < 1021 && _target >= 1021)
                    {
                        StyleUp(record);
                    }

                    if (_target < 1024)
                    {
                        TableStyle(record);
                    }
                    else
                    {
                        StyleVersion(record);
                    }

                    break;
                case "MLEADERSTYLE":
                    if (_target < 1027)
                    {
                        KeepExtendToText(record);
                    }
                    else if (_source < 1027)
                    {
                        GiveExtends(record, ExtendToTextRoundTripName, 298);
                    }

                    break;
                case "MULTILEADER":
                    if (_target < 1027)
                    {
                        ExtendToText(record);
                    }
                    else if (_source < 1027)
                    {
                        GiveExtends(record, ExtendLeaderRoundTripName, 295);
                    }

                    break;
                case "MTEXT":
                    if (_target >= 1021 && _source < 1021)
                    {
                        ColumnHeight(record);
                    }

                    if (_target >= 1032 && _source < 1032)
                    {
                        ColumnsUp(record);
                    }

                    if (_target < 1018)
                    {
                        Paragraphs(record);
                    }

                    if (_target < 1018)
                    {
                        MTextData(record);
                    }
                    else if (_source < 1018)
                    {
                        NoMTextData(record);
                    }

                    if (_target >= 1018)
                    {
                        FrameGroups(record);
                    }

                    break;
                case "ATTRIB":
                case "ATTDEF":
                    if (_target < 1032)
                    {
                        SingleLine(record);
                    }

                    if (_target < 1024)
                    {
                        AttributeVersion(record);
                    }

                    break;
                case "DIMENSION":
                case "LARGE_RADIAL_DIMENSION":
                    DimensionVersion(record);
                    break;
                case "ARC_DIMENSION":
                    ArcKind(record);
                    DimensionVersion(record);
                    break;
                case "ACAD_PROXY_ENTITY":
                case "ACAD_PROXY_OBJECT":
                    ProxyFormat(record);
                    break;
                case "ACDBASSOCEDGEACTIONPARAM":
                case "ACDBASSOCPATHACTIONPARAM":
                case "ACDBASSOCVERTEXACTIONPARAM":
                    ActionParameter(record, _target < 1027);
                    break;
                case "ACDBASSOCACTION":
                case "ACDBASSOCNETWORK":
                case "ACDBASSOCVARIABLE":
                case "ACDBASSOC2DCONSTRAINTGROUP":
                    if (_target < 1027)
                    {
                        ActionDown(record);
                    }
                    else
                    {
                        ActionUp(record);
                    }

                    break;
                case "BLOCK_RECORD":
                    if (_source >= 1021 && _target < 1021)
                    {
                        KeepBlockRecordSettings(record);
                    }
                    else if (_source < 1021 && _target >= 1021)
                    {
                        SpaceSettings(record);
                    }

                    break;
                case "LAYOUT":
                    if (_source < 1018 && _target >= 1018)
                    {
                        ShadePlot(record);
                    }

                    break;
            }

            // Dimension style overrides in ACAD DSTYLE extended data (including DIMJOGANG and other R2007/R2010
            // variables) are kept across AC1015 to AC1032, as AutoCAD 2021's DXFOUT and SAVEAS keep them.
            Trim(record, type);
        }

        /// <summary>
        /// Limits the groups of a record to those of the version: each of a subclass that came with a later version taken out,
        /// its marker with them where it has nothing else, the groups of a dimension style by the version of the variable each
        /// holds, and the size of the graphics of a proxy (92, 160 from R2010) in the group the version has.
        /// </summary>
        private void Trim(Record record, string type)
        {
            List<Group> groups = record.Groups;
            List<Group> kept = null;
            string subclass = string.Empty;
            bool data = false;
            bool styled = type == "DIMSTYLE";
            int seventies = 0;

            for (int i = 1; i < groups.Count; i++)
            {
                Group group = groups[i];
                bool drop = false;
                Group written = group;

                if (group.Code == 1001)
                {
                    data = true;
                }

                if (!data && group.Code == 100)
                {
                    subclass = group.Value;
                    seventies = 0;
                    drop = DxfVersions.SinceOfSubclass(subclass) > _target;
                }
                else if (!data && subclass.Length > 0)
                {
                    if (styled)
                    {
                        seventies += group.Code == 70 ? 1 : 0;
                        drop = DxfFile.SinceOf("DIMSTYLE", group.Code, seventies > 1) > _target;
                    }
                    else
                    {
                        int since = DxfVersions.SinceOfGroup(subclass, group.Code);
                        drop = since > _target;

                        // A drawing of R2000 converted for its attributes of several lines alone keeps the true colours, gradients
                        // and backgrounds of the DWG it was read from, as one that has none of those attributes does.
                        drop &= !(
                            since == 1018
                            && _source == _target
                            && !_forDwg
                            && (
                                subclass == "AcDbEntity"
                                || subclass == "AcDbLayerTableRecord"
                                || subclass == "AcDbHatch"
                                || subclass == "AcDbMText"
                                || subclass == "AcDbColor"
                            )
                        );

                        drop &= !(_keepMaterials && group.Code == 347 && subclass == "AcDbEntity");

                        // Of a table, the version of its data is the 280 first in it: a later one says the title is left out.
                        drop &= !(group.Code == 280 && subclass == "AcDbTable" && groups[i - 1].Code != 100);

                        // A DWG of R2000 holds the index of each colour of a view style in the object, which the DXF of R2000 has no group for.
                        drop &= !(
                            _forDwg && group.Code == 62 && subclass.EndsWith("ViewStyle", StringComparison.Ordinal)
                        );

                        // A DWG of R2000 holds the colours of a table and of its style in the form of R2004, true colours and names kept.
                        drop &= !(
                            _forDwg
                            && group.Code >= 420
                            && group.Code <= 437
                            && (
                                subclass.StartsWith("AcDbTable", StringComparison.Ordinal)
                                || subclass == "AcDbCellStyleMap"
                            )
                        );
                    }

                    // A true colour an entity gives with no index of its own, as some programs write one, is left as the
                    // nearest of the index, as AutoCAD 2021 writes it in a DXF of R2000: 62 of 30 for 0xFF8000.
                    if (drop && !data && group.Code == 420 && subclass == "AcDbEntity" && NeedsIndex(groups, i))
                    {
                        if (
                            int.TryParse(
                                group.Value.Trim(),
                                NumberStyles.Integer,
                                CultureInfo.InvariantCulture,
                                out int rgb
                            )
                        )
                        {
                            drop = false;
                            written = new Group(
                                62,
                                DxfColor
                                    .FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
                                    .ColorIndex.ToString(CultureInfo.InvariantCulture)
                                    .PadLeft(6)
                            );
                        }
                    }

                    if (!drop && subclass == "AcDbEntity" && (group.Code == 92 || group.Code == 160))
                    {
                        int wanted = _target >= 1024 ? 160 : 92;

                        if (group.Code != wanted)
                        {
                            written = new Group(wanted, group.Value);
                        }
                    }
                }

                if (drop || written.Code != group.Code)
                {
                    if (kept == null)
                    {
                        kept = groups.GetRange(0, i);
                    }
                }

                if (!drop)
                {
                    kept?.Add(written);
                }
            }

            if (kept != null)
            {
                record.Groups = kept;
            }
        }

        /// <summary>Whether the subclass a group of a record stands in gives no index of a colour (62).</summary>
        private static bool NeedsIndex(List<Group> groups, int at)
        {
            int first = at;

            while (first > 0 && groups[first].Code != 100)
            {
                first--;
            }

            for (int i = first + 1; i < groups.Count && groups[i].Code != 100 && groups[i].Code != 1001; i++)
            {
                if (groups[i].Code == 62)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Trims the own-part groups of a single entity to those supported by <paramref name="targetFile"/>'s DXF version,
        /// reusing <see cref="Trim(Record, string)"/>; returns null when every group is already supported.
        /// </summary>
        internal static KeyValuePair<int, string>[] TrimOwnGroups(
            string type,
            IReadOnlyList<DxfTypedValue> ownGroups,
            DxfFile targetFile
        )
        {
            if (targetFile == null || !targetFile.HasMarkers || ownGroups.Count == 0)
            {
                return null;
            }

            int target = DxfVersions.Number(targetFile.Version);

            if (target < 0)
            {
                return null;
            }

            var record = new Record();
            record.Groups.Add(new Group(0, type));

            for (int i = 0; i < ownGroups.Count; i++)
            {
                record.Groups.Add(new Group(ownGroups[i].TypeCode, ownGroups[i].Value));
            }

            List<Group> original = record.Groups;
            new DxfVersionConverter(target, false).Trim(record, type);

            if (ReferenceEquals(record.Groups, original))
            {
                return null;
            }

            var kept = new KeyValuePair<int, string>[record.Groups.Count - 1];

            for (int i = 1; i < record.Groups.Count; i++)
            {
                kept[i - 1] = new KeyValuePair<int, string>(record.Groups[i].Code, record.Groups[i].Value);
            }

            return kept;
        }

        /// <summary>Where a subclass of a record stands: from its marker to the next, or to the extended data, or to the end.</summary>
        private static bool Subclass(List<Group> groups, string name, out int start, out int end)
        {
            start = -1;
            end = groups.Count;

            for (int i = 1; i < groups.Count; i++)
            {
                if (groups[i].Code == 1001)
                {
                    end = Math.Min(end, i);
                    break;
                }

                if (groups[i].Code == 100)
                {
                    if (start >= 0)
                    {
                        end = i;
                        break;
                    }

                    if (groups[i].Value == name)
                    {
                        start = i;
                    }
                }
            }

            return start >= 0;
        }

        #endregion

        #region A table made a block

        /// <summary>
        /// Makes a table the INSERT of the block it is drawn with, its anonymous block: the groups of its entity and of the
        /// block reference it also is, which hold the block's name and where it stands, and none of its cells, its graphics
        /// of a proxy or its extension dictionary, which is left out with what it owns.
        /// </summary>
        private void Block(Record table)
        {
            List<Group> groups = table.Groups;
            var made = new List<Group>(groups.Count) { new Group(0, "INSERT") };
            string subclass = string.Empty;

            for (int i = 1; i < groups.Count; i++)
            {
                Group group = groups[i];

                if (group.Code == 1001 || (group.Code == 100 && group.Value == "AcDbTable"))
                {
                    break;
                }

                if (group.Code == 100)
                {
                    subclass = group.Value;
                }
                else if (subclass == "AcDbEntity" && (group.Code == 92 || group.Code == 160 || group.Code == 310))
                {
                    continue;
                }
                else if (group.Code == 102 && group.Value == "{ACAD_XDICTIONARY" && i + 2 < groups.Count)
                {
                    _owning.Add(groups[i + 1].Value.Trim());
                    i += 2;
                    continue;
                }

                made.Add(group);
            }

            table.Groups = made;
            _replaced["ACAD_TABLE"] = _replaced.TryGetValue("ACAD_TABLE", out int count) ? count + 1 : 1;
        }

        #endregion

        #region Hatches

        /// <summary>
        /// Leaves a hatch filled with a gradient, which R2000 has not, filled solid with the first colour of the gradient: that
        /// colour (63) is the colour of the hatch (62) then, as AutoCAD's SaveAs gives it. A true colour with no 63 beside it,
        /// as <c>SetGradientColors</c> writes one, gives the index nearest it (421).
        /// </summary>
        private void Solid(Record record)
        {
            List<Group> groups = record.Groups;

            if (!Subclass(groups, "AcDbHatch", out int start, out int end))
            {
                return;
            }

            int gradient = groups.FindIndex(start, end - start, g => g.Code == 450);
            // The first stop's 63, which comes before its 421.
            int colour =
                gradient < 0 ? -1 : groups.FindIndex(gradient, end - gradient, g => g.Code == 63 || g.Code == 421);

            if (colour < 0 || !Number(groups[gradient].Value, out int on) || on != 1)
            {
                return;
            }

            string index = groups[colour].Value;

            if (groups[colour].Code == 421)
            {
                if (!Number(index, out int rgb))
                {
                    return;
                }

                index = DxfColor.OfRgb(rgb & 0xFFFFFF, null).ColorIndex.ToString(CultureInfo.InvariantCulture);
            }

            Group made = new Group(62, index);

            if (!Subclass(groups, "AcDbEntity", out int first, out int last))
            {
                return;
            }

            int own = groups.FindIndex(first, last - first, g => g.Code == 62);

            if (own >= 0)
            {
                groups[own] = made;
                return;
            }

            // After the layer and the linetype, where AutoCAD writes the colour.
            int after = first + 1;

            for (int i = first + 1; i < last; i++)
            {
                if (groups[i].Code == 8 || groups[i].Code == 6 || groups[i].Code == 67 || groups[i].Code == 410)
                {
                    after = i + 1;
                }
            }

            groups.Insert(after, made);
        }

        /// <summary>
        /// Takes the group 295 a multileader of R2013 and later has after the attachment types of its text (273), whether its leader
        /// is extended to the text, out, and keeps it (<see cref="KeepExtends"/>); the 295 before it, whether its text is a block,
        /// is every version's.
        /// </summary>
        private void ExtendToText(Record record)
        {
            List<Group> groups = record.Groups;
            int types = AttachmentTypes(groups);

            if (types >= 0 && types + 1 < groups.Count && groups[types + 1].Code == 295)
            {
                bool extends = groups[types + 1].Value.Trim() != "0";
                groups.RemoveAt(types + 1);
                KeepExtends(record, ExtendLeaderRoundTripName, 295, extends);
            }
        }

        /// <summary>Where the attachment types of the text of a multileader end, its 273 after a 271 and a 272; -1 with none.</summary>
        private static int AttachmentTypes(List<Group> groups)
        {
            for (int i = 2; i < groups.Count; i++)
            {
                if (groups[i].Code == 273 && groups[i - 1].Code == 272 && groups[i - 2].Code == 271)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// Keeps whether a multileader style extends its leaders to the words (298), which no version before R2013 has a group
        /// for (<see cref="KeepExtends"/>).
        /// </summary>
        private void KeepExtendToText(Record style)
        {
            int at = style.Groups.FindIndex(g => g.Code == 298);

            if (at >= 0)
            {
                KeepExtends(style, ExtendToTextRoundTripName, 298, style.Groups[at].Value.Trim() != "0");
            }
        }

        /// <summary>
        /// Keeps whether a multileader (295) or a style of one (298) extends its leaders to the words before R2013, as AutoCAD 2021
        /// does: a 1 in a record of its round trip, without which AutoCAD reads 0. One that holds the record already is given what
        /// it says now.
        /// </summary>
        private void KeepExtends(Record record, string name, int code, bool extends)
        {
            Record kept = RoundTripRecord(record);
            int held = kept == null ? -1 : kept.Groups.FindIndex(g => g.Code == 102 && g.Value == name);

            if (held >= 0)
            {
                if (held + 1 < kept.Groups.Count && kept.Groups[held + 1].Code == code)
                {
                    kept.Groups[held + 1] = new Group(code, extends ? "1" : "0");
                }
            }
            else if (extends)
            {
                RoundTripRecord(record, new List<Group> { new Group(102, name), new Group(code, "1") });
            }
        }

        /// <summary>
        /// Gives a multileader (295) or a style of one (298) of a file older than R2013 the group for whether it extends its
        /// leaders to the words, after the attachment types of its text (273), or last of its own: the value its round trip record
        /// keeps, 0 with none. AutoCAD 2021 reads 1 from one of R2013 or later without the group, whatever that record says.
        /// </summary>
        private void GiveExtends(Record record, string name, int code)
        {
            List<Group> groups = record.Groups;
            int types = AttachmentTypes(groups);

            if (types < 0)
            {
                types = groups.FindIndex(g => g.Code == 1001) - 1;
                types = types < 0 ? groups.Count - 1 : types;
            }

            if (groups[types].Code == code || (types + 1 < groups.Count && groups[types + 1].Code == code))
            {
                return;
            }

            Record kept = RoundTripRecord(record);
            int held = kept == null ? -1 : kept.Groups.FindIndex(g => g.Code == 102 && g.Value == name);
            bool extends =
                held >= 0
                && held + 1 < kept.Groups.Count
                && kept.Groups[held + 1].Code == code
                && kept.Groups[held + 1].Value.Trim() != "0";
            groups.Insert(types + 1, new Group(code, extends ? "1" : "0"));
        }

        /// <summary>The name in the round trip record of a multileader style of whether it extends its leaders (298).</summary>
        internal const string ExtendToTextRoundTripName = "ACAD_ROUNDTRIP_2012_MLEADER_STYLE";

        /// <summary>The name in the round trip record of a multileader of whether it extends its leaders (295).</summary>
        internal const string ExtendLeaderRoundTripName = "ACAD_ROUNDTRIP_2012_MLEADER";

        /// <summary>
        /// Names the data table a table keeps its round trip in as the version does: <c>ACDBDATATABLE</c>, in the subclass of that
        /// name, in R2000, <c>DATATABLE</c> in <c>AcDbDataTable</c> from R2004.
        /// </summary>
        private void DataTable(Record record)
        {
            bool old = _target < 1018;
            record.Groups[0] = new Group(0, old ? "ACDBDATATABLE" : "DATATABLE");
            int at = record.Groups.FindIndex(g =>
                g.Code == 100 && (g.Value == "ACDBDATATABLE" || g.Value == "AcDbDataTable")
            );

            if (at >= 0)
            {
                record.Groups[at] = new Group(100, old ? "ACDBDATATABLE" : "AcDbDataTable");
            }
        }

        /// <summary>Gives a table the group 280 R2010 and later write first in it, after its subclass marker (the version of its data, nought), where it has none there (a 280 after its flags is another group).</summary>
        private void TableVersion(Record record)
        {
            List<Group> groups = record.Groups;

            if (
                Subclass(groups, "AcDbTable", out int start, out int end)
                && !(start + 1 < end && groups[start + 1].Code == 280)
            )
            {
                groups.Insert(start + 1, Whole(280, 0));
            }
        }

        /// <summary>Takes the group 280 R2010 and later write first in a table style, before its description (3), out.</summary>
        private void TableStyle(Record record)
        {
            List<Group> groups = record.Groups;

            if (
                Subclass(groups, "AcDbTableStyle", out int start, out _)
                && start + 2 < groups.Count
                && groups[start + 1].Code == 280
                && groups[start + 2].Code == 3
            )
            {
                groups.RemoveAt(start + 1);
            }
        }

        /// <summary>
        /// Gives each spline edge of a hatch the count of its fit points (97) the version writes: from R2010 a 97 of nought where
        /// it has none, before it none; a spline with fit points keeps its count. The count of a path's source boundary objects
        /// (97 too) is told from it by what follows.
        /// </summary>
        private void FitCounts(Record record)
        {
            List<Group> groups = record.Groups;
            bool want = _target >= 1024;
            int paths = 0;
            int at = 0;

            for (int i = 1; i < groups.Count && at == 0; i++)
            {
                if (groups[i].Code == 91 && Number(groups[i].Value, out paths))
                {
                    at = i + 1;
                }
            }

            if (paths <= 0 || at == 0)
            {
                return;
            }

            var made = new List<Group>(groups.Count + 8);
            made.AddRange(groups.GetRange(0, at));

            for (int p = 0; p < paths; p++)
            {
                if (at >= groups.Count || groups[at].Code != 92 || !Number(groups[at].Value, out int flags))
                {
                    return;
                }

                made.Add(groups[at++]);

                if ((flags & 2) != 0)
                {
                    // A polyline: its flags (72, 73), its count of vertices (93), and the vertices, each with its bulge (42) if it has one.
                    while (at < groups.Count && groups[at].Code != 97)
                    {
                        made.Add(groups[at++]);
                    }
                }
                else
                {
                    if (at >= groups.Count || groups[at].Code != 93 || !Number(groups[at].Value, out int edges))
                    {
                        return;
                    }

                    made.Add(groups[at++]);

                    for (int e = 0; e < edges; e++)
                    {
                        if (at >= groups.Count || groups[at].Code != 72 || !Number(groups[at].Value, out int kind))
                        {
                            return;
                        }

                        made.Add(groups[at++]);
                        int start = at;

                        while (
                            at < groups.Count && groups[at].Code != 72 && !IsSources(groups, at, kind, e == edges - 1)
                        )
                        {
                            at++;
                        }

                        if (kind == 4)
                        {
                            made.AddRange(FitCount(groups.GetRange(start, at - start), want));
                        }
                        else
                        {
                            made.AddRange(groups.GetRange(start, at - start));
                        }
                    }
                }

                // The path's own source boundary objects: their count (97) and the pointers (330) after it.
                if (at < groups.Count && groups[at].Code == 97)
                {
                    made.Add(groups[at]);
                    Number(groups[at++].Value, out int sources);

                    for (int s = 0; s < sources && at < groups.Count && groups[at].Code == 330; s++)
                    {
                        made.Add(groups[at++]);
                    }
                }
            }

            made.AddRange(groups.GetRange(at, groups.Count - at));
            record.Groups = made;
        }

        /// <summary>
        /// Whether a 97 after the last edge of a path is the path's own count of source objects and not a spline's count of
        /// fit points, which comes before its fit points (11) and tangents (12, 13): the count of an edge that is not a spline
        /// always is; that of a spline is a nought followed by the path's 97 or a tangent, or a count of one or more followed
        /// by the fit points.
        /// </summary>
        private static bool IsSources(List<Group> groups, int at, int kind, bool last)
        {
            if (!last || groups[at].Code != 97)
            {
                return false;
            }

            if (kind != 4 || !Number(groups[at].Value, out int count))
            {
                return true;
            }

            int next = at + 1 < groups.Count ? groups[at + 1].Code : -1;
            return count > 0 ? next != 11 : next != 97 && next != 12 && next != 13;
        }

        /// <summary>Gives the groups of a spline edge the fit count the version writes, before its tangents (12, 13) or at its end; one with fit points as it is.</summary>
        private static List<Group> FitCount(List<Group> edge, bool want)
        {
            if (edge.Exists(g => g.Code == 11))
            {
                return edge;
            }

            int count = edge.FindIndex(g => g.Code == 97);

            if (count >= 0)
            {
                if (!want)
                {
                    edge.RemoveAt(count);
                }
            }
            else if (want)
            {
                int tangent = edge.FindIndex(g => g.Code == 12 || g.Code == 13);
                edge.Insert(tangent < 0 ? edge.Count : tangent, new Group(97, "0"));
            }

            return edge;
        }

        // The format of the drawing a proxy came from: R2018 holds its version (71) and its maintenance release (97) apart,
        // R2013 and before in one group 95, as 97 * 65536 + 71. AutoCAD 2021 discards a drawing that holds the other form
        // ("Xdata wasn't read" of the Floor Plan Sample saved as R2013 with 71 and 97).
        private void ProxyFormat(Record record)
        {
            string subclass = record.Type == "ACAD_PROXY_ENTITY" ? "AcDbProxyEntity" : "AcDbProxyObject";

            if (!Subclass(record.Groups, subclass, out int start, out int end))
            {
                return;
            }

            for (int i = start + 1; i < end; i++)
            {
                if (
                    _target < 1032
                    && record.Groups[i].Code == 71
                    && i + 1 < end
                    && record.Groups[i + 1].Code == 97
                    && Number(record.Groups[i].Value, out int release)
                    && Number(record.Groups[i + 1].Value, out int maintenance)
                )
                {
                    record.Groups[i] = Whole(95, unchecked((maintenance << 16) | (release & 0xFFFF)));
                    record.Groups.RemoveAt(i + 1);
                    return;
                }

                if (_target >= 1032 && record.Groups[i].Code == 95 && Number(record.Groups[i].Value, out int both))
                {
                    record.Groups[i] = Whole(71, both & 0xFFFF);
                    record.Groups.Insert(i + 1, Whole(97, both >> 16));
                    return;
                }
            }
        }

        private static bool Number(string text, out int value) =>
            int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        #endregion

        #region Text

        /// <summary>Appends <paramref name="data"/> to the record's <c>ACAD</c> extended data application, creating one if absent.</summary>
        private static void AppendAcadXData(List<Group> groups, List<Group> data)
        {
            int app = groups.FindIndex(g =>
                g.Code == 1001 && string.Equals(g.Value.Trim(), "ACAD", StringComparison.OrdinalIgnoreCase)
            );

            if (app < 0)
            {
                groups.Add(new Group(1001, "ACAD"));
                groups.AddRange(data);
                return;
            }

            int next = groups.FindIndex(app + 1, g => g.Code == 1001);
            groups.InsertRange(next < 0 ? groups.Count : next, data);
        }

        /// <summary>
        /// Gives an attribute of R2018 of several lines, whose text is an MTEXT embedded in it, the form of R2013 and before: its
        /// text in the text of the attribute itself, its type (71), alignment and embedded object out. An attribute with no
        /// embedded object as it is.
        /// </summary>
        private void SingleLine(Record record)
        {
            List<Group> groups = record.Groups;
            string subclass = record.Type == "ATTRIB" ? "AcDbAttribute" : "AcDbAttributeDefinition";

            if (!Subclass(groups, subclass, out int start, out int end))
            {
                return;
            }

            int embedded = groups.FindIndex(start, end - start, g => g.Code == 101);

            if (embedded < 0)
            {
                return;
            }

            var text = new StringBuilder();
            string last = null;

            for (int i = embedded + 1; i < end; i++)
            {
                if (groups[i].Code == 3)
                {
                    text.Append(groups[i].Value);
                }
                else if (groups[i].Code == 1)
                {
                    last = groups[i].Value;
                }
            }

            if (last != null && Subclass(groups, "AcDbText", out int textStart, out int textEnd))
            {
                int main = groups.FindIndex(textStart, textEnd - textStart, g => g.Code == 1);

                if (main >= 0)
                {
                    groups[main] = new Group(1, text.Append(last).ToString());
                }
            }

            int type = groups.FindIndex(start, embedded - start, g => g.Code == 71);
            groups.RemoveRange(type >= 0 ? type : embedded, end - (type >= 0 ? type : embedded));
        }

        /// <summary>
        /// Writes the paragraphs of an MTEXT the way R2000 does: its text (1, and 3 for what runs past 250 letters) holds the end
        /// of a paragraph as <c>\P</c>, where R2004 and later write the line feed, as <c>^J</c>.
        /// </summary>
        private void Paragraphs(Record record)
        {
            List<Group> groups = record.Groups;

            for (int i = 1; i < groups.Count; i++)
            {
                Group group = groups[i];

                if (group.Code == 1001)
                {
                    return;
                }

                if ((group.Code == 1 || group.Code == 3) && group.Value.IndexOf("^J", StringComparison.Ordinal) >= 0)
                {
                    groups[i] = new Group(group.Code, group.Value.Replace("^J", "\\P"));
                }
            }
        }

        /// <summary>
        /// Gives an MTEXT the extended data R2000 writes of every one (application ACAD, <c>MTEXTBEGIN</c> to <c>MTEXTEND</c>): its line
        /// spacing style (73) and factor (44) again, and a 74 of nought. They stand in the application the MTEXT already has data of, after the data of its columns, or in one made, after the groups of
        /// the entity and before the data of the other applications.
        /// </summary>
        private void MTextData(Record record)
        {
            List<Group> groups = record.Groups;

            if (
                groups.Exists(g => g.Code == 1000 && g.Value == "MTEXTBEGIN")
                || !Subclass(groups, "AcDbMText", out int start, out int end)
            )
            {
                return;
            }

            int style = groups.FindIndex(start, end - start, g => g.Code == 73);
            int factor = groups.FindIndex(start, end - start, g => g.Code == 44);
            var data = new List<Group>
            {
                new Group(1000, "MTEXTBEGIN"),
                Whole(1070, 73),
                Whole(
                    1070,
                    style >= 0
                    && int.TryParse(
                        groups[style].Value.Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int spacing
                    )
                        ? spacing
                        : 1
                ),
                Whole(1070, 44),
                new Group(1040, factor < 0 ? "1.0" : groups[factor].Value.Trim()),
                Whole(1070, 74),
                Whole(1070, 0),
                new Group(1000, "MTEXTEND"),
            };
            data.AddRange(BackgroundData(groups, start, end));
            int flag = groups.FindIndex(start, end - start, g => g.Code == 90);
            int reach = groups.FindIndex(start, end - start, g => g.Code == 45);
            string borders =
                flag >= 0 && (WholeValue(groups[flag].Value) & 16) != 0
                    ? reach < 0
                        ? "1.5"
                        : groups[reach].Value.Trim()
                    : null;
            AddAcadData(groups, data);

            // The frame is a block of its own, after the background's, as AutoCAD 2021 writes them.
            if (borders != null)
            {
                AddBorders(groups, borders);
            }
        }

        /// <summary>
        /// The extended data and own groups of an MTEXT (from its <c>100 AcDbMText</c>) with its background and frame as
        /// AutoCAD 2021 keeps them in a drawing of <paramref name="target"/>, whatever version's form they come in; the rest as
        /// it is.
        /// </summary>
        internal static List<DxfTypedValue> FillForm(IEnumerable<DxfTypedValue> groups, int target)
        {
            var record = new Record();
            record.Groups.Add(new Group(0, "MTEXT"));
            record.Groups.AddRange(groups.Select(g => new Group(g.TypeCode, g.Value)));
            var converter = new DxfVersionConverter(target, false);

            if (target >= 1018)
            {
                int background = record.Groups.FindIndex(g => g.Code == 1000 && g.Value == "ACAD_MTEXT_BBRT");

                if (background >= 0)
                {
                    converter.BackgroundUp(record, background);
                }

                converter.FrameForm(record.Groups);
            }
            else
            {
                converter.FillData(record.Groups);
            }

            return record.Groups.Skip(1).Select(g => DxfTypedValue.Read(g.Code, g.Value)).ToList();
        }

        /// <summary>Moves the background and the frame of an MTEXT's own groups into the extended data R2000 keeps them in.</summary>
        private void FillData(List<Group> groups)
        {
            if (!Subclass(groups, "AcDbMText", out int start, out int end))
            {
                return;
            }

            int embedded = groups.FindIndex(start, end - start, g => g.Code == 101);
            end = embedded < 0 ? end : embedded;
            int flags = groups.FindIndex(start, end - start, g => g.Code == 90);

            if (flags < 0)
            {
                return;
            }

            int scale = groups.FindIndex(start, end - start, g => g.Code == 45);
            string borders =
                (WholeValue(groups[flags].Value) & 16) == 0 ? null
                : scale < 0 ? "1.5"
                : groups[scale].Value.Trim();
            List<Group> data = BackgroundData(groups, start, end);

            for (int i = end - 1; i > start; i--)
            {
                int code = groups[i].Code;

                if (code == 90 || IsBackgroundCode(code))
                {
                    groups.RemoveAt(i);
                }
            }

            if (data.Count > 0)
            {
                AddAcadData(groups, data);
            }

            if (borders != null)
            {
                AddBorders(groups, borders);
            }
        }

        private static bool IsBackgroundCode(int code) =>
            code == 63 || code == 45 || code == 441 || code == 421 || code == 431;

        /// <summary>
        /// Gives the frame of an MTEXT going to R2004 or later, held in flag 16 of group 90 or in the extended data
        /// (<c>ACAD_MTEXT_TEXT_BORDERS</c>), the form AutoCAD 2021 saves it in, and discards or does not draw it otherwise: in
        /// R2018 the flag, with a colour (63), scale (45) and transparency (441) even with no mask; in R2013 the flag and the
        /// data; before, the data alone. A frame alone (no flag 1) has no 63, 45 or 441 before R2018, its scale in the data.
        /// </summary>
        /// <returns>The handle of the border polyline the data named where they were taken out; else null.</returns>
        private string FrameForm(List<Group> groups)
        {
            int begin = groups.FindIndex(g => g.Code == 1000 && g.Value == "ACAD_MTEXT_TEXT_BORDERS_BEGIN");
            int stop = begin < 0 ? -1 : groups.FindIndex(begin, g => g.Value == "ACAD_MTEXT_TEXT_BORDERS_END");

            if (!Subclass(groups, "AcDbMText", out int start, out int end))
            {
                return null;
            }

            // The object embedded for the columns (101) has a 45 of its own.
            int embedded = groups.FindIndex(start, end - start, g => g.Code == 101);
            end = embedded < 0 ? end : embedded;
            int Find(int code) => groups.FindIndex(start, end - start, g => g.Code == code);
            int flags = Find(90);
            int fill = flags < 0 ? 0 : WholeValue(groups[flags].Value);

            if (stop < 0 && (fill & 16) == 0)
            {
                return null;
            }

            string scale = null;
            string border = null;

            for (int i = begin + 1; i > 0 && i < stop; i++)
            {
                if (groups[i].Code == 1070 && groups[i].Value.Trim() == "46" && groups[i + 1].Code == 1040)
                {
                    scale = groups[i + 1].Value.Trim();
                }
                else if (groups[i].Code == 1005)
                {
                    border = groups[i].Value.Trim();
                }
            }

            int reach = Find(45);
            scale = reach >= 0 ? groups[reach].Value.Trim() : scale ?? "1.5";

            // The groups of the MTEXT's own stand before its data: taking those out or putting them in moves neither.
            if (_target >= 1032)
            {
                _framed = true;

                if (stop >= 0)
                {
                    groups.RemoveRange(begin, stop - begin + 1);

                    if (groups[begin - 1].Code == 1001 && (begin == groups.Count || groups[begin].Code == 1001))
                    {
                        groups.RemoveAt(begin - 1);
                    }
                }

                if (flags < 0)
                {
                    flags = end++;
                    groups.Insert(flags, Whole(90, 16));
                }
                else
                {
                    groups[flags] = Whole(90, fill | 16);
                }

                int at = flags + 1;

                if (Find(63) < 0)
                {
                    groups.Insert(at, Whole(63, 256));
                    end++;
                }

                at = Find(63) + 1;

                while (at < end && (groups[at].Code == 421 || groups[at].Code == 431))
                {
                    at++;
                }

                if (Find(45) < 0)
                {
                    groups.Insert(at, new Group(45, scale));
                    end++;
                }

                if (Find(441) < 0)
                {
                    groups.Insert(Find(45) + 1, Whole(441, 0));
                }

                return stop >= 0 ? border : null;
            }

            if (stop < 0)
            {
                AddBorders(groups, scale);
            }

            // Before R2013 AutoCAD takes no flag 16 of a DWG of R2004 to R2010.
            int written = _target >= 1027 ? fill | 16 : fill & ~16;

            if ((fill & 1) == 0)
            {
                for (int i = end - 1; i > start; i--)
                {
                    if (IsBackgroundCode(groups[i].Code))
                    {
                        groups.RemoveAt(i);
                        end--;
                    }
                }
            }

            flags = Find(90);

            if (written == 0)
            {
                if (flags >= 0)
                {
                    groups.RemoveAt(flags);
                }
            }
            else if (flags < 0)
            {
                groups.Insert(end, Whole(90, written));
            }
            else
            {
                groups[flags] = Whole(90, written);
            }

            return null;
        }

        /// <summary>
        /// Gives an MTEXT record the form of its frame in the version written, and takes out the border polyline the data named,
        /// which AutoCAD takes out as it reads them.
        /// </summary>
        private void FrameGroups(Record record)
        {
            string border = FrameForm(record.Groups);

            if (border == null)
            {
                return;
            }

            // Indexed once: a drawing may have a frame and its polyline in the tens of thousands.
            _borderLines = _borderLines ?? IndexEntitiesByHandle();

            if (_borderLines.TryGetValue(border, out Record drawn) && drawn.Type == "LWPOLYLINE" && !drawn.Dropped)
            {
                Drop(drawn, _quiet);
            }
        }

        /// <summary>
        /// Adds the frame of an MTEXT to its extended data of ACAD (<c>ACAD_MTEXT_TEXT_BORDERS</c>) as AutoCAD 2021 writes it,
        /// with the scale of its background, after the other data of the application; nothing where it has it.
        /// </summary>
        private void AddBorders(List<Group> groups, string scale)
        {
            if (groups.Exists(g => g.Value == "ACAD_MTEXT_TEXT_BORDERS_BEGIN"))
            {
                return;
            }

            var borders = new List<Group>
            {
                new Group(1000, "ACAD_MTEXT_TEXT_BORDERS_BEGIN"),
                Whole(1070, 80),
                Whole(1070, 16),
                Whole(1070, 46),
                new Group(1040, scale),
                Whole(1070, 81),
                Whole(1070, 1),
                new Group(1000, "ACAD_MTEXT_TEXT_BORDERS_END"),
            };
            int app = groups.FindIndex(g =>
                g.Code == 1001 && string.Equals(g.Value.Trim(), "ACAD", StringComparison.OrdinalIgnoreCase)
            );

            if (app < 0)
            {
                borders.Insert(0, new Group(1001, "ACAD"));
                int first = groups.FindIndex(g => g.Code == 1001);
                groups.InsertRange(first < 0 ? groups.Count : first, borders);
                return;
            }

            int next = groups.FindIndex(app + 1, g => g.Code == 1001);
            groups.InsertRange(next < 0 ? groups.Count : next, borders);
        }

        /// <summary>Puts data into the extended data of ACAD, after those of the columns, which AutoCAD writes before them.</summary>
        private static void AddAcadData(List<Group> groups, List<Group> data)
        {
            int app = groups.FindIndex(g =>
                g.Code == 1001 && string.Equals(g.Value.Trim(), "ACAD", StringComparison.OrdinalIgnoreCase)
            );

            if (app < 0)
            {
                data.Insert(0, new Group(1001, "ACAD"));
                int first = groups.FindIndex(g => g.Code == 1001);
                groups.InsertRange(first < 0 ? groups.Count : first, data);
                return;
            }

            int at = app + 1;
            int stop = groups.FindIndex(app + 1, g => g.Code == 1001);

            for (int i = app + 1; i < (stop < 0 ? groups.Count : stop); i++)
            {
                if (
                    groups[i].Code == 1000
                    && (groups[i].Value == "ACAD_MTEXT_COLUMN_INFO_END" || groups[i].Value == "ACAD_MTEXT_COLUMNS_END")
                )
                {
                    at = i + 1;
                }
            }

            groups.InsertRange(at, data);
        }

        /// <summary>
        /// Gives an MTEXT going to R2007 or later the height of its column (46) AutoCAD writes after its width (41): from its
        /// <c>ACAD_MTEXT_DEFINED_HEIGHT</c> extended data when present (stripping that pre-R2007 block), else nought.
        /// </summary>
        private static void ColumnHeight(Record record)
        {
            List<Group> groups = record.Groups;
            string defined = TakeDefinedHeightXData(groups);

            if (
                Subclass(groups, "AcDbMText", out int start, out int end)
                && groups.FindIndex(start, end - start, g => g.Code == 46) < 0
                && groups.FindIndex(start, end - start, g => g.Code == 41) is int width
                && width >= 0
            )
            {
                groups.Insert(width + 1, new Group(46, defined ?? "0.0"));
            }
        }

        /// <summary>
        /// The extended data R2000 keeps of the background of an MTEXT (<c>ACAD_MTEXT_BBRT</c> to <c>ACAD_MTEXT_BERT</c>), where R2004
        /// and later have the groups 90 (the flags, 91 here), 45 (the scale, 46), 63 and 421 (the colour, 64 as one number: 0xC3 in the
        /// top byte and the index, or 0xC2 and the red, green and blue), the colour name (65) and book name (66) of 431, and 441 (the
        /// transparency, 442). No data where the MTEXT has no background (no 90).
        /// </summary>
        private List<Group> BackgroundData(List<Group> groups, int start, int end)
        {
            var data = new List<Group>();
            int flags = groups.FindIndex(start, end - start, g => g.Code == 90);

            if (flags < 0)
            {
                return data;
            }

            int fill = WholeValue(groups[flags].Value);
            int Find(int code) => groups.FindIndex(start, end - start, g => g.Code == code);

            int scale = Find(45);
            int index = Find(63);
            int rgb = Find(421);
            int transparency = Find(441);
            int.TryParse(
                index < 0 ? "0" : groups[index].Value.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int aci
            );
            int colour =
                rgb >= 0
                && int.TryParse(
                    groups[rgb].Value.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int value
                )
                    ? unchecked((int)(0xC2000000u | (uint)value))
                : aci == 256 ? unchecked((int)0xC0000000u)
                : aci == 0 ? unchecked((int)0xC1000000u)
                : unchecked((int)(0xC3000000u | (uint)aci));
            string factor = scale < 0 ? "1.5" : groups[scale].Value.Trim();

            if ((fill & 1) == 0)
            {
                return data;
            }

            data.Add(new Group(1000, "ACAD_MTEXT_BBRT"));
            data.Add(Whole(1070, 91));
            data.Add(Whole(1071, fill & ~16));
            data.Add(Whole(1070, 46));
            data.Add(new Group(1040, factor));
            data.Add(Whole(1070, 64));
            data.Add(Whole(1071, colour));
            // The name of a colour of a book, book$colour, in two.
            int named = Find(431);
            string name = named < 0 ? string.Empty : groups[named].Value;
            int split = name.IndexOf('$');
            data.Add(Whole(1070, 65));
            data.Add(new Group(1000, name.Substring(split + 1)));
            data.Add(Whole(1070, 66));
            data.Add(new Group(1000, split < 0 ? string.Empty : name.Substring(0, split)));
            data.Add(Whole(1070, 442));
            data.Add(Whole(1071, transparency < 0 ? 0 : WholeValue(groups[transparency].Value)));
            data.Add(new Group(1000, "ACAD_MTEXT_BERT"));
            return data;
        }

        /// <summary>
        /// Takes the extended data of R2000 that repeat the line spacing of an MTEXT (<c>MTEXTBEGIN</c> to <c>MTEXTEND</c>) out, and
        /// the application they are the only data of; the background it keeps in the data <c>ACAD_MTEXT_BBRT</c> comes out as the
        /// groups of R2004 and later, as <see cref="BackgroundData"/> made it.
        /// </summary>
        private void NoMTextData(Record record)
        {
            List<Group> groups = record.Groups;
            int background = groups.FindIndex(g => g.Code == 1000 && g.Value == "ACAD_MTEXT_BBRT");

            if (background >= 0)
            {
                BackgroundUp(record, background);
            }

            int begin = groups.FindIndex(g => g.Code == 1000 && g.Value == "MTEXTBEGIN");
            int end = begin < 0 ? -1 : groups.FindIndex(begin, g => g.Code == 1000 && g.Value == "MTEXTEND");

            if (end < 0)
            {
                return;
            }

            groups.RemoveRange(begin, end - begin + 1);

            if (groups[begin - 1].Code == 1001 && (begin == groups.Count || groups[begin].Code == 1001))
            {
                groups.RemoveAt(begin - 1);
            }
        }

        /// <summary>
        /// Turns the background an MTEXT of R2000 keeps in extended data into its groups (90, 63, 421 where the colour is a true
        /// one, 431 where it is of a book, 45 and 441, at the end of the MTEXT's own), and takes the data out, the application with it where it holds no more.
        /// </summary>
        private void BackgroundUp(Record record, int begin)
        {
            List<Group> groups = record.Groups;
            int end = groups.FindIndex(begin, g => g.Code == 1000 && g.Value == "ACAD_MTEXT_BERT");

            if (end < 0 || !Subclass(groups, "AcDbMText", out _, out int stop))
            {
                return;
            }

            // The values, each after the number (1070) that names it.
            string Of(int name)
            {
                for (int i = begin + 1; i + 1 < end; i++)
                {
                    if (groups[i].Code == 1070 && groups[i].Value.Trim() == name.ToString(CultureInfo.InvariantCulture))
                    {
                        return groups[i + 1].Value.Trim();
                    }
                }

                return null;
            }

            string flags = Of(91);
            string colour = Of(64);

            if (
                flags == null
                || colour == null
                || !int.TryParse(colour, NumberStyles.Integer, CultureInfo.InvariantCulture, out int packed)
            )
            {
                return;
            }

            uint bits = unchecked((uint)packed);
            var made = new List<Group> { Whole(90, WholeValue(flags)) };

            if ((bits >> 24) == 0xC2)
            {
                // A true colour: group 63 holds the index nearest it, as AutoCAD writes it (9 for the grey of the window's
                // background 0xC8C8C8, 102 for 0x0AC81E).
                made.Add(Whole(63, DxfColor.FromRgb((byte)(bits >> 16), (byte)(bits >> 8), (byte)bits).ColorIndex));
                made.Add(Whole(421, (int)(bits & 0xFFFFFF)));
            }
            else
            {
                made.Add(
                    Whole(
                        63,
                        (bits >> 24) == 0xC0 ? 256
                            : (bits >> 24) == 0xC1 ? 0
                            : (int)(bits & 0xFFFF)
                    )
                );
            }

            if (!string.IsNullOrEmpty(Of(65)) && !string.IsNullOrEmpty(Of(66)))
            {
                made.Add(new Group(431, Of(66) + "$" + Of(65)));
            }

            made.Add(new Group(45, Of(46) ?? "1.5"));
            made.Add(Whole(441, WholeValue(Of(442) ?? "0")));
            groups.RemoveRange(begin, end - begin + 1);

            if (begin > 0 && groups[begin - 1].Code == 1001 && (begin == groups.Count || groups[begin].Code == 1001))
            {
                groups.RemoveAt(begin - 1);
            }

            // Before the object embedded for the columns (101), which ColumnsUp has put at the end of the MTEXT's own.
            int embedded = groups.FindIndex(g => g.Code == 101);
            groups.InsertRange(embedded >= 0 && embedded < stop ? embedded : stop, made);
        }

        /// <summary>Takes the group 280 R2010 and later write first in an attribute, before its tag (2), out.</summary>
        private void AttributeVersion(Record record)
        {
            List<Group> groups = record.Groups;
            string subclass = record.Type == "ATTRIB" ? "AcDbAttribute" : "AcDbAttributeDefinition";

            if (
                Subclass(groups, subclass, out int start, out _)
                && start + 2 < groups.Count
                && groups[start + 1].Code == 280
                && (groups[start + 2].Code == 2 || groups[start + 2].Code == 3)
            )
            {
                groups.RemoveAt(start + 1);
            }
        }

        /// <summary>
        /// Gives a dimension the group 280 R2010 and later write first in its part <c>AcDbDimension</c>, its version (nought),
        /// where it has none, and takes it out for an earlier version, as AutoCAD 2021 writes each.
        /// </summary>
        private void DimensionVersion(Record record)
        {
            List<Group> groups = record.Groups;

            if (!Subclass(groups, "AcDbDimension", out int start, out int end))
            {
                return;
            }

            bool has = start + 1 < end && groups[start + 1].Code == 280;

            if (_target >= 1024 && !has)
            {
                groups.Insert(start + 1, Whole(280, 0));
            }
            else if (_target < 1024 && has)
            {
                groups.RemoveAt(start + 1);
            }
        }

        /// <summary>Gives an arc dimension the kind AutoCAD 2021 writes in its group 70: 5 in every version, its flags kept.</summary>
        private void ArcKind(Record record)
        {
            List<Group> groups = record.Groups;

            if (!Subclass(groups, "AcDbDimension", out int start, out int end))
            {
                return;
            }

            int at = groups.FindIndex(start, end - start, g => g.Code == 70);

            if (at >= 0 && Number(groups[at].Value, out int kind))
            {
                groups[at] = Whole(70, (kind & ~15) | 5);
            }
        }

        #endregion

        #region What a version holds that the record has not

        /// <summary>
        /// Keeps a block record's insert units (70), explodable flag (280) and block scaling (281) when saving to R2000 or
        /// R2004, as AutoCAD 2021 writes them: non-zero units in <c>ACAD</c> <c>DesignCenter Data</c> extended data
        /// (<c>1070=1</c>, <c>1070=units</c>), and non-default explodable/scaling (<c>280 != 1</c> or <c>281 != 0</c>) in
        /// the extension dictionary under <c>AcDbBlockTableRecordData</c> -&gt; <c>Edit</c> (<c>1070=0</c>, <c>1070=281</c>,
        /// <c>1070=280</c>), preserving any existing extension dictionary entries and extended data.
        /// </summary>
        private void KeepBlockRecordSettings(Record record)
        {
            List<Group> groups = record.Groups;

            if (!Subclass(groups, "AcDbBlockTableRecord", out int start, out int end))
            {
                return;
            }

            int units = 0;
            int explodable = 1;
            int scaling = 0;

            for (int i = start + 1; i < end; i++)
            {
                if (groups[i].Code == 70 && Number(groups[i].Value, out int u))
                {
                    units = u;
                }
                else if (groups[i].Code == 280 && Number(groups[i].Value, out int exp))
                {
                    explodable = exp;
                }
                else if (groups[i].Code == 281 && Number(groups[i].Value, out int scl))
                {
                    scaling = scl;
                }
            }

            if (FindDesignCenterUnits(groups, out int appAt, out int dcStart, out int dcEnd, out _))
            {
                if (units != 0)
                {
                    groups.RemoveRange(dcStart, dcEnd - dcStart);
                    groups.InsertRange(
                        dcStart,
                        new[]
                        {
                            new Group(1000, "DesignCenter Data"),
                            new Group(1002, "{"),
                            Whole(1070, 1),
                            Whole(1070, units),
                            new Group(1002, "}"),
                        }
                    );
                }
                else
                {
                    RemoveDesignCenterUnits(groups, appAt, dcStart, dcEnd);
                }
            }
            else if (units != 0)
            {
                AppendAcadXData(
                    groups,
                    new List<Group>
                    {
                        new Group(1000, "DesignCenter Data"),
                        new Group(1002, "{"),
                        Whole(1070, 1),
                        Whole(1070, units),
                        new Group(1002, "}"),
                    }
                );
            }

            string ownerHandle = HandleOf(record);

            if (ownerHandle == null || Find("OBJECTS") == null)
            {
                return;
            }

            int xdAt = groups.FindIndex(g => g.Code == 102 && g.Value == "{ACAD_XDICTIONARY");

            if (xdAt >= 0)
            {
                if (xdAt + 1 >= groups.Count || groups[xdAt + 1].Code != 360)
                {
                    return;
                }

                Record extDict = ObjectAt(groups[xdAt + 1].Value);

                if (extDict == null || extDict.Type != "DICTIONARY")
                {
                    return;
                }

                int existingBtrAt = extDict.Groups.FindIndex(g =>
                    g.Code == 3
                    && string.Equals(g.Value, "AcDbBlockTableRecordData", StringComparison.OrdinalIgnoreCase)
                );

                if (existingBtrAt >= 0)
                {
                    if (
                        existingBtrAt + 1 < extDict.Groups.Count
                        && (
                            extDict.Groups[existingBtrAt + 1].Code == 350
                            || extDict.Groups[existingBtrAt + 1].Code == 360
                        )
                    )
                    {
                        Record existingSub = ObjectAt(extDict.Groups[existingBtrAt + 1].Value);

                        if (existingSub != null && existingSub.Type == "DICTIONARY")
                        {
                            UpdateBlockRecordEditXrecord(existingSub, scaling, explodable);
                        }
                    }

                    return;
                }

                if (explodable == 1 && scaling == 0)
                {
                    return;
                }

                string[] handles = NewHandles(2);

                if (handles == null)
                {
                    return;
                }

                string extDictHandle = groups[xdAt + 1].Value.Trim();
                string subDictHandle = handles[0];
                string xrecHandle = handles[1];
                bool hardOwner = extDict.Groups.Exists(g => g.Code == 280 && Number(g.Value, out int h) && h != 0);
                int xdataAt = extDict.Groups.FindIndex(g => g.Code == 1001);
                int insertAt = xdataAt < 0 ? extDict.Groups.Count : xdataAt;
                extDict.Groups.InsertRange(
                    insertAt,
                    new[] { new Group(3, "AcDbBlockTableRecordData"), new Group(hardOwner ? 360 : 350, subDictHandle) }
                );
                AddBlockRecordSubDictAndXrecord(extDictHandle, subDictHandle, xrecHandle, scaling, explodable);
                return;
            }

            if (explodable == 1 && scaling == 0)
            {
                return;
            }

            string[] newHandles = NewHandles(3);

            if (newHandles == null)
            {
                return;
            }

            var madeExtDict = new Record();
            madeExtDict.Groups.AddRange(
                new[]
                {
                    new Group(0, "DICTIONARY"),
                    new Group(5, newHandles[0]),
                    new Group(330, ownerHandle),
                    new Group(100, "AcDbDictionary"),
                    Whole(280, 1),
                    Whole(281, 1),
                    new Group(3, "AcDbBlockTableRecordData"),
                    new Group(360, newHandles[1]),
                }
            );
            _added.Add(madeExtDict);
            AttachExtensionDictionary(record, newHandles[0]);
            AddBlockRecordSubDictAndXrecord(newHandles[0], newHandles[1], newHandles[2], scaling, explodable);
        }

        private void AddBlockRecordSubDictAndXrecord(
            string extDictHandle,
            string subDictHandle,
            string xrecHandle,
            int scaling,
            int explodable
        )
        {
            var subDict = new Record();
            subDict.Groups.AddRange(
                new[]
                {
                    new Group(0, "DICTIONARY"),
                    new Group(5, subDictHandle),
                    new Group(102, "{ACAD_REACTORS"),
                    new Group(330, extDictHandle),
                    new Group(102, "}"),
                    new Group(330, extDictHandle),
                    new Group(100, "AcDbDictionary"),
                    Whole(280, 1),
                    Whole(281, 1),
                    new Group(3, "Edit"),
                    new Group(360, xrecHandle),
                }
            );

            var xrec = MakeBlockRecordEditXrecord(subDictHandle, xrecHandle, scaling, explodable);
            _added.Add(subDict);
            _added.Add(xrec);
        }

        private Record MakeBlockRecordEditXrecord(string subDictHandle, string xrecHandle, int scaling, int explodable)
        {
            var xrec = new Record();
            xrec.Groups.AddRange(
                new[]
                {
                    new Group(0, "XRECORD"),
                    new Group(5, xrecHandle),
                    new Group(102, "{ACAD_REACTORS"),
                    new Group(330, subDictHandle),
                    new Group(102, "}"),
                    new Group(330, subDictHandle),
                    new Group(100, "AcDbXrecord"),
                    Whole(280, 1),
                    Whole(1070, 0),
                    Whole(1070, scaling),
                    Whole(1070, explodable),
                }
            );
            return xrec;
        }

        /// <summary>Rewrites an existing <c>AcDbBlockTableRecordData</c> -&gt; <c>Edit</c> xrecord from the record's 280/281 values, creating <c>Edit</c> when missing and non-default.</summary>
        private void UpdateBlockRecordEditXrecord(Record subDict, int scaling, int explodable)
        {
            int editAt = subDict.Groups.FindIndex(g =>
                g.Code == 3 && string.Equals(g.Value, "Edit", StringComparison.OrdinalIgnoreCase)
            );

            if (
                editAt >= 0
                && editAt + 1 < subDict.Groups.Count
                && (subDict.Groups[editAt + 1].Code == 350 || subDict.Groups[editAt + 1].Code == 360)
            )
            {
                Record xrec = ObjectAt(subDict.Groups[editAt + 1].Value);

                if (
                    xrec != null
                    && xrec.Type == "XRECORD"
                    && Subclass(xrec.Groups, "AcDbXrecord", out int xStart, out int xEnd)
                )
                {
                    xrec.Groups.RemoveRange(xStart + 1, xEnd - (xStart + 1));
                    xrec.Groups.InsertRange(
                        xStart + 1,
                        new[] { Whole(280, 1), Whole(1070, 0), Whole(1070, scaling), Whole(1070, explodable) }
                    );
                }

                return;
            }

            if (explodable == 1 && scaling == 0)
            {
                return;
            }

            string subHandle = HandleOf(subDict);
            string[] handles = subHandle == null ? null : NewHandles(1);

            if (handles == null)
            {
                return;
            }

            bool hardOwner = subDict.Groups.Exists(g => g.Code == 280 && Number(g.Value, out int h) && h != 0);
            int xdataAt = subDict.Groups.FindIndex(g => g.Code == 1001);
            int insertAt = xdataAt < 0 ? subDict.Groups.Count : xdataAt;
            subDict.Groups.InsertRange(
                insertAt,
                new[] { new Group(3, "Edit"), new Group(hardOwner ? 360 : 350, handles[0]) }
            );
            _added.Add(MakeBlockRecordEditXrecord(subHandle, handles[0], scaling, explodable));
        }

        private static void RemoveDesignCenterUnits(List<Group> groups, int appAt, int dcStart, int dcEnd)
        {
            groups.RemoveRange(dcStart, dcEnd - dcStart);

            if (appAt + 1 == groups.Count || groups[appAt + 1].Code == 1001)
            {
                groups.RemoveAt(appAt);
            }
        }

        /// <summary>
        /// Gives a block record its unit (70), explodable flag (280) and scaling (281), which AutoCAD writes from R2007,
        /// restoring values preserved in R2000/R2004 <c>DesignCenter Data</c> extended data and
        /// <c>AcDbBlockTableRecordData</c> -&gt; <c>Edit</c> extension-dictionary xrecords when present.
        /// </summary>
        private void SpaceSettings(Record record)
        {
            List<Group> groups = record.Groups;

            if (
                !Subclass(groups, "AcDbBlockTableRecord", out int start, out int end)
                || groups.FindIndex(start, end - start, g => g.Code == 280) >= 0
            )
            {
                return;
            }

            int units = 0;

            if (FindDesignCenterUnits(groups, out int appAt, out int dcStart, out int dcEnd, out int foundUnits))
            {
                units = foundUnits;
                RemoveDesignCenterUnits(groups, appAt, dcStart, dcEnd);
            }

            int explodable = 1;
            int scaling = 0;
            ReadAndDropBlockRecordData(groups, ref explodable, ref scaling);

            groups.InsertRange(end, new[] { Whole(70, units), Whole(280, explodable), Whole(281, scaling) });
        }

        /// <summary>
        /// Finds <c>DesignCenter Data { 1070=1, 1070=units }</c> inside a block record's <c>ACAD</c> extended data.
        /// </summary>
        private static bool FindDesignCenterUnits(
            List<Group> groups,
            out int appAt,
            out int dcStart,
            out int dcEnd,
            out int units
        )
        {
            appAt = -1;
            dcStart = -1;
            dcEnd = -1;
            units = 0;

            int app = groups.FindIndex(g =>
                g.Code == 1001 && string.Equals(g.Value.Trim(), "ACAD", StringComparison.OrdinalIgnoreCase)
            );

            if (app < 0)
            {
                return false;
            }

            int stop = groups.FindIndex(app + 1, g => g.Code == 1001);

            if (stop < 0)
            {
                stop = groups.Count;
            }

            if (
                !DxfBlockTableRecord.FindDesignCenterData(
                    groups,
                    app + 1,
                    stop,
                    g => g.Code,
                    g => g.Value,
                    out int from,
                    out int to,
                    out int? found
                )
            )
            {
                return false;
            }

            appAt = app;
            dcStart = from;
            dcEnd = to;
            units = found ?? 0;
            return true;
        }

        /// <summary>
        /// Reads <c>AcDbBlockTableRecordData</c> -&gt; <c>Edit</c> (<c>1070=0</c>, <c>1070=scaling</c>, <c>1070=explodable</c>)
        /// from a block record's extension dictionary and drops those pre-R2007 round-trip objects so <see cref="Clean"/>
        /// removes their dictionary entries (and any extension dictionary left empty).
        /// </summary>
        private void ReadAndDropBlockRecordData(List<Group> groups, ref int explodable, ref int scaling)
        {
            int xdAt = groups.FindIndex(g => g.Code == 102 && g.Value == "{ACAD_XDICTIONARY");

            if (xdAt < 0 || xdAt + 1 >= groups.Count || groups[xdAt + 1].Code != 360)
            {
                return;
            }

            Record extDict = ObjectAt(groups[xdAt + 1].Value);

            if (extDict == null || extDict.Type != "DICTIONARY")
            {
                return;
            }

            int btrAt = extDict.Groups.FindIndex(g =>
                g.Code == 3 && string.Equals(g.Value, "AcDbBlockTableRecordData", StringComparison.OrdinalIgnoreCase)
            );

            if (
                btrAt < 0
                || btrAt + 1 >= extDict.Groups.Count
                || (extDict.Groups[btrAt + 1].Code != 350 && extDict.Groups[btrAt + 1].Code != 360)
            )
            {
                return;
            }

            Record subDict = ObjectAt(extDict.Groups[btrAt + 1].Value);

            if (subDict == null || subDict.Type != "DICTIONARY")
            {
                return;
            }

            int editAt = subDict.Groups.FindIndex(g =>
                g.Code == 3 && string.Equals(g.Value, "Edit", StringComparison.OrdinalIgnoreCase)
            );

            if (
                editAt < 0
                || editAt + 1 >= subDict.Groups.Count
                || (subDict.Groups[editAt + 1].Code != 350 && subDict.Groups[editAt + 1].Code != 360)
            )
            {
                return;
            }

            Record xrec = ObjectAt(subDict.Groups[editAt + 1].Value);

            if (xrec == null || xrec.Type != "XRECORD")
            {
                return;
            }

            if (Subclass(xrec.Groups, "AcDbXrecord", out int xStart, out int xEnd))
            {
                int seen = 0;

                for (int i = xStart + 1; i < xEnd; i++)
                {
                    if (xrec.Groups[i].Code == 1070 && Number(xrec.Groups[i].Value, out int val))
                    {
                        seen++;

                        if (seen == 2)
                        {
                            scaling = val;
                        }
                        else if (seen == 3)
                        {
                            explodable = val;
                        }
                    }
                }
            }

            Drop(xrec, _quiet);

            if (
                !subDict.Groups.Exists(g =>
                    g.Code == 3 && !string.Equals(g.Value, "Edit", StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                Drop(subDict, _quiet);
            }
        }

        /// <summary>Gives a layout's page set-up its shade plot as displayed (76), at normal quality (77) and 300 dots an inch (78), as AutoCAD writes it from R2004.</summary>
        private void ShadePlot(Record record)
        {
            List<Group> groups = record.Groups;

            if (!Subclass(groups, "AcDbPlotSettings", out int start, out int end))
            {
                return;
            }

            if (groups.FindIndex(start, end - start, g => g.Code == 76) >= 0)
            {
                return;
            }

            int after = end;

            for (int i = start; i < end; i++)
            {
                if (groups[i].Code == 147)
                {
                    after = i + 1;
                }
            }

            groups.InsertRange(after, new[] { Whole(76, 0), Whole(77, 2), Whole(78, 300) });
        }

        #endregion
    }
}
