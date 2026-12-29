using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // What a constrained object of model or paper space moved by TransformBy takes with it: the values of its nodes in the
    // constraint group, as AutoCAD 2021 writes them after MOVE, ROTATE, SCALE and MIRROR of all the objects of a group. The
    // library solves nothing: an object moved alone leaves its constraints unmet. A caller that solves them itself holds the
    // nodes as they stand (KeepConstraintNodes).
    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// Keeps the nodes of the drawing's constraint groups as they stand while the scope given is open, on this thread, for
        /// a caller that solves the constraints itself and reads the nodes as they were before its edit: <c>TransformBy</c>
        /// then moves the entities alone and neither reads nor writes a group, so that none is cut either. No other drawing and
        /// no other thread is held: open and close the scope on one thread, with no <c>await</c> between.
        /// </summary>
        internal IDisposable KeepConstraintNodes() => File.KeepConstraintNodes();
    }

    internal sealed partial class DxfFile
    {
        // The dependencies of groups a copy placed where its copies are to be moved: that move is not taken a second time.
        private readonly HashSet<string> _placedAhead = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // The constraint groups read for a move, each with the record it was read from. A group is read once and written once
        // however many of its objects are moved: 640 entities of one group took 12 s where each move read and wrote the whole
        // group. A group moved is written before anything reads it or the file (WriteMovedNodes). One that no move has taken
        // yet, as where the transformation was refused, is kept for the next object as long as its record is the one read:
        // 40 of 5 000 lines moved out of their plane took 3.7 s where each read it again.
        private List<(DxfItem Group, DxfConstraintGraph Graph, Rec Read)> _movedNodes;

        // The dependencies on entities that left the plane of their group, whose constraints are cut when the file is saved.
        private HashSet<string> _leftPlane;

        // The drawings whose constraint nodes this thread keeps as they stand, each as often as a scope of it is open.
        [ThreadStatic]
        private static List<DxfFile> t_keepingNodes;

        /// <summary>
        /// Keeps the nodes of the drawing's constraint groups as they stand, on this thread, until what is given is disposed:
        /// <c>TransformBy</c> then moves the entities alone.
        /// </summary>
        internal IDisposable KeepConstraintNodes()
        {
            List<DxfFile> keeping = t_keepingNodes ?? (t_keepingNodes = new List<DxfFile>());
            keeping.Add(this);
            return new KeptNodes(this, keeping);
        }

        private sealed class KeptNodes : IDisposable
        {
            private readonly DxfFile _file;
            private List<DxfFile> _keeping;

            internal KeptNodes(DxfFile file, List<DxfFile> keeping)
            {
                _file = file;
                _keeping = keeping;
            }

            // Once: a second call would end an outer scope of the same drawing.
            public void Dispose()
            {
                _keeping?.Remove(_file);
                _keeping = null;
            }
        }

        /// <summary>Writes the moved nodes of a group given, or of every group, into its record.</summary>
        private void WriteMovedNodes(DxfItem only = null)
        {
            // Held here: writing a record comes back to this, which may let the field go.
            List<(DxfItem Group, DxfConstraintGraph Graph, Rec Read)> groups = _movedNodes;

            if (groups == null)
            {
                return;
            }

            for (int i = 0; i < groups.Count; i++)
            {
                (DxfItem group, DxfConstraintGraph graph, _) = groups[i];

                if (only != null && !ReferenceEquals(group, only))
                {
                    continue;
                }

                // Off the list first: writing reads the record.
                groups.RemoveAt(i--);

                if (graph.Moved && !group.IsRemoved)
                {
                    ReplaceTail(group, 0, graph.Groups(HandleOfObject(group)));
                }
            }

            if (groups.Count == 0)
            {
                _movedNodes = null;
            }
        }

        // The group as read for the moves, read now where it is not kept or its record has been written since; null where its
        // record is not as either layout writes it.
        private DxfConstraintGraph ReadForMoves(DxfItem group)
        {
            int at = _movedNodes?.FindIndex(m => ReferenceEquals(m.Group, group)) ?? -1;

            if (at >= 0)
            {
                (_, DxfConstraintGraph kept, Rec read) = _movedNodes[at];

                if (kept.Moved || Stands(group, read))
                {
                    return kept;
                }

                _movedNodes.RemoveAt(at);
            }

            DxfConstraintGraph graph = DxfConstraintGraph.Read(TailOf(group, 0));

            if (graph != null)
            {
                if (_movedNodes == null)
                {
                    _movedNodes = new List<(DxfItem Group, DxfConstraintGraph Graph, Rec Read)>();
                }

                _movedNodes.Add((group, graph, RecordAt(group, 0, false)));
            }

            return graph;
        }

        // Whether the record of an object is still the one given.
        private bool Stands(DxfItem item, Rec read)
        {
            if (item.IsRemoved)
            {
                return false;
            }

            Rec now = RecordAt(item, 0, false);
            return ReferenceEquals(now.Bytes, read.Bytes) && now.Start == read.Start && now.End == read.End;
        }

        // Cuts the constraints of the entities that left the plane of their group, as AutoCAD 2021 does at MOVE: as at ERASE.
        private void CutLeftPlane()
        {
            if (_leftPlane == null)
            {
                return;
            }

            foreach (string dependency in _leftPlane.OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                if (
                    ObjectItem(dependency) is DxfItem item
                    && ObjectItem(OwnerOf(item) ?? string.Empty) is DxfItem group
                    && group.Type == "ACDBASSOC2DCONSTRAINTGROUP"
                )
                {
                    ToCut(group);
                }
            }

            CutConstraintGroups();
            _leftPlane = null;
        }

        /// <summary>Takes the nodes of the constraints on an entity by the transformation the entity was taken by.</summary>
        internal void TransformConstraintNodes(DxfItem item, GeoTransform3 transform)
        {
            if (item.Parent != null || !HasClass("ACDBASSOC2DCONSTRAINTGROUP"))
            {
                return;
            }

            if (t_keepingNodes?.Contains(this) == true)
            {
                // The move CloneWithConstraints left to its caller is this one: the next is not to be taken for it.
                if (_placedAhead.Count > 0)
                {
                    _placedAhead.ExceptWith(ReactorsOf(item));
                }

                return;
            }

            // In the order of the entity's reactors.
            var groups = new List<KeyValuePair<DxfItem, HashSet<string>>>();

            foreach (string reactor in ReactorsOf(item))
            {
                if (
                    ObjectItem(reactor) is DxfItem dependency
                    && dependency.Type == "ACDBASSOCGEOMDEPENDENCY"
                    && !_placedAhead.Remove(reactor)
                    && ObjectItem(OwnerOf(dependency) ?? string.Empty) is DxfItem group
                    && group.Type == "ACDBASSOC2DCONSTRAINTGROUP"
                    && DxfDatabase.SameHandle(DependedOn(dependency), DxfEntity.Of(item).Handle)
                )
                {
                    HashSet<string> dependencies = groups.Find(g => ReferenceEquals(g.Key, group)).Value;

                    if (dependencies == null)
                    {
                        dependencies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        groups.Add(new KeyValuePair<DxfItem, HashSet<string>>(group, dependencies));
                    }

                    dependencies.Add(reactor);
                }
            }

            // Those of a block definition are the business of its own solver (DxfBlockConstraints).
            if (groups.Count == 0 || Database?.BlockTable.ByHandle(OwnerOf(item) ?? string.Empty)?.IsLayout != true)
            {
                return;
            }

            // A CIRCLE and an ARC keep their normal through a mirror; the arcs of a polyline and of a block do not.
            bool ownNormal = item.Type == "CIRCLE" || item.Type == "ARC";

            foreach (KeyValuePair<DxfItem, HashSet<string>> pair in groups)
            {
                DxfConstraintGraph graph = ReadForMoves(pair.Key);

                if (graph == null)
                {
                    continue;
                }

                if (graph.Transform(pair.Value, transform, ownNormal, out bool left))
                {
                    graph.Moved = true;
                }
                else if (left)
                {
                    (_leftPlane ?? (_leftPlane = new HashSet<string>(StringComparer.OrdinalIgnoreCase))).UnionWith(
                        pair.Value
                    );
                }
            }
        }
    }
}
