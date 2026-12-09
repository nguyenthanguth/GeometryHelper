using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The RASTERVARIABLES of a DXF file, as AutoCAD's <c>RasterVariables</c>: how the images of the drawing are shown, the
    /// entry ACAD_IMAGE_VARS of the named object dictionary, which AutoCAD 2021 writes once a drawing holds an image or
    /// IMAGEFRAME is first changed (<see cref="GetRasterVariables"/>): <c>db.NamedObjectsDictionary.GetAt("ACAD_IMAGE_VARS")</c>.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 gives a drawing whose variables of images are first made frames shown (70 of 1), pictures shown finely
    /// (71 of 1) and the unit of the drawing from <c>$INSUNITS</c> (72: 1 for millimetres, 5 for inches, 0 for undefined).
    /// Each value is written as its number.
    /// </remarks>
    public sealed class DxfRasterVariables : DxfDBObject
    {
        // The groups of AcDbRasterVariables in the order AutoCAD 2021 writes them.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(new[] { 100, 90, 70, 71, 72 });

        internal DxfRasterVariables(DxfItem item)
            : base(item) { }

        /// <summary>
        /// Gets or sets whether the frames of the images are shown (group 70), as AutoCAD's <c>ImageFrame</c>: written as the
        /// number of the setting, 0 to 3, as AutoCAD 2021 writes it; <see cref="DxfFrameSetting.ImageFrameOff"/> where the record
        /// gives none, <see cref="DxfFrameSetting.ImageFrameInvalid"/> for a number outside 0 to 3.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the setting set is not one of 0 to 3.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the variables are erased.</exception>
        public DxfFrameSetting ImageFrame
        {
            get
            {
                int frame = Whole(70, 0);
                return frame >= 0 && frame <= 3 ? (DxfFrameSetting)frame : DxfFrameSetting.ImageFrameInvalid;
            }
            set
            {
                if (value < DxfFrameSetting.ImageFrameOff || value > DxfFrameSetting.ImageFrameOnNoPlot)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "The frame of the images is set to one of ImageFrameOff to ImageFrameOnNoPlot."
                    );
                }

                Set(70, (int)value, ImageFrame == value);
            }
        }

        /// <summary>
        /// Gets or sets how finely the images are shown (group 71), as AutoCAD's <c>ImageQuality</c>: draft (0) or high (1);
        /// high where the record gives none, <see cref="DxfImageQuality.Invalid"/> for another number.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the quality set is neither draft nor high.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the variables are erased.</exception>
        public DxfImageQuality ImageQuality
        {
            get
            {
                int quality = Whole(71, 1);
                return quality == 0 || quality == 1 ? (DxfImageQuality)quality : DxfImageQuality.Invalid;
            }
            set
            {
                if (value != DxfImageQuality.Draft && value != DxfImageQuality.High)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "The images are shown in draft or high quality."
                    );
                }

                Set(71, (int)value, ImageQuality == value);
            }
        }

        /// <summary>
        /// Gets or sets the unit images are scaled in where the drawing gives none (group 72), as AutoCAD's <c>UserScale</c>:
        /// none (0) where the record gives none, and for a number outside 0 to 20.
        /// </summary>
        /// <value>Set, written as its number; AutoCAD 2021's own <c>UserScale</c> left 72 at 0 when set to millimetres, feet or
        /// microns, which the library does not follow.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the unit set is not one of <see cref="DxfUnit"/>.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the variables are erased.</exception>
        public DxfUnit UserScale
        {
            get
            {
                int unit = Whole(72, 0);
                return unit >= 0 && unit <= 20 ? (DxfUnit)unit : DxfUnit.None;
            }
            set
            {
                if (value < DxfUnit.None || value > DxfUnit.Parsecs)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "The unit images are scaled in is one of DxfUnit."
                    );
                }

                Set(72, (int)value, UserScale == value);
            }
        }

        /// <summary>
        /// Gets the variables of images of a drawing, as AutoCAD's <c>RasterVariables.GetRasterVariables</c>: its entry
        /// ACAD_IMAGE_VARS, made where it has none, as AutoCAD 2021 makes it when IMAGEFRAME is first changed or an image is
        /// first attached or brought into a drawing with no variables yet: frames shown (70 of 1), pictures shown finely (71
        /// of 1), and the unit images are inserted in (72) that of the drawing (<c>$INSUNITS</c>), as AutoCAD numbers it
        /// there: 1 for millimetres, 2 centimetres, 3 metres, 4 kilometres, 5 inches, 6 feet, 7 yards, 8 miles, 9
        /// microinches, 10 mils, 11 to 20 angstroms to parsecs, and 0 for none or US survey units; the class
        /// RASTERVARIABLES listed. A metric drawing of millimetres is given <c>70 1, 71 1, 72 1</c>.
        /// </summary>
        /// <param name="database">The drawing.</param>
        /// <returns>The variables.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the drawing is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the drawing has no named object dictionary, as one of R12.</exception>
        public static DxfRasterVariables GetRasterVariables(DxfDatabase database)
        {
            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            DxfDBDictionary root = database.NamedObjectsDictionary
                ?? throw new InvalidOperationException(
                    "The drawing has no named object dictionary to keep the variables of images in."
                );

            if (!root.Contains("ACAD_IMAGE_VARS"))
            {
                database.File.ImageVariables();
            }

            return root.GetAt("ACAD_IMAGE_VARS") as DxfRasterVariables
                ?? throw new InvalidOperationException(
                    "The entry ACAD_IMAGE_VARS of the drawing is no RASTERVARIABLES."
                );
        }

        /// <summary>
        /// The number RASTERVARIABLES gives a unit of the drawing (<c>$INSUNITS</c>) in its 72, as AutoCAD 2021 writes it:
        /// 1 for millimetres, 2 centimetres, 3 metres, 4 kilometres, 5 inches, 6 feet, 7 yards, 8 miles, 9 microinches, 10
        /// mils, 11 to 20 angstroms to parsecs, 0 for undefined or US survey feet (21), and 0 also for US survey inches,
        /// yards and miles (22 to 24, where AutoCAD 2021 writes out-of-range numbers 68, 110 and 109).
        /// </summary>
        internal static int UnitNumber(DxfUnits units)
        {
            switch (units)
            {
                case DxfUnits.Millimeters:
                    return 1;
                case DxfUnits.Centimeters:
                    return 2;
                case DxfUnits.Meters:
                    return 3;
                case DxfUnits.Kilometers:
                    return 4;
                case DxfUnits.Inches:
                    return 5;
                case DxfUnits.Feet:
                    return 6;
                case DxfUnits.Yards:
                    return 7;
                case DxfUnits.Miles:
                    return 8;
                case DxfUnits.MicroInches:
                    return 9;
                case DxfUnits.Mils:
                    return 10;
                case DxfUnits.Angstroms:
                    return 11;
                case DxfUnits.Nanometers:
                    return 12;
                case DxfUnits.Microns:
                    return 13;
                case DxfUnits.Decimeters:
                    return 14;
                case DxfUnits.Dekameters:
                    return 15;
                case DxfUnits.Hectometers:
                    return 16;
                case DxfUnits.Gigameters:
                    return 17;
                case DxfUnits.Astronomical:
                    return 18;
                case DxfUnits.LightYears:
                    return 19;
                case DxfUnits.Parsecs:
                    return 20;
                default:
                    return 0;
            }
        }

        /// <summary>Gives the variables as a line for debugging: their type, their handle and their three settings.</summary>
        /// <returns>The line, such as <c>RASTERVARIABLES 19A ImageFrameAbove High None</c>.</returns>
        public override string ToString() =>
            "RASTERVARIABLES " + (Handle ?? string.Empty) + " " + ImageFrame + " " + ImageQuality + " " + UserScale;

        /// <summary>Writes a setting where it changes, in AutoCAD's order of the groups; nothing where it is the one read.</summary>
        private void Set(int code, int value, bool same)
        {
            if (!same)
            {
                InFile("be changed")
                    .SetValues(
                        Item,
                        new[] { new KeyValuePair<int, string>(code, value.ToString(CultureInfo.InvariantCulture)) },
                        Order,
                        false
                    );
            }
        }

        /// <summary>The first group of a code of the variables' own part; null where they have none.</summary>
        private string Text(int code)
        {
            foreach (DxfTypedValue group in Item.File.ObjectGroupsOf(Item))
            {
                if (group.TypeCode == code)
                {
                    return group.Value;
                }
            }

            return null;
        }

        private int Whole(int code, int fallback) =>
            int.TryParse(Text(code)?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : fallback;
    }
}
