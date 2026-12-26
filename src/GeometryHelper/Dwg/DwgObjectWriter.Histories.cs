using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    // The history of a solid, as DwgObjectReader reads it: the groups of the DXF taken in their order.
    internal sealed partial class DwgObjectWriter
    {
        /// <summary>Whether the type is a node of the history of a solid.</summary>
        internal static bool IsHistoryNode(string type) =>
            type.StartsWith("ACSH_", StringComparison.Ordinal) && type != "ACSH_HISTORY_CLASS";

        private void WriteShHistory()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            _data.BitLong(Whole(groups, ref at, 90, 33));
            _data.BitLong(Whole(groups, ref at, 91, 174));
            ulong graph = DwgRecord.Hex(Take(groups, ref at, 360));
            _data.BitLong(Whole(groups, ref at, 92));
            _data.Bit(Whole(groups, ref at, 280) != 0);
            _data.Bit(Whole(groups, ref at, 281, 1) != 0);
            H(3, graph);
        }

        private void WriteShNode(List<KeyValuePair<int, string>> groups, ref int at)
        {
            WriteEvalExpression(groups, ref at);
            _data.BitLong(Whole(groups, ref at, 90, 33));
            _data.BitLong(Whole(groups, ref at, 91, 174));

            for (int i = 0; i < 16; i++)
            {
                // The DXF writes the numbers of the codes from 50 in degrees.
                double value = Real(groups, ref at, 40 + i);
                _data.BitDouble(i < 10 ? value : RadiansGiving(value));
            }

            int index = Whole(groups, ref at, 62, 256);
            int rgb = Whole(groups, ref at, 420, -1);
            string book = Take(groups, ref at, 430, null);
            WriteColour(index, rgb, book);
            _data.BitLong(Whole(groups, ref at, 92));
            H(5, DwgRecord.Hex(Take(groups, ref at, 347)));
        }

        /// <summary>
        /// The radians that the reader turns into exactly <paramref name="degrees"/>, so that a place of 4.5 read and written
        /// again is 4.5 and not 4.500000000000001: of the product and the numbers beside it that give the same degrees,
        /// the roundest.
        /// </summary>
        private static double RadiansGiving(double degrees)
        {
            double radians = degrees * Math.PI / 180.0;
            long bits = BitConverter.DoubleToInt64Bits(radians);
            double best = radians;
            int roundest = -1;

            for (long step = -1; step <= 1; step++)
            {
                double near = BitConverter.Int64BitsToDouble(bits + step);
                int zeros = 0;

                while (zeros < 52 && (((bits + step) >> zeros) & 1) == 0)
                {
                    zeros++;
                }

                // Exact on purpose: the question is which number gave these digits, not how near two places are.
                if (zeros > roundest && (near * 180.0 / Math.PI).Equals(degrees))
                {
                    best = near;
                    roundest = zeros;
                }
            }

            return best;
        }

        // The two version numbers of the class of a node.
        private void WriteShVersions(List<KeyValuePair<int, string>> groups, ref int at)
        {
            _data.BitLong(Whole(groups, ref at, 90, 33));
            _data.BitLong(Whole(groups, ref at, 91, 174));
        }

        private void WriteShReal(List<KeyValuePair<int, string>> groups, ref int at, int code) =>
            _data.BitDouble(Real(groups, ref at, code));

        private void WriteShLong(List<KeyValuePair<int, string>> groups, ref int at, int code) =>
            _data.BitLong(Whole(groups, ref at, code));

        /// <summary>A box, a wedge, a sphere, a torus, a cylinder or a cone: <paramref name="count"/> lengths from 40.</summary>
        private void WriteShLengths(int count)
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteShNode(groups, ref at);
            WriteShVersions(groups, ref at);

            for (int i = 0; i < count; i++)
            {
                WriteShReal(groups, ref at, 40 + i);
            }
        }

        private void WriteShPyramid()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteShNode(groups, ref at);
            WriteShVersions(groups, ref at);
            WriteShReal(groups, ref at, 40);
            WriteShLong(groups, ref at, 92);
            WriteShReal(groups, ref at, 41);
            WriteShReal(groups, ref at, 42);
        }

        private void WriteShBoolean()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteShNode(groups, ref at);
            WriteShVersions(groups, ref at);
            _data.RawChar((byte)Whole(groups, ref at, 280));
            WriteShLong(groups, ref at, 92);
            WriteShLong(groups, ref at, 93);
        }

        private void WriteShFillet()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteShNode(groups, ref at);
            WriteShVersions(groups, ref at);
            WriteShLong(groups, ref at, 92);
            WriteShList(groups, ref at, 93, 94);

            foreach (int code in new[] { 95, 96, 97 })
            {
                int count = WholeCount(groups, ref at, code);
                _data.BitLong(count);

                for (int i = 0; i < count; i++)
                {
                    WriteShReal(groups, ref at, code - 54);
                }
            }
        }

        private void WriteShList(List<KeyValuePair<int, string>> groups, ref int at, int countCode, int code)
        {
            int count = WholeCount(groups, ref at, countCode);
            _data.BitLong(count);

            for (int i = 0; i < count; i++)
            {
                WriteShLong(groups, ref at, code);
            }
        }

        private void WriteShChamfer()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteShNode(groups, ref at);
            WriteShVersions(groups, ref at);
            WriteShLong(groups, ref at, 92);
            WriteShReal(groups, ref at, 41);
            WriteShReal(groups, ref at, 42);
            WriteShList(groups, ref at, 93, 94);
            WriteShLong(groups, ref at, 95);
        }

        /// <summary>An extrusion or a sweep (AcDbShSweepBase): the direction, the options, the two matrices, the profile and the path.</summary>
        private void WriteShSweep()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteShNode(groups, ref at);
            WriteShVersions(groups, ref at);
            _data.Point3(Point(groups, ref at, 10));
            SurfaceEntity profile = TakeShEntity(groups, ref at, 92, 90);
            SurfaceEntity path = TakeShEntity(groups, ref at, 93, 90);
            // What follows the curves: a profile kept as ACIS data has a group 70 of its own, which is not that of the options.
            var own = new DwgGroups(groups.GetRange(at, groups.Count - at), null);
            WriteSweepOptions(own);
            WriteMatrix(own, 46);
            WriteMatrix(own, 47);
            WriteShEntity(profile);
            WriteShEntity(path);
        }

        // A curve a node holds: its type under typeCode (0 for none), then the count of its bits and the bits of its 310
        // groups, or, for one kept as ACIS data, a group 70 and the lines of its SAT.
        private SurfaceEntity TakeShEntity(
            List<KeyValuePair<int, string>> groups,
            ref int at,
            int typeCode,
            int countCode
        )
        {
            int type = Whole(groups, ref at, typeCode);

            if (type == 0)
            {
                return new SurfaceEntity { Data = new byte[0] };
            }

            if (DwgObjectReader.IsShBody(type))
            {
                Whole(groups, ref at, 70);
                List<string> lines = DxfUnknownEntity.SatLinesAt(groups, ref at);
                return new SurfaceEntity { Type = type, Data = lines.Count == 0 ? null : ShSab(lines) };
            }

            int bits = Whole(groups, ref at, countCode);
            var bytes = new List<byte>();

            while (at < groups.Count && groups[at].Key == 310)
            {
                bytes.AddRange(Unhex(groups[at++].Value.Trim()));
            }

            return new SurfaceEntity
            {
                Type = type,
                Bits = Math.Max(0, Math.Min(bits, bytes.Count * 8)),
                Data = bytes.ToArray(),
            };
        }

        private byte[] ShSab(List<string> lines) =>
            DwgSat.ToSab(lines, AcisFormat.For("AC" + _version.ToString(CultureInfo.InvariantCulture)), null);

        /// <summary>
        /// Whether the curves a node keeps as ACIS data (<see cref="DwgObjectReader.IsShBody"/>) can be turned into the SAB
        /// of the version written.
        /// </summary>
        private bool ShCurvesAreWritable(DwgRecord record)
        {
            List<KeyValuePair<int, string>> groups = record.Body;

            for (int at = 2; at < groups.Count; at++)
            {
                if (
                    groups[at].Key != 1
                    || groups[at - 1].Key != 70
                    || !(groups[at - 2].Key == 92 || groups[at - 2].Key == 93 || groups[at - 2].Key == 96)
                )
                {
                    continue;
                }

                if (ShSab(DxfUnknownEntity.SatLinesAt(groups, ref at)) == null)
                {
                    return false;
                }
            }

            return true;
        }

        // A type of 0 stands alone, with no count of bits.
        private void WriteShEntity(SurfaceEntity entity)
        {
            if (entity.Type == 0)
            {
                _data.BitLong(0);
                return;
            }

            if (DwgObjectReader.IsShBody(entity.Type))
            {
                _data.BitLong(entity.Type);
                WriteShSab(entity.Data);
                return;
            }

            WriteSurfaceEntity(entity);
        }

        // ACIS data as the object holds them: a bit set for none, else a clear bit, the version 2 and the SAB.
        private void WriteShSab(byte[] sab)
        {
            _data.Bit(sab == null);

            if (sab != null)
            {
                _data.Bit(false);
                _data.BitShort(2);
                _data.Bytes(sab);
            }
        }

        private void WriteShRevolve()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteShNode(groups, ref at);
            WriteShVersions(groups, ref at);
            _data.Point3(Point(groups, ref at, 10));
            _data.Point3(Point(groups, ref at, 11));
            WriteShReal(groups, ref at, 40);
            WriteShReal(groups, ref at, 41);
            SurfaceEntity profile = TakeShEntity(groups, ref at, 92, 90);

            for (int code = 43; code <= 46; code++)
            {
                WriteShReal(groups, ref at, code);
            }

            _data.Bit(Whole(groups, ref at, 290) != 0);
            _data.Bit(Whole(groups, ref at, 291) != 0);
            WriteShEntity(profile);
        }

        /// <summary>A loft; the two version numbers DXF gives before its cross sections are not in the DWG.</summary>
        private void WriteShLoft()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteShNode(groups, ref at);
            Whole(groups, ref at, 90);
            Whole(groups, ref at, 91);
            WriteShCurves(groups, ref at, 92, 93, 94);
            WriteShCurves(groups, ref at, 95, 96, 97);
            WriteShEntity(TakeShEntity(groups, ref at, 98, 99));
            int normals = Whole(groups, ref at, 70);

            for (int code = 41; code <= 44; code++)
            {
                WriteShReal(groups, ref at, code);
            }

            for (int code = 290; code <= 297; code++)
            {
                _data.Bit(Whole(groups, ref at, code) != 0);
            }

            _data.BitShort(normals);
        }

        private void WriteShCurves(
            List<KeyValuePair<int, string>> groups,
            ref int at,
            int countCode,
            int typeCode,
            int bitsCode
        )
        {
            int count = WholeCount(groups, ref at, countCode);
            _data.BitLong(count);

            for (int i = 0; i < count; i++)
            {
                WriteShEntity(TakeShEntity(groups, ref at, typeCode, bitsCode));
            }
        }

        /// <summary>A body of a solid's own: the SAB of its SAT, as the node holds it in the object itself in every version.</summary>
        private void WriteShBrep()
        {
            List<KeyValuePair<int, string>> groups = Sequence();
            int at = 0;
            WriteShNode(groups, ref at);
            WriteShSab(ShBody(_record));
        }

        private readonly Dictionary<ulong, byte[]> _shBodies = new Dictionary<ulong, byte[]>();

        /// <summary>The SAB of the SAT of a BREP node, in the form of the version written; null where it cannot be made or there is none.</summary>
        private byte[] ShBody(DwgRecord record)
        {
            if (!_shBodies.TryGetValue(record.Handle, out byte[] sab))
            {
                List<string> lines = DwgDrawing.SatLines(record, "AcDbShBrep", out _, out _, out _);
                sab = lines.Count == 0 ? null : ShSab(lines);
                _shBodies[record.Handle] = sab;
            }

            return sab;
        }
    }
}
