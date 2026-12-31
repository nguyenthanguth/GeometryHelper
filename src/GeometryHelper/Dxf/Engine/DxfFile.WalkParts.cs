using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GeometryHelper.Dxf
{
    // The walk of a large file in parts, on several threads. The header, the classes and the tables are walked first, alone,
    // as what they say decides what is noted further on; what stands after them is cut into parts that each begin with a
    // record, found by its bytes. A part is taken only where the one before it ended exactly on its first record, in the
    // section it was walked in; else, and where anything is thrown, the file is walked from its start on one thread, which
    // gives what it always gave, its messages too. A state of 800 MB of a drawing of 50 000 blocks was walked in 375 ms on
    // one thread.
    internal sealed partial class DxfFile
    {
        /// <summary>
        /// The bytes a part of the walk has at least, so that a file of less than two of them is walked on one thread. Set by
        /// the tests alone, which walk small drawings in many parts; what is read is the same whatever it is.
        /// </summary>
        internal static int WalkPartBytes = 4 << 20;

        /// <summary>How many parts the file was last walked in; 1 where it was walked on one thread.</summary>
        internal int WalkedParts { get; private set; }

        /// <summary>How many times a record to cut the file at was looked for, by going through its lines.</summary>
        internal int CutsSought { get; private set; }

        private Walk Walked(CancellationToken stop)
        {
            WalkedParts = 1;
            int part = WalkPartBytes;

            // A reading asked for behind other work, on a thread of low priority, takes no more than its own.
            if (
                _length / 2 < part
                || Environment.ProcessorCount < 2
                || Thread.CurrentThread.Priority < ThreadPriority.Normal
            )
            {
                return new Walk(this, stop);
            }

            try
            {
                return WalkedInParts(stop, part) ?? new Walk(this, stop);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e) when (e is FormatException || e is AggregateException)
            {
                // Walked again from the start, which says what is wrong with the file and on which line.
                return new Walk(this, stop);
            }
        }

        private Walk WalkedInParts(CancellationToken stop, int part)
        {
            var first = new Walk(this, stop, _decoding.Start, null);

            // Where no text style is met before the drawing, a STYLE table stands after it, or there is none.
            if (first.Ended || !first.MetStyle)
            {
                return null;
            }

            int from = first.EndAt;
            int count = Math.Min(Environment.ProcessorCount, (_length - from) / part);

            if (count < 2)
            {
                return null;
            }

            var begins = new List<int> { from };
            int size = (_length - from) / count;
            int reached = from;

            for (int i = 1; i < count; i++)
            {
                // No record begins between the last place looked from and the one found: a record of many megabytes, an
                // OLE object's, was gone through once for each part that would have begun in it, 45 MB read in 390 ms
                // for 150.
                if (from + i * size <= reached)
                {
                    continue;
                }

                CutsSought++;
                reached = RecordAfter(from + i * size);

                if (reached < _length)
                {
                    begins.Add(reached);
                }
            }

            var options = new ParallelOptions { CancellationToken = stop };
            var opened = new List<KeyValuePair<int, string>>[begins.Count];
            Parallel.For(0, begins.Count, options, i =>
                opened[i] = SectionsOpened(begins[i], i + 1 < begins.Count ? begins[i + 1] : _length)
            );

            var sections = new string[begins.Count];
            string section = first.Section;

            for (int i = 0; i < begins.Count; i++)
            {
                sections[i] = section;

                if (opened[i].Count > 0)
                {
                    section = opened[i][opened[i].Count - 1].Value;
                }
            }

            var parts = new Walk[begins.Count];
            Parallel.For(0, begins.Count, options, i =>
                parts[i] = new Walk(
                    this,
                    stop,
                    begins[i],
                    sections[i],
                    i + 1 < begins.Count ? begins[i + 1] : int.MaxValue,
                    first.Unnamed != null
                )
            );

            int records = first.Starts.Count;

            foreach (Walk walked in parts)
            {
                records += walked.Starts.Count;
            }

            // Sized once: the lists of a million records are not doubled as the parts are put together.
            first.Starts.Capacity = records;
            first.Types.Capacity = records;

            for (int i = 0; i < parts.Length; i++)
            {
                if (first.EndAt != begins[i] || first.Section != sections[i])
                {
                    return null;
                }

                first.Append(parts[i]);

                // What stands after the EOF is not read.
                if (parts[i].Ended)
                {
                    WalkedParts = i + 2;

                    if (!first.HasEntities)
                    {
                        throw NoEntities();
                    }

                    return first;
                }
            }

            return null;
        }

        private static FormatException NoEntities() =>
            new FormatException("This is not a DXF that can be read: it has no ENTITIES section.");

        /// <summary>
        /// Where the first record at or past a byte begins: a line of the code 0 whose next line is a word of capitals. A value
        /// 0 is followed by a code, which is a number, so that no value is taken for a record; where what is found is not one
        /// all the same, the part before does not end on it and the file is walked on one thread.
        /// </summary>
        private int RecordAfter(int at)
        {
            LineEnd(at, out int line);

            while (line < _length)
            {
                int end = LineEnd(line, out int next);

                if (next < _length && IsZero(line, end) && _bytes[next] >= (byte)'A' && _bytes[next] <= (byte)'Z')
                {
                    return line;
                }

                line = next;
            }

            return _length;
        }

        private bool IsZero(int start, int end)
        {
            while (start < end && _bytes[start] == (byte)' ')
            {
                start++;
            }

            return end - start == 1 && _bytes[start] == (byte)'0';
        }

        /// <summary>The sections opened by records that begin between two bytes, each where it begins and its name, in order.</summary>
        private List<KeyValuePair<int, string>> SectionsOpened(int from, int to)
        {
            var opened = new List<KeyValuePair<int, string>>();
            int at = from;

            while ((at = Array.IndexOf(_bytes, (byte)'S', at, to - at)) >= 0)
            {
                if (StartsWith(_bytes, at, _length, "SECTION") && (at == 0 || _bytes[at - 1] == (byte)'\n'))
                {
                    // The word alone on its line, then the code 2, then the name.
                    LineEnd(at, out int code);

                    if (code < _length)
                    {
                        int codeEnd = LineEnd(code, out int name);

                        if (name < _length && TryCode(_bytes, code, codeEnd, out int two) && two == 2)
                        {
                            opened.Add(new KeyValuePair<int, string>(at, Text(name, LineEnd(name, out _)).Trim()));
                        }
                    }
                }

                at++;
            }

            return opened;
        }

        private sealed partial class Walk
        {
            // Whether this is a walk of a part of the file, which does not say what the whole lacks.
            private readonly bool _part;

            // The section the walk begins in, then the one it ended in, and the first record of that: -1 where the section
            // was opened before the walk began.
            private string _section;
            private int _openFirst;

            /// <summary>The walk of the header and the tables: stops before the first record of BLOCKS or ENTITIES.</summary>
            internal Walk(DxfFile file, CancellationToken stop, int from, string section)
                : this(file, stop, from, section, int.MaxValue, false, true) { }

            /// <summary>The walk of a part, from a record to the first at or past a byte.</summary>
            internal Walk(DxfFile file, CancellationToken stop, int from, string section, int limit, bool unnamed)
                : this(file, stop, from, section, limit, unnamed, false) { }

            private Walk(
                DxfFile file,
                CancellationToken stop,
                int from,
                string section,
                int limit,
                bool unnamed,
                bool toDrawing
            )
            {
                _file = file;
                _stop = stop;
                _at = from;
                _limit = limit;
                _toDrawing = toDrawing;
                _part = true;
                _section = section;

                if (!toDrawing)
                {
                    _styleMet = true;
                    Unnamed = unnamed ? new List<int>() : null;
                }

                Run();
            }

            /// <summary>Whether the walk met the EOF.</summary>
            internal bool Ended { get; private set; }

            /// <summary>Where the record the walk stopped before begins.</summary>
            internal int EndAt { get; private set; }

            internal string Section => _section;

            internal bool MetStyle => _styleMet;

            internal bool HasEntities { get; private set; }

            /// <summary>Takes in what the walk of the part that follows found, as one walk over both would have.</summary>
            internal void Append(Walk next)
            {
                int before = Starts.Count;

                foreach (Section section in next.Sections)
                {
                    Sections.Add(
                        section.First < 0
                            ? new Section(section.Name, _openFirst, section.Last + before)
                            : new Section(section.Name, section.First + before, section.Last + before)
                    );
                }

                if (next._section != null && next._openFirst >= 0)
                {
                    _openFirst = next._openFirst + before;
                }

                _section = next._section;
                EndAt = next.EndAt;
                HasEntities |= next.HasEntities;
                Starts.AddRange(next.Starts);
                Types.AddRange(next.Types);
                Extra.AddRange(next.Extra);
                CrLf += next.CrLf;
                Lf += next.Lf;
                Padded += next.Padded;

                if (next.Unnamed != null)
                {
                    Unnamed?.AddRange(next.Unnamed);
                }

                MostHandle = Math.Max(MostHandle, next.MostHandle);
                MostPointed = Math.Max(MostPointed, next.MostPointed);
                Bare |= next.Bare;
                BareViewport |= next.BareViewport;
                Clash |= next.Clash;

                // A set nothing was taken out of gives what it holds in the order it was put in: that of the file.
                Named.UnionWith(next.Named);
                Suspects.UnionWith(next.Suspects);

                if (next._met.Length > _met.Length)
                {
                    Array.Resize(ref _met, next._met.Length);
                }

                for (int i = 0; i < next._met.Length; i++)
                {
                    Clash |= (_met[i] & next._met[i]) != 0;
                    _met[i] |= next._met[i];
                }

                if (next._metBeyond != null)
                {
                    foreach (ulong handle in next._metBeyond)
                    {
                        Met(handle);
                    }
                }
            }
        }
    }
}
