using System;
using System.Collections.Generic;
using static GeometryHelper.Dxf.DxfLeaderGroups;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfMLeader
    {
        /// <summary>
        /// Replaces the context data of the record (the groups between <c>CONTEXT_DATA{</c> and its closing brace) by the groups
        /// of the context of a scale that has become the default, as AutoCAD 2021 rewrites the record when the default scale is
        /// deleted; the groups before and after it are kept.
        /// </summary>
        internal void SetContextData(List<KeyValuePair<int, string>> inner)
        {
            Rec rec = Read();
            var run = new List<KeyValuePair<int, string>>(rec.Before) { G(300, rec.Context?.Open ?? "CONTEXT_DATA{") };
            run.AddRange(inner);
            run.Add(G(301, rec.Context?.Close ?? "}"));
            run.AddRange(rec.After);
            Write(Rec.Read(run));
        }

        /// <summary>
        /// What gives the record of a multileader, once it is out of annotation, what AutoCAD 2021 keeps: the context data
        /// given, where the scale kept is not the one the record holds, and the factor given as its scale (group 40 of the
        /// context data and 45 of the record), marked as overriding the style where it is not one.
        /// </summary>
        internal Action KeptOfContext(List<KeyValuePair<int, string>> data, double scale) =>
            () =>
            {
                if (data != null)
                {
                    SetContextData(data);
                }

                Rec rec = Read();
                Ctx ctx = Context(rec);
                PutNumber(ctx.Head, 40, scale, 1.0, ContextOrder);
                PutNumber(rec.After, 45, scale, 1.0, TopOrder);

                if (!Same(scale, 1.0))
                {
                    // The landing gap, the dogleg, the arrowhead and the height of the words, as AutoCAD 2021 flags them.
                    foreach (int bit in new[] { 5, 7, 9, 16 })
                    {
                        SetBit(rec, bit);
                    }
                }

                Write(rec);
            };
    }
}
