using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace GeometryHelper.Dxf
{
    // What a recovery does with a record of data, a dictionary, a draw order table or an object of a dynamic block whose
    // owner is in no record of the drawing: one that a dictionary, an extension dictionary or an evaluation graph still lists
    // belongs to its lister, and one that nothing lists is left out with
    // what it owns, as AutoCAD 2021 leaves out an object whose owner is not in the file. Kept, each is an error Audit counts.
    public sealed partial class DxfDatabase
    {
        private static bool LeftOutWithoutOwner(string type) =>
            type == "XRECORD"
            || type == "DICTIONARY"
            || type == "SORTENTSTABLE"
            || type == "ACAD_EVAL_GRAPH"
            || type.StartsWith("BLOCK", StringComparison.Ordinal) && type != "BLOCK" && type != "BLOCK_RECORD"
            || type.StartsWith("ACDB_BLOCK", StringComparison.Ordinal)
            || type.StartsWith("ACDB_DYNAMICBLOCK", StringComparison.Ordinal);

        private void MendOrphans(List<DxfRepair> repairs, ProgressSteps steps)
        {
            List<DxfRepair> orphans = repairs
                .Where(r =>
                    r.Kind == DxfRepairKind.BadOwner
                    && !r.IsFixed
                    && r.Handle != null
                    && LeftOutWithoutOwner(r.ObjectType)
                )
                .ToList();

            if (orphans.Count == 0)
            {
                return;
            }

            var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var listers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            ReadOwnersAndListers(owners, listers);

            var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Looked up and not searched for: 48 000 orphans took half a minute.
            var orphaned = new HashSet<string>(orphans.Select(o => o.Handle), StringComparer.OrdinalIgnoreCase);
            var places = new Dictionary<DxfRepair, int>(orphans.Count);

            for (int i = 0; i < repairs.Count; i++)
            {
                places[repairs[i]] = i;
            }

            bool IsGone(string handle) => !listers.TryGetValue(handle, out List<string> by) || by.All(gone.Contains);

            foreach (DxfRepair orphan in orphans)
            {
                if (IsGone(orphan.Handle))
                {
                    gone.Add(orphan.Handle);
                }
            }

            // What is left out takes with it what only it listed or owned.
            for (bool more = gone.Count > 0; more; )
            {
                more = false;

                foreach (KeyValuePair<string, string> record in owners)
                {
                    steps?.Check();
                    bool follows =
                        !gone.Contains(record.Key)
                        && (gone.Contains(record.Value) || orphaned.Contains(record.Key))
                        && IsGone(record.Key)
                        && File.ObjectItem(record.Key) != null;

                    more |= follows && gone.Add(record.Key);
                }
            }

            foreach (DxfRepair orphan in orphans)
            {
                steps?.Check();
                DxfItem item = File.ObjectItem(orphan.Handle);

                if (item == null)
                {
                    continue;
                }

                string said = "The " + orphan.ObjectType + " " + orphan.Handle;

                if (gone.Contains(orphan.Handle))
                {
                    repairs[places[orphan]] = new DxfRepair(
                        DxfRepairKind.BadOwner,
                        said + " is of an owner no record has and no dictionary lists it: it was left out.",
                        0,
                        orphan.Handle,
                        true,
                        DxfRepairAction.Erased,
                        true,
                        orphan.ObjectType,
                        null,
                        orphan.TargetHandle
                    );
                    continue;
                }

                string lister = listers[orphan.Handle].First(h => !gone.Contains(h));
                IReadOnlyList<DxfTypedValue> groups = File.GroupsOf(item);
                int depth = 0;

                for (int i = 0; i < groups.Count && groups[i].TypeCode != 100; i++)
                {
                    if (groups[i].TypeCode == 102)
                    {
                        depth += groups[i].Value.Trim().StartsWith("{", StringComparison.Ordinal) ? 1 : -1;
                    }
                    else if (groups[i].TypeCode == 330 && depth <= 0)
                    {
                        File.SetValueAt(item, i, lister);
                        repairs[places[orphan]] = new DxfRepair(
                            DxfRepairKind.BadOwner,
                            said + " is of an owner no record has: it now names " + lister + ", which lists it.",
                            0,
                            orphan.Handle,
                            true,
                            DxfRepairAction.Fixed,
                            true,
                            orphan.ObjectType,
                            null,
                            orphan.TargetHandle
                        );
                        break;
                    }
                }
            }

            foreach (string handle in gone.OrderBy(h => h, StringComparer.Ordinal))
            {
                DxfItem item = File.ObjectItem(handle);

                if (item == null)
                {
                    continue;
                }

                if (!orphaned.Contains(handle))
                {
                    repairs.Add(
                        new DxfRepair(
                            DxfRepairKind.BadOwner,
                            "The " + item.Type + " " + handle + " was left out with its owner " + owners[handle] + ".",
                            0,
                            handle,
                            true,
                            DxfRepairAction.Erased,
                            true,
                            item.Type,
                            null,
                            owners[handle]
                        )
                    );
                }

                File.RemoveRecord(item);
            }

            ForgetHandles();
        }

        // The owner of every record with a handle (its first group 330 outside braces), and the records that list each
        // handle: a dictionary by its entries (350, 360), any record by its extension dictionary, the evaluation graph of a
        // dynamic block its nodes (360).
        private void ReadOwnersAndListers(Dictionary<string, string> owners, Dictionary<string, List<string>> listers)
        {
            string[] lines;

            using (var memory = new MemoryStream())
            {
                File.Save(memory);

                // Handles and group codes are of ASCII, whatever the code page of the drawing.
                lines = Encoding.UTF8.GetString(memory.ToArray()).Split('\n');
            }

            string type = null;
            string handle = null;
            string owner = null;
            string braces = null;
            var listed = new List<string>();

            void Close()
            {
                if (handle != null)
                {
                    if (owner != null)
                    {
                        owners[handle] = owner;
                    }

                    foreach (string target in listed)
                    {
                        if (!listers.TryGetValue(target, out List<string> by))
                        {
                            listers[target] = by = new List<string>();
                        }

                        by.Add(handle);
                    }
                }

                handle = owner = braces = null;
                listed.Clear();
            }

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (!int.TryParse(lines[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
                {
                    continue;
                }

                string value = lines[i + 1].Trim();

                if (code == 0)
                {
                    Close();
                    type = value;
                }
                else if (code == 5 && handle == null)
                {
                    handle = value;
                }
                else if (code == 102)
                {
                    braces = value.StartsWith("{", StringComparison.Ordinal) ? value : null;
                }
                else if (code == 330 && owner == null && braces == null)
                {
                    owner = value;
                }
                else if (
                    (code == 350 || code == 360)
                        && (type == "DICTIONARY" || type == "ACDBDICTIONARYWDFLT" || braces == "{ACAD_XDICTIONARY")
                    || code == 360 && type == "ACAD_EVAL_GRAPH"
                )
                {
                    listed.Add(value);
                }
            }

            Close();
        }
    }
}
