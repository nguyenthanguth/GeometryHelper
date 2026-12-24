using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    // The lengths the action of an associative surface keeps, scaled with the surface.
    internal sealed partial class DxfFile
    {
        /// <summary>
        /// Scales the lengths kept by the action that makes an associative surface: the height of an extrusion, the distance
        /// of an offset, the radius of a fillet (<c>ExtrusionHeight</c>, <c>OffsetDistance</c>, <c>FilletRadius</c>), which
        /// AutoCAD 2021 scales with the surface. Left as they were, the surface went back to its old height at the next change
        /// of the curve it was made from: 20 where AutoCAD's own had 50. The angles and factors of the action stay, and so do
        /// the copies it keeps of the curves, which AutoCAD takes anew from the curves themselves.
        /// </summary>
        internal void ScaleSurfaceAction(DxfItem surface, double scale)
        {
            if (RawObjects != null && Database != null && TryHex(surface.Handle, out ulong handle))
            {
                Database.ScaleUnreadActionOf(handle, scale);
            }

            foreach (string reactor in ReactorsOf(surface))
            {
                DxfItem dependency = ObjectItem(reactor);

                if (
                    dependency == null
                    || dependency.Type != "ACDBASSOCDEPENDENCY"
                    || !SameHandle(DependedOn(dependency), surface.Handle)
                    || !IsWritten(dependency)
                )
                {
                    continue;
                }

                DxfItem action = ObjectItem(OwnerOf(dependency) ?? string.Empty);

                if (action == null || action.Type != "ACDBASSOCACTION")
                {
                    continue;
                }

                // The values stand in the action from R2013 on and in its body before.
                ScaleLengths(action, scale);

                foreach (DxfTypedValue owned in TailOf(action, 0).Where(g => g.TypeCode == 360))
                {
                    DxfItem body = ObjectItem(owned.Value.Trim());

                    if (body != null && body.Type.EndsWith("ACTIONBODY", StringComparison.Ordinal))
                    {
                        ScaleLengths(body, scale);
                    }
                }
            }
        }

        private static bool SameHandle(string a, string b) =>
            TryHex(a, out ulong x) && TryHex(b, out ulong y) && x == y;

        // Whether the action of a dependency makes what it depends on: the second flag of its subclass. The first is of what
        // the action reads, as the surface an offset is made from.
        private bool IsWritten(DxfItem dependency) =>
            TailOf(dependency, 0)
                .SkipWhile(g => g.TypeCode != 100 || g.Value.Trim() != "AcDbAssocDependency")
                .Where(g => g.TypeCode == 290)
                .Skip(1)
                .Take(1)
                .Any(g => g.Value.Trim() == "1");

        // A value: its name (1), its unit (90, 1 for a length and 2 for an angle), the count of its numbers (90) and each (40).
        private void ScaleLengths(DxfItem item, double scale)
        {
            List<DxfTypedValue> tail = TailOf(item, 0);
            var groups = new List<KeyValuePair<int, string>>(tail.Count);
            bool scaled = false;

            for (int i = 0; i < tail.Count; i++)
            {
                string value = tail[i].Value;

                if (
                    i >= 3
                    && tail[i].TypeCode == 40
                    && tail[i - 1].TypeCode == 90
                    && tail[i - 2].TypeCode == 90
                    && tail[i - 2].Value.Trim() == "1"
                    && tail[i - 3].TypeCode == 1
                    && Numbers.TryRead(value.Trim(), out double length)
                )
                {
                    value = Numbers.Exact(length * scale);
                    scaled = true;
                }

                groups.Add(new KeyValuePair<int, string>(tail[i].TypeCode, value));
            }

            if (scaled)
            {
                ReplaceTail(item, 0, groups);
            }
        }
    }
}
