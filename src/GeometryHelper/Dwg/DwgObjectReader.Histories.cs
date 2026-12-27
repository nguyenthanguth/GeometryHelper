using System;
using System.Collections.Generic;

namespace GeometryHelper.Dwg
{
    // The history of a solid: the ACSH_HISTORY_CLASS it names (350), the evaluation graph that owns (360), and a node a
    // step in it, a class each. The nodes are what a solid was made of: a box, a sweep, a boolean, a fillet, or (BREP) a
    // body of its own. The layouts were worked out from drawings AutoCAD 2021 saved as DWG and as DXF of R2007 to R2018,
    // one value changed at a time, and are the same in all of them.
    internal sealed partial class DwgObjectReader
    {
        /// <summary>
        /// The history of a solid (AcDbShHistory): two version numbers, the number of its last step, whether it is recorded
        /// (281) and shown (280), and the graph it owns, which DXF gives before the step.
        /// </summary>
        private void ReadShHistory()
        {
            int major = _data.BitLong();
            int minor = _data.BitLong();
            int step = _data.BitLong();
            bool shown = _data.Bit();
            bool recorded = _data.Bit();
            _object.Add(100, "AcDbShHistory");
            _object.Add(90, major);
            _object.Add(91, minor);
            _object.Add(360, H());
            _object.Add(92, step);
            _object.Add(280, shown ? 1 : 0);
            _object.Add(281, recorded ? 1 : 0);
        }

        /// <summary>
        /// The start of every node (AcDbShHistoryNode): the expression, two version numbers, the place of the node as 16
        /// numbers of a matrix by rows (40 to 55, those from 50 written as degrees), its colour, the number of its step and its material.
        /// </summary>
        private void ReadShNode()
        {
            ReadEvalExpression();
            int major = _data.BitLong();
            int minor = _data.BitLong();
            _object.Add(100, "AcDbShHistoryNode");
            _object.Add(90, major);
            _object.Add(91, minor);

            for (int i = 0; i < 16; i++)
            {
                // DXF takes the codes from 50 to 59 for angles and writes them in degrees, the matrix's numbers too.
                double value = _data.BitDouble();
                _object.Add(40 + i, i < 10 ? value : value * 180.0 / Math.PI);
            }

            AddColour(_object.Body, ReadColour(), false);
            _object.Add(92, _data.BitLong());
            _object.Add(347, H());
        }

        /// <summary>A solid made from a shape (AcDbShPrimitive), of the class <paramref name="marker"/>, and its versions.</summary>
        private void ReadShPrimitive(string marker)
        {
            ReadShNode();
            _object.Add(100, "AcDbShPrimitive");
            _object.Add(100, marker);
            ReadShVersions();
        }

        private void ReadShVersions()
        {
            _object.Add(90, _data.BitLong());
            _object.Add(91, _data.BitLong());
        }

        /// <summary>A primitive of <paramref name="count"/> lengths from 40: a box, a wedge, a sphere, a torus, a cylinder or a cone.</summary>
        private void ReadShLengths(string marker, int count)
        {
            ReadShPrimitive(marker);

            for (int i = 0; i < count; i++)
            {
                _object.Add(40 + i, _data.BitDouble());
            }
        }

        private void ReadShCone()
        {
            ReadShLengths("AcDbShCylinder", 4);
            _object.Add(100, "AcDbShCone");
        }

        /// <summary>A pyramid: its height, the number of its sides (92) and its base and top radius.</summary>
        private void ReadShPyramid()
        {
            ReadShPrimitive("AcDbShPyramid");
            _object.Add(40, _data.BitDouble());
            _object.Add(92, _data.BitLong());
            _object.Add(41, _data.BitDouble());
            _object.Add(42, _data.BitDouble());
        }

        /// <summary>A boolean step: its operation (280) and the nodes of its two operands.</summary>
        private void ReadShBoolean()
        {
            ReadShNode();
            _object.Add(100, "AcDbShBoolean");
            ReadShVersions();
            _object.Add(280, _data.RawChar());
            _object.Add(92, _data.BitLong());
            _object.Add(93, _data.BitLong());
        }

        /// <summary>A fillet: the number of the method (92), the edges it rounds (93, 94) and their radii and setbacks (95 to 97, 41 to 43).</summary>
        private void ReadShFillet()
        {
            ReadShNode();
            _object.Add(100, "AcDbShFillet");
            ReadShVersions();
            _object.Add(92, _data.BitLong());
            ReadShList(93, 94);
            ReadShReals(95, 41);
            ReadShReals(96, 42);
            ReadShReals(97, 43);
        }

        private void ReadShList(int countCode, int code)
        {
            int count = Count(_data.BitLong());
            _object.Add(countCode, count);

            for (int i = 0; i < count; i++)
            {
                _object.Add(code, _data.BitLong());
            }
        }

        private void ReadShReals(int countCode, int code)
        {
            int count = Count(_data.BitLong());
            _object.Add(countCode, count);

            for (int i = 0; i < count; i++)
            {
                _object.Add(code, _data.BitDouble());
            }
        }

        /// <summary>A chamfer: a method (92), its two distances, the edges it cuts (93, 94) and the face they are measured on (95).</summary>
        private void ReadShChamfer()
        {
            ReadShNode();
            _object.Add(100, "AcDbShChamfer");
            ReadShVersions();
            _object.Add(92, _data.BitLong());
            _object.Add(41, _data.BitDouble());
            _object.Add(42, _data.BitDouble());
            ReadShList(93, 94);
            _object.Add(95, _data.BitLong());
        }

        /// <summary>
        /// The start of an extrusion or a sweep (AcDbShSweepBase): its direction (10), the options of a sweep, the two
        /// matrices, the profile and, of a sweep, the path (93 0 for none).
        /// </summary>
        private void ReadShSweepBase()
        {
            ReadShPrimitive("AcDbShSweepBase");
            _object.AddPoint(10, _data.Point3());
            SweepOptions options = ReadSweepOptions();
            double[] sweep = ReadMatrix();
            double[] path = ReadMatrix();
            ReadShEntity(92, 90);
            ReadShEntity(93, 90);
            AddSweepOptions(options, path, sweep);
        }

        /// <summary>A curve a node holds as the file holds it: its type under <paramref name="typeCode"/> (0 for none), its bits' count and bits.</summary>
        private void ReadShEntity(int typeCode, int countCode)
        {
            int type = _data.BitLong();
            _object.Add(typeCode, type);

            if (IsShBody(type))
            {
                ReadShBody();
            }
            else if (type != 0)
            {
                ReadShEntityBits(countCode);
            }
        }

        /// <summary>
        /// Whether a curve a node holds is kept as ACIS data and not as the bits of an entity: a 3D polyline (16), as the
        /// path of a sweep, and a REGION (37), as the profile of an extrusion.
        /// </summary>
        internal static bool IsShBody(int type) => type == 16 || type == 37;

        /// <summary>The ACIS data a node holds, in binary (SAB), which DXF writes as SAT after a group 70.</summary>
        private void ReadShBody()
        {
            bool empty = _data.Bit();
            var text = new List<byte>();

            if (!empty)
            {
                _data.Bit();

                if (_data.BitShort() != 2 || !AddSat(text))
                {
                    throw new FormatException("The body of a history is not of the form the reader knows.");
                }
            }

            _object.Add(70, 1);
            AddSatLines(text);
        }

        private void ReadShEntityBits(int countCode)
        {
            SurfaceEntity entity = ReadEntityBits();
            _object.Add(countCode, entity.Bits);

            for (int at = 0; at < entity.Data.Length; at += 127)
            {
                _object.Add(310, Hex(entity.Data, at, Math.Min(127, entity.Data.Length - at)));
            }
        }

        private void ReadShExtrusion()
        {
            ReadShSweepBase();
            _object.Add(100, "AcDbShExtrusion");
        }

        private void ReadShSweep()
        {
            ReadShSweepBase();
            _object.Add(100, "AcDbShSweep");
        }

        /// <summary>A revolution: the axis (10 and 11), the angle and start angle, four numbers, two flags and the profile.</summary>
        private void ReadShRevolve()
        {
            ReadShPrimitive("AcDbShRevolve");
            _object.AddPoint(10, _data.Point3());
            _object.AddPoint(11, _data.Point3());
            _object.Add(40, _data.BitDouble());
            _object.Add(41, _data.BitDouble());
            var numbers = new double[4];

            for (int i = 0; i < numbers.Length; i++)
            {
                numbers[i] = _data.BitDouble();
            }

            bool first = _data.Bit();
            bool second = _data.Bit();
            ReadShEntity(92, 90);

            for (int i = 0; i < numbers.Length; i++)
            {
                _object.Add(43 + i, numbers[i]);
            }

            _object.Add(290, first ? 1 : 0);
            _object.Add(291, second ? 1 : 0);
        }

        /// <summary>
        /// A loft: the cross sections (92, each a type 93, a count of bits 94 and the bits), the guides (95, each 96 and 97),
        /// the path (98 and 99, 98 0 for none), the draft angles and magnitudes, eight flags and the surface's normals (70).
        /// The two version numbers DXF gives before them are not in the DWG.
        /// </summary>
        private void ReadShLoft()
        {
            ReadShNode();
            _object.Add(100, "AcDbShPrimitive");
            _object.Add(100, "AcDbShLoft");
            _object.Add(90, 33);
            _object.Add(91, 174);
            ReadShCurves(92, 93, 94);
            ReadShCurves(95, 96, 97);
            ReadShEntity(98, 99);
            var numbers = new double[4];

            for (int i = 0; i < numbers.Length; i++)
            {
                numbers[i] = _data.BitDouble();
            }

            var flags = new bool[8];

            for (int i = 0; i < flags.Length; i++)
            {
                flags[i] = _data.Bit();
            }

            _object.Add(70, _data.BitShort());

            for (int i = 0; i < numbers.Length; i++)
            {
                _object.Add(41 + i, numbers[i]);
            }

            for (int i = 0; i < flags.Length; i++)
            {
                _object.Add(290 + i, flags[i] ? 1 : 0);
            }
        }

        private void ReadShCurves(int countCode, int typeCode, int bitsCode)
        {
            int count = Count(_data.BitLong());
            _object.Add(countCode, count);

            for (int i = 0; i < count; i++)
            {
                ReadShEntity(typeCode, bitsCode);
            }
        }

        /// <summary>
        /// A body of a solid's own, one that no step made: the ACIS data in binary (SAB), which DXF writes as SAT. The two
        /// version numbers DXF gives before them are not in the DWG.
        /// </summary>
        private void ReadShBrep()
        {
            ReadShNode();
            _object.Add(100, "AcDbShPrimitive");
            _object.Add(100, "AcDbShBrep");
            _object.Add(90, 33);
            _object.Add(91, 174);
            ReadShBody();
        }
    }
}
