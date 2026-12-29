using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A field of a DXF file, as AutoCAD's <c>Field</c>: a FIELD of the OBJECTS section, the code AutoCAD evaluates to the words
    /// a text shows, kept in the extension dictionary of the object it belongs to, in its dictionary ACAD_FIELD, and reached by
    /// <see cref="DxfDBObject.GetField()"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A text with fields in it holds a text field, of the evaluator <c>_text</c>, whose code is the text with each field standing
    /// as <c>%&lt;\_FldIdx 0&gt;%</c>, <c>%&lt;\_FldIdx 1&gt;%</c> and on, the fields its children in that order (90 and 360). The
    /// TEXT that reads Drawn 27/10/2026, the date a field, has the text field of the code <c>Drawn %&lt;\_FldIdx 0&gt;%</c> and one
    /// child, of the evaluator AcVar and the code <c>\AcVar Date \f "dd/MM/yyyy"</c>, and its
    /// <see cref="DxfDBText.GetTextWithFieldCodes"/> gives <c>Drawn %&lt;\AcVar Date \f "dd/MM/yyyy"&gt;%</c>.
    /// </para>
    /// <para>
    /// The library does not evaluate a field: the words of the text are those AutoCAD wrote when it last evaluated it, and
    /// <see cref="GetStringValue"/> the value it kept. A field made in code, <c>new DxfField("Drawn %&lt;\\AcVar Date&gt;%", true)</c>,
    /// and given to a text by <see cref="DxfDBObject.SetField(DxfField)"/>, is written in the groups the DXF reference gives a
    /// FIELD, marked not evaluated (95 of 1) and to be evaluated whenever AutoCAD evaluates its fields (91 of 63), the text keeping
    /// its words until then. That layout has not been read by AutoCAD itself yet: the state (94 of 0), the empty value's flag
    /// (93 of 1) and, before R2007, the format (group 4 between 331 and 91, which libredwg reads in a DWG of that version and the
    /// library does not write) are the library's reading of the reference and of libredwg, to be checked on a drawing AutoCAD saved.
    /// </para>
    /// </remarks>
    public sealed class DxfField : DxfDBObject
    {
        // The evaluator of a text with fields in it.
        private const string TextEvaluator = "_text";

        // The most fields a draft takes, and the length the codes of a text grow to before the rest of its placeholders are
        // kept as written: a file whose fields name one another twice at each of 40 levels would give 2 to the 40th of them.
        private const int MostDrafted = 100000;
        private const int MostCodes = 1000000;

        private readonly string _madeEvaluator;
        private readonly string _madeCode;
        private readonly List<DxfField> _madeChildren = new List<DxfField>();

        /// <summary>
        /// Initializes a field made in code of the code of one field, as AutoCAD's <c>Field(fieldCode)</c>: the code in its
        /// markers, <c>%&lt;\AcVar Date \f "dd/MM/yyyy"&gt;%</c>, its evaluator the word after the backslash, AcVar, its code what
        /// the markers hold; to be given to an object by <see cref="DxfDBObject.SetField(DxfField)"/>.
        /// </summary>
        /// <param name="fieldCode">The code of the field, in its markers <c>%&lt;</c> and <c>&gt;%</c>.</param>
        /// <exception cref="ArgumentNullException">Thrown when the code is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the code has a line break in it, is not one field in its markers, or
        /// names no evaluator after the backslash it begins with.</exception>
        public DxfField(string fieldCode)
            : this(fieldCode, false) { }

        /// <summary>
        /// Initializes a field made in code, as AutoCAD's <c>Field(fieldCode, textField)</c>: of one field as
        /// <see cref="DxfField(string)"/>, or, as a text field, of a text with fields in it, each field in its markers, its
        /// evaluator <c>_text</c>: <c>new DxfField("Drawn %&lt;\\AcVar Date&gt;% by %&lt;\\AcVar Login&gt;%", true)</c> is the
        /// text field of the code <c>Drawn %&lt;\_FldIdx 0&gt;% by %&lt;\_FldIdx 1&gt;%</c> with the two fields as its children. A
        /// marker inside a field, as the object of <c>%&lt;\AcObjProp Object(%&lt;\_ObjId 2130&gt;%).Area&gt;%</c>, is part of that
        /// field's code, kept as written: the library names no object for it (97 of 0 and no 331 written), so that AutoCAD cannot
        /// find the object such a field reads, and shows it as one it could not evaluate.
        /// </summary>
        /// <param name="fieldCode">The code: one field in its markers, or a text with fields in it.</param>
        /// <param name="textField">Whether the code is a text with fields in it.</param>
        /// <exception cref="ArgumentNullException">Thrown when the code is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the code has a line break in it or a field marker it does not close,
        /// or, of one field, is not one field in its markers or names no evaluator.</exception>
        public DxfField(string fieldCode, bool textField)
        {
            if (fieldCode == null)
            {
                throw new ArgumentNullException(nameof(fieldCode));
            }

            if (fieldCode.IndexOf('\n') >= 0 || fieldCode.IndexOf('\r') >= 0)
            {
                throw new ArgumentException(
                    "The code of a field is written on one line: it has no line break in it.",
                    nameof(fieldCode)
                );
            }

            if (!textField)
            {
                string field = fieldCode.Trim();

                if (!field.StartsWith("%<", StringComparison.Ordinal) || Closing(field, 0) != field.Length - 2)
                {
                    throw new ArgumentException(
                        "The code of one field is that field in its markers, as %<\\AcVar Date>%: a text with fields in it is a text field, new DxfField(code, true).",
                        nameof(fieldCode)
                    );
                }

                string inner = field.Substring(2, field.Length - 4);
                int end = 1;

                while (
                    end < inner.Length && (char.IsLetterOrDigit(inner[end]) || inner[end] == '_' || inner[end] == '.')
                )
                {
                    end++;
                }

                if (inner.Length == 0 || inner[0] != '\\' || end == 1)
                {
                    throw new ArgumentException(
                        "The code of a field begins with its evaluator after a backslash, as \\AcVar Date: '"
                            + fieldCode
                            + "' names none.",
                        nameof(fieldCode)
                    );
                }

                _madeEvaluator = inner.Substring(1, end - 1);
                _madeCode = inner;
                return;
            }

            var code = new StringBuilder(fieldCode.Length);
            int at = 0;

            while (at < fieldCode.Length)
            {
                int open = fieldCode.IndexOf("%<", at, StringComparison.Ordinal);

                if (open < 0)
                {
                    code.Append(fieldCode, at, fieldCode.Length - at);
                    break;
                }

                int close = Closing(fieldCode, open);

                if (close < 0)
                {
                    throw new ArgumentException(
                        "The code '" + fieldCode + "' opens a field with %< that it does not close with >%.",
                        nameof(fieldCode)
                    );
                }

                code.Append(fieldCode, at, open - at);
                code.Append(Placeholder(_madeChildren.Count));
                _madeChildren.Add(new DxfField(fieldCode.Substring(open, close + 2 - open), false));
                at = close + 2;
            }

            _madeEvaluator = TextEvaluator;
            _madeCode = code.ToString();
        }

        internal DxfField(DxfItem item)
            : base(item) { }

        /// <summary>
        /// Gets the evaluator of the field (group 1), as AutoCAD's <c>EvaluatorId</c>: <c>_text</c> for a text with fields in it,
        /// AcVar for a variable of the drawing, AcObjProp for a property of an object, AcExpr for a formula; empty where the
        /// record gives none.
        /// </summary>
        public string EvaluatorId => Item == null ? _madeEvaluator : Text(Own(), 1) ?? string.Empty;

        /// <summary>
        /// Gets whether the field is a text with fields in it, as AutoCAD's <c>IsTextField</c>: its evaluator <c>_text</c>.
        /// </summary>
        public bool IsTextField => string.Equals(EvaluatorId, TextEvaluator, StringComparison.Ordinal);

        /// <summary>
        /// Gets the code of the field (pieces of 250 characters in group 3, and the rest in group 2), as AutoCAD's
        /// <c>GetFieldCode()</c>: as the file holds it, a child standing as <c>%&lt;\_FldIdx 0&gt;%</c>, the object of a property
        /// as <c>%&lt;\_ObjIdx 0&gt;%</c>; <c>\AcVar Date \f "dd/MM/yyyy"</c> for a date, <c>Drawn %&lt;\_FldIdx 0&gt;%</c> for a
        /// text with it in it. Empty where the record gives none.
        /// </summary>
        /// <returns>The code.</returns>
        public string GetFieldCode()
        {
            if (Item == null)
            {
                return _madeCode;
            }

            var code = new StringBuilder();

            foreach (DxfTypedValue group in Own())
            {
                if (group.TypeCode == 90)
                {
                    break;
                }

                if (group.TypeCode == 2 || group.TypeCode == 3)
                {
                    code.Append(group.Value);
                }
            }

            return code.ToString();
        }

        /// <summary>
        /// Gets the fields of the field, as AutoCAD's <c>GetChildren</c>: those its groups 360 name, in their order, each the
        /// field <c>%&lt;\_FldIdx&gt;%</c> of its index stands for; null in the place of a handle that names no FIELD of the file,
        /// so that each keeps the index its placeholder gives it.
        /// </summary>
        /// <returns>The fields, a new array on each call, null in the place of a handle that names no FIELD; empty where it has none.</returns>
        public DxfField[] GetChildren()
        {
            if (Item == null)
            {
                return _madeChildren.ToArray();
            }

            var children = new List<DxfField>();

            foreach (DxfTypedValue group in Own())
            {
                if (group.TypeCode == 360)
                {
                    DxfItem child = Item.File.ObjectItem(group.Value);
                    children.Add(child == null ? null : OfObject(child) as DxfField);
                }
            }

            return children.ToArray();
        }

        /// <summary>Whether the field, or a field it holds at any depth, is in a file already, as one given to an object is.</summary>
        internal bool AnyInFile()
        {
            if (Item != null)
            {
                return true;
            }

            foreach (DxfField child in _madeChildren)
            {
                if (child.AnyInFile())
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Gets the value AutoCAD kept for the field when it last evaluated it, as AutoCAD's <c>GetStringValue</c>: the text of its
        /// cache, the value after <c>7 ACFD_FIELD_VALUE</c>, as it was shown (302), or, where it has none, its text (1); empty
        /// where the field has no value kept, as one made in code.
        /// </summary>
        /// <remarks>
        /// The value stands in 1 and the text it shows in 302, as AutoCAD 2021 writes a Filename field (measured): an empty 302
        /// is taken before a 1 that has words, and the 301 after the cache, which the reference calls the format and libredwg
        /// the value as text, is not read. A text of more than 250 characters is written in pieces, the text of the value in 2
        /// before its last part in 1 and the text it shows in 303 before 302; the pieces are joined.
        /// </remarks>
        /// <returns>The value, as a text.</returns>
        public string GetStringValue()
        {
            if (Item == null)
            {
                return string.Empty;
            }

            List<DxfTypedValue> own = Own();
            int start = own.FindIndex(g => g.TypeCode == 7 && g.Value.Trim() == "ACFD_FIELD_VALUE");
            string text = null;

            // A value over 250 characters is written by AutoCAD in pieces: the text in 2 before its last part in 1, and the
            // text it shows in 303 before its last part in 302.
            var textPieces = new StringBuilder();
            var shownPieces = new StringBuilder();

            for (int i = start + 1; start >= 0 && i < own.Count; i++)
            {
                int code = own[i].TypeCode;

                if (code == 304 || code == 301 || code == 6 || code == 7)
                {
                    break;
                }

                if (code == 302)
                {
                    return shownPieces.Append(own[i].Value).ToString();
                }

                if (code == 303)
                {
                    shownPieces.Append(own[i].Value);
                }
                else if (code == 2 && text == null)
                {
                    textPieces.Append(own[i].Value);
                }
                else if (code == 1 && text == null)
                {
                    text = textPieces.Append(own[i].Value).ToString();
                }
            }

            return text ?? string.Empty;
        }

        /// <summary>
        /// The words AutoCAD 2021 shows for the field: its <see cref="GetStringValue"/>, or where that is empty the text after
        /// its kept value (301), as it writes "----" for one it could not work out. Empty for a field made in code.
        /// </summary>
        internal string ShownValue()
        {
            string value = GetStringValue();

            if (value.Length > 0 || Item == null)
            {
                return value;
            }

            List<DxfTypedValue> own = Own();
            int start = own.FindIndex(g => g.TypeCode == 7 && g.Value.Trim() == "ACFD_FIELD_VALUE");
            int after = start < 0 ? -1 : own.FindIndex(start, g => g.TypeCode == 301);
            return after < 0 ? string.Empty : own[after].Value;
        }

        /// <summary>Gives the field as a line for debugging: its type, its handle, its evaluator and its code.</summary>
        /// <returns>The line, such as <c>FIELD 2F AcVar \AcVar Date</c>.</returns>
        public override string ToString() =>
            "FIELD " + (Handle ?? string.Empty) + " " + EvaluatorId + " " + GetFieldCode();

        /// <summary>
        /// The text with the codes of a field in place: the code of a text field, of one field that code in its markers, each
        /// child's placeholder <c>%&lt;\_FldIdx n&gt;%</c> standing as the child in its markers, at every depth; a placeholder of
        /// no child kept as written, and one of a field among those it stands inside, as in a file whose fields own each other,
        /// too. Once the text is 1 000 000 characters long the placeholders that follow are kept as written.
        /// </summary>
        internal static string WithCodes(DxfField field)
        {
            var inside = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (field.Handle != null)
            {
                inside.Add(field.Handle);
            }

            var text = new StringBuilder();
            // The code and the children of each field met, read once however many times it is named.
            var read = new Dictionary<DxfField, KeyValuePair<string, DxfField[]>>();

            // Writes one field into the text, stopping at each child for it to be written in its place.
            IEnumerable<DxfField> Below(DxfField at)
            {
                if (!read.TryGetValue(at, out KeyValuePair<string, DxfField[]> own))
                {
                    own = new KeyValuePair<string, DxfField[]>(at.GetFieldCode(), at.GetChildren());
                    read.Add(at, own);
                }

                string code = own.Key;
                DxfField[] children = own.Value;
                bool marked = at != field || !at.IsTextField;
                int from = 0;

                if (marked)
                {
                    text.Append("%<");
                }

                while (from < code.Length)
                {
                    int open = code.IndexOf(@"%<\_FldIdx ", from, StringComparison.Ordinal);
                    int close = open < 0 ? -1 : code.IndexOf(">%", open, StringComparison.Ordinal);

                    if (close < 0)
                    {
                        text.Append(code, from, code.Length - from);
                        break;
                    }

                    text.Append(code, from, open - from);
                    string index = code.Substring(open + 11, close - open - 11);

                    if (
                        text.Length < MostCodes
                        && int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                        && n < children.Length
                        && children[n] != null
                        && (children[n].Handle == null || inside.Add(children[n].Handle))
                    )
                    {
                        yield return children[n];

                        if (children[n].Handle != null)
                        {
                            inside.Remove(children[n].Handle);
                        }
                    }
                    else
                    {
                        text.Append(code, open, close + 2 - open);
                    }

                    from = close + 2;
                }

                if (marked)
                {
                    text.Append(">%");
                }
            }

            Down(field, Below);
            return text.ToString();
        }

        /// <summary>
        /// Walks down from a field, or from what stands for one, without recursion, so that a chain of fields 10 000 deep
        /// does not overflow the stack: <paramref name="below"/> is the work at one of them, giving back each one under it
        /// where that is to be walked, and going on once it has been.
        /// </summary>
        private static void Down<T>(T top, Func<T, IEnumerable<T>> below)
        {
            var open = new Stack<IEnumerator<T>>();
            open.Push(below(top).GetEnumerator());

            while (open.Count > 0)
            {
                IEnumerator<T> at = open.Peek();

                if (at.MoveNext())
                {
                    open.Push(below(at.Current).GetEnumerator());
                }
                else
                {
                    open.Pop().Dispose();
                }
            }
        }

        // The states of AutoCAD 2021's fields once evaluated: a field of its own kind, and a text field.
        internal const int EvaluatedState = 59;
        internal const int EvaluatedTextState = 13;

        /// <summary>
        /// The value the field keeps as its own (ACFD_FIELD_VALUE), as its groups; whether it is one it was worked out to (its
        /// status 95 of 2), and the words it shows. Null where the field is not laid out so.
        /// </summary>
        internal List<KeyValuePair<int, string>> KeptValue(out bool evaluated, out string shown)
        {
            List<DxfTypedValue> own = Own();
            evaluated = false;
            shown = string.Empty;
            int start = own.FindIndex(g => g.TypeCode == 7 && g.Value.Trim() == "ACFD_FIELD_VALUE");

            if (start < 0)
            {
                return null;
            }

            int status = own.FindIndex(g => g.TypeCode == 95);
            evaluated = status >= 0 && status < start && own[status].Value.Trim() == "2";
            var value = new List<KeyValuePair<int, string>>();

            for (int i = start + 1; i < own.Count && own[i].TypeCode != 301; i++)
            {
                value.Add(G(own[i].TypeCode, own[i].Value));
            }

            shown = ShownValue();
            return value;
        }

        /// <summary>
        /// Writes into the field's record what it was worked out to: its value and words (null leaves them), its state with
        /// the status of one evaluated (null leaves both as they are), and the checksum of a text field's words.
        /// </summary>
        internal void Keep(DxfFieldValue value, int? state, double? checksum)
        {
            DxfFile file = Item.File;
            IReadOnlyList<DxfTypedValue> groups = file.GroupsOf(Item);
            int marker = IndexFrom(groups, 0, g => g.TypeCode == 100 && g.Value.Trim() == "AcDbField");
            int at = marker < 0 ? -1 : IndexFrom(groups, marker, g => g.TypeCode == 94);
            int count = at < 0 ? -1 : IndexFrom(groups, at, g => g.TypeCode == 93);
            int seven =
                count < 0 ? -1 : IndexFrom(groups, count, g => g.TypeCode == 7 && g.Value.Trim() == "ACFD_FIELD_VALUE");
            int words = seven < 0 ? -1 : IndexFrom(groups, seven, g => g.TypeCode == 98);

            if (words < 0)
            {
                return;
            }

            List<DxfTypedValue> tail = file.TailOf(Item, at);
            var made = tail.ConvertAll(g => G(g.TypeCode, g.Value));

            if (state != null)
            {
                Set(made, 94, state.Value.ToString(CultureInfo.InvariantCulture));
                Set(made, 95, "2");
                Set(made, 96, "0");
                Set(made, 300, string.Empty);
            }

            if (value != null)
            {
                var fresh = new List<KeyValuePair<int, string>>();
                AddValue(fresh, value, file.Supports(1021));
                fresh.Add(G(301, value.Shown));
                fresh.Add(G(98, value.Shown.Length.ToString(CultureInfo.InvariantCulture)));
                made.RemoveRange(seven - at + 1, words - seven);
                made.InsertRange(seven - at + 1, fresh);
            }

            if (checksum != null)
            {
                int name = made.FindIndex(g => g.Key == 6 && g.Value.Trim() == ChecksumKey);

                if (name >= 0)
                {
                    int number = made.FindIndex(name, g => g.Key == 140);

                    if (number >= 0)
                    {
                        made[number] = G(140, Number(checksum.Value));
                    }
                }
                else if (made[count - at].Value.Trim() == "0")
                {
                    made[count - at] = G(93, "1");
                    var entry = new List<KeyValuePair<int, string>> { G(6, ChecksumKey) };
                    AddValue(entry, DxfFieldValue.Checksum(checksum.Value), file.Supports(1021));
                    made.InsertRange(count - at + 1, entry);
                }
            }

            file.ReplaceTail(Item, at, made);

            void Set(List<KeyValuePair<int, string>> list, int code, string text)
            {
                int index = list.FindIndex(g => g.Key == code);

                if (index >= 0 && index < count - at)
                {
                    list[index] = G(code, text);
                }
            }
        }

        private static int IndexFrom(IReadOnlyList<DxfTypedValue> groups, int from, Func<DxfTypedValue, bool> found)
        {
            for (int i = from; i < groups.Count; i++)
            {
                if (found(groups[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// Writes a field made in code into a dictionary of fields under a name, with its children, in the layout of
        /// <see cref="Made"/>: the field in the entry's place, owned by the dictionary, each child after it owned by its parent and
        /// named by it (360). The FIELD of the name, where there is one, is erased with its children.
        /// </summary>
        internal static void Write(DxfDBDictionary fields, string key, DxfField made, string words)
        {
            Write(fields, key, Unevaluated(made, words));
        }

        /// <summary>
        /// Writes a field described by a draft into a dictionary of fields under a name, with its children, in the layout of
        /// <see cref="Layout"/>: the FIELD of the name, where there is one, erased with its children, the fields written
        /// listed in the drawing's list of fields (ACAD_FIELDLIST), made where the drawing has none, as AutoCAD lists them.
        /// </summary>
        /// <returns>The field written, which is the field made in code of the draft where it names one.</returns>
        internal static DxfField Write(DxfDBDictionary fields, string key, DxfFieldDraft draft)
        {
            DxfFile file = fields.Item.File;
            file.AddClass("FIELD", "AcDbField", 1152);
            EraseOld(fields, key);
            var written = new List<DxfItem>();
            DxfItem root = WriteTree(
                file,
                Layout(draft, file.Supports(1021)),
                groups => fields.Add(key, "FIELD", groups),
                written
            );
            Register(file, written);
            return (DxfField)OfObject(root);
        }

        /// <summary>
        /// Writes a field made in code at the end of the OBJECTS section, owned by an object that points at it itself, as a table
        /// points at the field of a cell (344), with its children, in the layout of <see cref="Made"/>; the class FIELD listed.
        /// </summary>
        internal static DxfItem WriteOwned(DxfFile file, string owner, DxfField made)
        {
            file.AddClass("FIELD", "AcDbField", 1152);
            return WriteTree(file, Made(made, file.Supports(1021)), groups => file.AddObject("FIELD", owner, groups));
        }

        /// <summary>
        /// Writes a copy of a field of the file into a dictionary of fields under a name, with its children, as AutoCAD copies
        /// one: every group of its own part kept, its children copied after it and named by the copies' handles. The FIELD of
        /// the name, where there is one, is erased with its children first. The copies are listed in the drawing's list of
        /// fields (ACAD_FIELDLIST) as <see cref="Write(DxfDBDictionary, string, DxfFieldDraft)"/> lists them.
        /// </summary>
        internal static void WriteCopy(DxfDBDictionary fields, string key, DxfField source)
        {
            DxfFile file = fields.Item.File;
            // Read whole before the old field goes.
            Node node = Copied(source, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { source.Handle });
            file.AddClass("FIELD", "AcDbField", 1152);
            EraseOld(fields, key);
            var written = new List<DxfItem>();
            WriteTree(file, node, groups => fields.Add(key, "FIELD", groups), written);
            Register(file, written);
        }

        /// <summary>
        /// Erases the fields a field owns, at every depth, from the deepest up, as AutoCAD erases a field's children with it:
        /// each a FIELD its groups 360 name whose owner (330) it is, each taken once; and takes them and the field, which its
        /// caller erases next, out of the drawing's list of fields (ACAD_FIELDLIST) where it has one. The fields are read, not
        /// the rest of the file, so that the fields of 6 000 texts are taken out in time linear in them.
        /// </summary>
        internal static void EraseChildren(DxfField field)
        {
            DxfFile file = field.Item.File;
            var tree = new List<DxfItem>();
            Walk(
                file,
                field.Item,
                tree,
                new Dictionary<DxfItem, DxfItem>(),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { field.Handle }
            );
            var erased = new List<string>(tree.Count + 1);

            foreach (DxfItem item in tree)
            {
                file.RemoveRecord(item);
                erased.Add(item.Handle);
            }

            erased.Add(field.Handle);
            Unlist(file, erased);
        }

        /// <summary>
        /// Erases fields a table's cells let go of with the fields they own, at every depth, from the deepest up, each taken
        /// once: a field of them that anything else of the file points at (a cell of this or another table, as a copy of a
        /// table holds its original's, an XRECORD, a field outside them), the fields themselves and the drawing's list of
        /// fields (ACAD_FIELDLIST) aside, is left with the fields it owns, the file read once for them all. A field kept whose
        /// owner goes is given another: a field outside them that names it by 360, where one does and does not stand below it,
        /// else the owner of the field it was erased under, the table. The handles of those erased are taken out of the
        /// drawing's list of fields where it has one.
        /// </summary>
        internal static void Erase(DxfFile file, IReadOnlyList<DxfItem> fields)
        {
            IReadOnlyList<DxfItem> roots = fields;
            // The fields owned, each after those it owns, with the field that owns it; the roots last, where they go too.
            var tree = new List<DxfItem>();
            var parents = new Dictionary<DxfItem, DxfItem>();
            var reached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfItem root in roots)
            {
                reached.Add(root.Handle);
            }

            foreach (DxfItem root in roots)
            {
                Walk(file, root, tree, parents, reached);
                tree.Add(root);
            }

            if (tree.Count == 0)
            {
                return;
            }

            var aside = new List<string>();
            aside.AddRange(reached);
            var handles = new List<string>(tree.Count);

            foreach (DxfItem item in tree)
            {
                handles.Add(item.Handle);
            }

            Dictionary<string, string> held = file.PointedAmong(
                handles,
                aside,
                new[] { "FIELDLIST" },
                out Dictionary<string, string> named
            );
            var erased = new List<string>();

            foreach (DxfItem item in tree)
            {
                if (!Kept(item, held, parents))
                {
                    erased.Add(item.Handle);
                    file.RemoveRecord(item);
                }
                else if (
                    held.ContainsKey(item.Handle)
                    && parents.TryGetValue(item, out DxfItem parent)
                    && !Kept(parent, held, parents)
                )
                {
                    // Kept by another while the field that owns it goes: given an owner, so that it does not go with its old
                    // owner when the file is saved, nor stand in a circle of owners none of the drawing reaches.
                    named.TryGetValue(item.Handle, out string holder);
                    Reown(
                        file,
                        item,
                        parent.Handle,
                        holder != null && !Below(file, holder, item.Handle) ? holder : TopOwner(file, parent, parents)
                    );
                }
            }

            Unlist(file, erased);
        }

        /// <summary>The fields a field owns, at every depth, each after those it owns, in the order of their 360s.</summary>
        private static void Walk(
            DxfFile file,
            DxfItem top,
            List<DxfItem> tree,
            Dictionary<DxfItem, DxfItem> parents,
            HashSet<string> reached
        )
        {
            IEnumerable<DxfItem> Below(DxfItem item)
            {
                foreach (DxfTypedValue group in file.ObjectGroupsOf(item))
                {
                    if (group.TypeCode != 360)
                    {
                        continue;
                    }

                    DxfItem child = file.ObjectItem(group.Value);

                    if (
                        child != null
                        && !child.IsRemoved
                        && child.Type == "FIELD"
                        && DxfDatabase.SameHandle(file.OwnerOf(child), item.Handle)
                        && reached.Add(child.Handle)
                    )
                    {
                        parents[child] = item;
                        yield return child;
                        tree.Add(child);
                    }
                }
            }

            Down(top, Below);
        }

        /// <summary>Whether a record stands below a field among the owners (330) of owners: the field one of them, at any height.</summary>
        private static bool Below(DxfFile file, string handle, string field)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (
                string at = handle;
                at != null && seen.Add(at);
                at = file.ObjectItem(at) is DxfItem item ? file.OwnerOf(item) : null
            )
            {
                if (DxfDatabase.SameHandle(at, field))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The owner of the field at the top of those a field was erased under: the table whose cell let it go.</summary>
        private static string TopOwner(DxfFile file, DxfItem field, Dictionary<DxfItem, DxfItem> parents)
        {
            DxfItem top = field;

            while (parents.TryGetValue(top, out DxfItem parent))
            {
                top = parent;
            }

            return file.OwnerOf(top);
        }

        /// <summary>Gives a field, or another object, another owner: its owner (the first 330) and its reactor of the old owner made the new one.</summary>
        internal static void Reown(DxfFile file, DxfItem item, string oldOwner, string newOwner)
        {
            IReadOnlyList<DxfTypedValue> groups = file.GroupsOf(item);
            bool braced = false;
            bool owner = false;

            for (int i = 0; i < groups.Count; i++)
            {
                int code = groups[i].TypeCode;

                if (code == 102)
                {
                    braced = groups[i].Value.Trim().StartsWith("{", StringComparison.Ordinal);
                    continue;
                }

                if (code == 330 && (braced ? DxfDatabase.SameHandle(groups[i].Value.Trim(), oldOwner) : !owner))
                {
                    owner |= !braced;
                    file.SetValueAt(item, i, newOwner);
                }
            }
        }

        /// <summary>Whether a field is kept: something else holds it, or a field that owns it, at any height.</summary>
        private static bool Kept(DxfItem item, Dictionary<string, string> held, Dictionary<DxfItem, DxfItem> parents)
        {
            for (DxfItem at = item; at != null; at = parents.TryGetValue(at, out DxfItem parent) ? parent : null)
            {
                if (held.ContainsKey(at.Handle))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Takes the handles of fields erased out of the drawing's list of fields, the FIELDLIST of the entry ACAD_FIELDLIST of
        /// its root dictionary, where it has one: each 330 of them taken out, and the count (90) made that of the 330s left.
        /// </summary>
        private static void Unlist(DxfFile file, List<string> erased)
        {
            string root = erased.Count == 0 ? null : file.KeptRootDictionaryHandle();
            DxfItem rootItem = root == null ? null : file.ObjectItem(root);

            if (
                rootItem == null
                || !(OfObject(rootItem) is DxfDBDictionary dictionary)
                || !dictionary.Contains("ACAD_FIELDLIST")
            )
            {
                return;
            }

            DxfDBObject list = dictionary.GetAt("ACAD_FIELDLIST");

            if (list?.Item == null || list.Item.IsRemoved || list.Item.Type != "FIELDLIST")
            {
                return;
            }

            var gone = new HashSet<string>(erased, StringComparer.OrdinalIgnoreCase);
            var g = new DxfDimGroups(list.Item);
            int taken = 0;

            for (int i = g.List.Count - 1; i >= 0; i--)
            {
                if (g.List[i].Key == 330 && gone.Contains(g.List[i].Value.Trim()))
                {
                    g.RemoveAt(i);
                    taken++;
                }
            }

            int count = g.Find(90, g.All);

            if (taken == 0)
            {
                return;
            }

            if (count >= 0)
            {
                g.List[count] = new KeyValuePair<int, string>(
                    90,
                    g.List.FindAll(group => group.Key == 330).Count.ToString(CultureInfo.InvariantCulture)
                );
            }

            g.Write(new[] { 100, 90, 330 });
        }

        /// <summary>Erases the children of the FIELD of a name of a dictionary of fields, where it has one, before the entry is given another.</summary>
        private static void EraseOld(DxfDBDictionary fields, string key)
        {
            if (fields.Contains(key) && fields.GetAt(key) is DxfField old && !old.IsErased)
            {
                EraseChildren(old);
            }
        }

        /// <summary>
        /// Writes a field and its children: the field by the way given, its groups after its marker AcDbField with a
        /// placeholder for each child's handle; then each child, owned by it; then the handles in the placeholders' places.
        /// </summary>
        private static DxfItem WriteTree(
            DxfFile file,
            Node top,
            Func<Action<DxfFile.Builder>, DxfItem> add,
            List<DxfItem> listed = null
        )
        {
            DxfItem Add(Node node, Func<Action<DxfFile.Builder>, DxfItem> way)
            {
                DxfItem item = way(b =>
                {
                    b.Group(100, "AcDbField");

                    foreach (KeyValuePair<int, string> group in node.Groups)
                    {
                        b.Group(group.Key, group.Value);
                    }
                });

                node.Made?.Bind(item);
                listed?.Add(item);
                return item;
            }

            IEnumerable<KeyValuePair<Node, DxfItem>> Below(KeyValuePair<Node, DxfItem> at)
            {
                DxfItem item = at.Value;
                var handles = new List<string>(at.Key.Children.Count);

                foreach (Node child in at.Key.Children)
                {
                    DxfItem made = Add(child, groups => file.AddObject("FIELD", item.Handle, groups));
                    handles.Add(made.Handle);
                    yield return new KeyValuePair<Node, DxfItem>(child, made);
                }

                IReadOnlyList<DxfTypedValue> written = file.GroupsOf(item);
                int k = 0;

                for (int i = 0; i < written.Count && k < handles.Count; i++)
                {
                    if (written[i].TypeCode == 360)
                    {
                        file.SetValueAt(item, i, handles[k++]);
                    }
                }
            }

            DxfItem root = Add(top, add);
            Down(new KeyValuePair<Node, DxfItem>(top, root), Below);
            return root;
        }

        /// <summary>
        /// The groups of a field made in code, after its marker, in the order the DXF reference gives them, unchecked in AutoCAD
        /// as <see cref="DxfField"/> says: its evaluator
        /// (1), its code (pieces of 250 characters in 3, then the rest in 2), its children (90, a 360 for each), no objects (97), evaluated
        /// automatically (91 of 63), filed in full (92), in no state yet (94), not evaluated (95 of 1, 96 of 0, 300 of nothing),
        /// no data (93), and its cache ACFD_FIELD_VALUE empty: from R2007 on a value of no type flagged empty, closed by
        /// ACVALUE_END, before it a type unknown (90 of 0); then the text it was shown as, none (301, 98).
        /// </summary>
        private static Node Made(DxfField field, bool r2007)
        {
            var node = new Node { Made = field };
            string code = field._madeCode;
            node.Groups.Add(G(1, field._madeEvaluator));
            node.Groups.AddRange(CodeGroups(code));
            node.Groups.Add(G(90, field._madeChildren.Count.ToString(CultureInfo.InvariantCulture)));

            foreach (DxfField child in field._madeChildren)
            {
                node.Groups.Add(G(360, "0"));
                node.Children.Add(Made(child, r2007));
            }

            node.Groups.Add(G(97, "0"));
            node.Groups.Add(G(91, "63"));
            node.Groups.Add(G(92, "0"));
            node.Groups.Add(G(94, "0"));
            node.Groups.Add(G(95, "1"));
            node.Groups.Add(G(96, "0"));
            node.Groups.Add(G(300, string.Empty));
            node.Groups.Add(G(93, "0"));
            node.Groups.Add(G(7, "ACFD_FIELD_VALUE"));

            if (r2007)
            {
                node.Groups.Add(G(93, "1"));
                node.Groups.Add(G(90, "0"));
                node.Groups.Add(G(94, "0"));
                node.Groups.Add(G(300, string.Empty));
                node.Groups.Add(G(302, string.Empty));
                node.Groups.Add(G(304, "ACVALUE_END"));
            }
            else
            {
                node.Groups.Add(G(90, "0"));
            }

            node.Groups.Add(G(301, string.Empty));
            node.Groups.Add(G(98, "0"));
            return node;
        }

        /// <summary>
        /// The field as a draft to be evaluated and written again: its evaluator, code, format, children and the handles of the
        /// objects it reads, and when it is evaluated; none of the values it kept. A child that names no FIELD is left out,
        /// and so is one that is the field itself or a field it stands in (a ring of fields is cut where it closes). A field two
        /// others name is drafted under each; after 100 000 fields the rest are left out.
        /// </summary>
        internal DxfFieldDraft ToDraft()
        {
            // The handles of the fields a child stands in: one of them is left out, so that a ring of fields ends.
            var inside = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Handle ?? string.Empty };
            int left = MostDrafted;
            // What each field met holds, read once however many times it is named: the drafts of one field share its code, so
            // that 100 000 drafts of a code of 60 000 characters hold it once.
            var read = new Dictionary<DxfField, KeyValuePair<DxfFieldDraft, DxfField[]>>();

            KeyValuePair<DxfFieldDraft, DxfField[]> Read(DxfField field)
            {
                if (!read.TryGetValue(field, out KeyValuePair<DxfFieldDraft, DxfField[]> own))
                {
                    own = new KeyValuePair<DxfFieldDraft, DxfField[]>(field.OwnDraft(), field.GetChildren());
                    read.Add(field, own);
                }

                return own;
            }

            // A draft of its own for each place a field stands in, which its caller may change.
            DxfFieldDraft Drafted(DxfField field)
            {
                DxfFieldDraft own = Read(field).Key;
                var made = new DxfFieldDraft
                {
                    Evaluator = own.Evaluator,
                    Code = own.Code,
                    Format = own.Format,
                    Option = own.Option,
                };
                made.Objects.AddRange(own.Objects);
                return made;
            }

            IEnumerable<KeyValuePair<DxfField, DxfFieldDraft>> Below(KeyValuePair<DxfField, DxfFieldDraft> at)
            {
                foreach (DxfField child in Read(at.Key).Value)
                {
                    if (left > 0 && child != null && (child.Handle == null || inside.Add(child.Handle)))
                    {
                        left--;
                        DxfFieldDraft made = Drafted(child);
                        at.Value.Children.Add(made);
                        yield return new KeyValuePair<DxfField, DxfFieldDraft>(child, made);

                        if (child.Handle != null)
                        {
                            inside.Remove(child.Handle);
                        }
                    }
                }
            }

            DxfFieldDraft draft = Drafted(this);
            Down(new KeyValuePair<DxfField, DxfFieldDraft>(this, draft), Below);
            return draft;
        }

        /// <summary>The draft of the field alone, without its children.</summary>
        private DxfFieldDraft OwnDraft()
        {
            var draft = new DxfFieldDraft { Evaluator = EvaluatorId, Code = GetFieldCode() };
            bool counted = false;
            bool formatted = false;

            foreach (DxfTypedValue group in Own())
            {
                if (group.TypeCode == 331)
                {
                    draft.Objects.Add(group.Value.Trim());
                }
                else if (group.TypeCode == 4 && !formatted && !counted)
                {
                    formatted = true;
                    draft.Format = group.Value;
                }
                else if (group.TypeCode == 91 && !counted)
                {
                    counted = true;
                    draft.Option = int.TryParse(
                        group.Value,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int o
                    )
                        ? o
                        : DxfFieldDraft.Automatic;
                }
            }

            return draft;
        }

        /// <summary>The words the field shows (301), as it last showed them; empty for one made in code and not evaluated.</summary>
        internal string ShownText()
        {
            if (Item == null)
            {
                return string.Empty;
            }

            string shown = string.Empty;

            foreach (DxfTypedValue group in Own())
            {
                if (group.TypeCode == 301)
                {
                    shown = group.Value;
                }
            }

            return shown;
        }

        // The data a text field keeps its words' checksum under, and the value AutoCAD shows for a field it has not evaluated.
        internal const string ChecksumKey = "ACFD_FIELDTEXT_CHECKSUM";
        private const string NotEvaluated = "####";

        /// <summary>
        /// The draft of a field made in code, as AutoCAD writes one it has not evaluated: its state initialised and modified
        /// (5 of a text field, 37 of a field), not evaluated (95 of 1), its value empty and shown as <c>####</c>, a text
        /// field with the checksum of the words the object has, a field of the date to be evaluated on demand only (91 of 32)
        /// and every other in every context (63).
        /// </summary>
        private static DxfFieldDraft Unevaluated(DxfField field, string words)
        {
            var draft = new DxfFieldDraft
            {
                Evaluator = field._madeEvaluator,
                Code = field._madeCode,
                Made = field,
            };

            foreach (DxfField child in field._madeChildren)
            {
                draft.Children.Add(Unevaluated(child, null));
            }

            if (field.IsTextField)
            {
                draft.Data.Add(
                    new KeyValuePair<string, DxfFieldValue>(ChecksumKey, DxfFieldValue.Checksum(Checksum(words)))
                );
                draft.Value = new DxfFieldValue { Flags = 3 };
                return draft;
            }

            string format = FormatOf(field._madeCode);
            draft.Format = format;
            draft.Option = IsDate(field._madeCode) ? DxfFieldDraft.OnDemand : DxfFieldDraft.Automatic;
            draft.State = 37;
            draft.Value = DxfFieldValue.None(format);
            draft.Shown = NotEvaluated;
            return draft;
        }

        /// <summary>Whether the code of a field is of the variable Date, which AutoCAD evaluates on demand only.</summary>
        internal static bool IsDate(string code) =>
            code.StartsWith(@"\AcVar Date", StringComparison.Ordinal)
            && (code.Length == 11 || code[11] == ' ' || code[11] == '\\');

        /// <summary>The format of a code, the text of its <c>\f "..."</c>; empty where it has none.</summary>
        internal static string FormatOf(string code)
        {
            int at = code.IndexOf(@"\f """, StringComparison.Ordinal);
            int end = at < 0 ? -1 : code.IndexOf('"', at + 4);
            return end < 0 ? string.Empty : code.Substring(at + 4, end - at - 4);
        }

        /// <summary>
        /// The checksum AutoCAD keeps of the words of a text field, to know that they were not changed outside it: each letter
        /// (UTF-16 unit) counted as many times as its place from one, 1 for the first; 0 for none.
        /// </summary>
        internal static double Checksum(string words)
        {
            double sum = 0.0;

            for (int i = 0; words != null && i < words.Length; i++)
            {
                sum += (i + 1.0) * words[i];
            }

            return sum;
        }

        /// <summary>
        /// The groups of a draft's own FIELD record after the marker <c>AcDbField</c>, in the layout of AutoCAD 2021 for the
        /// file version: the evaluator (1), the code (pieces of 250 in 3, then the rest in 2), the children (90, a 360 each), the objects
        /// read (97, a 331 each), before R2007 the format (4), when it is evaluated (91), how it is filed (92), its state (94),
        /// its status (95), the error and its message (96, 300), the values kept by name (93, a 6 and a value each, in the order
        /// of their names), <c>ACFD_FIELD_VALUE</c> and its own value, the words it shows (301) and their length (98). A value
        /// is, from R2007, its flags (93), type (90), value, unit (94), format (300), words (302) and <c>304 ACVALUE_END</c>;
        /// before it, its type and value alone.
        /// </summary>
        /// <param name="draft">The field draft to lay out.</param>
        /// <param name="r2007">Whether to write the R2007 and later value layout (AC1021 and newer); false for R2004 (AC1018).</param>
        /// <param name="childHandles">The handles to write in groups 360 when updating an existing FIELD in place; null to write
        /// a <c>"0"</c> placeholder for each child in <see cref="DxfFieldDraft.Children"/>. When given, the child count in
        /// group 90 is <c>childHandles.Count</c>.</param>
        /// <returns>The code-value groups after <c>100 AcDbField</c>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="draft"/> is null.</exception>
        internal static List<KeyValuePair<int, string>> LayoutGroups(
            DxfFieldDraft draft,
            bool r2007,
            IReadOnlyList<string> childHandles = null
        )
        {
            if (draft == null)
            {
                throw new ArgumentNullException(nameof(draft));
            }

            var groups = new List<KeyValuePair<int, string>>(32);
            groups.Add(G(1, draft.Evaluator));
            groups.AddRange(CodeGroups(draft.Code));

            if (childHandles != null)
            {
                groups.Add(G(90, childHandles.Count.ToString(CultureInfo.InvariantCulture)));

                for (int i = 0; i < childHandles.Count; i++)
                {
                    groups.Add(G(360, childHandles[i]));
                }
            }
            else
            {
                groups.Add(G(90, draft.Children.Count.ToString(CultureInfo.InvariantCulture)));

                for (int i = 0; i < draft.Children.Count; i++)
                {
                    groups.Add(G(360, "0"));
                }
            }

            groups.Add(G(97, draft.Objects.Count.ToString(CultureInfo.InvariantCulture)));

            foreach (string handle in draft.Objects)
            {
                groups.Add(G(331, handle));
            }

            if (!r2007)
            {
                groups.Add(G(4, draft.Format));
            }

            groups.Add(G(91, draft.Option.ToString(CultureInfo.InvariantCulture)));
            groups.Add(G(92, draft.Filing.ToString(CultureInfo.InvariantCulture)));
            groups.Add(G(94, draft.State.ToString(CultureInfo.InvariantCulture)));
            groups.Add(G(95, draft.Status.ToString(CultureInfo.InvariantCulture)));
            groups.Add(G(96, draft.Error.ToString(CultureInfo.InvariantCulture)));
            groups.Add(G(300, draft.Message));
            groups.Add(G(93, draft.Data.Count.ToString(CultureInfo.InvariantCulture)));

            foreach (KeyValuePair<string, DxfFieldValue> data in draft.Data)
            {
                groups.Add(G(6, data.Key));
                AddValue(groups, data.Value, r2007);
            }

            groups.Add(G(7, "ACFD_FIELD_VALUE"));
            AddValue(groups, draft.Value, r2007);
            groups.Add(G(301, draft.Shown));
            groups.Add(G(98, draft.Shown.Length.ToString(CultureInfo.InvariantCulture)));
            return groups;
        }

        /// <summary>A draft as the groups of its FIELD (from <see cref="LayoutGroups"/>) and those of its children.</summary>
        private static Node Layout(DxfFieldDraft draft, bool r2007)
        {
            var top = new Node(LayoutGroups(draft, r2007)) { Made = draft.Made };

            IEnumerable<KeyValuePair<DxfFieldDraft, Node>> Below(KeyValuePair<DxfFieldDraft, Node> at)
            {
                foreach (DxfFieldDraft child in at.Key.Children)
                {
                    var node = new Node(LayoutGroups(child, r2007)) { Made = child.Made };
                    at.Value.Children.Add(node);
                    yield return new KeyValuePair<DxfFieldDraft, Node>(child, node);
                }
            }

            Down(new KeyValuePair<DxfFieldDraft, Node>(draft, top), Below);
            return top;
        }

        private static void AddValue(List<KeyValuePair<int, string>> groups, DxfFieldValue value, bool r2007)
        {
            if (r2007)
            {
                groups.Add(G(93, value.Flags.ToString(CultureInfo.InvariantCulture)));
            }

            groups.Add(G(90, value.Type.ToString(CultureInfo.InvariantCulture)));

            // Of R2007 on, a value that holds nothing writes no value; before, one of no type writes a long of nought.
            if (!r2007 || (value.Flags & 1) == 0)
            {
                switch (value.Type)
                {
                    case 0:
                    case 1:
                        groups.Add(G(91, value.Long.ToString(CultureInfo.InvariantCulture)));
                        break;
                    case 2:
                        groups.Add(G(140, Number(value.Double)));
                        break;
                    case 8:
                        string bytes = DateBytes(value.Date, r2007);
                        groups.Add(G(92, (bytes.Length / 2).ToString(CultureInfo.InvariantCulture)));
                        groups.Add(G(310, bytes));
                        break;
                    case 16:
                    case 32:
                        groups.Add(G(11, Number(value.X)));
                        groups.Add(G(21, Number(value.Y)));

                        if (value.Type == 32)
                        {
                            groups.Add(G(31, Number(value.Z)));
                        }

                        break;
                    case 64:
                        groups.Add(G(330, value.Handle));
                        break;
                    default:
                        groups.Add(G(1, value.Text));
                        break;
                }
            }

            if (r2007)
            {
                groups.Add(G(94, value.Unit.ToString(CultureInfo.InvariantCulture)));
                groups.Add(G(300, value.Format));
                groups.Add(G(302, value.Shown));
                groups.Add(G(304, "ACVALUE_END"));
            }
        }

        /// <summary>A real as AutoCAD writes one in a FIELD: the shortest text of 15 to 17 digits that reads back as it was, with a point where it is a whole number.</summary>
        private static string Number(double value)
        {
            // The fewest digits, of 15 to 17, that read back as the same real: AutoCAD writes 314.1592653589793, not 314.15926535897933.
            string text = Numbers.Exact(value + 0.0);
            return text.IndexOfAny(new[] { '.', 'E' }) < 0 ? text + ".0" : text;
        }

        /// <summary>
        /// A date as its bytes in hexadecimal: from R2007 the 16 of a Windows <c>SYSTEMTIME</c> in the time of the place (year,
        /// month, day of the week, day, hour, minute, second and millisecond, each in two bytes), before it the seconds
        /// since 1970 in universal time in four bytes and four of nought.
        /// </summary>
        private static string DateBytes(DateTime date, bool r2007) => DateBytes(date, r2007, TimeZoneInfo.Local);

        internal static string DateBytes(DateTime date, bool r2007, TimeZoneInfo localZone)
        {
            var bytes = new List<byte>();

            if (r2007)
            {
                foreach (
                    int part in new[]
                    {
                        date.Year,
                        date.Month,
                        (int)date.DayOfWeek,
                        date.Day,
                        date.Hour,
                        date.Minute,
                        date.Second,
                        date.Millisecond,
                    }
                )
                {
                    bytes.Add((byte)part);
                    bytes.Add((byte)(part >> 8));
                }
            }
            else
            {
                uint clamped;

                if (date.Kind == DateTimeKind.Utc)
                {
                    double seconds = (date - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                    clamped =
                        seconds <= 0.0 ? 0u
                        : seconds >= uint.MaxValue ? uint.MaxValue
                        : (uint)seconds;
                }
                else if (date < new DateTime(1969, 1, 1, 0, 0, 0, DateTimeKind.Unspecified))
                {
                    clamped = 0u;
                }
                else if (date > new DateTime(2107, 1, 1, 0, 0, 0, DateTimeKind.Unspecified))
                {
                    clamped = uint.MaxValue;
                }
                else
                {
                    DateTime unspecified = DateTime.SpecifyKind(date, DateTimeKind.Unspecified);
                    DateTime utc = localZone.IsInvalidTime(unspecified)
                        ? unspecified - localZone.GetUtcOffset(unspecified)
                        : TimeZoneInfo.ConvertTimeToUtc(unspecified, localZone);
                    double seconds = (utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                    clamped =
                        seconds <= 0.0 ? 0u
                        : seconds >= uint.MaxValue ? uint.MaxValue
                        : (uint)seconds;
                }

                bytes.AddRange(BitConverter.GetBytes(clamped));
                bytes.AddRange(new byte[4]);
            }

            var hex = new StringBuilder(bytes.Count * 2);

            foreach (byte b in bytes)
            {
                hex.Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }

            return hex.ToString();
        }

        /// <summary>
        /// Lists the fields written in the drawing's list of fields (ACAD_FIELDLIST of its root dictionary, a FIELDLIST of an
        /// id set), as AutoCAD lists every field it makes, the list made where the drawing has none.
        /// </summary>
        internal static void Register(DxfFile file, List<DxfItem> written)
        {
            string root = file.KeptRootDictionaryHandle();
            DxfItem rootItem = root == null ? null : file.ObjectItem(root);

            if (rootItem == null || !(OfObject(rootItem) is DxfDBDictionary dictionary))
            {
                return;
            }

            if (!dictionary.Contains("ACAD_FIELDLIST"))
            {
                file.AddClass("FIELDLIST", "AcDbFieldList", 1152);
                dictionary.Add("ACAD_FIELDLIST", "FIELDLIST", b =>
                {
                    b.Group(100, "AcDbIdSet");
                    b.Group(90, "0");
                    b.Group(100, "AcDbFieldList");
                });
            }

            DxfDBObject list = dictionary.GetAt("ACAD_FIELDLIST");

            if (list?.Item == null || list.Item.IsRemoved || list.Item.Type != "FIELDLIST")
            {
                return;
            }

            var g = new DxfDimGroups(list.Item);
            int at = g.List.FindIndex(group => group.Key == 100 && group.Value.Trim() == "AcDbFieldList");
            at = at < 0 ? g.List.Count : at;

            foreach (DxfItem item in written)
            {
                g.Insert(at++, new KeyValuePair<int, string>(330, item.Handle));
            }

            int count = g.Find(90, g.All);

            if (count >= 0)
            {
                g.List[count] = new KeyValuePair<int, string>(
                    90,
                    g.List.FindAll(group => group.Key == 330).Count.ToString(CultureInfo.InvariantCulture)
                );
            }

            g.Write(new[] { 100, 90, 330 });
        }

        /// <summary>
        /// The groups of a field of the file to be copied, after its marker, as the file holds them, with its children's: a
        /// child's 360 a placeholder for the copy's handle; a 360 that names no FIELD, or a field copied already, as one a
        /// field names twice or one that stands inside itself, left out, so that each FIELD is copied once whatever names it;
        /// the count of children (90) made to agree and the placeholders of the code numbered anew, the children kept counting
        /// from nought in their order and the placeholder of one left out standing past them, for no child.
        /// </summary>
        private static Node Copied(DxfField source, HashSet<string> reached)
        {
            var top = new Node();
            Down(new KeyValuePair<DxfField, Node>(source, top), at => CopyOne(at.Key, at.Value, reached));
            return top;
        }

        /// <summary><see cref="Copied"/> at one field: its groups into its node, stopping at each child for it to be copied.</summary>
        private static IEnumerable<KeyValuePair<DxfField, Node>> CopyOne(
            DxfField source,
            Node node,
            HashSet<string> reached
        )
        {
            DxfFile file = source.Item.File;
            var slots = new List<int>();
            int count = -1;
            int code = -1;

            foreach (DxfTypedValue group in source.Own())
            {
                if (group.TypeCode == 360)
                {
                    DxfItem child = file.ObjectItem(group.Value);

                    if (child == null || child.Type != "FIELD" || !reached.Add(child.Handle))
                    {
                        slots.Add(-1);
                        continue;
                    }

                    slots.Add(node.Children.Count);
                    node.Groups.Add(G(360, "0"));
                    var copy = new Node();
                    node.Children.Add(copy);
                    yield return new KeyValuePair<DxfField, Node>((DxfField)OfObject(child), copy);
                    continue;
                }

                if (group.TypeCode == 90 && count < 0)
                {
                    count = node.Groups.Count;
                }

                if (count < 0 && (group.TypeCode == 2 || group.TypeCode == 3))
                {
                    code = code < 0 ? node.Groups.Count : code;
                }

                node.Groups.Add(G(group.TypeCode, group.Value));
            }

            if (count >= 0)
            {
                node.Groups[count] = G(90, node.Children.Count.ToString(CultureInfo.InvariantCulture));
            }

            if (code >= 0 && slots.Contains(-1))
            {
                int end = count >= 0 ? count : node.Groups.Count;
                var pieces = new StringBuilder();
                var rest = new List<KeyValuePair<int, string>>();

                for (int i = code; i < end; i++)
                {
                    if (node.Groups[i].Key == 2 || node.Groups[i].Key == 3)
                    {
                        pieces.Append(node.Groups[i].Value);
                    }
                    else
                    {
                        rest.Add(node.Groups[i]);
                    }
                }

                var groups = new List<KeyValuePair<int, string>>(node.Groups.GetRange(0, code));
                groups.AddRange(CodeGroups(Renumbered(pieces.ToString(), slots, node.Children.Count)));
                groups.AddRange(rest);
                groups.AddRange(node.Groups.GetRange(end, node.Groups.Count - end));
                node.Groups.Clear();
                node.Groups.AddRange(groups);
            }
        }

        /// <summary>
        /// A code with its placeholders numbered anew: that of a child kept its new index, that of one left out its old index
        /// past the children kept, so that it stands for none; one past every child as it was.
        /// </summary>
        private static string Renumbered(string code, List<int> slots, int kept)
        {
            var text = new StringBuilder(code.Length);
            int at = 0;

            while (at < code.Length)
            {
                int open = code.IndexOf(@"%<\_FldIdx ", at, StringComparison.Ordinal);
                int close = open < 0 ? -1 : code.IndexOf(">%", open, StringComparison.Ordinal);

                if (close < 0)
                {
                    text.Append(code, at, code.Length - at);
                    break;
                }

                text.Append(code, at, open - at);

                if (
                    int.TryParse(
                        code.Substring(open + 11, close - open - 11),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out int n
                    )
                    && n < slots.Count
                )
                {
                    text.Append(Placeholder(slots[n] >= 0 ? slots[n] : kept + n));
                }
                else
                {
                    text.Append(code, open, close + 2 - open);
                }

                at = close + 2;
            }

            return text.ToString();
        }

        /// <summary>The groups a code is written in: pieces of 250 characters in 3s, the rest in a 2, as AutoCAD writes a FIELD.</summary>
        private static List<KeyValuePair<int, string>> CodeGroups(string code)
        {
            var groups = new List<KeyValuePair<int, string>>();
            int from = 0;

            while (code.Length - from > 250)
            {
                int take = char.IsHighSurrogate(code[from + 249]) ? 249 : 250;
                groups.Add(G(3, code.Substring(from, take)));
                from += take;
            }

            groups.Add(G(2, code.Substring(from)));
            return groups;
        }

        /// <summary>The groups of the field's own part, after its marker AcDbField and up to its extended data, each text with its escapes read as letters.</summary>
        private List<DxfTypedValue> Own()
        {
            IReadOnlyList<DxfTypedValue> groups = Item.File.GroupsOf(Item);
            bool braced = false;
            int from = groups.Count;

            for (int i = 0; i < groups.Count; i++)
            {
                DxfTypedValue group = groups[i];

                if (group.TypeCode == 102)
                {
                    braced = group.Value.Trim().StartsWith("{", StringComparison.Ordinal);
                }
                else if (!braced && group.TypeCode == 100 && group.Value.Trim() == "AcDbField")
                {
                    from = i + 1;
                    break;
                }
            }

            return Item.File.TailOf(Item, from);
        }

        /// <summary>The text of the first group of a code; null where there is none.</summary>
        private static string Text(List<DxfTypedValue> groups, int code)
        {
            foreach (DxfTypedValue group in groups)
            {
                if (group.TypeCode == code)
                {
                    return group.Value;
                }
            }

            return null;
        }

        /// <summary>Where the marker <c>&gt;%</c> that closes the field opened at an index stands, fields inside it counted; -1 where none does.</summary>
        private static int Closing(string code, int open)
        {
            int depth = 0;
            int i = open;

            while (i + 1 < code.Length)
            {
                if (code[i] == '%' && code[i + 1] == '<')
                {
                    depth++;
                    i += 2;
                }
                else if (code[i] == '>' && code[i + 1] == '%')
                {
                    if (--depth == 0)
                    {
                        return i;
                    }

                    i += 2;
                }
                else
                {
                    i++;
                }
            }

            return -1;
        }

        /// <summary>The placeholder of a child in the code of its text field, <c>%&lt;\_FldIdx 0&gt;%</c>.</summary>
        private static string Placeholder(int index) =>
            @"%<\_FldIdx " + index.ToString(CultureInfo.InvariantCulture) + ">%";

        private static KeyValuePair<int, string> G(int code, string value) =>
            new KeyValuePair<int, string>(code, value);

        /// <summary>A field to be written: its groups after its marker, a 360 for each child in its children's order, and the field made in code it stands for, where it is one.</summary>
        private sealed class Node
        {
            internal Node()
                : this(new List<KeyValuePair<int, string>>()) { }

            internal Node(List<KeyValuePair<int, string>> groups)
            {
                Groups = groups;
            }

            internal List<KeyValuePair<int, string>> Groups { get; }

            internal List<Node> Children { get; } = new List<Node>();

            internal DxfField Made { get; set; }
        }
    }
}
