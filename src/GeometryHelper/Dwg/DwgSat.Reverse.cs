using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    // The other way: the SAT of a body read back into the SAB it came from. A SAT value says what it is no better than its
    // look does (0 is a whole number or a real, a vector is three numbers), so the records are read by the grammars of
    // ToSat(byte[]) turned round, and the records whose values the grammars leave to "*" (the transform, the
    // edges and the tolerant ones, the point, the name attribute) by a layout of their own that gives each value its kind.
    // A record, a subtype or a value that fits no grammar refuses the data, so that no SAB is written that is not AutoCAD's.
    // The SAT of R2000, ACIS 4.00, is read as the records of R2004 (DwgSat.Acis4.cs) and written from them.
    internal static partial class DwgSat
    {
        /// <summary>The records whose values the grammars leave to "*": each value with its kind, as the SAB gives it.</summary>
        private static readonly Dictionary<string, string> Layouts = new Dictionary<string, string>(
            StringComparer.Ordinal
        )
        {
            ["transform"] = "r i V V V V d b(no_rotate,rotate) b(no_reflect,reflect) b(no_shear,shear)",
            ["point"] = "r i r P",
            ["straight-curve"] = "r i r P V I I",
            ["sphere-surface"] = "r i r P d V V b(forward_v,reverse_v) I I I I",
            ["edge"] = "r i r r d r d r r b(forward,reversed) s",
            ["tedge-edge"] = "r i r r d r d r r b(forward,reversed) s d oi",
            ["tcoedge-coedge"] = "r i r r r r r b(forward,reversed) r oi r d d or",
            ["tvertex-vertex"] = "r i r r oi r d od od",
            ["pcurve"] = "r i r i or o(forward,reversed) o{} d d",
            ["int64_attrib-name_attrib-gen-attrib"] = "r i r r r e(2=copy) e(4=keep_all) e(1=ignore) e(2=copy) s L",
        };

        /// <summary>The versions of ASM data whose records the grammars know: the SAT of R2004, R2007 and R2010 and the SAB of R2013 and R2018.</summary>
        private static bool IsKnownVersion(int version) =>
            version == 20800 || version == 21200 || version == 21500 || version == 21800 || version == 22300;

        /// <summary>
        /// The SAB of the SAT in <paramref name="lines"/> (the lines of the data of a body, as the groups of a DXF hold them,
        /// deciphered) in the form of <paramref name="form"/>, its date <paramref name="date"/> (null: the date the head of the
        /// SAT gives); null where the SAT holds a record, a subtype or a value the grammars do not place, or is of a version
        /// whose records are not known.
        /// </summary>
        internal static byte[] ToSab(IReadOnlyList<string> lines, AcisFormat form, string date)
        {
            SatBody sat = ParseSat(lines, form.Version);

            if (sat == null || !Adjust(sat.Records, sat.Version, form, cached: true))
            {
                return null;
            }

            return Encode(
                sat.Records,
                form,
                sat.Roots,
                sat.Strings[0],
                sat.Strings[1],
                date ?? sat.Strings[2],
                sat.Reals
            );
        }

        /// <summary>
        /// The SAT in <paramref name="lines"/> in the form of <paramref name="form"/>, another version of the modeler's text:
        /// the head's version and flags the form's, a vertex's number in or out. Null where the SAT holds what the grammars do
        /// not place, or is of a version whose records are not known. ACIS 4.00, the version of R2000, is read and written: the
        /// form of R2000 has no asmheader, so one root.
        /// </summary>
        internal static string ToSat(IReadOnlyList<string> lines, AcisFormat form, bool cached = false)
        {
            SatBody sat = ParseSat(lines);

            if (sat == null || !Adjust(sat.Records, sat.Version, form, cached))
            {
                return null;
            }

            try
            {
                return Print(
                    sat.Records,
                    sat.Records.Count,
                    form.Version,
                    form.Version == Acis4Version ? form.Roots : sat.Roots,
                    form.Flags,
                    sat.Strings,
                    sat.Reals,
                    form.Version == Acis4Version
                );
            }
            catch (FormatException)
            {
                return null;
            }
        }

        /// <summary>The head and the records of a SAT, the records as the values of SAB.</summary>
        private sealed class SatBody
        {
            public int Version;
            public int Roots;
            public readonly List<string> Strings = new List<string>();
            public readonly List<double> Reals = new List<double>();
            public readonly List<List<Token>> Records = new List<List<Token>>();
        }

        /// <summary>Reads the SAT of a body into its head and records; null where it holds a record, a subtype or a value the grammars do not place.</summary>
        private static SatBody ParseSat(
            IReadOnlyList<string> lines,
            int sabVersion = 0,
            bool cut = false,
            bool asked = false
        )
        {
            var text = new StringBuilder();

            foreach (string line in lines)
            {
                text.Append(line).Append('\n');
            }

            string sat = text.ToString();
            int at = 0;
            var read = new SatBody();

            if (
                !WholeOf(sat, ref at, out read.Version)
                || !WholeOf(sat, ref at, out int records)
                || !WholeOf(sat, ref at, out read.Roots)
                || !WholeOf(sat, ref at, out int _)
                || !(IsKnownVersion(read.Version) || read.Version == Acis4Version)
            )
            {
                return null;
            }

            for (int i = 0; i < 3; i++)
            {
                if (!WholeOf(sat, ref at, out int length) || length < 0)
                {
                    return null;
                }

                if (length > 0)
                {
                    if (at >= sat.Length || length > sat.Length - at - 1)
                    {
                        return null;
                    }

                    at++;
                    read.Strings.Add(sat.Substring(at, length));
                    at += length;
                }
                else
                {
                    read.Strings.Add(string.Empty);
                }
            }

            if (read.Strings[0].Length == 0 || read.Strings[1].Length == 0)
            {
                return null;
            }

            for (int i = 0; i < 3; i++)
            {
                string word = WordOf(sat, ref at);

                if (word == null || !Real(word, out double real))
                {
                    return null;
                }

                read.Reals.Add(real);
            }

            while (true)
            {
                List<RawToken> raw = RecordOf(sat, ref at, out bool ended);

                if (raw == null)
                {
                    return null;
                }

                if (!ended)
                {
                    break;
                }

                // A record of ACIS 4.00 is read as the record of ASM it becomes.
                if (read.Version == Acis4Version && (raw = LiftRecord(raw)) == null)
                {
                    return null;
                }

                var reader = new Reader(raw, read.Version, sabVersion);

                if (!reader.Record())
                {
                    return null;
                }

                read.Records.Add(reader.Result);
            }

            // The head counts the records, or says 0. Fewer, and a pointer beyond the last of them: a body cut short or one
            // that has lost a record, whose pointers name others than they did. AutoCAD 2021 did not open a DWG with one.
            int count = read.Records.Count;

            if (
                count == 0
                || (
                    !asked
                    && count < records
                    && read.Records.Exists(r => r.Exists(t => t.Kind == 'r' && t.Whole >= count))
                )
                || (read.Version == Acis4Version && !Finish(read, cut, asked))
                // A body to be written again has to name what it should; one only read for its faces is taken as it is.
                || (!cut && !Sound(read.Records))
            )
            {
                return null;
            }

            return read;
        }

        #region Reading the SAT

        /// <summary>A value of SAT before the grammars give it its kind: a text (<c>@7 unknown</c>) or the word between two spaces.</summary>
        private readonly struct RawToken
        {
            internal RawToken(bool text, string value)
            {
                IsText = text;
                Value = value;
            }

            internal bool IsText { get; }

            internal string Value { get; }
        }

        private static void SkipSpace(string text, ref int at)
        {
            while (at < text.Length && (text[at] == ' ' || text[at] == '\n' || text[at] == '\r' || text[at] == '\t'))
            {
                at++;
            }
        }

        /// <summary>The next word, up to the space after it; null at the end.</summary>
        private static string WordOf(string text, ref int at)
        {
            SkipSpace(text, ref at);

            if (at >= text.Length)
            {
                return null;
            }

            int start = at;

            while (at < text.Length && text[at] != ' ' && text[at] != '\n' && text[at] != '\r' && text[at] != '\t')
            {
                at++;
            }

            return text.Substring(start, at - start);
        }

        private static bool WholeOf(string text, ref int at, out int value)
        {
            string word = WordOf(text, ref at);
            value = 0;
            return word != null
                && int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>
        /// The values of the next record, up to its hash: <paramref name="ended"/> false and an empty list where the data ends
        /// with none; null where a text runs past the end.
        /// </summary>
        private static List<RawToken> RecordOf(string text, ref int at, out bool ended)
        {
            var values = new List<RawToken>();
            ended = false;

            while (true)
            {
                SkipSpace(text, ref at);

                if (at >= text.Length)
                {
                    return values.Count == 0 ? values : null;
                }

                if (text[at] == '#')
                {
                    at++;
                    ended = true;
                    return values;
                }

                if (text[at] == '@')
                {
                    int digits = at + 1;

                    while (digits < text.Length && text[digits] >= '0' && text[digits] <= '9')
                    {
                        digits++;
                    }

                    if (
                        digits == at + 1
                        || !int.TryParse(
                            text.Substring(at + 1, digits - at - 1),
                            NumberStyles.None,
                            CultureInfo.InvariantCulture,
                            out int length
                        )
                        || digits >= text.Length
                        || length > text.Length - digits - 1
                    )
                    {
                        return null;
                    }

                    values.Add(new RawToken(true, text.Substring(digits + 1, length)));
                    at = digits + 1 + length;
                    continue;
                }

                values.Add(new RawToken(false, WordOf(text, ref at)));
            }
        }

        /// <summary>A real as the SAT writes it; -0 keeps its sign.</summary>
        private static bool Real(string word, out double value) => Export.Numbers.TryRead(word, out value);

        private static bool IsWhole(string word) =>
            word.Length > 0
            && int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int _);

        /// <summary>The value a word names in the spec of a flag or an enum ("w0,w1" by place, "2=w,4=v" by value); false where it names none.</summary>
        private static bool ValueOf(string spec, string word, out long value, out bool byPlace)
        {
            value = 0;
            byPlace = spec.IndexOf('=') < 0;
            string[] parts = spec.Split(',');

            for (int i = 0; i < parts.Length; i++)
            {
                if (byPlace)
                {
                    if (parts[i] == word && word != "!")
                    {
                        value = i;
                        return true;
                    }

                    continue;
                }

                int equals = parts[i].IndexOf('=');

                if (equals > 0 && parts[i].Substring(equals + 1) == word)
                {
                    value = long.Parse(parts[i].Substring(0, equals), CultureInfo.InvariantCulture);
                    return true;
                }
            }

            return false;
        }

        /// <summary>Reads one record of SAT by its grammar into the values of SAB: <see cref="Writer"/> turned round.</summary>
        private sealed class Reader
        {
            private readonly List<RawToken> _raw;
            private readonly int _version;
            private readonly int _sabVersion;
            private int _at;
            private int _depth;
            private long _last;

            public Reader(List<RawToken> raw, int version, int sabVersion)
            {
                _raw = raw;
                _version = version;
                _sabVersion = sabVersion;
                Result = new List<Token>();
            }

            /// <summary>The values of the record, its name first, as the SAB holds them.</summary>
            public List<Token> Result { get; }

            private bool Done => _at >= _raw.Count;

            /// <summary>The next value if it is a word, not a text.</summary>
            private string Peek => Done || _raw[_at].IsText ? null : _raw[_at].Value;

            public bool Record()
            {
                string name = Peek;

                if (name == null || name.Length == 0)
                {
                    return false;
                }

                _at++;
                string[] parts = name.Split('-');

                for (int i = 0; i < parts.Length; i++)
                {
                    Result.Add(new Token { Kind = i < parts.Length - 1 ? 'n' : 'N', Text = parts[i] });
                }

                if (!Layouts.TryGetValue(name, out string grammar) && !Records.TryGetValue(name, out grammar))
                {
                    return false;
                }

                string[] items = Items(grammar);
                return Run(items, 0, items.Length) && Done;
            }

            private bool Pointer()
            {
                string word = Peek;

                if (word == null || word.Length < 2 || word[0] != '$' || !IsWhole(word.Substring(1)))
                {
                    return false;
                }

                _at++;
                Result.Add(
                    new Token { Kind = 'r', Whole = long.Parse(word.Substring(1), CultureInfo.InvariantCulture) }
                );
                return true;
            }

            private bool Whole(char kind)
            {
                string word = Peek;

                if (
                    word == null
                    || (kind != 'L' && !IsWhole(word))
                    || !long.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value)
                )
                {
                    return false;
                }

                _at++;
                _last = value;
                Result.Add(new Token { Kind = kind, Whole = value });
                return true;
            }

            private bool Number(char kind)
            {
                string word = Peek;

                if (word == null || !Real(word, out double value))
                {
                    return false;
                }

                _at++;
                Result.Add(new Token { Kind = kind, Real = value });
                return true;
            }

            private bool Triple(char kind, bool unit)
            {
                var values = new double[3];

                for (int i = 0; i < 3; i++)
                {
                    string word = Peek;

                    if (word == null || !Real(word, out values[i]))
                    {
                        return false;
                    }

                    _at++;
                }

                Result.Add(
                    new Token
                    {
                        Kind = kind,
                        Triple = values,
                        Exact = unit,
                    }
                );
                return true;
            }

            private bool Text()
            {
                if (Done || !_raw[_at].IsText)
                {
                    return false;
                }

                Result.Add(new Token { Kind = 's', Text = _raw[_at++].Value });
                return true;
            }

            /// <summary>A word of the next value, taken as a flag or an enum of the spec; false (nothing taken) where it is not one.</summary>
            private bool Worded(string spec, char kind, bool optional)
            {
                string word = Peek;

                if (word != null && ValueOf(spec, word, out long value, out bool byPlace))
                {
                    _at++;
                    Result.Add(new Token { Kind = byPlace ? 'b' : 'e', Whole = value });
                    return true;
                }

                return optional;
            }

            /// <summary>Whatever of a pointer, a whole number, a real or a text stands next, until a word of another kind or the end.</summary>
            private void Any()
            {
                while (!Done)
                {
                    if (_raw[_at].IsText)
                    {
                        Text();
                        continue;
                    }

                    string word = _raw[_at].Value;

                    if (word.Length > 1 && word[0] == '$')
                    {
                        if (!Pointer())
                        {
                            return;
                        }
                    }
                    else if (IsWhole(word))
                    {
                        Whole('i');
                    }
                    else if (!Number('d'))
                    {
                        return;
                    }
                }
            }

            private bool Run(string[] items, int from, int to)
            {
                for (int i = from; i < to; i++)
                {
                    if (items[i] != "[")
                    {
                        if (!Item(items[i]))
                        {
                            return false;
                        }

                        continue;
                    }

                    int depth = 1;
                    int end = i + 1;

                    while (depth > 0)
                    {
                        depth +=
                            items[end] == "[" ? 1
                            : items[end] == "]" ? -1
                            : 0;
                        end++;
                    }

                    long times = _last;

                    if (times < 0 || times > _raw.Count)
                    {
                        return false;
                    }

                    for (long n = 0; n < times; n++)
                    {
                        if (!Run(items, i + 1, end - 1))
                        {
                            return false;
                        }
                    }

                    i = end - 1;
                }

                return true;
            }

            private bool Item(string item)
            {
                switch (item)
                {
                    case "*":
                        Any();
                        return true;
                    case "r":
                        return Pointer();
                    case "d":
                        return Number('d');
                    case "P":
                        return Triple('P', false);
                    case "V":
                        return Triple('V', false);
                    case "U":
                        return Triple('V', true);
                    case "s":
                        return Text();
                    case "i":
                        return Whole('i');
                    case "L":
                        return Whole('L');
                    case "LAW":
                        // The count of the spans of a loft's law and n, then of each span 4 + 2n reals.
                        if (!Whole('i'))
                        {
                            return false;
                        }

                        long spans = _last;

                        if (!Whole('i') || spans < 0 || _last < 0 || spans + _last > _raw.Count)
                        {
                            return false;
                        }

                        for (long n = spans * (4 + (2 * _last)); n > 0; n--)
                        {
                            if (!Number('d'))
                            {
                                return false;
                            }
                        }

                        return true;
                    case "bV":
                        bool directed = Peek == "T";
                        return Worded("F,T", 'b', false) && (!directed || Triple('V', false));
                    case "oi":
                        return Peek == null || !IsWhole(Peek) || Whole('i');
                    case "od":
                        // The tolerances a tolerant vertex of R2018 adds after its own.
                        return Peek == null || Item("d");
                    case "ox":
                        return _version < 21500 || Item("b(F,T)");
                    case "ob":
                        // A flag the SAB of R2013 and later holds and no text does: nought, by the version of the SAB made rather than
                        // of the text read. The SAB of R2010, which a DWG keeps in the entity, and of R2007 and before has none
                        // (AutoCAD 2021 refuses a drawing whose surface of R2010 has it).
                        if (_sabVersion >= 21800)
                        {
                            Result.Add(new Token { Kind = 'b', Whole = 0 });
                        }

                        return true;
                    case "i1":
                        // The 1 the text of R2010 writes for the -1 of the SAB (the first of a swept surface's profile).
                        if (Peek == "1")
                        {
                            _at++;
                            _last = -1;
                            Result.Add(new Token { Kind = 'i', Whole = -1 });
                            return true;
                        }

                        return Whole('i');
                    case "RAIL":
                        return Rail();
                    case "CYLTAIL":
                    {
                        string[] tail = Items(
                            Peek == "full" ? ExactTail : CylinderSurface.Substring("/ CURVE / V / P / ".Length)
                        );
                        return Run(tail, 0, tail.Length);
                    }
                    case "or":
                        return Peek == null || !Peek.StartsWith("$", StringComparison.Ordinal) || Pointer();
                    case "/":
                        return true;
                    case "I":
                        // A bound: I where there is none, F and the bound where there is.
                        if (Peek == "I")
                        {
                            _at++;
                            Result.Add(new Token { Kind = 'b', Whole = 0 });
                            return true;
                        }

                        if (Peek != "F")
                        {
                            return false;
                        }

                        _at++;
                        Result.Add(new Token { Kind = 'b', Whole = 1 });
                        return Number('d');
                    case "{}":
                        return Subtype();
                    case "o{}":
                        return Peek != "{" || Subtype();
                    case "SURF":
                        return InLine(Surfaces);
                    case "CURVE":
                        return InLine(Curves);
                    case "PCUR":
                        return Spline(2);
                    case "A":
                        if (!Whole('i'))
                        {
                            return false;
                        }

                        long count = _last;

                        if (count < 0 || count > _raw.Count - _at)
                        {
                            return false;
                        }

                        for (long n = 0; n < count; n++)
                        {
                            if (!Number('d'))
                            {
                                return false;
                            }
                        }

                        return true;
                    case "BS3C":
                        return Spline(3);
                    case "oBS3C":
                        return (Peek != "nubs" && Peek != "nurbs") || Spline(3);
                    case "BS2C":
                        return Spline(2);
                    case "BS3S":
                        return SplineSurface();
                }

                if (item.StartsWith("b(", StringComparison.Ordinal) || item.StartsWith("e(", StringComparison.Ordinal))
                {
                    return Worded(item.Substring(2, item.Length - 3), item[0], false);
                }

                if (item.StartsWith("o(", StringComparison.Ordinal))
                {
                    return Worded(item.Substring(2, item.Length - 3), 'o', true);
                }

                throw new InvalidOperationException("The grammar of SAT names an item that is not known: " + item);
            }

            /// <summary>
            /// What a swept surface holds after its profile, as <see cref="Writer"/> writes it: the law of the sweep with its edges
            /// and the flag the text leaves out, or <c>no_rail</c>, its curve and the law of a surface scaled along its path.
            /// </summary>
            private bool Rail()
            {
                if (Peek == "no_rail")
                {
                    if (!Worded("!,no_rail", 'b', false) || !Item("CURVE") || !Item("I") || !Item("I"))
                    {
                        return false;
                    }

                    return Whole('i')
                        && Whole('i')
                        && Number('d')
                        && Number('d')
                        && Number('d')
                        && Number('d')
                        && Number('d')
                        && Number('d')
                        && Worded("not_periodic,periodic", 'b', false)
                        && Worded("no_x_scaling,yes_x_scaling", 'b', false)
                        && Worded("no_y_scaling,yes_y_scaling", 'b', false);
                }

                if (!Text() || !Whole('i'))
                {
                    return false;
                }

                long count = _last;

                if (count < 0 || count > _raw.Count)
                {
                    return false;
                }

                for (long n = 0; n < count; n++)
                {
                    if (!Text() || !Item("CURVE") || !Number('d') || !Number('d'))
                    {
                        return false;
                    }
                }

                // The flag after the edges, which the SAB of R2013 and later holds, by the version of the SAB made.
                if (_sabVersion >= 21800)
                {
                    Result.Add(new Token { Kind = 'b', Whole = 0 });
                }

                return true;
            }

            private bool Name(out string name)
            {
                name = Peek;

                if (name == null)
                {
                    return false;
                }

                _at++;
                Result.Add(new Token { Kind = 'N', Text = name });
                return true;
            }

            private bool Subtype()
            {
                if (++_depth > Deepest || Peek != "{")
                {
                    return false;
                }

                _at++;
                Result.Add(new Token { Kind = '{' });

                if (!Name(out string name) || !Subtypes.TryGetValue(name, out string grammar))
                {
                    return false;
                }

                if (_version == Acis4Version && (name == "sumsur" || name == "rotsur"))
                {
                    grammar = name == "sumsur" ? Acis4Sum : Acis4Turn;
                }

                string[] items = Items(grammar);

                if (!Run(items, 0, items.Length) || Peek != "}")
                {
                    return false;
                }

                _at++;
                Result.Add(new Token { Kind = '}' });
                _depth--;
                return true;
            }

            private bool InLine(Dictionary<string, string> kinds)
            {
                if (!Name(out string name) || !kinds.TryGetValue(name, out string grammar))
                {
                    return false;
                }

                string[] items = Items(grammar);
                return Run(items, 0, items.Length);
            }

            private bool Knots(long count, out long sum)
            {
                sum = 0;

                for (long i = 0; i < count; i++)
                {
                    if (!Number('d') || !Whole('i') || _last < 0)
                    {
                        return false;
                    }

                    sum += _last;
                }

                return true;
            }

            private bool Points(long count, int size)
            {
                if (count < 0 || count > (_raw.Count - _at) / size)
                {
                    return false;
                }

                for (long i = 0; i < count * size; i++)
                {
                    if (!Number('d'))
                    {
                        return false;
                    }
                }

                return true;
            }

            /// <summary>The name of a spline: nullbs (taken, true, and no more), nubs or nurbs (taken, <paramref name="rational"/> for the second), false where it is none.</summary>
            private bool SplineName(out bool rational, out bool none)
            {
                rational = false;
                none = false;

                if (Peek == "nullbs")
                {
                    none = true;
                    return Name(out string _);
                }

                if ((Peek != "nubs" && Peek != "nurbs") || !Name(out string kind))
                {
                    return false;
                }

                rational = kind == "nurbs";
                return true;
            }

            private bool Spline(int dimension)
            {
                if (!SplineName(out bool rational, out bool none))
                {
                    return false;
                }

                if (none)
                {
                    return true;
                }

                if (!Whole('i'))
                {
                    return false;
                }

                long degree = _last;

                if (
                    !Worded("0=open,1=closed,2=periodic", 'e', false)
                    || !Whole('i')
                    || _last < 0
                    || _last > _raw.Count
                    || !Knots(_last, out long sum)
                )
                {
                    return false;
                }

                return Points(sum - degree + 1, dimension + (rational ? 1 : 0));
            }

            private bool SplineSurface()
            {
                if (!SplineName(out bool rational, out bool none))
                {
                    return false;
                }

                if (none)
                {
                    return true;
                }

                if (!Whole('i'))
                {
                    return false;
                }

                long u = _last;

                if (!Whole('i'))
                {
                    return false;
                }

                long v = _last;

                // A rational surface may name the direction its weights are in (u, v or both) after the degrees.
                if (rational && (Peek == "u" || Peek == "v" || Peek == "both"))
                {
                    Name(out string _);
                }

                if (
                    !Worded("0=open,1=closed,2=periodic", 'e', false)
                    || !Worded("0=open,1=closed,2=periodic", 'e', false)
                    || !Worded("0=none,1=low,2=high,3=both", 'e', false)
                    || !Worded("0=none,1=low,2=high,3=both", 'e', false)
                    || !Whole('i')
                )
                {
                    return false;
                }

                long us = _last;

                if (!Whole('i'))
                {
                    return false;
                }

                long vs = _last;

                if (us < 0 || vs < 0 || us + vs > _raw.Count || !Knots(us, out long uSum) || !Knots(vs, out long vSum))
                {
                    return false;
                }

                long uCount = uSum - u + 1;
                long vCount = vSum - v + 1;

                if (uCount <= 0 || vCount <= 0 || uCount > (_raw.Count - _at) / vCount)
                {
                    return false;
                }

                return Points(uCount * vCount, 3 + (rational ? 1 : 0));
            }
        }

        #endregion

        #region Between the forms

        /// <summary>The index of a record's first value: past the parts of its name.</summary>
        private static int FirstValue(List<Token> record)
        {
            int at = 0;

            while (at < record.Count && record[at].Kind == 'n')
            {
                at++;
            }

            return at + 1;
        }

        /// <summary>
        /// Takes off each tolerant coedge of ASM 218 and later the curve that may stand after its values: a 1, the word
        /// intcurve and the curve itself, or a 0 and the word null_curve where it has none, which AutoCAD's SAVEAS to R2010
        /// leaves out. A subtype taken out that another record names is written there, at its first naming, and the
        /// subtypes are numbered anew.
        /// </summary>
        private static bool DropCoedgeCurves(List<List<Token>> records)
        {
            // Most curves taken off hold no subtype, and nothing is numbered then.
            bool taken = false;

            foreach (List<Token> record in records)
            {
                int at = CoedgeCurve(record);
                taken |= at >= 0 && record.FindIndex(at, t => t.Kind == '{') >= 0;
            }

            if (!taken)
            {
                foreach (List<Token> record in records)
                {
                    int at = CoedgeCurve(record);

                    if (at >= 0)
                    {
                        record.RemoveRange(at, record.Count - at);
                    }
                }

                return true;
            }

            // Each subtype that is no naming of another is numbered in the order they open, those within others counted: the
            // number is carried on its brace while the records are changed, and its values kept to be written again.
            var values = new List<List<Token>>();

            foreach (List<Token> record in records)
            {
                for (int i = 0; i < record.Count; i++)
                {
                    if (record[i].Kind == '{' && !IsNaming(record, i))
                    {
                        record[i] = new Token { Kind = '{', Whole = values.Count };
                        values.Add(null);
                    }
                }

                for (int i = 0; i < record.Count; i++)
                {
                    if (record[i].Kind == '{' && !IsNaming(record, i))
                    {
                        int close = Close(record, i);

                        if (close < 0)
                        {
                            return false;
                        }

                        values[(int)record[i].Whole] = record.GetRange(i, close - i + 1);
                    }
                }

                int at = CoedgeCurve(record);

                if (at >= 0)
                {
                    record.RemoveRange(at, record.Count - at);
                }
            }

            var numbers = new Dictionary<long, long>();
            long next = 0;

            foreach (List<Token> record in records)
            {
                for (int i = 0; i < record.Count; i++)
                {
                    if (record[i].Kind != '{')
                    {
                        continue;
                    }

                    if (!IsNaming(record, i))
                    {
                        numbers[record[i].Whole] = next++;
                        record[i] = new Token { Kind = '{' };
                        continue;
                    }

                    long named = i + 2 < record.Count ? record[i + 2].Whole : -1;

                    if (numbers.TryGetValue(named, out long now))
                    {
                        record[i + 2] = new Token { Kind = record[i + 2].Kind, Whole = now };
                    }
                    else if (named >= 0 && named < values.Count && i + 3 < record.Count && record[i + 3].Kind == '}')
                    {
                        // The subtype named was taken out with its coedge's curve: it stands here now, and is read again.
                        record.RemoveRange(i, 4);
                        record.InsertRange(i, values[(int)named]);
                        i--;
                    }
                    else
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>Where the curve after the values of a tolerant coedge begins (a 1 and the curve, or a 0 and no curve); -1 for none.</summary>
        private static int CoedgeCurve(List<Token> record)
        {
            if (NameOf(record) != "tcoedge-coedge")
            {
                return -1;
            }

            // r i r r r r r b r i r d d r, then the tail: i, N intcurve and the curve.
            int at = FirstValue(record) + 14;
            return
                at + 1 < record.Count
                && record[at].Kind == 'i'
                && (record[at + 1].Text == "intcurve" || record[at + 1].Text == "null_curve")
                ? at
                : -1;
        }

        /// <summary>Whether the brace at <paramref name="open"/> names a subtype before it (<c>ref 4</c>) and holds none.</summary>
        private static bool IsNaming(List<Token> record, int open) =>
            open + 1 < record.Count && record[open + 1].Text == "ref";

        private static string NameOf(List<Token> record)
        {
            var name = new StringBuilder();
            int first = FirstValue(record);

            for (int i = 0; i < first && i < record.Count; i++)
            {
                name.Append(i > 0 ? "-" : string.Empty).Append(record[i].Text);
            }

            return name.ToString();
        }

        /// <summary>
        /// Gives the records the numbers the form has and the version they come from has not, or takes out those it has not: a
        /// coedge's (a whole number after the face, in the SAB of R2013) and a vertex's (a whole number after its edge, from
        /// R2007). The number of a vertex that has none is that of the end it stands at, 0 at the start of its edge and 1 at the
        /// end of it, which AutoCAD writes for most; a vertex of a closed edge has 0, where AutoCAD gives 2 to the seam of a swept
        /// surface. ACIS 4.00 comes in as the records of R2004 (its vertices numbered 2 from R2007) and goes out as them less the
        /// header, the history and what is left of the edges (<c>Lower</c>). False where the version is one whose records are not
        /// known, and where the records are not laid out as those of the version are (a file cut short or broken): the body is
        /// then left out and named, and the drawing is written.
        /// </summary>
        private static bool Adjust(List<List<Token>> records, int from, AcisFormat to, bool cached, bool laws = false)
        {
            try
            {
                return Turn(records, from, to, cached, laws);
            }
            catch (Exception e)
                when (e is FormatException
                    || e is ArgumentException
                    || e is ArithmeticException
                    || e is IndexOutOfRangeException
                    || e is NullReferenceException
                )
            {
                return false;
            }
        }

        private static bool Turn(List<List<Token>> records, int from, AcisFormat to, bool cached, bool laws)
        {
            if (!IsKnownVersion(from) && from != Acis4Version)
            {
                return false;
            }

            // ACIS 4.00 was read as the records of R2004; a vertex it gives ASM later has no end known: AutoCAD writes 2 for it.
            bool fromAcis4 = from == Acis4Version;
            from = fromAcis4 ? 20800 : from;
            bool hadCoedge = from >= 21800;
            bool hadVertex = from >= 21200;
            int fromForm =
                from >= 21500 ? 2
                : from >= 21200 ? 1
                : 0;
            int toForm =
                to.Version >= 21500 ? 2
                : to.Version >= 21200 ? 1
                : 0;

            // A sweep or a loft of R2010's own kind: R2004 and R2007 read it as a solid of no volume. Where the caller takes the
            // surface that approximates it, that is written in its place; else there is no form (Splines), and the SAT of
            // R2010 stays.
            if (cached && fromForm == 2 && toForm < 2 && !Cached(records, to))
            {
                return false;
            }

            // A sweep along a law (a twist written as a formula, "-(0.052*X)") has no words in the text of R2010: AutoCAD 2021
            // saves such a solid with the surface it holds, to R2010 too. ToSat asks for that where the records do not print.
            if (laws)
            {
                if (!Cached(records, to))
                {
                    return false;
                }

                TolerantTails(records);
            }

            // A tolerant coedge of R2013 and later may end with the curve it runs along, which the SAT before them has not.
            if (hadCoedge && !to.CoedgeNumber && !DropCoedgeCurves(records))
            {
                return false;
            }

            if (fromForm < 2 && toForm == 2)
            {
                TolerantTails(records);
            }
            else if (fromForm == 2 && toForm < 2)
            {
                DropTolerantTails(records);
            }

            Dictionary<long, double> reach = fromForm != 0 && toForm == 0 ? Reach(records) : null;

            for (int i = 0; i < records.Count; i++)
            {
                List<Token> record = records[i];
                string name = NameOf(record);
                int v = FirstValue(record);

                if (fromAcis4 && (!SumToCylinder(record) || !TurnToSurface(record)))
                {
                    return false;
                }

                // AutoCAD 2021 refuses a drawing of R2004 or R2007 with a loft closed on itself turned from R2010's records.
                if (fromForm == 2 && toForm < 2 && record.Exists(t => t.Kind == 'N' && t.Text == "cl_loft_spl_sur"))
                {
                    return false;
                }

                if (fromForm != toForm && !Splines(record, fromForm, toForm, fromAcis4))
                {
                    return false;
                }

                if (hadCoedge != to.Binary && !LoftNumber(record, to.Binary))
                {
                    return false;
                }

                // The tolerance of a tolerant vertex of R2004 is -1 from R2007 on, where AutoCAD leaves it to be worked out again.
                if (name == "tvertex-vertex" && (fromForm == 0) != (toForm == 0))
                {
                    if (record[record.Count - 1].Kind != 'd')
                    {
                        return false;
                    }

                    double tolerance = record[record.Count - 1].Real;

                    // R2004 keeps the tolerance itself: how far the vertex's tolerant edges may be off, or those of the
                    // body where none ends at it.
                    if (toForm == 0 && !(tolerance > 0.0))
                    {
                        if (reach.Count == 0)
                        {
                            return false;
                        }

                        tolerance = (reach.TryGetValue(i, out double near) ? near : reach.Values.Max()) + 1E-10;
                    }

                    record[record.Count - 1] = new Token { Kind = 'd', Real = toForm == 0 ? tolerance : -1.0 };
                }

                // A tolerant coedge of R2007 and later ends with a pointer more than that of R2004.
                if (name == "tcoedge-coedge" && (fromForm == 0) != (toForm == 0))
                {
                    if (toForm == 0)
                    {
                        if (record[record.Count - 1].Kind != 'r')
                        {
                            return false;
                        }

                        record.RemoveAt(record.Count - 1);
                    }
                    else
                    {
                        record.Add(new Token { Kind = 'r', Whole = -1 });
                    }
                }

                // A tolerant coedge of R2013 and later ends in the curve it runs along, of no curve where it comes from an earlier
                // version, as AutoCAD 2021's SAVEAS writes it; without it AutoCAD 2021 gives a surface no area.
                if (name == "tcoedge-coedge" && !hadCoedge && to.CoedgeNumber)
                {
                    record.Add(new Token { Kind = 'i', Whole = 0 });
                    record.Add(new Token { Kind = 'N', Text = "null_curve" });
                }

                if ((name == "coedge" || name == "tcoedge-coedge") && hadCoedge != to.CoedgeNumber)
                {
                    // r i r r r r r b r [i] r: the number stands after the face (the pointer after the flag).
                    if (record.Count <= v + 9 || record[v + 7].Kind != 'b' || record[v + 8].Kind != 'r')
                    {
                        return false;
                    }

                    if (hadCoedge)
                    {
                        if (record[v + 9].Kind != 'i')
                        {
                            return false;
                        }

                        record.RemoveAt(v + 9);
                    }
                    else
                    {
                        record.Insert(v + 9, new Token { Kind = 'i', Whole = 0 });
                    }
                }
                else if (name == "vertedge-sys-attrib" && hadVertex != to.VertexNumber)
                {
                    if (!EdgeEnds(records, record, hadVertex, fromAcis4))
                    {
                        return false;
                    }
                }
                else if ((name == "vertex" || name == "tvertex-vertex") && hadVertex != to.VertexNumber)
                {
                    // r i r r [i] r: the number stands after the edge.
                    if (record.Count <= v + 4 || record[v + 3].Kind != 'r')
                    {
                        return false;
                    }

                    if (hadVertex)
                    {
                        if (record[v + 4].Kind != 'i')
                        {
                            return false;
                        }

                        record.RemoveAt(v + 4);
                    }
                    else
                    {
                        record.Insert(
                            v + 4,
                            new Token
                            {
                                Kind = 'i',
                                Whole = fromAcis4 ? 2 : EndOf(records, i, record[v + 3].Whole, name == "vertex"),
                            }
                        );
                    }
                }
            }

            // ACIS 4.00 is the form of R2004 without the history, the header and what is left of the edges.
            if (fromAcis4 && toForm == 2)
            {
                Dated(records);
            }

            return to.Version != Acis4Version || Lower(records);
        }

        /// <summary>
        /// Gives the splines of a record the form of another version of the modeler, one step at a time: R2004 (0), R2007 (1) and
        /// R2010 and later (2) each name and hold the curves and surfaces of a spline their own way. False where a spline of the
        /// record has no form in the other version that is known (a loft or a sweep of R2010's own kind turned back).
        /// </summary>
        private static bool Splines(List<Token> record, int from, int to, bool fromAcis4)
        {
            if (!record.Exists(t => t.Kind == '{'))
            {
                return true;
            }

            if (from == 2 && to < 2 && record.Exists(IsSweepOrLoft))
            {
                return false;
            }

            for (; from < to; from++)
            {
                if (from == 0 ? !Step(record, true) : !Numbers(record, true))
                {
                    return false;
                }
            }

            for (; from > to; from--)
            {
                if (from == 2 ? !Numbers(record, false) : !Step(record, false))
                {
                    return false;
                }
            }

            return true;
        }

        // What the tolerant edges and vertices of R2010 end with beyond those of R2007, as AutoCAD 2021's SAVEAS adds it: the
        // version of its tolerance (21301) after an edge's, and on a vertex its tolerance twice, the greatest of its edges'
        // and 1E-10. Without them AutoCAD 2021 reads a surface of R2007 in a drawing of R2018 with no area.
        private static void TolerantTails(List<List<Token>> records)
        {
            Dictionary<long, double> reach = Reach(records);

            foreach (List<Token> record in records)
            {
                if (NameOf(record) == "tedge-edge" && record.Count > 0 && record[record.Count - 1].Kind == 'd')
                {
                    record.Add(new Token { Kind = 'i', Whole = 21301 });
                }
            }

            // A tolerant vertex where no tolerant edge ends (its own edges exact) has the two as well, of the greatest of the
            // body's: left without them, the DWG of R2010 is one AutoCAD 2021 does not open (modeling error 75007).
            double most = reach.Count > 0 ? reach.Values.Max() : 1E-6;

            for (int i = 0; i < records.Count; i++)
            {
                List<Token> vertex = records[i];

                // A vertex that has its two already ends in three reals.
                if (
                    NameOf(vertex) != "tvertex-vertex"
                    || (
                        vertex.Count > 2 && vertex[vertex.Count - 2].Kind == 'd' && vertex[vertex.Count - 3].Kind == 'd'
                    )
                )
                {
                    continue;
                }

                double tolerance = (reach.TryGetValue(i, out double near) ? near : most) + 1E-10;

                for (int k = 0; k < 2; k++)
                {
                    vertex.Add(new Token { Kind = 'd', Real = tolerance });
                }
            }
        }

        // The greatest tolerance of the tolerant edges that begin or end at each vertex, by the number of its record.
        private static Dictionary<long, double> Reach(List<List<Token>> records)
        {
            var reach = new Dictionary<long, double>();

            foreach (List<Token> record in records)
            {
                if (NameOf(record) != "tedge-edge" || record.Count == 0 || record[record.Count - 1].Kind != 'd')
                {
                    continue;
                }

                double tolerance = record[record.Count - 1].Real;
                List<Token> named = record.FindAll(x => x.Kind == 'r');

                // The edge's pointers: its attribute, its owner, the vertices it begins and ends at, its coedge and its curve.
                for (int k = 2; k < 4 && k < named.Count; k++)
                {
                    reach[named[k].Whole] = reach.TryGetValue(named[k].Whole, out double was)
                        ? Math.Max(was, tolerance)
                        : tolerance;
                }
            }

            return reach;
        }

        // Takes off what TolerantTails adds, going below R2010, as AutoCAD 2021's SAVEAS to R2007 and R2004 does.
        private static void DropTolerantTails(List<List<Token>> records)
        {
            foreach (List<Token> record in records)
            {
                string name = NameOf(record);
                int n = record.Count;

                if (name == "tedge-edge" && n > 1 && record[n - 1].Kind == 'i' && record[n - 2].Kind == 'd')
                {
                    record.RemoveAt(n - 1);
                }
                else if (
                    name == "tvertex-vertex"
                    && n > 2
                    && record[n - 1].Kind == 'd'
                    && record[n - 2].Kind == 'd'
                    && record[n - 3].Kind == 'd'
                )
                {
                    record.RemoveRange(n - 2, 2);
                }
            }
        }

        private static bool IsSweepOrLoft(Token token) =>
            token.Kind == 'N'
            && (token.Text == "sweep_sur" || token.Text == "loft_spl_sur" || token.Text == "cl_loft_spl_sur");

        /// <summary>
        /// Writes each sweep and loft of the records going below R2010 as the exact spline surface it holds. A record names a
        /// subtype before it by its number (<c>ref 4</c>), those within others counted, and a sweep takes the curves of its
        /// profile and path with it: the numbers after it are given again, and a curve that is gone is written whole where it
        /// is named first (AutoCAD 2021 ends on opening a drawing whose numbers name another subtype). False where a sweep or
        /// a loft holds no surface, or a number names nothing before it.
        /// </summary>
        private static bool Cached(List<List<Token>> records, AcisFormat to)
        {
            if (!records.Exists(record => record.Exists(IsSweepOrLoft)))
            {
                return true;
            }

            // Each brace that opens a subtype holds its number until the numbers are given again.
            long count = 0;

            foreach (List<Token> record in records)
            {
                for (int i = 0; i + 1 < record.Count; i++)
                {
                    if (record[i].Kind == '{' && record[i + 1].Text != "ref")
                    {
                        record[i] = new Token { Kind = '{', Whole = count++ };
                    }
                }
            }

            var gone = new Dictionary<long, List<Token>>();
            double fit = 0.0;

            bool flagged = to.Version >= 21500;

            if (!records.TrueForAll(record => Cached(record, flagged, gone, ref fit)))
            {
                return false;
            }

            var numbers = new Dictionary<long, long>();

            foreach (List<Token> record in records)
            {
                for (int i = 0; i + 2 < record.Count; i++)
                {
                    if (record[i].Kind != '{')
                    {
                        continue;
                    }

                    if (record[i + 1].Text != "ref")
                    {
                        numbers[record[i].Whole] = numbers.Count;
                        continue;
                    }

                    long named = record[i + 2].Whole;

                    if (numbers.TryGetValue(named, out long number))
                    {
                        record[i + 2] = new Token { Kind = 'i', Whole = number };
                    }
                    else if (gone.TryGetValue(named, out List<Token> curve))
                    {
                        // The brace, the word, the number and the closing brace: the curve in their place is read next.
                        record.RemoveRange(i, 4);
                        record.InsertRange(i--, curve);
                    }
                    else
                    {
                        return false;
                    }
                }
            }

            // ACIS 4.00 has no tolerant edges.
            if (to.Version != Acis4Version)
            {
                Loosen(records, fit, to.Version < 21200);
            }

            return true;
        }

        /// <summary>
        /// Writes each sweep and loft of a record going below R2010, which have no such surfaces, as the exact spline
        /// surface they hold, as AutoCAD 2021 saves them down: the surface that approximates them, its lists and its own
        /// bounds. False where one holds no surface. The subtypes that go with it are put in <paramref name="gone"/> by number, and
        /// <paramref name="fit"/> is raised to how far the surface may be from the sweep or loft.
        /// </summary>
        private static bool Cached(List<Token> record, bool flagged, Dictionary<long, List<Token>> gone, ref double fit)
        {
            if (!CachedOffsetCurves(record, flagged))
            {
                return false;
            }

            for (int i = 0; i + 1 < record.Count; i++)
            {
                if (record[i].Kind != '{' || record[i + 1].Kind != 'N' || !IsSweepOrLoft(record[i + 1]))
                {
                    continue;
                }

                int close = Close(record, i);
                int depth = 0;
                int surface = -1;

                // The surface is the last full spline between the subtype's own braces.
                for (int at = i; at < close; at++)
                {
                    depth +=
                        record[at].Kind == '{' ? 1
                        : record[at].Kind == '}' ? -1
                        : 0;

                    if (
                        depth == 1
                        && record[at].Kind == 'N'
                        && (record[at].Text == "nubs" || record[at].Text == "nurbs")
                        && record[at - 1].Kind == 'e'
                    )
                    {
                        surface = at;
                    }
                }

                if (surface < 0 || !KnotBounds(record, surface, out List<Token> _, out int end))
                {
                    return false;
                }

                fit = Math.Max(fit, record[end - 1].Real);

                for (int list = 0; list < 6; list++)
                {
                    if (end >= close || record[end].Kind != 'i')
                    {
                        return false;
                    }

                    end += 1 + (int)record[end].Whole;
                }

                // The number of the surface, the spline with its lists, four bounds that are set and the closing word.
                var exact = record.GetRange(surface - 1, end - surface + 1);
                exact.Insert(0, new Token { Kind = 'i', Whole = 22600 });

                // The exact surface of R2010 holds a flag more, before its bounds.
                if (flagged)
                {
                    exact.Add(new Token { Kind = 'b', Whole = 0 });
                }

                foreach (double none in new[] { 1.0, 0.0, 1.0, 0.0 })
                {
                    exact.Add(new Token { Kind = 'b', Whole = 1 });
                    exact.Add(new Token { Kind = 'd', Real = none });
                }

                exact.Add(new Token { Kind = 'e' });

                for (int at = i + 2; at < close; at++)
                {
                    if (record[at].Kind == '{' && record[at + 1].Text != "ref")
                    {
                        gone[record[at].Whole] = record.GetRange(at, Close(record, at) - at + 1);
                    }
                }

                record.RemoveRange(i + 2, close - i - 2);
                record.InsertRange(i + 2, exact);
                record[i + 1] = new Token { Kind = 'N', Text = "exact_spl_sur" };
            }

            return true;
        }

        // An edge that is an offset curve (the rim of a sweep along a law) has no words of its own either: it goes as the exact
        // spline curve it holds, what says how it was offset taken off. False where it is not laid out as one of no surfaces.
        private static bool CachedOffsetCurves(List<Token> record, bool flagged)
        {
            for (int i = 0; i + 1 < record.Count; i++)
            {
                if (record[i].Kind != '{' || record[i + 1].Kind != 'N' || record[i + 1].Text != "offset_int_cur")
                {
                    continue;
                }

                int close = Close(record, i);
                int nulls = record.FindIndex(i, close - i, t => t.Kind == 'N' && t.Text == "nullbs");

                // null_surface null_surface nullbs nullbs, the two bounds, three counts of discontinuities and one whole number
                // more.
                if (
                    nulls < 2
                    || nulls + 7 >= close
                    || record[nulls - 1].Text != "null_surface"
                    || record[nulls - 2].Text != "null_surface"
                    || record[nulls + 1].Text != "nullbs"
                    || record.GetRange(nulls + 2, 2).Exists(t => t.Kind != 'b')
                    || record.GetRange(nulls + 4, 4).Exists(t => t.Kind != 'i' || t.Whole != 0)
                    || record.GetRange(nulls + 8, close - nulls - 8).Exists(t => t.Kind == '{')
                )
                {
                    return false;
                }

                record.RemoveRange(nulls + 8, close - nulls - 8);
                var bounds = new List<Token>
                {
                    new Token { Kind = 'b' },
                    new Token { Kind = 'b' },
                };

                // The exact curve of R2010 says after its bounds that it is extended at neither end.
                if (flagged)
                {
                    bounds.AddRange(
                        new[]
                        {
                            new Token { Kind = 'e' },
                            new Token { Kind = 'e' },
                        }
                    );
                }

                record.InsertRange(nulls + 8, bounds);
                record[i + 1] = new Token { Kind = 'N', Text = "exact_int_cur" };
            }

            return true;
        }

        /// <summary>
        /// Makes each edge that lies off the surface of a face, where that only comes near the sweep or loft it was, a tolerant
        /// one with its coedges and vertices, as AutoCAD 2021 does: the lower part of a pipe along a helix cut off by a box is
        /// else the whole pipe, with nothing said. The tolerance is how far the edge is off, at most the fit of the surface: the
        /// circles of a loft of three are 5.0E-4 and 6.3E-4 off (3.7E-4 and 4.6E-4 in AutoCAD's own save). An edge within 1E-6,
        /// the tolerance of the data, stays as it is.
        /// R2004 gives a tolerant vertex its tolerance (<paramref name="measured"/>), later versions work it out again (-1).
        /// </summary>
        private static void Loosen(List<List<Token>> records, double fit, bool measured)
        {
            // Of a coedge the edge is the fourth pointer past the history; of an edge the vertices are the first and the second.
            byte[] sab = Encode(
                records,
                AcisFormat.For("AC1032"),
                2,
                "-",
                "-",
                "-",
                new List<double> { 1.0, 1E-6, 1E-10 }
            );
            AcisFrame frame = sab == null ? null : AcisReader.FrameFromSab(sab);
            var edges = new double[records.Count];
            var vertices = new double[records.Count];

            foreach (AcisFrameFace face in frame?.Faces ?? new List<AcisFrameFace>())
            {
                if (!(face.Surface is AcisSplineSurface surface))
                {
                    continue;
                }

                foreach (AcisCoedge coedge in face.Loops.SelectMany(loop => loop))
                {
                    int edge = coedge.Edge.Record;

                    if (coedge.Edge.Piece != null && NameOf(records[edge]) == "edge")
                    {
                        edges[edge] = Math.Max(edges[edge], Math.Min(fit, Off(coedge.Edge.Piece, surface)));
                    }
                }
            }

            for (int i = 0; i < records.Count; i++)
            {
                List<Token> record = records[i];
                int v = FirstValue(record);

                if (NameOf(record) == "coedge" && edges[(int)record[v + 6].Whole] > 1E-6)
                {
                    // The parameters of the edge, negated where the coedge runs against it, and a pointer to nothing.
                    List<Token> edge = records[(int)record[v + 6].Whole];
                    int e = FirstValue(edge);
                    bool against = record[v + 7].Whole != 0;
                    record.Add(new Token { Kind = 'd', Real = against ? -edge[e + 6].Real : edge[e + 4].Real });
                    record.Add(new Token { Kind = 'd', Real = against ? -edge[e + 4].Real : edge[e + 6].Real });
                    record.Add(new Token { Kind = 'r', Whole = -1 });
                    record.Insert(0, new Token { Kind = 'n', Text = "tcoedge" });
                }
                else if (edges[i] > 1E-6)
                {
                    vertices[(int)record[v + 3].Whole] = Math.Max(vertices[(int)record[v + 3].Whole], edges[i]);
                    vertices[(int)record[v + 5].Whole] = Math.Max(vertices[(int)record[v + 5].Whole], edges[i]);
                }
            }

            for (int i = 0; i < records.Count; i++)
            {
                double off = Math.Max(edges[i], vertices[i]);

                if (off > 1E-6)
                {
                    bool edge = edges[i] > 1E-6;
                    records[i].Add(new Token { Kind = 'd', Real = edge || measured ? off : -1.0 });
                    records[i].Insert(0, new Token { Kind = 'n', Text = edge ? "tedge" : "tvertex" });
                }
            }
        }

        // How far an edge comes off a surface, at the places of it that are looked at.
        private static double Off(AcisPiece edge, AcisSurface surface)
        {
            const int Places = 64;
            double off = 0.0;
            double u = 0.0;
            double v = 0.0;

            for (int i = 0; i <= Places; i++)
            {
                AcisVec point = edge.At(edge.T0 + (edge.T1 - edge.T0) * i / Places);
                surface.TryParam(point, ref u, ref v);
                off = Math.Max(off, point.DistanceTo(surface.Point(u, v)));
            }

            return off;
        }

        /// <summary>
        /// Between the SAT of R2010 and before and the SAB of R2013 and later: the surface of a loft (<c>loft_spl_sur</c>) holds
        /// one whole number more in the SAB, a nought after the whole number that follows its four flags and before the word
        /// that says its spline is full (<c>F F F F 1 full nubs</c> is <c>F F F F 1 0 full nubs</c>). False where the surface is
        /// not laid out that way.
        /// </summary>
        private static bool LoftNumber(List<Token> record, bool put)
        {
            for (int i = 0; i + 1 < record.Count; i++)
            {
                if (record[i].Kind != '{' || record[i + 1].Kind != 'N' || record[i + 1].Text != "loft_spl_sur")
                {
                    continue;
                }

                int close = Close(record, i);
                int at = close - 1;

                // The last spline surface before the end of the loft: its word, the word before it that says it is full, then
                // the whole number, and before that either the number that is not new or the last of the four flags.
                while (at > i + 4 && !(record[at].Kind == 'N' && record[at - 1].Kind == 'e'))
                {
                    at--;
                }

                if (
                    close < 0
                    || at <= i + 4
                    || record[at - 2].Kind != 'i'
                    || (record[at - 3].Kind != 'i' && record[at - 3].Kind != 'b')
                )
                {
                    return false;
                }

                bool has = record[at - 3].Kind == 'i';

                if (put && !has)
                {
                    record.Insert(at - 1, new Token { Kind = 'i', Whole = 0 });
                }
                else if (!put && has)
                {
                    record.RemoveAt(at - 2);
                }
            }

            return true;
        }

        /// <summary>The index of the closing brace of the subtype that opens at <paramref name="open"/>; -1 where it has none.</summary>
        private static int Close(List<Token> record, int open)
        {
            int depth = 0;

            for (int i = open; i < record.Count; i++)
            {
                depth +=
                    record[i].Kind == '{' ? 1
                    : record[i].Kind == '}' ? -1
                    : 0;

                if (depth == 0)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>The index where the last <paramref name="bounds"/> bounds before <paramref name="close"/> begin (an I, or an F and its value each); -1 where they are not there.</summary>
        private static int BoundsAt(List<Token> record, int close, int bounds)
        {
            int at = close;

            for (int n = 0; n < bounds; n++)
            {
                if (at >= 2 && record[at - 1].Kind == 'd' && record[at - 2].Kind == 'b' && record[at - 2].Whole == 1)
                {
                    at -= 2;
                }
                else if (at >= 1 && record[at - 1].Kind == 'b' && record[at - 1].Whole == 0)
                {
                    at -= 1;
                }
                else
                {
                    return -1;
                }
            }

            return at;
        }

        /// <summary>
        /// Between the forms of R2004 and R2007: the names of the exact curve and surface and the parametric curve of intersection
        /// change (exactcur, exactsur, parcur, exppc to exact_int_cur, exact_spl_sur, par_int_cur, exp_par_cur), the first and the
        /// third hold a whole number of nought before what they ended with, as a curve of intersection of two surfaces (surfintcur,
        /// int_int_cur) holds one at its end, the surface the number 22600 at its head and a
        /// word that says it is unextended at its tail, and a helix (helixintcur, helix_int_cur) the axis it rises along and
        /// the two surfaces and two parameter curves it has none of. False for the others, whose forms are not known.
        /// </summary>
        private static bool Step(List<Token> record, bool up)
        {
            for (int i = 0; i + 1 < record.Count; i++)
            {
                if (record[i].Kind != '{' || record[i + 1].Kind != 'N')
                {
                    continue;
                }

                int close = Close(record, i);
                string name = record[i + 1].Text;

                if (close < 0)
                {
                    return false;
                }

                // The form of R2004 is the one named in either direction: its own going up, the one of R2007 turned back going down.
                switch (up ? name : Old(name))
                {
                    case "exactcur":
                    {
                        int at = BoundsAt(record, close, 2);

                        if (at < 0 || (!up && (at < 1 || record[at - 1].Kind != 'i')))
                        {
                            return false;
                        }

                        if (up)
                        {
                            record.Insert(at, new Token { Kind = 'i', Whole = 0 });
                        }
                        else
                        {
                            record.RemoveAt(at - 1);
                        }

                        break;
                    }
                    case "parcur":
                    {
                        int at = close - 1;

                        if (record[at].Kind != 'b' || (!up && (at < 1 || record[at - 1].Kind != 'i')))
                        {
                            return false;
                        }

                        if (up)
                        {
                            record.Insert(at, new Token { Kind = 'i', Whole = 0 });
                        }
                        else
                        {
                            record.RemoveAt(at - 1);
                        }

                        break;
                    }
                    case "exactsur":
                        if (up)
                        {
                            record.Insert(close, new Token { Kind = 'e', Whole = 0 });
                            record.Insert(i + 2, new Token { Kind = 'i', Whole = 22600 });
                        }
                        else if (record[i + 2].Kind != 'i' || record[close - 1].Kind != 'e')
                        {
                            return false;
                        }
                        else
                        {
                            record.RemoveAt(close - 1);
                            record.RemoveAt(i + 2);
                        }

                        break;
                    case "exppc":
                        break;
                    case "cylsur":
                    case "sumsur":
                    case "rotsur":
                        if (up)
                        {
                            record.Insert(i + 2, new Token { Kind = 'i', Whole = 22600 });
                        }
                        else if (record[i + 2].Kind != 'i')
                        {
                            return false;
                        }
                        else
                        {
                            record.RemoveAt(i + 2);
                        }

                        break;
                    case "helixintcur":
                        if (up)
                        {
                            // The range, the center, the radii, the rise of a turn and the taper: the axis runs along the rise.
                            double[] rise = close < 3 ? null : record[close - 2].Triple;
                            double length =
                                rise == null
                                    ? 0.0
                                    : Math.Sqrt(rise[0] * rise[0] + rise[1] * rise[1] + rise[2] * rise[2]);

                            // A flat spiral does not say which way its axis points.
                            if (!(length > 0.0) || double.IsInfinity(length))
                            {
                                return false;
                            }

                            record.Insert(
                                close++,
                                new Token
                                {
                                    Kind = 'V',
                                    Triple = new[] { rise[0] / length, rise[1] / length, rise[2] / length },
                                }
                            );

                            foreach (string none in NoSides)
                            {
                                record.Insert(close++, new Token { Kind = 'N', Text = none });
                            }

                            break;
                        }

                        for (int n = NoSides.Length - 1; n >= 0; n--)
                        {
                            // A helix that lies on a surface has no form known in R2004.
                            if (record[--close].Kind != 'N' || record[close].Text != NoSides[n])
                            {
                                return false;
                            }

                            record.RemoveAt(close);
                        }

                        if (record[close - 1].Kind != 'V')
                        {
                            return false;
                        }

                        record.RemoveAt(close - 1);
                        break;
                    case "surfintcur":
                        // A curve where two surfaces cross ends in a whole number of nought from R2007 on.
                        if (up)
                        {
                            record.Insert(close, new Token { Kind = 'i', Whole = 0 });
                        }
                        else if (record[close - 1].Kind != 'i')
                        {
                            return false;
                        }
                        else
                        {
                            record.RemoveAt(close - 1);
                        }

                        break;
                }

                record[i + 1] = new Token { Kind = 'N', Text = up ? Newer(name) : Old(name) };
            }

            return true;
        }

        // What a helix of R2007 on ends with: the surfaces and the parameter curves of an intersection, none of which it has.
        private static readonly string[] NoSides = { "null_surface", "null_surface", "nullbs", "nullbs" };

        /// <summary>The name of a subtype of R2004 in R2007 and later; the name itself where it has no other.</summary>
        private static string Newer(string name)
        {
            switch (name)
            {
                case "exactcur":
                    return "exact_int_cur";
                case "exactsur":
                    return "exact_spl_sur";
                case "parcur":
                    return "par_int_cur";
                case "exppc":
                    return "exp_par_cur";
                case "surfintcur":
                    return "int_int_cur";
                case "helixintcur":
                    return "helix_int_cur";
                case "cylsur":
                    return "cyl_spl_sur";
                case "sumsur":
                    return "sum_spl_sur";
                case "rotsur":
                    return "rot_spl_sur";
                default:
                    return name;
            }
        }

        /// <summary>The name of a subtype of R2007 and later in R2004; the name itself where it has no other.</summary>
        private static string Old(string name)
        {
            switch (name)
            {
                case "exact_int_cur":
                    return "exactcur";
                case "exact_spl_sur":
                    return "exactsur";
                case "par_int_cur":
                    return "parcur";
                case "exp_par_cur":
                    return "exppc";
                case "int_int_cur":
                    return "surfintcur";
                case "helix_int_cur":
                    return "helixintcur";
                case "cyl_spl_sur":
                    return "cylsur";
                case "sum_spl_sur":
                    return "sumsur";
                case "rot_spl_sur":
                    return "rotsur";
                default:
                    return name;
            }
        }

        /// <summary>
        /// The place before the four bounds that end a surface whose closing brace is at <paramref name="end"/>, past the word
        /// that says it is unextended: each bound is a flag, with its real where it has one. Negative where they are not there.
        /// </summary>
        private static int BeforeBounds(List<Token> record, int end)
        {
            int at = end - 1;

            if (at >= 0 && record[at].Kind == 'e')
            {
                at--;
            }

            for (int bound = 0; bound < 4; bound++)
            {
                if (at >= 0 && record[at].Kind == 'd')
                {
                    at--;
                }

                if (at < 0 || record[at].Kind != 'b')
                {
                    return -1;
                }

                at--;
            }

            return at;
        }

        /// <summary>
        /// Between the forms of R2007 and R2010: the curves of intersection of the exact, interpolated and parametric kinds and
        /// the helices carry the number of their version after their name (22600), which in a helix of R2007 makes AutoCAD 2021
        /// refuse the file, and the exact curve two words that say it is unextended before its closing brace.
        /// </summary>
        private static bool Numbers(List<Token> record, bool put)
        {
            for (int i = 0; i + 1 < record.Count; i++)
            {
                if (record[i].Kind != '{' || record[i + 1].Kind != 'N')
                {
                    continue;
                }

                string name = record[i + 1].Text;

                if (name == "cyl_spl_sur" || name == "sum_spl_sur" || name == "rot_spl_sur")
                {
                    // R2010 ends the surface of a cylinder swept along a curve, of an oblique extrusion and of a revolved spline with
                    // a flag, F, before its closing brace.
                    int end = Close(record, i);

                    if (end < 0)
                    {
                        return false;
                    }

                    bool flagged = record[end - 1].Kind == 'b';

                    if (put && !flagged)
                    {
                        record.Insert(end, new Token { Kind = 'b', Whole = 0 });
                    }
                    else if (!put && flagged)
                    {
                        record.RemoveAt(end - 1);
                    }

                    continue;
                }

                if (name == "exact_spl_sur")
                {
                    // An exact spline surface of R2010 has a flag before its four bounds, which R2007 has not.
                    int end = Close(record, i);
                    int at = end < 0 ? -1 : BeforeBounds(record, end);

                    if (at >= 0 && put != (record[at].Kind == 'b'))
                    {
                        if (put)
                        {
                            record.Insert(at + 1, new Token { Kind = 'b', Whole = 0 });
                        }
                        else
                        {
                            record.RemoveAt(at);
                        }
                    }

                    continue;
                }

                if (
                    name != "exact_int_cur"
                    && name != "int_int_cur"
                    && name != "par_int_cur"
                    && name != "helix_int_cur"
                )
                {
                    continue;
                }

                bool has = i + 2 < record.Count && record[i + 2].Kind == 'i';

                if (put && !has)
                {
                    record.Insert(i + 2, new Token { Kind = 'i', Whole = 22600 });
                }
                else if (!put && has)
                {
                    record.RemoveAt(i + 2);
                }

                if (name == "par_int_cur")
                {
                    // A parametric curve ends in a flag more from R2010 (its surface's side, then a nought) than in R2007.
                    int end = Close(record, i);

                    if (end < 2)
                    {
                        return false;
                    }

                    bool flagged = record[end - 1].Kind == 'b' && record[end - 2].Kind == 'b';

                    if (put && !flagged)
                    {
                        record.Insert(end, new Token { Kind = 'b', Whole = 0 });
                    }
                    else if (!put && flagged)
                    {
                        record.RemoveAt(end - 1);
                    }
                }

                if (name != "exact_int_cur")
                {
                    continue;
                }

                int close = Close(record, i);

                if (close < 0)
                {
                    return false;
                }

                if (put)
                {
                    if (record[close - 1].Kind != 'e')
                    {
                        record.Insert(close, new Token { Kind = 'e', Whole = 0 });
                        record.Insert(close, new Token { Kind = 'e', Whole = 0 });
                    }
                }
                else
                {
                    for (int n = 0; n < 2 && record[close - 1].Kind == 'e'; n++)
                    {
                        record.RemoveAt(close - 1);
                        close--;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Gives the attribute that a vertex touching other edges carries (<c>vertedge-sys-attrib</c>) the form of the other
        /// version, or takes it out: r i r r r i, the vertex and the count of its edges, then each edge by a pointer, and from
        /// R2007 a whole number after each pointer, the end of the edge the vertex stands at (2 where there is no edge, and
        /// where ACIS 4.00 gave the edges, which does not tell it). False where the record is not of that form.
        /// </summary>
        private static bool EdgeEnds(List<List<Token>> records, List<Token> record, bool remove, bool fromAcis4)
        {
            int v = FirstValue(record);
            int step = remove ? 2 : 1;

            if (record.Count <= v + 5 || record[v + 4].Kind != 'r' || record[v + 5].Kind != 'i')
            {
                return false;
            }

            long count = record[v + 5].Whole;

            if (count < 0 || count > record.Count || record.Count != v + 6 + count * step)
            {
                return false;
            }

            for (int edge = (int)count - 1; edge >= 0; edge--)
            {
                int at = v + 6 + edge * step;

                if (record[at].Kind != 'r')
                {
                    return false;
                }

                if (remove)
                {
                    if (record[at + 1].Kind != 'i')
                    {
                        return false;
                    }

                    record.RemoveAt(at + 1);
                }
                else
                {
                    long pointer = record[at].Whole;
                    long end = fromAcis4 || pointer < 0 ? 2 : EndOf(records, (int)record[v + 4].Whole, pointer, false);
                    record.Insert(at + 1, new Token { Kind = 'i', Whole = end });
                }
            }

            return true;
        }

        /// <summary>
        /// The number of a vertex: 0 where it opens the edge its record names, 1 where it closes it; where the edge is closed 0, and 2
        /// where another edge ends there too (the seam of a surface swept along a curve, which the closed edge of its profile meets). Only a plain vertex has it: a tolerant one has 0. A plain vertex that names no edge has 2.
        /// </summary>
        private static long EndOf(List<List<Token>> records, int vertex, long edge, bool plain)
        {
            if (edge < 0)
            {
                // A vertex no edge names (the point where a solid touches itself): AutoCAD writes 2, as for the seam.
                return plain ? 2 : 0;
            }

            if (edge >= records.Count)
            {
                return 0;
            }

            List<Token> record = records[(int)edge];
            int v = FirstValue(record);
            string name = NameOf(record);

            if ((name != "edge" && name != "tedge-edge") || record.Count <= v + 5)
            {
                return 0;
            }

            if (record[v + 3].Whole == vertex && record[v + 5].Whole == vertex)
            {
                return plain && MeetsSeam(records, vertex, edge) ? 2 : 0;
            }

            return record[v + 3].Whole != vertex && record[v + 5].Whole == vertex ? 1 : 0;
        }

        /// <summary>Whether an edge other than <paramref name="edge"/> starts or ends at the vertex.</summary>
        private static bool MeetsSeam(List<List<Token>> records, int vertex, long edge)
        {
            for (int i = 0; i < records.Count; i++)
            {
                List<Token> other = records[i];
                int v = FirstValue(other);
                string name = NameOf(other);

                if (
                    i != edge
                    && (name == "edge" || name == "tedge-edge")
                    && other.Count > v + 5
                    && (other[v + 3].Whole == vertex || other[v + 5].Whole == vertex)
                )
                {
                    return true;
                }
            }

            return false;
        }

        #endregion

        #region Writing the SAB

        /// <summary>The SAB of the records and the head given: the tag of each value, the end of each record, the name of the end of the data.</summary>
        private static byte[] Encode(
            List<List<Token>> records,
            AcisFormat form,
            int roots,
            string product,
            string modeler,
            string date,
            List<double> reals
        )
        {
            var bytes = new List<byte>(
                Encoding.ASCII.GetBytes(form.Version >= 22000 ? "ASM BinaryFile4" : "ACIS BinaryFile")
            );
            Put(bytes, form.Version);
            Put(bytes, 0);
            Put(bytes, roots);
            Put(bytes, form.Flags);
            PutText(bytes, product);
            PutText(bytes, modeler);
            PutText(bytes, date);

            foreach (double real in reals)
            {
                bytes.Add(0x06);
                bytes.AddRange(BitConverter.GetBytes(real));
            }

            foreach (List<Token> record in records)
            {
                foreach (Token token in record)
                {
                    switch (token.Kind)
                    {
                        case 'i':
                            bytes.Add(0x04);
                            Put(bytes, (int)token.Whole);
                            break;
                        case 'L':
                            bytes.Add(0x17);
                            bytes.AddRange(BitConverter.GetBytes(token.Whole));
                            break;
                        case 'r':
                            bytes.Add(0x0C);
                            Put(bytes, (int)token.Whole);
                            break;
                        case 'e':
                            bytes.Add(0x15);
                            Put(bytes, (int)token.Whole);
                            break;
                        case 'd':
                            bytes.Add(0x06);
                            bytes.AddRange(BitConverter.GetBytes(token.Real));
                            break;
                        case 'P':
                        case 'V':
                            bytes.Add(token.Kind == 'P' ? (byte)0x13 : (byte)0x14);

                            foreach (double value in token.Triple)
                            {
                                bytes.AddRange(BitConverter.GetBytes(value));
                            }

                            break;
                        case 's':
                            PutText(bytes, token.Text);
                            break;
                        case 'N':
                        case 'n':
                            if (token.Text.Length > byte.MaxValue)
                            {
                                return null;
                            }

                            bytes.Add(token.Kind == 'N' ? (byte)0x0D : (byte)0x0E);
                            bytes.Add((byte)token.Text.Length);
                            bytes.AddRange(Encoding.ASCII.GetBytes(token.Text));
                            break;
                        case 'b':
                            bytes.Add(token.Whole != 0 ? (byte)0x0A : (byte)0x0B);
                            break;
                        case '{':
                            bytes.Add(0x0F);
                            break;
                        case '}':
                            bytes.Add(0x10);
                            break;
                    }
                }

                bytes.Add(0x11);
            }

            // The data of R2004 to R2010 ends in the name of ACIS, that of R2013 and later in the name of ASM.
            foreach (string part in new[] { "End", "of", form.Version >= 21800 ? "ASM" : "ACIS", "data" })
            {
                bytes.Add(part == "data" ? (byte)0x0D : (byte)0x0E);
                bytes.Add((byte)part.Length);
                bytes.AddRange(Encoding.ASCII.GetBytes(part));
            }

            return bytes.ToArray();
        }

        private static void Put(List<byte> bytes, int value) => bytes.AddRange(BitConverter.GetBytes(value));

        /// <summary>A text: tag 0x07 (1-byte length), 0x08 (2-byte length), or 0x09 (4-byte length past 65535).</summary>
        private static void PutText(List<byte> bytes, string text)
        {
            if (text.Length < 256)
            {
                bytes.Add(0x07);
                bytes.Add((byte)text.Length);
            }
            else if (text.Length <= ushort.MaxValue)
            {
                bytes.Add(0x08);
                bytes.AddRange(BitConverter.GetBytes((ushort)text.Length));
            }
            else
            {
                bytes.Add(0x09);
                Put(bytes, text.Length);
            }

            bytes.AddRange(Encoding.ASCII.GetBytes(text));
        }

        #endregion
    }
}
