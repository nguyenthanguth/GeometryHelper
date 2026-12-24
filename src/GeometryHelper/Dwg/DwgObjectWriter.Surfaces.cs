using System;
using System.Collections.Generic;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// The seven surfaces of AutoCAD, as <see cref="DwgObjectReader"/> reads them: the ACIS data of a body, the isolines of
    /// AcDbSurface, then the parameters of the class.
    /// </content>
    internal sealed partial class DwgObjectWriter
    {
        /// <summary>Whether <paramref name="type"/> is the DXF name of one of the seven surfaces.</summary>
        internal static bool IsSurface(string type)
        {
            switch (type)
            {
                case "SURFACE":
                case "PLANESURFACE":
                case "NURBSURFACE":
                case "EXTRUDEDSURFACE":
                case "REVOLVEDSURFACE":
                case "LOFTEDSURFACE":
                case "SWEPTSURFACE":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The entities a surface was made of (their type, the count of their bits and the bits) by the code DXF names each under.</summary>
        private sealed class SurfaceEntity
        {
            public int Code,
                Type,
                Bits;
            public byte[] Data;
        }

        /// <summary>
        /// The entities of the groups of a class of surface: the code (90, 91 or 92) with the type, 90 with the count of the
        /// bits, then the bits under 310. Null where one holds fewer bytes than its bits, or is kept as ACIS text, as a REGION
        /// is: a loft written without that cross section would be another loft.
        /// </summary>
        private static List<SurfaceEntity> SurfaceEntities(DwgGroups groups)
        {
            var found = new List<SurfaceEntity>();
            var all = new List<KeyValuePair<int, string>>(groups.All);

            for (int i = 0; i < all.Count; i++)
            {
                int code = all[i].Key;

                if (code < 90 || code > 92)
                {
                    continue;
                }

                if (i + 2 >= all.Count || all[i + 1].Key != 90 || all[i + 2].Key != 310)
                {
                    return null;
                }

                var entity = new SurfaceEntity
                {
                    Code = code,
                    Type = DwgRecord.Int(all[i].Value),
                    Bits = DwgRecord.Int(all[i + 1].Value),
                };

                var bytes = new List<byte>();

                for (i += 2; i < all.Count && all[i].Key == 310; i++)
                {
                    bytes.AddRange(Unhex(all[i].Value));
                }

                i--;

                if (entity.Bits < 0 || bytes.Count < (entity.Bits + 7L) / 8)
                {
                    return null;
                }

                entity.Data = bytes.ToArray();
                found.Add(entity);
            }

            return found;
        }

        private static string SurfaceClass(string type)
        {
            switch (type)
            {
                case "EXTRUDEDSURFACE":
                    return "AcDbExtrudedSurface";
                case "REVOLVEDSURFACE":
                    return "AcDbRevolvedSurface";
                case "SWEPTSURFACE":
                    return "AcDbSweptSurface";
                case "LOFTEDSURFACE":
                    return "AcDbLoftedSurface";
                case "NURBSURFACE":
                    return "AcDbNurbSurface";
                default:
                    return null;
            }
        }

        /// <summary>
        /// Whether the data of a surface's class can be written: every entity it was made of whole, and the reference vector
        /// of a sweep nought, the one DWG has a form for.
        /// </summary>
        private static bool SurfaceDataIsWritable(DwgRecord record)
        {
            string name = SurfaceClass(record.Type);

            if (name == null || record.Type == "NURBSURFACE")
            {
                return true;
            }

            DwgGroups own = record.Of(name);
            List<SurfaceEntity> entities = SurfaceEntities(own);

            if (entities == null)
            {
                return false;
            }

            switch (record.Type)
            {
                case "EXTRUDEDSURFACE":
                    return entities.Count == 1 && IsNought(own.Point(11));
                case "SWEPTSURFACE":
                    return entities.Count == 2 && IsNought(own.Point(11));
                case "REVOLVEDSURFACE":
                    return entities.Count == 1;
                default:
                    // One flag says a loft has a path, with room for one.
                    return entities.FindAll(e => e.Code == 92).Count <= 1;
            }
        }

        private static bool IsNought(double[] point) => point[0] == 0.0 && point[1] == 0.0 && point[2] == 0.0;

        private void WriteSurface()
        {
            WriteModelerGeometry(false);
            DwgGroups surface = _record.Of("AcDbSurface");
            _data.BitShort(surface.Int(71));
            _data.BitShort(surface.Int(72));
            string name = SurfaceClass(_record.Type);

            if (name == null)
            {
                return;
            }

            DwgGroups own = _record.Of(name);

            switch (_record.Type)
            {
                case "NURBSURFACE":
                    _data.BitShort(own.Int(170));
                    _data.Bit(own.Int(290) != 0);

                    for (int i = 0; i < 4; i++)
                    {
                        _data.Point3(own.Point(10 + i));
                    }

                    break;
                case "EXTRUDEDSURFACE":
                    WriteExtrudedSurface(own);
                    break;
                case "SWEPTSURFACE":
                    WriteSweptSurface(own);
                    break;
                case "REVOLVEDSURFACE":
                    WriteRevolvedSurface(own);
                    break;
                default:
                    WriteLoftedSurface(own);
                    break;
            }
        }

        // The options an extrusion and a swept surface share; the six bits 0, 1, 0, 1, 0, 1 stand for DXF's reference vector (0, 0, 0).
        private void WriteSweepOptions(DwgGroups own)
        {
            foreach (int code in new[] { 42, 43, 44, 45, 48, 49 })
            {
                _data.BitDouble(own.Double(code));
            }

            _data.Bit(own.Int(290) != 0);
            _data.BitShort(own.Int(70));
            _data.BitShort(own.Int(71));

            for (int code = 292; code <= 295; code++)
            {
                _data.Bit(own.Int(code) != 0);
            }

            for (int i = 0; i < 6; i++)
            {
                _data.Bit((i & 1) != 0);
            }

            _data.Bit(own.Int(296) != 0);
        }

        private void WriteMatrix(DwgGroups own, int code)
        {
            List<string> values = own.Each(code);

            for (int i = 0; i < 16; i++)
            {
                _data.BitDouble(i < values.Count ? DwgRecord.Double(values[i]) : 0.0);
            }
        }

        private void WriteSurfaceEntity(SurfaceEntity entity)
        {
            _data.BitLong(entity.Type);
            _data.BitLong(entity.Bits);

            for (int i = 0; i < entity.Bits; i++)
            {
                _data.Bit((entity.Data[i >> 3] & (0x80 >> (i & 7))) != 0);
            }
        }

        private void WriteExtrudedSurface(DwgGroups own)
        {
            WriteSweepOptions(own);
            WriteMatrix(own, 46);
            WriteMatrix(own, 47);
            _data.Point3(own.Point(10));
            WriteMatrix(own, 40);
            WriteSurfaceEntity(SurfaceEntities(own)[0]);
        }

        private void WriteSweptSurface(DwgGroups own)
        {
            WriteSweepOptions(own);
            WriteMatrix(own, 46);
            WriteMatrix(own, 47);
            WriteMatrix(own, 40);
            WriteMatrix(own, 41);

            foreach (SurfaceEntity entity in SurfaceEntities(own))
            {
                WriteSurfaceEntity(entity);
            }
        }

        private void WriteRevolvedSurface(DwgGroups own)
        {
            for (int code = 43; code <= 46; code++)
            {
                _data.BitDouble(own.Double(code));
            }

            _data.Bit(own.Int(290) != 0);
            _data.Bit(own.Int(291) != 0);
            _data.Point3(own.Point(10));
            _data.Point3(own.Point(11));
            _data.BitDouble(own.Double(40));
            _data.BitDouble(own.Double(41));
            WriteMatrix(own, 42);
            WriteSurfaceEntity(SurfaceEntities(own)[0]);
        }

        private void WriteLoftedSurface(DwgGroups own)
        {
            List<SurfaceEntity> entities = SurfaceEntities(own);
            WriteMatrix(own, 40);
            _data.BitLong(entities.FindAll(e => e.Code == 90).Count);
            _data.BitLong(entities.FindAll(e => e.Code == 91).Count);
            _data.Bit(entities.Exists(e => e.Code == 92));

            for (int code = 41; code <= 44; code++)
            {
                _data.BitDouble(own.Double(code));
            }

            for (int code = 290; code <= 297; code++)
            {
                _data.Bit(own.Int(code) != 0);
            }

            _data.BitShort(own.Int(70));

            foreach (int code in new[] { 90, 91, 92 })
            {
                foreach (SurfaceEntity entity in entities.FindAll(e => e.Code == code))
                {
                    WriteSurfaceEntity(entity);
                }
            }
        }
    }
}
