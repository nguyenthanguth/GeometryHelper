using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // A table broken into pieces, as AutoCAD 2021 breaks one. It is one table here, every row in its record; the XRECORD of
    // ACAD_ROUNDTRIP_2008_TABLE_ENTITY holds how it breaks. A file holds it split (DxfDatabase.TableBreaks.cs).
    public sealed partial class DxfTable
    {
        private const string BreakEntry = "ACAD_XREC_ROUNDTRIP";
        private const string BreakRun = "ACAD_ROUNDTRIP_2008_TABLE_ENTITY";

        private const int BreaksOn = 1;
        private const int BreaksRepeatTop = 2;
        private const int BreaksRepeatBottom = 4;
        private const int BreaksManualPositions = 8;
        private const int BreaksManualHeights = 16;

        // The flags of a break of its own: it has a point, it has a height.
        private const int BreakPoint = 1;
        private const int BreakHigh = 2;

        #region The members

        /// <summary>
        /// Gets or sets whether the table is broken into pieces, as AutoCAD's Properties row Enabled. A table of 10 rows 9 and
        /// 11 high broken at a height of 40 is one table of 10 rows, drawn as three pieces side by side. Turned on for the
        /// first time the break height is the table's height, so that it stands whole until <see cref="TableBreakHeight"/> is
        /// lowered; turned off, its height is kept.
        /// </summary>
        /// <remarks>
        /// The table is one <see cref="DxfTable"/> with all its rows, as AutoCAD has it. A file holds it as AutoCAD writes it:
        /// the table with the rows of its first piece, and each later piece a table of its own beside it, made as the drawing
        /// is saved and joined again as it is opened. A change of the breaks is drawn by <see cref="RecomputeTableBlock()"/>.
        /// </remarks>
        /// <exception cref="InvalidOperationException">Thrown when set on a table in no drawing, erased, or of a drawing before R2007.</exception>
        public bool BreakEnabled
        {
            get => ((ReadBreaks()?.Options ?? 0) & BreaksOn) != 0;
            set => SetOption(BreaksOn, value);
        }

        /// <summary>
        /// Gets or sets the height a piece of a broken table holds, as AutoCAD's Properties row Table break height: rows go
        /// into a piece while their heights add to no more, one row at least, merged rows never apart. 40 puts rows 11, 9, 9
        /// and 9 high into the first piece. Nought is no limit. For a table never broken, its height.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a number below nought or not finite.</exception>
        /// <exception cref="InvalidOperationException">As <see cref="BreakEnabled"/>.</exception>
        public double TableBreakHeight
        {
            get => GetBreakHeight(0);
            set => SetBreakHeight(0, value);
        }

        /// <summary>
        /// Gets the height one piece was given, as AutoCAD's <c>BreakHeight</c>: that of the first piece is
        /// <see cref="TableBreakHeight"/>; a later piece has its own only with <see cref="AllowManualHeights"/>, else nought,
        /// and is then laid out at the first one's height. Of a table broken at 40 whose second piece was set to 20 with
        /// manual heights, the pieces give 40, 20, 0.
        /// </summary>
        /// <param name="index">The piece, from nought.</param>
        /// <returns>The height; nought for a later piece with none of its own.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is below nought.</exception>
        public double GetBreakHeight(int index)
        {
            if (index < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "Pieces count from nought.");
            }

            TableBreaks breaks = ReadBreaks();

            if (breaks == null || breaks.Entries.Count == 0)
            {
                return index == 0 ? Height : 0.0;
            }

            return index == 0 || breaks.HasOwnHeight(index) ? breaks.HeightOf(index) : 0.0;
        }

        /// <summary>
        /// Sets the height one piece holds, as AutoCAD's <c>SetBreakHeight</c>; a piece other than the first takes its own only
        /// with <see cref="AllowManualHeights"/>.
        /// </summary>
        /// <param name="index">The piece, from nought.</param>
        /// <param name="height">The height, nought or more; nought is no limit. AutoCAD 2021 also takes -1 and then puts one
        /// row into each piece, a table of 8 rows coming out as 8 tables side by side: a file that holds it is read and drawn
        /// so, and it is not set here.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index or the height is below nought, or the height is not finite.</exception>
        /// <exception cref="InvalidOperationException">As <see cref="BreakEnabled"/>.</exception>
        public void SetBreakHeight(int index, double height)
        {
            if (index < 0 || index >= NumRows)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "A table has no more pieces than rows.");
            }

            if (!(height >= 0.0) || double.IsInfinity(height))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(height),
                    height,
                    "A break height is nought or more, nought being no limit; a height below nought only cuts the table into pieces of one row."
                );
            }

            TableBreaks breaks = BreaksToWrite();

            while (breaks.Entries.Count <= index)
            {
                breaks.Entries.Add(new BreakEntryOf { Height = breaks.HeightOf(0) });
            }

            breaks.Entries[index].Height = height;

            breaks.Entries[index].Flags |= BreakHigh;

            WriteBreaks(breaks);
        }

        /// <summary>
        /// Gets where a piece stands from the table's point, in world coordinates, as AutoCAD's <c>BreakOffset</c>: nought for
        /// the first; to the right with the default spacing, the second of a table 90 wide stands at (114.75, 0, 0).
        /// </summary>
        /// <param name="index">The piece, from nought.</param>
        /// <returns>The offset.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the table has no such piece.</exception>
        public GeoVector3 GetBreakOffset(int index)
        {
            List<GeoVector3> offsets = BreakPieces().Select(piece => piece.Offset).ToList();

            if (index < 0 || index >= offsets.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "The table has no such piece.");
            }

            return offsets[index];
        }

        /// <summary>
        /// Puts a piece where it is given from the table's point, as AutoCAD's <c>SetBreakOffset</c>, and allows manual
        /// positions (<see cref="AllowManualPositions"/>); the pieces after it that have no place of their own follow it.
        /// </summary>
        /// <param name="index">The piece, from one: the first stands at the table's point.</param>
        /// <param name="offset">Where, from the table's point, in world coordinates.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is below one or the table has no such piece, or the offset is not finite.</exception>
        /// <exception cref="InvalidOperationException">As <see cref="BreakEnabled"/>.</exception>
        public void SetBreakOffset(int index, GeoVector3 offset)
        {
            if (index < 1 || index >= BreakPieces().Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "The table has no such piece.");
            }

            Guard.Argument(
                Guard.IsFinite(offset.X) && Guard.IsFinite(offset.Y) && Guard.IsFinite(offset.Z),
                nameof(offset),
                "A piece stands at a finite point."
            );
            TableBreaks breaks = BreaksToWrite();
            breaks.Options |= BreaksManualPositions;
            PlaceEntry(breaks, index, offset);
            WriteBreaks(breaks);
        }

        /// <summary>
        /// Gets or sets the gap between pieces, as AutoCAD's Properties row Spacing; for a table never broken five and a half
        /// text heights of its data, 24.75 for text 4.5 high.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a number below nought or not finite.</exception>
        /// <exception cref="InvalidOperationException">As <see cref="BreakEnabled"/>.</exception>
        public double BreakSpacing
        {
            get => ReadBreaks() is TableBreaks breaks && breaks.Kind == 1 ? breaks.Spacing : DefaultSpacing();
            set
            {
                if (!(value >= 0.0) || double.IsInfinity(value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "A spacing is nought or more.");
                }

                TableBreaks breaks = BreaksToWrite();
                breaks.Spacing = value;
                WriteBreaks(breaks);
            }
        }

        /// <summary>
        /// Gets or sets where each piece stands from the one before it, as AutoCAD's Properties row Direction of the breaks.
        /// A file may hold 3, which AutoCAD 2021 takes from a program, lays out as <see cref="DxfTableBreakFlowDirection.Down"/>
        /// and cannot give back: it reads as Down here, and stays in the file as it was until a direction is set.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a value that is none of the three.</exception>
        /// <exception cref="InvalidOperationException">As <see cref="BreakEnabled"/>.</exception>
        public DxfTableBreakFlowDirection BreakFlowDirection
        {
            get =>
                ReadBreaks() is TableBreaks breaks && breaks.Kind == 1
                    ? (DxfTableBreakFlowDirection)breaks.Direction
                    : DxfTableBreakFlowDirection.Right;
            set
            {
                if (!Enum.IsDefined(typeof(DxfTableBreakFlowDirection), value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Right, Down or Left.");
                }

                TableBreaks breaks = BreaksToWrite();
                breaks.Flow = (int)value;
                WriteBreaks(breaks);
            }
        }

        /// <summary>
        /// Gets or sets whether the title and header rows are repeated at the top of every later piece, as AutoCAD's
        /// Properties row Repeat top labels; their heights count in each piece.
        /// </summary>
        /// <exception cref="InvalidOperationException">As <see cref="BreakEnabled"/>.</exception>
        public bool RepeatTopLabels
        {
            get => (ReadBreaks()?.Options & BreaksRepeatTop) == BreaksRepeatTop;
            set => SetOption(BreaksRepeatTop, value);
        }

        /// <summary>
        /// Gets or sets AutoCAD's Properties row Repeat bottom labels, kept for AutoCAD: a table of its Standard style has no
        /// footer rows to repeat, and none are repeated here.
        /// </summary>
        /// <exception cref="InvalidOperationException">As <see cref="BreakEnabled"/>.</exception>
        public bool RepeatBottomLabels
        {
            get => (ReadBreaks()?.Options & BreaksRepeatBottom) == BreaksRepeatBottom;
            set => SetOption(BreaksRepeatBottom, value);
        }

        /// <summary>Gets or sets whether a piece may be put where it is moved, as AutoCAD's Properties row Manual positions.</summary>
        /// <exception cref="InvalidOperationException">As <see cref="BreakEnabled"/>.</exception>
        public bool AllowManualPositions
        {
            get => (ReadBreaks()?.Options & BreaksManualPositions) == BreaksManualPositions;
            set => SetOption(BreaksManualPositions, value);
        }

        /// <summary>Gets or sets whether each piece may have a height of its own, as AutoCAD's Properties row Manual heights.</summary>
        /// <exception cref="InvalidOperationException">As <see cref="BreakEnabled"/>.</exception>
        public bool AllowManualHeights
        {
            get => (ReadBreaks()?.Options & BreaksManualHeights) == BreaksManualHeights;
            set => SetOption(BreaksManualHeights, value);
        }

        #endregion

        #region The record

        // One break of its own: where the piece stands and how high it is, by its flags.
        internal sealed class BreakEntryOf
        {
            internal GeoVector3 Point;
            internal double Height;
            internal int Flags;
        }

        // A piece: where it stands from the table's point, in world coordinates, and its rows of the table, the labels repeated
        // above them left out.
        internal struct BreakPiece
        {
            internal GeoVector3 Offset;
            internal int First;
            internal int Last;
        }

        // The run of ACAD_ROUNDTRIP_2008_TABLE_ENTITY. Kind 1 is a table with breaks, on or off; 2 one that never had them.
        internal sealed class TableBreaks
        {
            internal string Content = "0";
            internal string Geometry = "0";
            internal int Kind = 2;
            internal int Options;
            internal int Flow = 1;
            internal double Spacing;
            internal int TopRows;
            internal int BottomRows;
            internal readonly List<BreakEntryOf> Entries = new List<BreakEntryOf>();
            internal readonly List<BreakPiece> Pieces = new List<BreakPiece>();
            internal readonly List<string> Handles = new List<string>();

            // What a copy of the table takes: its own settings, not the pieces nor the records of the table it was taken from.
            internal TableBreaks OfCopy()
            {
                var copy = new TableBreaks
                {
                    Kind = Kind,
                    Options = Options,
                    Flow = Flow,
                    Spacing = Spacing,
                    BottomRows = BottomRows,
                };
                copy.Entries.AddRange(
                    Entries.Select(e => new BreakEntryOf
                    {
                        Point = e.Point,
                        Height = e.Height,
                        Flags = e.Flags,
                    })
                );
                return copy;
            }

            // The direction the pieces run: 3, both of Right and Down, AutoCAD 2021 lays out as Down.
            internal int Direction =>
                Flow == ((int)DxfTableBreakFlowDirection.Right | (int)DxfTableBreakFlowDirection.Down)
                    ? (int)DxfTableBreakFlowDirection.Down
                    : Flow;

            // Whether a piece has a height of its own: manual heights on, and the flag of a height.
            internal bool HasOwnHeight(int piece) =>
                (Options & BreaksManualHeights) != 0
                && piece < Entries.Count
                && (Entries[piece].Flags & BreakHigh) != 0;

            // A height counts with its flag alone: AutoCAD 2021 laid a table whose first break held 40 and the flag of a
            // point only as one piece.
            internal double HeightOf(int piece)
            {
                int of = HasOwnHeight(piece) ? piece : 0;
                return of < Entries.Count && (Entries[of].Flags & BreakHigh) != 0 ? Entries[of].Height : 0.0;
            }
        }

        /// <summary>The XRECORD that holds the run of the table's breaks; null where the table has none.</summary>
        internal DxfXrecord BreakRecord()
        {
            DxfDBDictionary dictionary = IsResident ? ExtensionDictionary : null;

            if (dictionary == null || !dictionary.Contains(BreakEntry))
            {
                return null;
            }

            return
                dictionary.GetAt(BreakEntry) is DxfXrecord record
                && record.Data.Any(g => g.TypeCode == 102 && g.Value.Trim() == BreakRun)
                ? record
                : null;
        }

        // Whether the XRECORD of the table holds breaks, on or off, asked of its bytes.
        private bool MayBeBroken()
        {
            DxfFile file = Item.File;
            DxfItem dictionary = file.ObjectItem(file.ExtensionDictionaryOf(Item));
            DxfItem record =
                dictionary == null || dictionary.Type != "DICTIONARY"
                    ? null
                    : file.ObjectItem(EntryOf(file.GroupsOf(dictionary), BreakEntry));
            return record != null && record.Type == "XRECORD" && file.HoldsBreaks(record);
        }

        // Where the run begins (its 102) and ends (the next run, else the end of the data).
        private static void RunOf(IReadOnlyList<DxfTypedValue> data, out int from, out int to)
        {
            from = 0;

            while (from < data.Count && !(data[from].TypeCode == 102 && data[from].Value.Trim() == BreakRun))
            {
                from++;
            }

            to = Math.Min(data.Count, from + 1);

            while (to < data.Count && data[to].TypeCode != 102)
            {
                to++;
            }
        }

        // The breaks of a copy in no file, which has no extension dictionary: given an XRECORD as it is added to a drawing.
        private TableBreaks _copiedBreaks;

        // A copy added to a drawing is broken as the table it was taken from.
        private void BreakAsCopied()
        {
            TableBreaks copied = _copiedBreaks;
            _copiedBreaks = null;

            if (copied == null || copied.Kind != 1 || !Item.File.Supports(1021))
            {
                return;
            }

            TableBreaks breaks = BreaksToWrite();
            breaks.Options = copied.Options;
            breaks.Flow = copied.Flow;
            breaks.Spacing = copied.Spacing;
            breaks.BottomRows = copied.BottomRows;
            breaks.Entries.Clear();
            breaks.Entries.AddRange(copied.Entries);
            WriteBreaks(breaks);
        }

        /// <summary>The breaks of the table as its XRECORD holds them; null where it holds none, or not as AutoCAD writes them.</summary>
        internal TableBreaks ReadBreaks()
        {
            DxfXrecord record = BreakRecord();

            if (record == null)
            {
                return IsResident ? null : _copiedBreaks;
            }

            IReadOnlyList<DxfTypedValue> data = record.Data;
            RunOf(data, out int at, out int end);
            var breaks = new TableBreaks();
            bool whole = true;

            string Next(int code)
            {
                at++;

                if (!whole || at >= end || data[at].TypeCode != code)
                {
                    whole = false;
                    return "0";
                }

                return data[at].Value.Trim();
            }

            int Count(int code) =>
                int.TryParse(Next(code), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
            double Number(int code) => Numbers.TryRead(Next(code), out double value) ? value : 0.0;
            GeoVector3 Point()
            {
                double x = Number(10);
                double y = Number(20);
                return new GeoVector3(x, y, Number(30));
            }

            breaks.Content = Next(360);
            breaks.Kind = Count(70);

            if (breaks.Kind != 1)
            {
                return whole ? breaks : null;
            }

            breaks.Options = Count(90);
            breaks.Flow = Count(90);
            breaks.Spacing = Number(40);
            breaks.TopRows = Count(90);
            breaks.BottomRows = Count(90);

            for (int k = Count(90); whole && k > 0; k--)
            {
                GeoVector3 point = Point();
                double height = Number(40);
                breaks.Entries.Add(
                    new BreakEntryOf
                    {
                        Point = point,
                        Height = height,
                        Flags = Count(90),
                    }
                );
            }

            for (int k = Count(90); whole && k > 0; k--)
            {
                GeoVector3 offset = Point();
                int first = Count(90);
                breaks.Pieces.Add(
                    new BreakPiece
                    {
                        Offset = offset,
                        First = first,
                        Last = Count(90),
                    }
                );
            }

            for (int k = Count(90); whole && k > 0; k--)
            {
                breaks.Handles.Add(Next(330));
            }

            breaks.Geometry = at + 1 < end && data[at + 1].TypeCode == 361 ? data[at + 1].Value.Trim() : "0";
            return whole ? breaks : null;
        }

        // The breaks to be changed: as the table has them, else as AutoCAD gives a table it first breaks. A table with no
        // XRECORD is given one with its TABLECONTENT.
        private TableBreaks BreaksToWrite()
        {
            CheckEditable();

            if (!IsResident || Item.File.Database == null || !Item.File.Supports(1021))
            {
                throw new InvalidOperationException(
                    "A table is broken in a drawing of R2007 (AC1021) or later: add the table to one first."
                );
            }

            MergeAsLoaded();

            if (BreakRecord() == null)
            {
                NewContent();
            }

            TableBreaks breaks = ReadBreaks()
                ?? throw new InvalidOperationException(
                    "The table " + Handle + " holds its breaks in a form that is not read, and is not changed."
                );

            if (breaks.Kind != 1)
            {
                breaks.Kind = 1;
                breaks.Options = 0;
                breaks.Flow = 1;
                breaks.Spacing = DefaultSpacing();
            }

            if (breaks.Entries.Count == 0)
            {
                // AutoCAD 2021 reads a height only with its flag: a first break of none was read as no break height at all.
                breaks.Entries.Add(new BreakEntryOf { Height = Height, Flags = BreakHigh });
            }

            return breaks;
        }

        private double DefaultSpacing()
        {
            string given = StyleLooks()[2][Array.IndexOf(KindLookCodes, 140)];
            List<KeyValuePair<int, string>> own = OwnLooks(Read())[2];
            int at = own.FindIndex(g => g.Key == 140);
            double height = Numbers.TryRead(at >= 0 ? own[at].Value : given, out double h) && h > 0.0 ? h : 4.5;
            return 5.5 * height;
        }

        private void SetOption(int option, bool on)
        {
            TableBreaks breaks = BreaksToWrite();
            breaks.Options = on ? breaks.Options | option : breaks.Options & ~option;
            WriteBreaks(breaks);
        }

        // An entry for the piece that gives it the point.
        private static void PlaceEntry(TableBreaks breaks, int index, GeoVector3 point)
        {
            while (breaks.Entries.Count <= index)
            {
                breaks.Entries.Add(new BreakEntryOf { Height = breaks.HeightOf(0) });
            }

            breaks.Entries[index].Point = point;
            breaks.Entries[index].Flags |= BreakPoint;
        }

        /// <summary>Writes the breaks into the XRECORD, their pieces laid out anew from the rows, every other run of the record kept.</summary>
        internal void WriteBreaks(TableBreaks breaks, bool layOut = true)
        {
            if (!IsResident)
            {
                _copiedBreaks = breaks;
                return;
            }

            if (layOut)
            {
                breaks.TopRows = (breaks.Options & BreaksRepeatTop) != 0 ? LabelRows() : 0;
                List<BreakPiece> pieces = LayOut(breaks);
                breaks.Pieces.Clear();
                breaks.Pieces.AddRange(pieces);
            }

            string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);
            string Real(double value) => AsReal(value + 0.0);
            var run = new List<DxfTypedValue>
            {
                new DxfTypedValue(102, BreakRun),
                new DxfTypedValue(360, breaks.Content),
                new DxfTypedValue(70, "1"),
                new DxfTypedValue(90, Whole(breaks.Options)),
                new DxfTypedValue(90, Whole(breaks.Flow)),
                new DxfTypedValue(40, Real(breaks.Spacing)),
                new DxfTypedValue(90, Whole(breaks.TopRows)),
                new DxfTypedValue(90, Whole(breaks.BottomRows)),
                new DxfTypedValue(90, Whole(breaks.Entries.Count)),
            };

            void Point(GeoVector3 p)
            {
                run.Add(new DxfTypedValue(10, Real(p.X)));
                run.Add(new DxfTypedValue(20, Real(p.Y)));
                run.Add(new DxfTypedValue(30, Real(p.Z)));
            }

            foreach (BreakEntryOf entry in breaks.Entries)
            {
                Point(entry.Point);
                run.Add(new DxfTypedValue(40, Real(entry.Height)));
                run.Add(new DxfTypedValue(90, Whole(entry.Flags)));
            }

            run.Add(new DxfTypedValue(90, Whole(breaks.Pieces.Count)));

            foreach (BreakPiece piece in breaks.Pieces)
            {
                Point(piece.Offset);
                run.Add(new DxfTypedValue(90, Whole(piece.First)));
                run.Add(new DxfTypedValue(90, Whole(piece.Last)));
            }

            run.Add(new DxfTypedValue(90, Whole(breaks.Handles.Count)));
            run.AddRange(breaks.Handles.Select(handle => new DxfTypedValue(330, handle)));
            run.Add(new DxfTypedValue(361, breaks.Geometry));

            DxfXrecord record = BreakRecord();
            IReadOnlyList<DxfTypedValue> data = record.Data;
            RunOf(data, out int from, out int to);
            record.SetKept(data.Take(from).Concat(run).Concat(data.Skip(to)).ToList());
        }

        #endregion

        #region The pieces

        // The title and header rows the table has, which a later piece repeats.
        private int LabelRows()
        {
            int rows = NumRows;
            int labels = 0;

            while (labels < Math.Min(2, rows) && RowType(labels) != DxfRowType.DataRow)
            {
                labels++;
            }

            return labels;
        }

        // How far a row is drawn from its place in the whole table: nought, but for the rows of the later pieces of a broken
        // table. The labels a later piece repeats are a row of the first.
        private GeoVector3 ShiftOfRow(Layout layout, int row, GeoVector3 down)
        {
            List<BreakPiece> pieces = BreakPieces();

            for (int k = 1; k < pieces.Count; k++)
            {
                if (row >= pieces[k].First && row <= pieces[k].Last)
                {
                    // The piece's rows stand below its labels, the rows before the first piece's first.
                    double up = 0.0;

                    for (int r = pieces[0].First; r < pieces[k].First; r++)
                    {
                        up += Real(layout.Groups, layout.RowAt[r]);
                    }

                    return pieces[k].Offset + down.Multiply(-up);
                }
            }

            return new GeoVector3(0.0, 0.0, 0.0);
        }

        // The row and column of a broken table under a point given from the table's point: each piece in turn, its repeated
        // labels above its rows; false where no piece is there.
        private bool PlaceInPieces(
            Layout layout,
            List<BreakPiece> pieces,
            GeoVector3 offset,
            GeoVector3 along,
            GeoVector3 down,
            double slack,
            out int row,
            out int column
        )
        {
            double labelled = 0.0;

            for (int r = 0; r < pieces[0].First; r++)
            {
                labelled += Real(layout.Groups, layout.RowAt[r]);
            }

            foreach (BreakPiece piece in pieces)
            {
                GeoVector3 local = offset - piece.Offset;
                column = Place(layout, layout.ColumnAt, local.DotProduct(along), slack);
                double y = local.DotProduct(down);

                if (column < 0 || y < -slack)
                {
                    continue;
                }

                if (labelled > 0.0 && y <= labelled + slack)
                {
                    row = Place(layout, layout.RowAt, y, slack);
                    return true;
                }

                double above = 0.0;

                for (int r = 0; r < piece.First; r++)
                {
                    above += Real(layout.Groups, layout.RowAt[r]);
                }

                row = Place(layout, layout.RowAt, y - labelled + above, slack);

                // The top line of a piece is the bottom of the rows before it, which are not in it.
                if (row >= 0)
                {
                    row = Math.Max(row, piece.First);
                }

                if (row >= 0 && row <= piece.Last)
                {
                    return true;
                }
            }

            row = column = -1;
            return false;
        }

        /// <summary>
        /// Gets the pieces the table is drawn in as its rows stand now: one of every row where it is not broken. Of a table of
        /// 8 rows 9 high, the title 11, broken at 40, two pieces: rows 0 to 3 at the table's point and rows 4 to 7 one spacing
        /// to their right. The list is a copy; a change of the table after it is taken is not in it.
        /// </summary>
        /// <returns>The pieces in their order, the first at the table's point.</returns>
        public IReadOnlyList<DxfTableBreakPiece> GetBreakPieces()
        {
            List<BreakPiece> pieces = BreakPieces();
            var found = new DxfTableBreakPiece[pieces.Count];

            for (int k = 0; k < found.Length; k++)
            {
                // In one piece the labels a later one would repeat are rows of it like the others.
                int first = found.Length == 1 ? 0 : pieces[k].First;
                found[k] = new DxfTableBreakPiece(pieces[k].Offset, first, pieces[k].Last);
            }

            return Array.AsReadOnly(found);
        }

        /// <summary>The pieces the table is broken into as its rows stand; one of every row where it is not broken.</summary>
        internal List<BreakPiece> BreakPieces()
        {
            // Every table drawn and saved asks: the bytes of the XRECORD say first whether there is anything to read.
            TableBreaks breaks = IsResident && !MayBeBroken() ? null : ReadBreaks();
            return breaks == null || breaks.Kind != 1 || (breaks.Options & BreaksOn) == 0
                ? new List<BreakPiece> { new BreakPiece { Last = NumRows - 1 } }
                : LayOut(breaks);
        }

        // The rows of each piece and where it stands, as AutoCAD 2021 lays them out: rows while their heights add to no more
        // than the break height, one at least, rows merged together never apart; each piece the spacing from the one before it
        // by the direction, or where it was put.
        private List<BreakPiece> LayOut(TableBreaks breaks)
        {
            Layout layout = Read();
            int rows = layout.Rows;
            var pieces = new List<BreakPiece>();

            if ((breaks.Options & BreaksOn) == 0)
            {
                pieces.Add(new BreakPiece { Last = rows - 1 });
                return pieces;
            }

            int columns = layout.Columns;
            int[] owner = Owners(layout);
            int labels = (breaks.Options & BreaksRepeatTop) != 0 ? LabelRows() : 0;
            var high = new double[rows];

            for (int r = 0; r < rows; r++)
            {
                high[r] = Real(layout.Groups, layout.RowAt[r]);
            }

            double labelled = high.Take(labels).Sum();
            double width = Width;
            Frame(layout, out GeoVector3 normal, out _, out GeoVector3 along, out GeoVector3 down);
            GeoVector3 across = DxfOcsTransform.Normalized(along);
            GeoVector3 up = DxfOcsTransform.Normalized(normal.CrossProduct(across));

            // Which way the rows run along that: AutoCAD 2021's direction Down is up for a table whose rows run up.
            double onward = down.DotProduct(up) > 0.0 ? 1.0 : -1.0;
            if (labels >= rows)
            {
                labels = 0;
            }

            double x = 0.0;
            double y = 0.0;
            double before = 0.0;

            // Every piece holds the labels repeated, the first among them: its rows are counted after them.
            for (int first = labels; first < rows; )
            {
                int index = pieces.Count;
                double limit = breaks.HeightOf(index);
                double sum = labels > 0 ? labelled : 0.0;
                int next = first;

                while (next < rows)
                {
                    // The rows from here that hang together by a merged cell.
                    int end = next + 1;

                    while (
                        end < rows
                        && Enumerable
                            .Range(0, columns)
                            .Any(c => owner[end * columns + c] == owner[(end - 1) * columns + c])
                    )
                    {
                        end++;
                    }

                    double more = 0.0;

                    for (int r = next; r < end; r++)
                    {
                        more += high[r];
                    }

                    // Nought is no limit; a height below nought, which AutoCAD 2021 takes, leaves each piece one row.
                    if (next > first && limit != 0.0 && sum + more > limit + Tolerance.Default.EqualPoint)
                    {
                        break;
                    }

                    sum += more;
                    next = end;
                }

                if (index > 0)
                {
                    if (
                        (breaks.Options & BreaksManualPositions) != 0
                        && index < breaks.Entries.Count
                        && (breaks.Entries[index].Flags & BreakPoint) != 0
                    )
                    {
                        x = breaks.Entries[index].Point.DotProduct(across);
                        y = breaks.Entries[index].Point.DotProduct(up);
                    }
                    else if (breaks.Direction == (int)DxfTableBreakFlowDirection.Down)
                    {
                        y += onward * (before + breaks.Spacing);
                    }
                    else
                    {
                        x +=
                            (breaks.Direction == (int)DxfTableBreakFlowDirection.Left ? -1.0 : 1.0)
                            * (width + breaks.Spacing);
                    }
                }

                pieces.Add(
                    new BreakPiece
                    {
                        Offset = across.Multiply(x).Add(up.Multiply(y)),
                        First = first,
                        Last = next - 1,
                    }
                );
                before = sum;
                first = next;
            }

            return pieces;
        }

        // A move, turn or scale carried into what the breaks hold of their own: their points, heights and spacing. The places
        // of pieces nobody put anywhere follow from the table's frame. A mirror (no turn given) leaves the points where they
        // are from the table's point, as AutoCAD 2021's MIRROR leaves a piece put at (150, -80) in any mirror line.
        private void TransformBreaks(GeoTransform3 linear, double scale)
        {
            var x = new GeoVector3(1.0, 0.0, 0.0);
            var y = new GeoVector3(0.0, 1.0, 0.0);

            // A move alone leaves the record as it is, as AutoCAD 2021's MOVE does.
            bool turned =
                linear == null
                    ? Math.Abs(scale - 1.0) > 1E-9
                    : !linear.Transform(x).IsEqualTo(x, Tolerance.Default)
                        || !linear.Transform(y).IsEqualTo(y, Tolerance.Default);
            // The bytes of the XRECORD say first whether there is a table broken to read: one that never was has its own too.
            TableBreaks breaks = turned && !(IsResident && !MayBeBroken()) ? ReadBreaks() : null;

            if (breaks == null || breaks.Kind != 1)
            {
                return;
            }

            breaks.Spacing *= scale;

            foreach (BreakEntryOf entry in breaks.Entries)
            {
                entry.Height *= scale;
                entry.Point = linear == null ? entry.Point.Multiply(scale) : linear.Transform(entry.Point);
            }

            WriteBreaks(breaks);
        }

        #endregion
    }
}
