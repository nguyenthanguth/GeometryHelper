using System;
using System.Collections.Generic;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// Whether the pointers of a body's records name what they should. A record count that holds says nothing of that: with
    /// two records swapped, or a pointer to a record of another kind, past the end or to another of its kind, AutoCAD 2021
    /// does not open the DWG the body is written to, or opens it without the body.
    /// </content>
    internal static partial class DwgSat
    {
        /// <summary>
        /// The pointers of each kind of record after its attribute and its pattern, in their order: the kinds each may name,
        /// with a <c>?</c> where it may name none. A kind not listed here holds no pointer of the body's topology.
        /// </summary>
        private static readonly Dictionary<string, string[]> Topology = new Dictionary<string, string[]>(
            StringComparer.Ordinal
        )
        {
            ["body"] = new[] { "lump?", "wire?", "transform?" },
            ["lump"] = new[] { "lump?", "shell?", "body" },
            ["shell"] = new[] { "shell?", "subshell?", "face?", "wire?", "lump" },
            ["face"] = new[] { "face?", "loop?", "shell|subshell", "subshell?", "surface" },
            ["loop"] = new[] { "loop?", "coedge", "face" },
            ["coedge"] = new[] { "coedge?", "coedge?", "coedge?", "edge", "loop|wire", "pcurve?" },
            ["edge"] = new[] { "vertex", "vertex", "coedge", "curve?" },
            // A vertex's edge may be any record but itself: AutoCAD 2021 opens a body whose vertex names another one there,
            // and drops one whose vertex names itself.
            ["vertex"] = new[] { "?", "point" },
        };

        /// <summary>
        /// Whether the SAB of a body names what it should (<see cref="Sound(List{List{Token}})"/>); true where it cannot be
        /// read as records, which is another question than this one.
        /// </summary>
        internal static bool Sound(byte[] sab)
        {
            List<List<Token>> records;

            try
            {
                records = Tokens(sab);
            }
            catch (FormatException)
            {
                return true;
            }

            if (records.Count < 2)
            {
                return true;
            }

            // The head's values stand before the first record, and the mark of the end after the last.
            List<Token> head = records[0];
            int first = head.FindIndex(token => token.Kind == 'N' || token.Kind == 'n');

            if (first < 0)
            {
                return true;
            }

            records[0] = head.GetRange(first, head.Count - first);
            records.RemoveAt(records.Count - 1);
            return Sound(records);
        }

        /// <summary>
        /// Whether the SAT of ACIS 4.00 in <paramref name="lines"/>, which a file of R2000 keeps as it is, names what it
        /// should (<see cref="Sound(List{List{Token}})"/>); true where it cannot be read as records.
        /// </summary>
        internal static bool Sound(IReadOnlyList<string> lines)
        {
            // Read as one only cut for its faces is: an edge whose parameters are not worked out does not end the reading.
            // A body cut short is read too, to be refused for the pointers that run past its last record.
            SatBody sat = ParseSat(lines, cut: true, asked: true);
            return sat == null || Sound(sat.Records);
        }

        /// <summary>
        /// Whether the records of a body name one another as a body's records do: every pointer within them and of the kind it
        /// asks; every lump, shell, face, loop and coedge of a loop reached once, from the body down (the loops of a face a
        /// subshell holds from the face itself), each naming the one it is
        /// reached from; a loop's coedges a ring through the vertices of their edges; an edge's coedge one of that edge, its partners
        /// of the same edge and leading round to it;
        /// and every attribute that names an owner reached from that record. Records with no body among them are asked only that
        /// their pointers lie within them.
        /// </summary>
        private static bool Sound(List<List<Token>> records)
        {
            int count = records.Count;
            var kinds = new string[count];
            var at = new int[count][];
            var reversed = new bool[count];

            var pointers = new List<int>(16);
            bool body = false;

            for (int i = 0; i < count; i++)
            {
                List<Token> record = records[i];
                pointers.Clear();
                int flag = -1;

                // The kind of a record is the last word of its name: tedge-edge an edge, cone-surface a surface.
                string kind = null;

                foreach (Token token in record)
                {
                    if (token.Kind == 'r')
                    {
                        if (token.Whole >= count || token.Whole < -1)
                        {
                            return false;
                        }

                        pointers.Add((int)token.Whole);
                    }
                    else if (token.Kind == 'b')
                    {
                        flag = flag < 0 ? (token.Whole != 0 ? 1 : 0) : flag;
                    }
                    else if (token.Kind == 'N' && kind == null)
                    {
                        kind = token.Text;
                    }
                }

                kinds[i] = kind ?? string.Empty;
                at[i] = pointers.ToArray();
                body |= kind == "body";

                // The first word of a flag in a coedge says whether it runs its edge backwards.
                reversed[i] = flag == 1 && kind == "coedge";
            }

            // Records with no body among them are no body's, and have no topology to hold them to.
            if (!body)
            {
                return true;
            }

            var reached = new bool[count];
            bool subshells = false;

            for (int i = 0; i < count; i++)
            {
                subshells |= kinds[i] == "subshell";

                if (!Topology.TryGetValue(kinds[i], out string[] takes))
                {
                    continue;
                }

                int[] p = at[i];

                if (p.Length < takes.Length + 2 || (p[0] >= 0 && kinds[p[0]] != "attrib"))
                {
                    return false;
                }

                for (int k = 0; k < takes.Length; k++)
                {
                    int to = p[k + 2];

                    if (to < 0 ? !takes[k].EndsWith("?", StringComparison.Ordinal) : !Takes(takes[k], kinds[to]))
                    {
                        return false;
                    }
                }
            }

            // Down from the body. A record reached a second time closes a chain on itself, or has two owners.
            for (int i = 0; i < count; i++)
            {
                if (kinds[i] != "body")
                {
                    continue;
                }

                for (int lump = at[i][2]; lump >= 0; lump = at[lump][2])
                {
                    if (reached[lump] || at[lump][4] != i)
                    {
                        return false;
                    }

                    reached[lump] = true;

                    for (int shell = at[lump][3]; shell >= 0; shell = at[shell][2])
                    {
                        if (reached[shell] || at[shell][6] != lump)
                        {
                            return false;
                        }

                        reached[shell] = true;

                        for (int face = at[shell][4]; face >= 0; face = at[face][2])
                        {
                            if (reached[face] || at[face][4] != shell)
                            {
                                return false;
                            }

                            reached[face] = true;

                            if (!Loops(kinds, at, reversed, face, reached))
                            {
                                return false;
                            }
                        }
                    }
                }
            }

            // A face a subshell holds is on no shell's chain: its loops are walked from the face itself.
            for (int i = 0; subshells && i < count; i++)
            {
                if (kinds[i] == "face" && !reached[i] && !Loops(kinds, at, reversed, i, reached))
                {
                    return false;
                }
            }

            for (int i = 0; i < count; i++)
            {
                switch (kinds[i])
                {
                    case "lump":
                    case "shell":
                    case "loop":
                        if (!reached[i])
                        {
                            return false;
                        }

                        break;
                    case "face":
                        if (!reached[i] && !subshells)
                        {
                            return false;
                        }

                        break;
                    case "vertex":
                        if (at[i][2] == i)
                        {
                            return false;
                        }

                        break;
                    case "edge":
                        if (at[at[i][4]][5] != i || !LeadsBack(at, at[i][4]))
                        {
                            return false;
                        }

                        break;
                    case "coedge":
                        // A partner is a coedge of the same edge, and names a partner too: AutoCAD 2021 does not open a body
                        // where the coedge an edge names says it has none while the other still names it.
                        if (
                            (kinds[at[i][6]] == "loop" && !reached[i])
                            || (at[i][4] >= 0 && (at[at[i][4]][5] != at[i][5] || at[at[i][4]][4] < 0))
                        )
                        {
                            return false;
                        }

                        break;
                }
            }

            return Owned(kinds, at);
        }

        /// <summary>Whether each loop of a face is met once, names that face and goes round (<see cref="Ring"/>).</summary>
        private static bool Loops(string[] kinds, int[][] at, bool[] reversed, int face, bool[] reached)
        {
            for (int loop = at[face][3]; loop >= 0; loop = at[loop][2])
            {
                if (reached[loop] || at[loop][4] != face || !Ring(kinds, at, reversed, loop, reached))
                {
                    return false;
                }

                reached[loop] = true;
            }

            return true;
        }

        /// <summary>
        /// Whether the coedges of a loop go round: each next one of the loop, naming this one before it and starting at the
        /// vertex this one ends at, back to the first.
        /// </summary>
        private static bool Ring(string[] kinds, int[][] at, bool[] reversed, int loop, bool[] reached)
        {
            int first = at[loop][3];
            int coedge = first;

            do
            {
                if (reached[coedge] || at[coedge][6] != loop)
                {
                    return false;
                }

                reached[coedge] = true;
                int next = at[coedge][2];

                if (
                    next < 0
                    || kinds[next] != "coedge"
                    || at[next][3] != coedge
                    || at[at[coedge][5]][reversed[coedge] ? 2 : 3] != at[at[next][5]][reversed[next] ? 3 : 2]
                )
                {
                    return false;
                }

                coedge = next;
            } while (coedge != first);

            return true;
        }

        /// <summary>
        /// Whether the partners of an edge's own coedge, where it has any, lead round to it again. Only from there: AutoCAD
        /// 2021 takes a coedge that names itself where the edge names that one, and not where it names another.
        /// </summary>
        private static bool LeadsBack(int[][] at, int coedge)
        {
            int partner = at[coedge][4];

            for (int step = 0; step < at.Length && partner >= 0 && partner != coedge; step++)
            {
                if (at[partner].Length < 8)
                {
                    return false;
                }

                partner = at[partner][4];
            }

            return partner < 0 ? at[coedge][4] < 0 : partner == coedge;
        }

        /// <summary>
        /// Whether every attribute hangs from its owner: its pointers are its own attribute, the next, the one before and the
        /// owner, and it is met once along the chain of the record it names.
        /// </summary>
        private static bool Owned(string[] kinds, int[][] at)
        {
            var met = new bool[at.Length];

            for (int i = 0; i < at.Length; i++)
            {
                if (at[i].Length == 0)
                {
                    continue;
                }

                int before = -1;

                for (int attribute = at[i][0]; attribute >= 0; attribute = at[attribute][1])
                {
                    if (
                        kinds[attribute] != "attrib"
                        || met[attribute]
                        || at[attribute].Length < 4
                        || (at[attribute][2] != before && at[attribute][2] >= 0)
                        || (at[attribute][3] != i && at[attribute][3] >= 0)
                    )
                    {
                        return false;
                    }

                    met[attribute] = true;
                    before = attribute;
                }
            }

            for (int i = 0; i < at.Length; i++)
            {
                // An attribute that names no owner hangs from nothing, and needs no record to hold it.
                if (kinds[i] == "attrib" && !met[i] && at[i].Length > 3 && at[i][3] >= 0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Whether a pointer of <see cref="Topology"/> takes a record of a kind: one of its words between bars.</summary>
        private static bool Takes(string takes, string kind)
        {
            if (takes == "?")
            {
                return true;
            }

            int at = takes.IndexOf(kind, StringComparison.Ordinal);
            int end = at + kind.Length;
            return at >= 0
                && (at == 0 || takes[at - 1] == '|')
                && (end == takes.Length || takes[end] == '|' || takes[end] == '?');
        }
    }
}
