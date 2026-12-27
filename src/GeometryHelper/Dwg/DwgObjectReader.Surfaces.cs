using System;
using System.Collections.Generic;

namespace GeometryHelper.Dwg
{
    // The seven surfaces of AutoCAD: SURFACE, PLANESURFACE, NURBSURFACE, EXTRUDEDSURFACE, REVOLVEDSURFACE,
    // LOFTEDSURFACE and SWEPTSURFACE. Each is the ACIS data of a body, as a 3DSOLID keeps them, then the isolines of
    // AcDbSurface and the parameters of its class, which DWG orders otherwise than DXF. The layout is that of AutoCAD
    // 2021's files of R2000 to R2018, the same in all of them.
    internal sealed partial class DwgObjectReader
    {
        /// <summary>
        /// Reads a surface into the groups of its DXF; false where its data are not of the layout met, or its ACIS data
        /// have no form in DXF, and the surface is then kept as the file holds it.
        /// </summary>
        private bool ReadSurface(string name)
        {
            try
            {
                if (!ReadModelerGeometry(false, true))
                {
                    return false;
                }

                _object.Add(100, "AcDbSurface");
                _object.Add(71, _data.BitShort());
                _object.Add(72, _data.BitShort());

                switch (name)
                {
                    case "EXTRUDEDSURFACE":
                        ReadExtrudedSurface();
                        break;
                    case "REVOLVEDSURFACE":
                        ReadRevolvedSurface();
                        break;
                    case "SWEPTSURFACE":
                        ReadSweptSurface();
                        break;
                    case "LOFTEDSURFACE":
                        ReadLoftedSurface();
                        break;
                    case "NURBSURFACE":
                        ReadNurbSurface();
                        break;
                }
            }
            catch (FormatException)
            {
                return false;
            }

            // Bits left over are of a layout not met: nothing is said of the surface rather than something else.
            return _data.Remaining == 0;
        }

        /// <summary>
        /// The options of a sweep, which an extrusion and a swept surface share: in DWG the draft angle and distances, the
        /// twist, the scale and the align angle, then the flags and the alignment, and six bits that AutoCAD gives as
        /// 0, 1, 0, 1, 0, 1, where DXF has the reference vector (0, 0, 0), before the last flag.
        /// </summary>
        private sealed class SweepOptions
        {
            public double[] Numbers = new double[6];
            public bool Solid;
            public int Alignment,
                Miter;
            public bool[] Flags = new bool[5];
        }

        private SweepOptions ReadSweepOptions()
        {
            var options = new SweepOptions();

            for (int i = 0; i < options.Numbers.Length; i++)
            {
                options.Numbers[i] = _data.BitDouble();
            }

            options.Solid = _data.Bit();
            options.Alignment = _data.BitShort();
            options.Miter = _data.BitShort();

            for (int i = 0; i < 4; i++)
            {
                options.Flags[i] = _data.Bit();
            }

            for (int i = 0; i < 6; i++)
            {
                if (_data.Bit() != ((i & 1) != 0))
                {
                    throw new FormatException("The reference vector of the surface is of another form.");
                }
            }

            options.Flags[4] = _data.Bit();
            return options;
        }

        private void AddSweepOptions(SweepOptions options, double[] pathMatrix, double[] sweepMatrix)
        {
            int[] codes = { 42, 43, 44, 45, 48, 49 };

            for (int i = 0; i < codes.Length; i++)
            {
                _object.Add(codes[i], options.Numbers[i]);
            }

            AddMatrix(46, sweepMatrix);
            AddMatrix(47, pathMatrix);
            _object.Add(290, options.Solid ? 1 : 0);
            _object.Add(70, options.Alignment);
            _object.Add(71, options.Miter);

            for (int i = 0; i < options.Flags.Length; i++)
            {
                _object.Add(292 + i, options.Flags[i] ? 1 : 0);
            }

            _object.AddPoint(11, new double[3]);
        }

        private double[] ReadMatrix()
        {
            var matrix = new double[16];

            for (int i = 0; i < matrix.Length; i++)
            {
                matrix[i] = _data.BitDouble();
            }

            return matrix;
        }

        private void AddMatrix(int code, double[] matrix)
        {
            foreach (double value in matrix)
            {
                _object.Add(code, value);
            }
        }

        // An entity a surface was made of, as the file holds it: its type, the count of its bits and the bits, which DXF
        // gives under the code of its part and 90 and 310. AutoCAD 2021 writes one byte of CC after the bytes of the bits.
        private sealed class SurfaceEntity
        {
            public int Type,
                Bits;
            public byte[] Data;
        }

        private SurfaceEntity ReadSurfaceEntity()
        {
            int type = _data.BitLong();
            SurfaceEntity entity = ReadEntityBits();
            entity.Type = type;
            return entity;
        }

        // The count of bits of an entity and the bits, past its type.
        private SurfaceEntity ReadEntityBits()
        {
            var entity = new SurfaceEntity { Bits = _data.BitLong() };

            if (entity.Bits < 0 || entity.Bits > _data.Remaining)
            {
                throw new FormatException("An entity of the surface names more bits than it has room for.");
            }

            entity.Data = new byte[((entity.Bits + 7) / 8) + 1];
            entity.Data[entity.Data.Length - 1] = 0xCC;

            for (int i = 0; i < entity.Bits; i++)
            {
                if (_data.Bit())
                {
                    entity.Data[i >> 3] |= (byte)(0x80 >> (i & 7));
                }
            }

            return entity;
        }

        private void AddSurfaceEntity(int code, SurfaceEntity entity)
        {
            _object.Add(code, entity.Type);
            _object.Add(90, entity.Bits);

            for (int at = 0; at < entity.Data.Length; at += 127)
            {
                _object.Add(310, Hex(entity.Data, at, Math.Min(127, entity.Data.Length - at)));
            }
        }

        private void ReadExtrudedSurface()
        {
            SweepOptions options = ReadSweepOptions();
            double[] sweep = ReadMatrix();
            double[] path = ReadMatrix();
            double[] direction = _data.Point3();
            double[] matrix = ReadMatrix();
            SurfaceEntity profile = ReadSurfaceEntity();

            _object.Add(100, "AcDbExtrudedSurface");
            AddSurfaceEntity(90, profile);
            _object.AddPoint(10, direction);
            AddMatrix(40, matrix);
            AddSweepOptions(options, path, sweep);
        }

        private void ReadSweptSurface()
        {
            SweepOptions options = ReadSweepOptions();
            double[] sweep = ReadMatrix();
            double[] path = ReadMatrix();
            double[] sweptMatrix = ReadMatrix();
            double[] pathMatrix = ReadMatrix();
            SurfaceEntity swept = ReadSurfaceEntity();
            SurfaceEntity along = ReadSurfaceEntity();

            _object.Add(100, "AcDbSweptSurface");
            AddSurfaceEntity(90, swept);
            AddSurfaceEntity(91, along);
            AddMatrix(40, sweptMatrix);
            AddMatrix(41, pathMatrix);
            AddSweepOptions(options, path, sweep);
        }

        private void ReadRevolvedSurface()
        {
            var numbers = new double[4];

            for (int i = 0; i < numbers.Length; i++)
            {
                numbers[i] = _data.BitDouble();
            }

            bool solid = _data.Bit();
            bool closeToAxis = _data.Bit();
            double[] axisPoint = _data.Point3();
            double[] axis = _data.Point3();
            double angle = _data.BitDouble();
            double start = _data.BitDouble();
            double[] matrix = ReadMatrix();
            SurfaceEntity profile = ReadSurfaceEntity();

            _object.Add(100, "AcDbRevolvedSurface");
            AddSurfaceEntity(90, profile);
            _object.AddPoint(10, axisPoint);
            _object.AddPoint(11, axis);
            _object.Add(40, angle);
            _object.Add(41, start);
            AddMatrix(42, matrix);

            for (int i = 0; i < numbers.Length; i++)
            {
                _object.Add(43 + i, numbers[i]);
            }

            _object.Add(290, solid ? 1 : 0);
            _object.Add(291, closeToAxis ? 1 : 0);
        }

        private void ReadLoftedSurface()
        {
            double[] matrix = ReadMatrix();
            int sections = Count(_data.BitLong());
            int guides = Count(_data.BitLong());
            bool hasPath = _data.Bit();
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

            int normals = _data.BitShort();
            var entities = new List<KeyValuePair<int, SurfaceEntity>>();

            for (int i = 0; i < sections; i++)
            {
                entities.Add(new KeyValuePair<int, SurfaceEntity>(90, ReadSurfaceEntity()));
            }

            for (int i = 0; i < guides; i++)
            {
                entities.Add(new KeyValuePair<int, SurfaceEntity>(91, ReadSurfaceEntity()));
            }

            if (hasPath)
            {
                entities.Add(new KeyValuePair<int, SurfaceEntity>(92, ReadSurfaceEntity()));
            }

            _object.Add(100, "AcDbLoftedSurface");
            AddMatrix(40, matrix);

            foreach (KeyValuePair<int, SurfaceEntity> one in entities)
            {
                AddSurfaceEntity(one.Key, one.Value);
            }

            _object.Add(70, normals);

            for (int i = 0; i < numbers.Length; i++)
            {
                _object.Add(41 + i, numbers[i]);
            }

            for (int i = 0; i < flags.Length; i++)
            {
                _object.Add(290 + i, flags[i] ? 1 : 0);
            }
        }

        private void ReadNurbSurface()
        {
            int flag = _data.BitShort();
            bool other = _data.Bit();
            var points = new double[4][];

            for (int i = 0; i < points.Length; i++)
            {
                points[i] = _data.Point3();
            }

            _object.Add(100, "AcDbNurbSurface");
            _object.Add(170, flag);
            _object.Add(290, other ? 1 : 0);

            for (int i = 0; i < points.Length; i++)
            {
                _object.AddPoint(10 + i, points[i]);
            }
        }
    }
}
