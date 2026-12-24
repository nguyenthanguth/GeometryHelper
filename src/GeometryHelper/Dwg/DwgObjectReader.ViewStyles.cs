using System;
using System.Collections.Generic;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// The detail and section view styles a new drawing holds from AutoCAD 2013 on, in every version AutoCAD saves them, and
    /// the manager of the persistent names of subentities beside the solids. The file keeps each property in an order of its
    /// own; DXF gives them in groups marked 71 0 to 71 4, which these put them back into.
    /// </content>
    internal sealed partial class DwgObjectReader
    {
        /// <summary>
        /// The part every model documentation view style starts with: its version, description and whether it is modified
        /// for recompute; from R2018 its display name and flags, which an older file keeps in a record of its extension
        /// dictionary.
        /// </summary>
        private void ReadModelDocViewStyle()
        {
            _object.Add(100, "AcDbModelDocViewStyle");
            _object.Add(70, _data.BitShort());
            _object.Add(3, T());
            _object.Add(290, _data.Bit() ? 1 : 0);

            if (R2018Plus)
            {
                _object.Add(300, T());
                _object.Add(90, _data.BitLong());
            }
        }

        /// <summary>
        /// The colour of a view style's part: its groups (62, and 420 for a true colour). AutoCAD's DXF of R2000 gives none,
        /// which keeps the index its file holds there; the reader gives it, so that the file written from the DXF is the
        /// file read (<c>DxfVersionConverter</c> leaves it out of the DXF it makes of R2000).
        /// </summary>
        private void AddViewColour(DwgColour colour)
        {
            AddColour(_object.Body, colour, false);
        }

        /// <summary>
        /// An ACDBDETAILVIEWSTYLE: the identifier and its arrow, the boundary, the view label, the border and the line that
        /// connects them, and the edge of the model.
        /// </summary>
        private void ReadDetailViewStyle()
        {
            ReadModelDocViewStyle();
            int version = _data.BitShort();
            int flags = _data.BitLong();
            DwgColour identifierColour = ReadStyleColour();
            double identifierHeight = _data.BitDouble();
            byte[] excluded = T();
            double identifierOffset = _data.BitDouble();
            int placement = _data.RawChar();
            DwgColour arrowColour = ReadStyleColour();
            double arrowSize = _data.BitDouble();
            int boundaryWeight = _data.BitLong();
            DwgColour boundaryColour = ReadStyleColour();
            DwgColour labelColour = ReadStyleColour();
            double labelHeight = _data.BitDouble();
            int attachment = _data.BitLong();
            double labelOffset = _data.BitDouble();
            int alignment = _data.BitLong();
            byte[] pattern = T();
            int borderWeight = _data.BitLong();
            DwgColour borderColour = ReadStyleColour();
            int connectionWeight = _data.BitLong();
            DwgColour connectionColour = ReadStyleColour();
            int edge = _data.RawChar();

            _object.Add(100, "AcDbDetailViewStyle");
            _object.Add(70, version);
            _object.Add(71, 0);
            _object.Add(90, flags);
            _object.Add(71, 1);
            _object.Add(340, H());
            AddViewColour(identifierColour);
            _object.Add(40, identifierHeight);
            _object.Add(340, H());
            AddViewColour(arrowColour);
            _object.Add(40, arrowSize);
            _object.Add(300, excluded);
            _object.Add(40, identifierOffset);
            _object.Add(280, placement);
            _object.Add(71, 2);
            _object.Add(340, H());
            _object.Add(90, boundaryWeight);
            AddViewColour(boundaryColour);
            _object.Add(71, 3);
            _object.Add(340, H());
            AddViewColour(labelColour);
            _object.Add(40, labelHeight);
            _object.Add(90, attachment);
            _object.Add(40, labelOffset);
            _object.Add(90, alignment);
            _object.Add(300, pattern);
            _object.Add(71, 4);
            _object.Add(340, H());
            _object.Add(90, borderWeight);
            AddViewColour(borderColour);
            _object.Add(340, H());
            _object.Add(90, connectionWeight);
            AddViewColour(connectionColour);
            _object.Add(280, edge);
        }

        /// <summary>
        /// An ACDBSECTIONVIEWSTYLE: the identifier and the arrows, the cutting plane and its bends, the view label and the
        /// hatch, with the angles of the hatch.
        /// </summary>
        private void ReadSectionViewStyle()
        {
            ReadModelDocViewStyle();
            int version = _data.BitShort();
            int flags = _data.BitLong();
            DwgColour identifierColour = ReadStyleColour();
            double identifierHeight = _data.BitDouble();
            DwgColour arrowColour = ReadStyleColour();
            double arrowSize = _data.BitDouble();
            byte[] excluded = T();
            double extension = _data.BitDouble();
            int planeWeight = _data.BitLong();
            DwgColour planeColour = ReadStyleColour();
            int bendWeight = _data.BitLong();
            DwgColour bendColour = ReadStyleColour();
            double bendLength = _data.BitDouble();
            double endLength = _data.BitDouble();
            DwgColour labelColour = ReadStyleColour();
            double labelHeight = _data.BitDouble();
            int attachment = _data.BitLong();
            double labelOffset = _data.BitDouble();
            int alignment = _data.BitLong();
            byte[] pattern = T();
            DwgColour hatchColour = ReadStyleColour();
            DwgColour hatchBackground = ReadStyleColour();
            byte[] hatchPattern = T();
            double hatchScale = _data.BitDouble();
            int hatchTransparency = _data.BitLong();
            bool first = _data.Bit();
            bool second = _data.Bit();
            int identifierPosition = _data.BitLong();
            double identifierOffset = _data.BitDouble();
            int arrowPosition = _data.BitLong();
            double overshoot = _data.BitDouble();
            int count = Count(_data.BitLong());
            var angles = new List<double>(InitialCapacity(count));

            for (int i = 0; i < count; i++)
            {
                angles.Add(_data.BitDouble());
            }

            _object.Add(100, "AcDbSectionViewStyle");
            _object.Add(70, version);
            _object.Add(71, 0);
            _object.Add(90, flags);
            _object.Add(71, 1);
            _object.Add(340, H());
            AddViewColour(identifierColour);
            _object.Add(40, identifierHeight);
            _object.Add(340, H());
            _object.Add(340, H());
            AddViewColour(arrowColour);
            _object.Add(40, arrowSize);
            _object.Add(300, excluded);
            _object.Add(40, extension);
            _object.Add(90, identifierPosition);
            _object.Add(40, identifierOffset);
            _object.Add(90, arrowPosition);
            _object.Add(71, 2);
            _object.Add(340, H());
            _object.Add(90, planeWeight);
            AddViewColour(planeColour);
            _object.Add(340, H());
            _object.Add(90, bendWeight);
            AddViewColour(bendColour);
            _object.Add(40, bendLength);
            _object.Add(40, overshoot);
            _object.Add(40, endLength);
            _object.Add(71, 3);
            _object.Add(340, H());
            AddViewColour(labelColour);
            _object.Add(40, labelHeight);
            _object.Add(90, attachment);
            _object.Add(40, labelOffset);
            _object.Add(90, alignment);
            _object.Add(300, pattern);
            _object.Add(71, 4);
            AddViewColour(hatchColour);
            AddViewColour(hatchBackground);
            _object.Add(300, hatchPattern);
            _object.Add(40, hatchScale);
            _object.Add(90, hatchTransparency);
            _object.Add(290, first ? 1 : 0);
            _object.Add(290, second ? 1 : 0);
            _object.Add(90, count);

            foreach (double angle in angles)
            {
                _object.Add(40, angle);
            }
        }

        // Whether the next bits are those of the whole number 1: the code 01 and a byte. A real of 1 has the code alone.
        private bool NextIsAWholeOne()
        {
            long at = _data.Position;
            bool one = _data.Remaining > 10 && _data.Bits(2) == 1 && _data.Bits(8) == 1;
            _data.Position = at;
            return one;
        }

        /// <summary>
        /// An ACDBPERSSUBENTMANAGER, which the named object dictionary holds as ACAD_PERSUBENTMGR beside solids and surfaces:
        /// whole numbers to the end of its data, such as 2, 0, 2, 20, 0 and 0, as AutoCAD's DXF gives them. Left out, that
        /// entry names no object, and AutoCAD's AUDIT of the DXF reports it as permanently erased.
        /// </summary>
        private void ReadPersSubentManager()
        {
            _object.Add(100, "AcDbPersSubentManager");

            while (_data.Remaining >= 2)
            {
                _object.Add(90, _data.BitLong());
            }
        }

        /// <summary>
        /// An ACDBASSOCPERSSUBENTMANAGER, which AutoCAD keeps beside solids: whole numbers to the end of its data, among them
        /// the count of the identifiers given out and those identifiers, then a yes or no. AutoCAD's DXF of a drawing it opened
        /// gives them all. In the session that made the solids it gives a count of 0 and no identifiers where the two numbers
        /// that follow them (from its version 2, R2013) are 0, and so does the reader. The manager of a trimmed surface holds reals
        /// too among the whole numbers; they come under group 40 where they stand.
        /// </summary>
        private void ReadAssocPersSubentManager()
        {
            _object.Add(100, "AcDbAssocPersSubentManager");
            int version = _data.BitLong();
            _object.Add(90, version);

            for (int i = 0; i < 5; i++)
            {
                _object.Add(90, _data.BitLong());
            }

            var identifiers = new int[Count(_data.BitLong())];

            for (int i = 0; i < identifiers.Length; i++)
            {
                identifiers[i] = _data.BitLong();
            }

            // What follows differs with what the solids hold: as many numbers as there are, the last bit the yes or no.
            var rest = new List<int>();
            var reals = new Dictionary<int, double[]>();

            while (_data.Remaining > 1)
            {
                rest.Add(_data.BitLong());

                // After 1000000000, the tag 1001 and a count come that many reals, of a surface trimmed: -7 and 0 where a circle
                // of radius 7 trims it, 0 and -5 where a line does. Of an offset surface of a solid whole numbers go on there, the
                // first a 1.
                int count = rest.Count;

                if (count >= 3 && rest[count - 3] == 1000000000 && rest[count - 2] == 1001 && !NextIsAWholeOne())
                {
                    var values = new double[Count(rest[count - 1])];

                    for (int i = 0; i < values.Length; i++)
                    {
                        values[i] = _data.BitDouble();
                    }

                    reals.Add(count, values);
                }
            }

            if (version >= 2 && rest.Count == 2 && rest[0] == 0 && rest[1] == 0)
            {
                identifiers = Array.Empty<int>();
            }

            _object.Add(90, identifiers.Length);

            foreach (int identifier in identifiers)
            {
                _object.Add(90, identifier);
            }

            for (int i = 0; i < rest.Count; i++)
            {
                _object.Add(90, rest[i]);

                if (reals.TryGetValue(i + 1, out double[] values))
                {
                    foreach (double value in values)
                    {
                        _object.Add(40, value);
                    }
                }
            }

            _object.Add(290, _data.Bit() ? 1 : 0);
        }
    }
}
