using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    public abstract partial class DxfDBObject
    {
        private const string FlipArrowApplication = "ACAD_DSTYLE_DIMFLIPARROW_WHICH_SYMBOL";

        /// <summary>
        /// The context a copy of an annotative entity in a decomposition stands for: its class and the groups after the scale,
        /// as AutoCAD 2021 writes them opening a drawing of R2000 to R2007. False, with why, where the copy is of a kind no
        /// context is made of. An INSERT holds its context itself and is not asked here. Where <paramref name="ofDwg"/> is set,
        /// the copy was read from a DWG, and the context of a dimension records its style's overrides, as AutoCAD records them
        /// from a DWG and not from a DXF.
        /// </summary>
        internal bool TryCopyContext(
            bool ofDwg,
            out string type,
            out List<KeyValuePair<int, string>> groups,
            out string why
        )
        {
            groups = new List<KeyValuePair<int, string>>();
            why = null;
            type = null;

            switch (_item.Type)
            {
                case "TEXT":
                    type = DxfDBText.TextContextType;
                    TextContext(groups, false);
                    return true;

                case "ATTDEF":
                    type = DxfDBText.AttributeContextType;
                    TextContext(groups, true);
                    return true;

                case "ATTRIB":
                    // The context of an attribute in several lines holds that of its MTEXT too, which is not made here.
                    if (_item.File.GroupsOf(_item).Any(group => group.TypeCode == 101))
                    {
                        why = "an attribute in several lines";
                        return false;
                    }

                    type = DxfDBText.AttributeContextType;
                    TextContext(groups, true);
                    return true;

                case "MTEXT":
                    if (Rec(75, 0.0) != 0.0 || GetXDataForApplication("ACAD_MTEXT_COLUMN_INFO_BEGIN") != null)
                    {
                        why = "an MTEXT in columns";
                        return false;
                    }

                    type = DxfMText.ContextType;
                    MTextContextGroups(groups);
                    return true;

                case "HATCH":
                    type = HatchContextType;
                    HatchContextGroups(groups, 1.0);
                    ClearHatchDirection(groups);
                    return true;

                case "MULTILEADER":
                    type = MLeaderContextType;
                    MLeaderContextGroups(groups);
                    CompleteMLeaderContext(groups);
                    return true;

                case "TOLERANCE":
                    type = "ACDB_FCFOBJECTCONTEXTDATA_CLASS";
                    AddPoint(groups, 10, Rec(10, 0.0), Rec(20, 0.0), Rec(30, 0.0));
                    AddPoint(groups, 11, Rec(11, 1.0), Rec(21, 0.0), Rec(31, 0.0));
                    return true;

                case "LEADER":
                    type = "ACDB_LEADEROBJECTCONTEXTDATA_CLASS";
                    LeaderContext(groups);
                    return true;

                case "DIMENSION":
                case "ARC_DIMENSION":
                case "LARGE_RADIAL_DIMENSION":
                    type = DimensionContext(groups, ofDwg);

                    if (type == null)
                    {
                        why = "a dimension of a class no context is made of";
                        return false;
                    }

                    return true;

                default:
                    why = "a " + _item.Type;
                    return false;
            }
        }

        private static void AddPoint(List<KeyValuePair<int, string>> groups, int code, double x, double y, double z)
        {
            groups.Add(Pair(code, x));
            groups.Add(Pair(code + 10, y));
            groups.Add(Pair(code + 20, z));
        }

        // AutoCAD writes (0, 0, 0) for the direction of a pattern it puts together from a decomposition.
        private static void ClearHatchDirection(List<KeyValuePair<int, string>> groups)
        {
            bool inside = false;

            for (int i = 0; i < groups.Count; i++)
            {
                int code = groups[i].Key;

                if (code == 100)
                {
                    inside = true;
                }
                else if (inside && (code == 10 || code == 20 || code == 30))
                {
                    groups[i] = Pair(code, 0.0);
                }
            }
        }

        // The context data of a MULTILEADER's record of R2000 to R2007 has not the groups R2010 added: the direction of each
        // leader's content (271) before the brace that closes it, and the attachments above and below (272, 273) at the end.
        private static void CompleteMLeaderContext(List<KeyValuePair<int, string>> groups)
        {
            bool has271 = false;
            bool has272 = false;

            foreach (KeyValuePair<int, string> group in groups)
            {
                has271 |= group.Key == 271;
                has272 |= group.Key == 272;
            }

            if (!has271)
            {
                for (int i = groups.Count - 1; i >= 0; i--)
                {
                    if (groups[i].Key == 303 && groups[i].Value.Trim() == "}")
                    {
                        groups.Insert(i, Pair(271, 0));
                    }
                }
            }

            if (!has272)
            {
                groups.Add(Pair(272, 9));
                groups.Add(Pair(273, 9));
            }
        }

        // The vertices, the horizontal direction (211), the side of the hook line (74) and the offsets (212, 213) of a LEADER. A
        // DXF of R2000 lists the end of the hook line among the vertices where there is one (75), and the context does not; a
        // DWG lists none, so the vertex is told by its segment, which runs along the horizontal direction.
        private void LeaderContext(List<KeyValuePair<int, string>> groups)
        {
            var vertices = new List<double[]>();

            foreach (DxfTypedValue group in _item.File.GroupsOf(_item))
            {
                if (group.TypeCode == 1001)
                {
                    break;
                }

                if (group.TypeCode == 10)
                {
                    vertices.Add(new[] { NumberOf(group), 0.0, 0.0 });
                }
                else if (group.TypeCode == 20 && vertices.Count > 0)
                {
                    vertices[vertices.Count - 1][1] = NumberOf(group);
                }
                else if (group.TypeCode == 30 && vertices.Count > 0)
                {
                    vertices[vertices.Count - 1][2] = NumberOf(group);
                }
            }

            if (
                Rec(75, 0.0) == 1.0
                && DxfLeader.EndsInHook(
                    vertices.ConvertAll(v => new GeoPoint3(v[0], v[1], v[2])),
                    new GeoVector3(Rec(211, 1.0), Rec(221, 0.0), Rec(231, 0.0))
                )
            )
            {
                vertices.RemoveAt(vertices.Count - 2);
            }

            groups.Add(Pair(70, vertices.Count));

            foreach (double[] vertex in vertices)
            {
                AddPoint(groups, 10, vertex[0], vertex[1], vertex[2]);
            }

            AddPoint(groups, 11, Rec(211, 1.0), Rec(221, 0.0), Rec(231, 0.0));
            // The way the hook runs (74), which AutoCAD 2021 leaves out of a DXF for a leader of straight segments: its
            // contexts hold 1 for a leader with no annotation and for one whose last segment runs against its direction, else 0.
            int hook = 1;

            if (_item.File.ValueOf(_item, 340) != null && vertices.Count >= 2)
            {
                double[] last = vertices[vertices.Count - 1];
                double[] before = vertices[vertices.Count - 2];
                double along =
                    (last[0] - before[0]) * Rec(211, 1.0)
                    + (last[1] - before[1]) * Rec(221, 0.0)
                    + (last[2] - before[2]) * Rec(231, 0.0);
                hook = along < 0.0 ? 1 : 0;
            }

            groups.Add(Pair(290, (int)Rec(74, hook)));
            AddPoint(groups, 12, Rec(212, 0.0), Rec(222, 0.0), Rec(232, 0.0));
            AddPoint(groups, 13, Rec(213, 0.0), Rec(223, 0.0), Rec(233, 0.0));
        }

        private static double NumberOf(DxfTypedValue group) =>
            Numbers.TryRead(group.Value, out double number) ? number : 0.0;

        // The class of the context of a dimension, its groups filled in; null for a dimension of no class known.
        private string DimensionContext(List<KeyValuePair<int, string>> groups, bool ofDwg)
        {
            string block = null;
            string subclass = null;

            foreach (DxfTypedValue group in _item.File.GroupsOf(_item))
            {
                if (group.TypeCode == 1001)
                {
                    break;
                }

                if (group.TypeCode == 2 && block == null)
                {
                    block = group.Value;
                }
                else if (group.TypeCode == 100)
                {
                    string marker = group.Value.Trim();

                    // AcDbRotatedDimension follows the AcDbAlignedDimension it is a kind of.
                    if (marker != "AcDbEntity" && marker != "AcDbDimension" && marker != "AcDbRotatedDimension")
                    {
                        subclass = subclass ?? marker;
                    }
                }
            }

            string kind = _item.Type == "DIMENSION" ? subclass : _item.Type;
            string type;

            switch (kind)
            {
                case "AcDbAlignedDimension":
                    type = "ACDB_ALDIMOBJECTCONTEXTDATA_CLASS";
                    break;
                case "AcDbRadialDimension":
                    type = "ACDB_RADIMOBJECTCONTEXTDATA_CLASS";
                    break;
                case "AcDbDiametricDimension":
                    type = "ACDB_DMDIMOBJECTCONTEXTDATA_CLASS";
                    break;
                case "AcDb2LineAngularDimension":
                case "AcDb3PointAngularDimension":
                case "ARC_DIMENSION":
                    type = "ACDB_ANGDIMOBJECTCONTEXTDATA_CLASS";
                    break;
                case "AcDbOrdinateDimension":
                    type = "ACDB_ORDDIMOBJECTCONTEXTDATA_CLASS";
                    break;
                case "LARGE_RADIAL_DIMENSION":
                    type = "ACDB_RADIMLRGOBJECTCONTEXTDATA_CLASS";
                    break;
                default:
                    return null;
            }

            Dictionary<int, int> overrides = ofDwg ? StyleOverrides() : new Dictionary<int, int>();
            bool recorded =
                overrides.TryGetValue(279, out int textMove)
                & overrides.TryGetValue(289, out int fit)
                & overrides.TryGetValue(174, out int textInside)
                & overrides.TryGetValue(175, out int suppressOutside)
                & overrides.TryGetValue(172, out int lineInside);
            int flip = 0;
            IReadOnlyList<DxfTypedValue> flipped = GetXDataForApplication(FlipArrowApplication);

            for (int i = 0; flipped != null && i + 1 < flipped.Count; i++)
            {
                if (flipped[i].TypeCode == 1070 && flipped[i].Value.Trim() == "386")
                {
                    flip = (int)NumberOf(flipped[i + 1]);
                }
            }

            groups.Add(new KeyValuePair<int, string>(100, "AcDbDimensionObjectContextData"));
            groups.Add(new KeyValuePair<int, string>(2, block ?? string.Empty));
            groups.Add(Pair(293, 0));
            groups.Add(Pair(10, Rec(11, 0.0)));
            groups.Add(Pair(20, Rec(21, 0.0)));
            groups.Add(Pair(294, ((int)Rec(70, 0.0) & 128) == 0 ? 1 : 0));
            groups.Add(Pair(140, Rec(53, 0.0) * (Math.PI / 180.0)));
            groups.Add(Pair(298, recorded ? lineInside : 0));
            groups.Add(Pair(291, recorded ? suppressOutside : 0));
            groups.Add(Pair(70, recorded ? fit : 0));
            groups.Add(Pair(292, recorded ? textInside : 0));
            groups.Add(Pair(71, recorded ? textMove : 0));
            groups.Add(Pair(280, recorded ? 31 : 0));
            groups.Add(Pair(295, 0));
            groups.Add(Pair(296, flip & 1));
            groups.Add(Pair(297, (flip >> 1) & 1));

            switch (kind)
            {
                case "AcDbAlignedDimension":
                    Marker(groups, "AcDbAlignedDimensionObjectContextData");
                    CopyPoint(groups, 11, 10);
                    break;
                case "AcDbRadialDimension":
                    Marker(groups, "AcDbRadialDimensionObjectContextData");
                    CopyPoint(groups, 11, 15);
                    break;
                case "AcDbDiametricDimension":
                    Marker(groups, "AcDbDiametricDimensionObjectContextData");
                    CopyPoint(groups, 11, 15);
                    CopyPoint(groups, 12, 10);
                    break;
                case "AcDbOrdinateDimension":
                    Marker(groups, "AcDbOrdinateDimensionObjectContextData");
                    CopyPoint(groups, 11, 10);
                    CopyPoint(groups, 12, 14);
                    break;
                case "LARGE_RADIAL_DIMENSION":
                    Marker(groups, "AcDbRadialDimensionObjectContextData");
                    CopyPoint(groups, 11, 15);
                    Marker(groups, "AcDbRadialDimensionLargeObjectContextData");
                    CopyPoint(groups, 12, 13);
                    CopyPoint(groups, 13, 14);
                    break;
                default:
                    Marker(groups, "AcDbAngularDimensionObjectContextData");
                    CopyPoint(groups, 11, kind == "AcDb2LineAngularDimension" ? 16 : 10);
                    break;
            }

            // The overrides AutoCAD keeps with the context: the fit where it is its ATFIT 3, else the text movement where set.
            if (recorded && (fit == 3 || textMove != 0))
            {
                groups.Add(new KeyValuePair<int, string>(1001, "ACAD"));
                groups.Add(new KeyValuePair<int, string>(1000, "DSTYLE"));
                groups.Add(new KeyValuePair<int, string>(1002, "{"));
                groups.Add(Pair(1070, fit == 3 ? 289 : 279));
                groups.Add(Pair(1070, fit == 3 ? fit : textMove));
                groups.Add(new KeyValuePair<int, string>(1002, "}"));
            }

            return type;
        }

        private static void Marker(List<KeyValuePair<int, string>> groups, string marker) =>
            groups.Add(new KeyValuePair<int, string>(100, marker));

        private void CopyPoint(List<KeyValuePair<int, string>> groups, int to, int from) =>
            AddPoint(groups, to, Rec(from, 0.0), Rec(from + 10, 0.0), Rec(from + 20, 0.0));

        // The whole numbers of the DSTYLE overrides of the record, by the code of the variable.
        private Dictionary<int, int> StyleOverrides()
        {
            var overrides = new Dictionary<int, int>();
            IReadOnlyList<DxfTypedValue> data = GetXDataForApplication("ACAD");
            bool inside = false;

            for (int i = 0; data != null && i + 1 < data.Count; i++)
            {
                if (data[i].TypeCode == 1000 && data[i].Value.Trim() == "DSTYLE")
                {
                    inside = true;
                    i++;
                }
                else if (inside && data[i].TypeCode == 1002)
                {
                    break;
                }
                else if (inside && data[i].TypeCode == 1070)
                {
                    if (
                        data[i + 1].TypeCode == 1070
                        && int.TryParse(data[i].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int code)
                    )
                    {
                        overrides[code] = (int)NumberOf(data[i + 1]);
                    }

                    i++;
                }
            }

            return overrides;
        }

        /// <summary>
        /// Writes contexts into an entity's ACDB_ANNOTATIONSCALES after those it holds, each with its scale, its class and the
        /// groups after the scale; the first written into a dictionary holding none is the default.
        /// </summary>
        internal static void WriteCopyContexts(
            DxfItem owner,
            IEnumerable<Tuple<DxfAnnotationScale, string, List<KeyValuePair<int, string>>>> contexts
        )
        {
            DxfDBDictionary scales = EnsureContextDictionary(owner);

            foreach (Tuple<DxfAnnotationScale, string, List<KeyValuePair<int, string>>> context in contexts)
            {
                RegisterContextClass(owner.File, context.Item2);
                bool isDefault = scales.Count == 0;
                List<KeyValuePair<int, string>> groups = context.Item3;

                if (!isDefault)
                {
                    groups = NoDefaultOfItsMText(groups);
                }

                WriteContext(scales, context.Item2, context.Item1, isDefault, groups);
            }
        }

        // The context of an attribute in several lines holds that of its MTEXT, which says the default (290) as the whole does;
        // a copy's is the default of its own.
        private static List<KeyValuePair<int, string>> NoDefaultOfItsMText(List<KeyValuePair<int, string>> groups)
        {
            var written = new List<KeyValuePair<int, string>>(groups);
            bool inside = false;

            for (int i = 0; i < written.Count; i++)
            {
                inside |= written[i].Key == 101;

                if (inside && written[i].Key == 290)
                {
                    written[i] = Pair(290, 0);
                }
            }

            return written;
        }

        /// <summary>
        /// The class and the groups after the scale of the first context a record holds, as an INSERT and an ATTRIB of a
        /// decomposition each hold theirs; false where it holds none.
        /// </summary>
        internal static bool TryOwnContext(DxfItem item, out string type, out List<KeyValuePair<int, string>> groups)
        {
            groups = new List<KeyValuePair<int, string>>();
            type = null;
            List<KeyValuePair<string, DxfItem>> entries = ContextEntries(item);

            if (entries.Count == 0)
            {
                return false;
            }

            DxfItem context = entries[0].Value;
            type = context.Type;
            bool scaled = false;

            foreach (DxfTypedValue group in context.File.ObjectGroupsOf(context))
            {
                if (scaled)
                {
                    groups.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
                }
                else
                {
                    scaled = group.TypeCode == 340;
                }
            }

            return scaled;
        }

        /// <summary>
        /// Marks an entity put together from a decomposition annotative as AutoCAD 2021 does: its AcadAnnotative says so,
        /// but a MULTILEADER says it in its own 293; a dimension, a LEADER and a TOLERANCE have the DSTYLE override of
        /// DIMSCALE (40) of zero that stands for the scale's own.
        /// </summary>
        internal void MarkRecomposed()
        {
            if (_item.Type == "MULTILEADER")
            {
                IReadOnlyList<DxfTypedValue> record = _item.File.GroupsOf(_item);

                for (int i = record.Count - 1; i >= 0; i--)
                {
                    if (record[i].TypeCode == 293)
                    {
                        _item.File.SetValueAt(_item, i, "1");
                        break;
                    }
                }

                return;
            }

            // An INSERT is annotative by its block, and AutoCAD writes it none of its own.
            if (_item.Type == "INSERT")
            {
                return;
            }

            WriteXData(AnnotativeOn(), false);

            if (
                _item.Type == "DIMENSION"
                || _item.Type == "ARC_DIMENSION"
                || _item.Type == "LARGE_RADIAL_DIMENSION"
                || _item.Type == "LEADER"
                || _item.Type == "TOLERANCE"
            )
            {
                IReadOnlyList<DxfTypedValue> data = GetXDataForApplication("ACAD");

                if (data == null)
                {
                    return;
                }

                var changed = new List<DxfTypedValue>(data);

                for (int i = 0; i + 1 < changed.Count; i++)
                {
                    if (
                        changed[i].TypeCode == 1070
                        && changed[i].Value.Trim() == "40"
                        && changed[i + 1].TypeCode == 1040
                    )
                    {
                        changed[i + 1] = new DxfTypedValue(1040, "0.0");
                        WriteXData(changed, false);
                        break;
                    }
                }
            }
        }

        /// <summary>Writes the version of the first context a record holds as AutoCAD 2021's (70 of 4).</summary>
        internal static void UpgradeContext(DxfItem item)
        {
            List<KeyValuePair<string, DxfItem>> entries = ContextEntries(item);

            if (entries.Count == 0)
            {
                return;
            }

            DxfItem context = entries[0].Value;
            IReadOnlyList<DxfTypedValue> groups = context.File.GroupsOf(context);
            bool data = false;

            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i].TypeCode == 100)
                {
                    data = groups[i].Value.Trim() == ContextDataMarker;
                }
                else if (data && groups[i].TypeCode == 70)
                {
                    context.File.SetValueAt(context, i, "     4");
                    return;
                }
            }
        }

        /// <summary>Gets whether an entity holds a context.</summary>
        internal static bool HoldsContexts(DxfItem item) => ContextEntries(item).Count > 0;
    }
}
