using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // What a constrained object of model or paper space moved by TransformBy takes with it: the values of its nodes in the
    // constraint group, as AutoCAD 2021 writes them after MOVE, ROTATE, SCALE and MIRROR of all the objects of a group. The
    // library solves nothing: an object moved alone leaves its constraints unmet.
    internal sealed partial class DxfFile
    {
        // The dependencies of groups a copy placed where its copies are to be moved: that move is not taken a second time.
        private readonly HashSet<string> _placedAhead = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Takes the nodes of the constraints on an entity by the transformation the entity was taken by.</summary>
        internal void TransformConstraintNodes(DxfItem item, GeoTransform3 transform)
        {
            if (item.Parent != null || !HasClass("ACDBASSOC2DCONSTRAINTGROUP"))
            {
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

            foreach (KeyValuePair<DxfItem, HashSet<string>> pair in groups)
            {
                if (
                    DxfConstraintGraph.Read(TailOf(pair.Key, 0)) is DxfConstraintGraph graph
                    && graph.Transform(pair.Value, transform)
                )
                {
                    ReplaceTail(pair.Key, 0, graph.Groups(HandleOfObject(pair.Key)));
                }
            }
        }
    }
}
