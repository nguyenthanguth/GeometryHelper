using System;
using System.Collections.Generic;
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
        /// then moves the entities alone and neither reads nor writes a group. No other drawing and no other thread is held.
        /// </summary>
        internal IDisposable KeepConstraintNodes() => File.KeepConstraintNodes();
    }

    internal sealed partial class DxfFile
    {
        // The dependencies of groups a copy placed where its copies are to be moved: that move is not taken a second time.
        private readonly HashSet<string> _placedAhead = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // The constraint groups whose nodes were moved and are not yet written. A group is read once and written once however
        // many of its objects are moved: 640 entities of one group took 12 s where each move read and wrote the whole group.
        // It is written before anything reads the group or the file (WriteMovedNodes).
        private List<KeyValuePair<DxfItem, DxfConstraintGraph>> _movedNodes;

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
            List<KeyValuePair<DxfItem, DxfConstraintGraph>> groups = _movedNodes;

            if (groups == null)
            {
                return;
            }

            for (int i = 0; i < groups.Count; i++)
            {
                KeyValuePair<DxfItem, DxfConstraintGraph> pair = groups[i];

                if (only != null && !ReferenceEquals(pair.Key, only))
                {
                    continue;
                }

                // Off the list first: writing reads the record.
                groups.RemoveAt(i--);

                if (!pair.Key.IsRemoved)
                {
                    ReplaceTail(pair.Key, 0, pair.Value.Groups(HandleOfObject(pair.Key)));
                }
            }

            if (groups.Count == 0)
            {
                _movedNodes = null;
            }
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
                DxfConstraintGraph graph = _movedNodes?.Find(m => ReferenceEquals(m.Key, pair.Key)).Value;

                if (graph != null)
                {
                    graph.Transform(pair.Value, transform, ownNormal);
                }
                else if (
                    DxfConstraintGraph.Read(TailOf(pair.Key, 0)) is DxfConstraintGraph read
                    && read.Transform(pair.Value, transform, ownNormal)
                )
                {
                    var moved = new KeyValuePair<DxfItem, DxfConstraintGraph>(pair.Key, read);
                    (_movedNodes ?? (_movedNodes = new List<KeyValuePair<DxfItem, DxfConstraintGraph>>())).Add(moved);
                }
            }
        }
    }
}
