using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        // The bodies of regions written anew and not yet made into their data: regions united one by one, 500 boxes into one,
        // made the data of the whole region at each union, 10 of 21 s, and make it once, when it is next read or saved.

        /// <summary>The SAB of an entity still to be made, kept in the piece of its record of the data store.</summary>
        internal sealed class PendingSab : PendingRecord
        {
            private readonly Rec _record;

            internal PendingSab(Rec record, int at, Func<Rec> make, Action<Rec> settled)
            {
                _record = record;
                At = at;
                Make = make;
                Settled = settled;
            }

            /// <inheritdoc/>
            internal override int At { get; }

            /// <inheritdoc/>
            internal override Rec Base => _record;

            /// <summary>Makes the record that is to stand there.</summary>
            internal Func<Rec> Make { get; set; }

            /// <summary>Called with the record once it is made.</summary>
            internal Action<Rec> Settled { get; set; }

            /// <inheritdoc/>
            internal override Rec Settle(Rec record)
            {
                Rec made = Make();
                Settled(made);
                return made;
            }
        }

        /// <summary>The lines of a modeler's data of text still to be made, kept in the piece of the entity's own record.</summary>
        internal sealed class PendingSat : PendingRecord
        {
            private readonly DxfFile _file;
            private readonly Rec _record;

            internal PendingSat(DxfFile file, Rec record)
            {
                _file = file;
                _record = record;
            }

            /// <inheritdoc/>
            internal override Rec Base => _record;

            /// <summary>Makes the groups 1 and 3 that are to stand in the record's place of them.</summary>
            internal Func<List<KeyValuePair<int, string>>> Lines { get; set; }

            /// <summary>Called with the record once it is made.</summary>
            internal Action<Rec> Settled { get; set; }

            /// <inheritdoc/>
            internal override Rec Settle(Rec record)
            {
                // The groups 1 and 3 of AcDbModelerGeometry give way to the new ones, all else copied as it stands.
                var b = new Builder(_file);
                var walk = new PairWalk(record);
                bool modeler = false;
                bool written = false;
                int from = record.Start;

                while (walk.Next(out Pair pair))
                {
                    if (pair.Code == 100)
                    {
                        modeler = _file.Text(record, pair).Trim() == "AcDbModelerGeometry";
                    }
                    else if (modeler && (pair.Code == 1 || pair.Code == 3))
                    {
                        b.Raw(record, from, pair.Start);
                        from = pair.End;

                        if (!written)
                        {
                            written = true;

                            foreach (KeyValuePair<int, string> line in Lines())
                            {
                                b.Group(line.Key, line.Value);
                            }
                        }
                    }
                }

                b.Raw(record, from, record.End);
                Rec made = b.Done(record.Type);
                Settled(made);
                return made;
            }
        }

        /// <summary>
        /// What stands for the data of ACIS of an entity as it is now, for a reader that keeps what it read of it: what is
        /// still to be made of it, else the record it stands in, of the data store for a SAB and the entity's own for lines of
        /// text; null where there is none.
        /// </summary>
        internal object AcisStamp(DxfItem item, string handle)
        {
            if (handle == null)
            {
                return item.Piece?.Pending is PendingSat sat ? sat : (object)RecordAt(item, 0).Bytes;
            }

            if (!TryHex(handle.Trim(), out ulong key) || key == 0)
            {
                return null;
            }

            Dictionary<ulong, AcisPlace> places = _acisPlaces ?? (_acisPlaces = IndexAcis());

            if (!places.TryGetValue(key, out AcisPlace place) || !Stands(ref places, key, ref place))
            {
                return null;
            }

            return place.Piece?.Pending is PendingSab sab && sab.At == place.At ? sab : (object)RecordAt(place).Bytes;
        }

        /// <summary>
        /// Leaves the SAB of an entity to be made when its record of the data store is next read, as <see cref="SetAcisData"/>
        /// would write it now. False, nothing written, where the file has no record of its own piece for it, as one read from a
        /// file and not yet written over has none.
        /// </summary>
        internal bool DeferAcisData(DxfItem item, string handle, Func<byte[]> sab, Action<Rec> settled)
        {
            if (handle == null || !TryHex(handle.Trim(), out ulong key) || key == 0 || !CanDefer(item))
            {
                return false;
            }

            Dictionary<ulong, AcisPlace> places = _acisPlaces ?? (_acisPlaces = IndexAcis());

            if (
                !places.TryGetValue(key, out AcisPlace place)
                || !Stands(ref places, key, ref place)
                || place.Piece == null
                || _acisSchema < 0
            )
            {
                return false;
            }

            int number = _acisSchema;
            Func<Rec> make = () => AcisRecord(handle, sab(), number);
            Unread(key);

            if (place.Piece.Pending is PendingSab waiting && waiting.At == place.At)
            {
                waiting.Make = make;
                waiting.Settled = settled;
            }
            else
            {
                // Whatever else waits in the piece is put in first.
                Rec record = place.Piece.Records[place.At];
                place.Piece.Defer(new PendingSab(record, place.At, make, settled));
            }

            _editCount++;
            return true;
        }

        /// <summary>
        /// Leaves the lines of an entity's data of text to be made when its record is next read. False, nothing written, where
        /// its records cannot be kept apart (<see cref="CanDefer"/>).
        /// </summary>
        internal bool DeferAcisLines(DxfItem item, Func<List<KeyValuePair<int, string>>> lines, Action<Rec> settled)
        {
            if (!CanDefer(item))
            {
                return false;
            }

            Editable(item);

            if (!(item.Piece.Pending is PendingSat waiting))
            {
                waiting = new PendingSat(this, item.Piece.Records[0]);
            }

            waiting.Lines = lines;
            waiting.Settled = settled;
            item.Piece.Defer(waiting);
            UsageChanged();
            _editCount++;
            item.Changed(item.Type);

            // As the writing of the lines at once leaves it (ReplaceOwn): what a block holds and where it is placed is read again.
            TableEdited(item);
            return true;
        }
    }
}
