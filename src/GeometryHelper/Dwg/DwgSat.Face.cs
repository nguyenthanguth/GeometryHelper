using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// One face of a body taken out as a body of its own, as AutoCAD's EXPLODE gives a face of a solid: the records of the
    /// face, its loops, edges, curves and surface copied, whatever they are, and nothing of the other faces.
    /// </content>
    internal static partial class DwgSat
    {
        /// <summary>
        /// The SAB of a body of one face of the body in <paramref name="sab"/>, the face counted in the order its lumps and
        /// shells hold them; null where the data is not placed or holds no such face.
        /// </summary>
        internal static byte[] FaceBody(byte[] sab, int face)
        {
            try
            {
                List<List<Token>> records = Tokens(sab);
                List<Token> head = records[0];
                int first = head.FindIndex(token => token.Kind == 'N' || token.Kind == 'n');
                List<Token> strings = head.Take(first).Where(t => t.Kind == 's').ToList();
                List<double> reals = head.Take(first).Where(t => t.Kind == 'd').Select(t => t.Real).ToList();
                AcisFormat form = AcisFormatOf(Int(sab, 15));

                if (first < 0 || strings.Count < 2 || form == null || records.Count < 2)
                {
                    return null;
                }

                records[0] = head.GetRange(first, head.Count - first);
                records.RemoveAt(records.Count - 1);
                List<List<Token>> one = OneFace(records, face);

                return one == null
                    ? null
                    : Encode(one, form, Int(sab, 23), strings[0].Text, strings[1].Text, strings.Last().Text, reals);
            }
            catch (Exception e) when (e is FormatException || e is ArgumentException || e is IndexOutOfRangeException)
            {
                return null;
            }
        }

        /// <summary>The SAT of a body of one face of the body in <paramref name="lines"/>, as <see cref="FaceBody(byte[], int)"/>.</summary>
        internal static List<string> FaceBody(IReadOnlyList<string> lines, int face)
        {
            // A face cut out is written in the form it was read in, ACIS 4.00 too, which holds no parameters of its edges:
            // one whose parameters are not worked out (an edge run against its curve) does not stop the cut.
            SatBody sat = ParseSat(lines, cut: true);
            AcisFormat form = sat == null ? null : AcisFormatOf(sat.Version);
            List<List<Token>> one = form == null ? null : OneFace(sat.Records, face);

            if (one == null || !Adjust(one, sat.Version, form, cached: false))
            {
                return null;
            }

            try
            {
                string text = Print(
                    one,
                    one.Count,
                    form.Version,
                    form.Version == Acis4Version ? form.Roots : sat.Roots,
                    form.Flags,
                    sat.Strings,
                    sat.Reals,
                    form.Version == Acis4Version
                );
                return text?.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            }
            catch (FormatException)
            {
                return null;
            }
        }

        private static AcisFormat AcisFormatOf(int version) =>
            AcisFormat.For(
                version == Acis4Version ? "AC1015"
                : version == 20800 ? "AC1018"
                : version == 21200 ? "AC1021"
                : version == 21500 ? "AC1024"
                : version == 21800 ? "AC1027"
                : version == 22300 ? "AC1032"
                : null
            );

        // The records of a body of the face alone, the body and its transformation kept.
        private static List<List<Token>> OneFace(List<List<Token>> records, int face)
        {
            var names = records.Select(NameOf).ToList();
            int body = names.IndexOf("body");

            if (body < 0)
            {
                return null;
            }

            bool history = names[0] == "asmheader";

            // Where a record's own values start: after its name, its attribute and, past R2000, its history.
            int Own(int record) =>
                records[record].TakeWhile(t => t.Kind == 'N' || t.Kind == 'n').Count() + (history ? 3 : 1);

            int Ref(int record, int field)
            {
                int at = Own(record) + field;
                return at < records[record].Count && records[record][at].Kind == 'r'
                    ? (int)records[record][at].Whole
                    : -1;
            }

            bool Is(int record, string kind) =>
                record >= 0
                && record < records.Count
                && (names[record] == kind || names[record].EndsWith("-" + kind, StringComparison.Ordinal));

            var walked = new HashSet<int>();
            int chosen = -1;
            int lump = -1;
            int shell = -1;
            int count = 0;

            for (int l = Ref(body, 0); l >= 0 && walked.Add(l) && chosen < 0; l = Ref(l, 0))
            {
                for (int s = Ref(l, 1); s >= 0 && walked.Add(s) && chosen < 0; s = Ref(s, 0))
                {
                    for (int f = Ref(s, 2); f >= 0 && walked.Add(f) && chosen < 0; f = Ref(f, 0))
                    {
                        if (count++ == face)
                        {
                            chosen = f;
                            lump = l;
                            shell = s;
                        }
                    }
                }
            }

            if (chosen < 0)
            {
                return null;
            }

            // The coedges and edges the face's loops run over, and for each edge the coedge of the face and for each vertex
            // an edge of the face: an edge or a vertex shared with another face points back to one of those.
            var coedgeOf = new Dictionary<int, int>();
            var edgeOf = new Dictionary<int, KeyValuePair<int, int>>();
            var coedges = new HashSet<int>();

            for (int loop = Ref(chosen, 1); loop >= 0 && walked.Add(loop); loop = Ref(loop, 0))
            {
                for (int coedge = Ref(loop, 1); coedge >= 0 && coedges.Add(coedge); coedge = Ref(coedge, 0))
                {
                    int edge = Ref(coedge, 3);

                    if (edge < 0 || coedgeOf.ContainsKey(edge))
                    {
                        continue;
                    }

                    coedgeOf.Add(edge, coedge);

                    // The start and the end of the edge: the references in its record, the first two that are vertices.
                    int end = 0;

                    foreach (Token token in records[edge].Skip(Own(edge)))
                    {
                        if (token.Kind == 'r' && Is((int)token.Whole, "vertex"))
                        {
                            if (!edgeOf.ContainsKey((int)token.Whole))
                            {
                                edgeOf.Add((int)token.Whole, new KeyValuePair<int, int>(edge, end));
                            }

                            end++;
                        }
                    }
                }
            }

            var subtypes = SubtypesOf(records);
            var opened = new Dictionary<KeyValuePair<List<Token>, int>, int>();

            for (int i = 0; i < subtypes.Count; i++)
            {
                opened.Add(subtypes[i], i);
            }

            // The new number of each subtype written, and how many are written.
            var renumbered = new Dictionary<int, int>();
            int written = 0;
            var order = new List<int>();
            var number = new Dictionary<int, int>();

            void Take(int record)
            {
                if (record >= 0 && record < records.Count && !number.ContainsKey(record))
                {
                    number.Add(record, order.Count);
                    order.Add(record);
                }
            }

            if (history)
            {
                Take(0);
            }

            Take(body);
            var made = new List<List<Token>>();

            // Values of a record with each { ref n } given the number the subtype has among those written, and one that names
            // a subtype not written yet given the subtype itself. The source says where a brace opens the data.
            List<Token> Referred(List<Token> values, List<Token> source, int from, int to, int depth)
            {
                if (depth > Deepest)
                {
                    throw new FormatException("The data refers to itself.");
                }

                var result = new List<Token>(to - from);

                for (int i = from; i < to; i++)
                {
                    if (values[i].Kind != '{')
                    {
                        result.Add(values[i]);
                        continue;
                    }

                    if (!IsReference(values, i))
                    {
                        if (opened.TryGetValue(new KeyValuePair<List<Token>, int>(source, i), out int old))
                        {
                            renumbered[old] = written;
                        }

                        written++;
                        result.Add(values[i]);
                        continue;
                    }

                    long index = values[i + 2].Whole;

                    if (index < 0 || index >= subtypes.Count)
                    {
                        throw new FormatException("The data names a subtype it does not hold.");
                    }

                    int end = End(values, i);

                    if (renumbered.TryGetValue((int)index, out int number))
                    {
                        result.Add(values[i]);
                        result.Add(values[i + 1]);
                        result.Add(new Token { Kind = values[i + 2].Kind, Whole = number });
                        result.AddRange(values.GetRange(i + 3, end - i - 2));
                    }
                    else
                    {
                        List<Token> held = subtypes[(int)index].Key;
                        int open = subtypes[(int)index].Value;
                        result.AddRange(Referred(held, held, open, End(held, open) + 1, depth + 1));
                    }

                    i = end;
                }

                return result;
            }

            for (int i = 0; i < order.Count; i++)
            {
                int at = order[i];
                var record = new List<Token>(records[at]);
                int own = Own(at);

                void Set(int field, int target)
                {
                    if (own + field < record.Count && record[own + field].Kind == 'r')
                    {
                        record[own + field] = new Token { Kind = 'r', Whole = target };
                    }
                }

                if (!(history && at == 0))
                {
                    // Attributes name what the whole body had (its history, a face's colour); none is carried.
                    int attribute = own - (history ? 3 : 1);

                    if (record[attribute].Kind == 'r')
                    {
                        record[attribute] = new Token { Kind = 'r', Whole = -1 };
                    }
                }

                if (at == body)
                {
                    Set(0, lump);
                    Set(1, -1);
                }
                else if (at == lump)
                {
                    Set(0, -1);
                    Set(1, shell);
                }
                else if (at == shell)
                {
                    Set(0, -1);
                    Set(1, -1);
                    Set(2, chosen);
                    Set(3, -1);
                }
                else if (at == chosen)
                {
                    Set(0, -1);
                    Set(2, shell);
                    Set(3, -1);

                    // A face taken out is a sheet seen from both sides, as AutoCAD's EXPLODE writes it: double, out.
                    if (own + 6 < record.Count && record[own + 6].Kind == 'b' && record[own + 6].Whole == 0)
                    {
                        record[own + 6] = new Token { Kind = 'b', Whole = 1 };
                        record.Insert(own + 7, new Token { Kind = 'b', Whole = 0 });
                    }
                }
                else if (Is(at, "coedge"))
                {
                    // The partner belongs to the neighbouring face, but for the other side of a seam of this one.
                    if (!coedges.Contains(Ref(at, 2)))
                    {
                        Set(2, -1);
                    }
                }
                else if (Is(at, "edge") && coedgeOf.TryGetValue(at, out int use))
                {
                    for (int k = own; k < record.Count; k++)
                    {
                        if (record[k].Kind == 'r' && Is((int)record[k].Whole, "coedge"))
                        {
                            record[k] = new Token { Kind = 'r', Whole = use };
                        }
                    }
                }
                else if (Is(at, "vertex") && edgeOf.TryGetValue(at, out KeyValuePair<int, int> kept))
                {
                    // The edge of the face the vertex names, and which end of it it stands at, as AutoCAD numbers them anew.
                    Set(0, kept.Key);

                    if (own + 1 < record.Count && record[own + 1].Kind == 'i')
                    {
                        record[own + 1] = new Token { Kind = 'i', Whole = kept.Value };
                    }
                }

                record = Referred(record, records[at], 0, record.Count, 0);

                for (int k = 0; k < record.Count; k++)
                {
                    if (record[k].Kind == 'r' && record[k].Whole >= 0)
                    {
                        int target = (int)record[k].Whole;
                        Take(target);
                        record[k] = new Token { Kind = 'r', Whole = number.TryGetValue(target, out int n) ? n : -1 };
                    }
                }

                made.Add(record);
            }

            return made;
        }

        // The subtypes of the data in the order they open, which a { ref n } names.
        private static List<KeyValuePair<List<Token>, int>> SubtypesOf(List<List<Token>> records)
        {
            var subtypes = new List<KeyValuePair<List<Token>, int>>();

            foreach (List<Token> record in records)
            {
                for (int i = 0; i < record.Count; i++)
                {
                    if (record[i].Kind == '{' && !IsReference(record, i))
                    {
                        subtypes.Add(new KeyValuePair<List<Token>, int>(record, i));
                    }
                }
            }

            return subtypes;
        }

        private static bool IsReference(List<Token> record, int open) =>
            open + 1 < record.Count && record[open + 1].Text == "ref";

        // The values from a brace to the one that closes it.
        private static int End(List<Token> record, int open)
        {
            int depth = 0;

            for (int i = open; i < record.Count; i++)
            {
                if (record[i].Kind == '{')
                {
                    depth++;
                }
                else if (record[i].Kind == '}' && --depth == 0)
                {
                    return i;
                }
            }

            throw new FormatException("A subtype is not closed.");
        }
    }
}
