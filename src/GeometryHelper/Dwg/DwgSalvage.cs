using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// What the recovery of a DWG file found and did: each thing as a <see cref="DxfRepair"/>, in the order it was found, and
    /// the stop the recovery obeys.
    /// </summary>
    internal sealed class DwgSalvage
    {
        public DwgSalvage(CancellationToken stop) => Stop = stop;

        public CancellationToken Stop { get; }

        /// <summary>Where the walk over the objects tells how far it is; null for no one.</summary>
        public ProgressSteps Steps { get; set; }

        public List<DxfRepair> Repairs { get; } = new List<DxfRepair>();

        /// <summary>A part whose check sum is wrong, read past it.</summary>
        public void WrongCheckSum(string message) =>
            Add(DxfRepairKind.WrongCheckSum, message, true, DxfRepairAction.Fixed);

        /// <summary>A header or a map of the file lost or broken, found another way.</summary>
        public void Map(string message) => Add(DxfRepairKind.DamagedMap, message, true, DxfRepairAction.Fixed);

        /// <summary>A part of the file that could not be read and is not in the drawing.</summary>
        public void Lost(string message) => Add(DxfRepairKind.LostData, message, false, DxfRepairAction.Reported);

        /// <summary>One object left out, by its handle and its kind.</summary>
        public void LostObject(ulong handle, string kind, string why)
        {
            string hex = handle.ToString("X", CultureInfo.InvariantCulture);
            string named = kind == null || kind == "UNKNOWN" ? "object" : kind;
            Repairs.Add(
                new DxfRepair(
                    DxfRepairKind.LostData,
                    "The " + named + " " + hex + " was left out: " + why,
                    0,
                    hex,
                    true,
                    DxfRepairAction.Erased,
                    true,
                    kind
                )
            );
        }

        /// <summary>Something the drawing needs and the file lost, made anew.</summary>
        public void Rebuilt(string message) => Add(DxfRepairKind.Rebuilt, message, true, DxfRepairAction.Fixed);

        /// <summary>A file shorter than it says it is.</summary>
        public void CutShort(string message) => Add(DxfRepairKind.Truncated, message, false, DxfRepairAction.Reported);

        private void Add(DxfRepairKind kind, string message, bool isFixed, DxfRepairAction action) =>
            Repairs.Add(new DxfRepair(kind, message, 0, null, isFixed, action, isFixed));
    }
}
