using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        /// <summary>
        /// What the copy going into this drawing leaves behind, gathered to be said as one once it ends; null between copies.
        /// </summary>
        internal CopyLosses Losses { get; set; }

        /// <summary>
        /// What a copy into a drawing leaves behind: the bodies that drawing's version cannot be given, those with no data to
        /// give it, the surfaces it cannot be given where they are to stand, and the blocks copied whose entities not read stay in
        /// their DWG.
        /// </summary>
        internal sealed class CopyLosses
        {
            private readonly SortedDictionary<string, int> _cannot = new SortedDictionary<string, int>(
                StringComparer.Ordinal
            );
            private readonly SortedDictionary<string, int> _empty = new SortedDictionary<string, int>(
                StringComparer.Ordinal
            );
            private readonly SortedDictionary<string, int> _notMoved = new SortedDictionary<string, int>(
                StringComparer.Ordinal
            );
            private readonly HashSet<DxfItem> _behind = new HashSet<DxfItem>();
            private readonly Dictionary<DxfDatabase, List<DxfBlockTableRecord>> _unread =
                new Dictionary<DxfDatabase, List<DxfBlockTableRecord>>();

            /// <summary>
            /// Whether a body among the entities given to be copied is left out too, as in <c>Insert</c>, and not refused.
            /// </summary>
            internal bool LeavesGiven { get; set; }

            private int _movedPathArrays;

            /// <summary>Counts an associative path array that was moved as it was inserted, and left without its path.</summary>
            internal void MovedPathArray() => _movedPathArrays++;

            private int _besideUnread;

            /// <summary>Counts an associative array left without its association for records of a DWG that are not read.</summary>
            internal void BesideUnread() => _besideUnread++;

            private bool _colours;

            /// <summary>Notes that the drawing copied is taken as this one's version holds its colours.</summary>
            internal void ColoursReduced() => _colours = true;

            private int _constraints;

            /// <summary>Counts groups of 2D constraints left out of the copy.</summary>
            internal void Constraints(int groups) => _constraints += groups;

            private DxfFile _converted;
            private DxfFile _origin;

            /// <summary>The other drawing in this one's version, made once in a copy, which does not change it.</summary>
            internal DxfFile InVersion(DxfFile origin, string version)
            {
                if (!ReferenceEquals(_origin, origin))
                {
                    _converted = origin.Database.InVersion(version);
                    _origin = origin;
                }

                return _converted;
            }

            /// <summary>Counts a body left behind.</summary>
            internal void Body(string type, bool hasData) => Count(hasData ? _cannot : _empty, type);

            /// <summary>Notes a surface that cannot be given the transformation of the copy, which is left out so.</summary>
            internal void StaysBehind(DxfItem surface) => _behind.Add(surface);

            /// <summary>Whether <see cref="StaysBehind"/> noted the entity.</summary>
            internal bool HasBehind(DxfItem entity) => _behind.Contains(entity);

            /// <summary>Counts a surface left behind because it cannot be moved.</summary>
            internal void NotMoved(string type) => Count(_notMoved, type);

            private static void Count(SortedDictionary<string, int> counts, string type)
            {
                counts.TryGetValue(type, out int count);
                counts[type] = count + 1;
            }

            /// <summary>Notes blocks of a drawing that were copied, for the entities of a DWG they keep and have not read.</summary>
            internal void Copied(DxfDatabase source, IEnumerable<DxfBlockTableRecord> blocks)
            {
                if (!_unread.TryGetValue(source, out List<DxfBlockTableRecord> held))
                {
                    _unread.Add(source, held = new List<DxfBlockTableRecord>());
                }

                held.AddRange(blocks);
            }

            /// <summary>The sentences of what was left behind, for a drawing of a version; empty where nothing was.</summary>
            internal List<string> Said(string version)
            {
                var said = new List<string>();

                if (_cannot.Count > 0)
                {
                    said.Add(
                        "Left out of the copy, which " + version + " cannot hold as it is: " + Counted(_cannot) + "."
                    );
                }

                if (_empty.Count > 0)
                {
                    said.Add(
                        "Left out of the copy, having no ACIS data to give " + version + ": " + Counted(_empty) + "."
                    );
                }

                if (_movedPathArrays > 0)
                {
                    said.Add(
                        "Associative path arrays inserted moved no longer follow their paths: "
                            + _movedPathArrays.ToString(CultureInfo.InvariantCulture)
                            + "."
                    );
                }

                if (_besideUnread > 0)
                {
                    said.Add(
                        "Associative arrays copied as plain blocks, beside associative records of a DWG that are not read: "
                            + _besideUnread.ToString(CultureInfo.InvariantCulture)
                            + "."
                    );
                }

                if (_colours)
                {
                    said.Add(
                        "True colours, colour books, gradients and transparency came with R2004: they were copied as "
                            + version
                            + " holds them, a colour as the nearest of the index."
                    );
                }

                if (_constraints > 0)
                {
                    said.Add(
                        "Groups of 2D constraints left out of the copy: "
                            + _constraints.ToString(CultureInfo.InvariantCulture)
                            + "."
                    );
                }

                if (_notMoved.Count > 0)
                {
                    said.Add("Left out of the copy, which the library cannot move so: " + Counted(_notMoved) + ".");
                }

                // One source to a copy; more would be said one by one.
                foreach (KeyValuePair<DxfDatabase, List<DxfBlockTableRecord>> pair in _unread)
                {
                    if (pair.Key.UnreadEntitiesNotCopied(pair.Value) is string unread)
                    {
                        said.Add(unread);
                    }
                }

                return said;
            }

            private static string Counted(SortedDictionary<string, int> counts) =>
                string.Join(
                    ", ",
                    counts.Select(pair => pair.Key + " " + pair.Value.ToString(CultureInfo.InvariantCulture))
                );
        }

        /// <summary>
        /// Begins gathering what a copy into this drawing leaves behind; null where one is gathering already, which the copy is
        /// part of.
        /// </summary>
        internal CopyLosses BeginLosses() => Losses == null ? Losses = new CopyLosses() : null;

        /// <summary>
        /// Ends the gathering begun: what was left behind is given to the drawing (<see cref="DxfDatabase.CopyWarnings"/>) and
        /// the log, where <paramref name="done"/>; a copy refused says nothing. Nothing for null.
        /// </summary>
        internal void EndLosses(CopyLosses begun, bool done)
        {
            if (begun == null)
            {
                return;
            }

            Losses = null;
            List<string> said = done ? begun.Said(Version) : new List<string>();

            foreach (string sentence in said)
            {
                GeometryHelperLog.Warn("DxfDatabase: " + sentence);
            }

            if (Database != null)
            {
                Database.CopyWarnings = said.AsReadOnly();
            }
        }

        /// <summary>
        /// Whether this drawing can be given a copy of the body of another: one of its own version as it is, one of another
        /// with its data turned into this one's form.
        /// </summary>
        internal bool CanTakeBody(DxfUnknownEntity body)
        {
            if (string.Equals(body.Item.File.Version, Version, StringComparison.Ordinal))
            {
                return true;
            }

            try
            {
                ((DxfUnknownEntity)body.Clone()).Retarget(Version);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
