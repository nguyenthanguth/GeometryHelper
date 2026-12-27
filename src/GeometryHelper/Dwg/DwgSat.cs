using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// The ACIS data of a REGION, 3DSOLID or BODY of a DWG of R2004 to R2010, which AutoCAD keeps as SAB, binary, and
    /// writes in DXF as SAT, text: the SAB turned into the SAT AutoCAD writes of it, line for line. SAB gives each value
    /// a tag of its kind (a whole number, a real, a position, a reference, a word of the record's own), where SAT gives
    /// the words of a flag (<c>forward</c> or <c>reversed</c>, <c>I</c> or <c>F</c> before a bound) and breaks the data
    /// of a spline over lines; which word a flag takes and where a line ends depend on the record and on the subtype a
    /// spline holds, and the grammars below give them for the records and subtypes AutoCAD writes for its solids, as
    /// AutoCAD 2021 writes them in DXF of R2004, R2007 and R2010. A value the grammars do not place, or a record or
    /// subtype they do not know, refuses the data, so that no SAT is written that is not AutoCAD's.
    /// </summary>
    /// <remarks>
    /// A real is written to 19 significant digits, the shortest of them, as C's <c>%.19g</c> does: 25.4 is
    /// 25.39999999999999858 and 1E-6 is 9.999999999999999547e-07; -0 keeps its sign. The normal of a plane, an ellipse,
    /// a cone and a torus is divided by its length first, as AutoCAD writes it. The head gives the version, the count of
    /// records, the count of bodies and the flags of the SAB, the count followed by spaces to a width of 12; then the
    /// product and the ACIS version, each by its length, and an empty date, as AutoCAD writes it; then the unit and the
    /// two tolerances of the SAB.
    /// </remarks>
    internal static partial class DwgSat
    {
        /// <summary>The records of the SAB whose flags and enums take words, each by its name: the grammar of its values.</summary>
        private static readonly Dictionary<string, string> Records = new Dictionary<string, string>(
            StringComparer.Ordinal
        )
        {
            ["face"] = "* b(forward,reversed) b(single,double) o(out,in)",
            ["coedge"] = "* b(forward,reversed) *",
            ["tcoedge-coedge"] = "* b(forward,reversed) *",
            ["edge"] = "* b(forward,reversed) *",
            ["tedge-edge"] = "* b(forward,reversed) *",
            ["transform"] = "* b(no_rotate,rotate) b(no_reflect,reflect) b(no_shear,shear)",
            ["plane-surface"] = "r i r P U V b(forward_v,reverse_v) I I I I",
            ["sphere-surface"] = "* b(forward_v,reverse_v) I I I I",
            ["torus-surface"] = "r i r P U d d V b(forward_v,reverse_v) I I I I",
            ["cone-surface"] = "r i r P U V d I I d d d b(forward,reversed) I I I I",
            ["straight-curve"] = "* I I",
            ["ellipse-curve"] = "r i r P U V d I I",
            ["intcurve-curve"] = "* b(forward,reversed) {} I I",
            ["spline-surface"] = "* b(forward,reversed) {} I I I I",
            ["pcurve"] = "* o(forward,reversed) o{} *",
            ["int64_attrib-name_attrib-gen-attrib"] = "* e(2=copy) e(4=keep_all) e(1=ignore) e(2=copy) *",
            ["asmheader"] = "*",
            ["body"] = "*",
            ["lump"] = "*",
            ["shell"] = "*",
            ["wire"] = "* o(out,in)",
            ["loop"] = "*",
            ["vertex"] = "*",
            ["point"] = "*",
            ["tvertex-vertex"] = "*",
            ["persubent-acadSolidHistory-attrib"] = "*",
            ["vertedge-sys-attrib"] = "*",
            ["no_merge_attribute-st-attrib"] = "*",
            ["color-adesk-attrib"] = "*",
            ["truecolor-adesk-attrib"] = "*",
        };

        /// <summary>The curve of intersection the subtypes of an intcurve share: its spline, its surfaces and parameter curves, its range and its discontinuities.</summary>
        private const string IntCurve = "e(0=full) BS3C d / / SURF / SURF / PCUR / PCUR / I I / A / A / A /";

        /// <summary>The surface of a cylinder swept along a curve the two names of its subtype share.</summary>
        private const string CylinderSurface =
            "/ CURVE / V / P / e(2=none) I I I I e(0=OPEN,1=CLOSED,2=PERIODIC) e(0=OPEN,1=CLOSED,2=PERIODIC) e(0=NON_SINGULAR) e(0=NON_SINGULAR) "
            + "/ A / A / A / A / A / A / o(F,T)";

        /// <summary>The exact spline surface that ends the subtypes of a spline swept, extruded or turned along a curve.</summary>
        private const string ExactTail = "e(0=full) BS3S d / / A / A / A / A / A / A / o(F,T)";

        /// <summary>
        /// One cross section, guide or path of a loft: the count of its curves (2 for a path of a line and an arc), each with
        /// the surface and curve on it that it keeps, its law and the direction it takes where it has one, then the curve they
        /// make together and the splines of the last.
        /// </summary>
        private const string LoftSection = "i [ i CURVE SURF PCUR b(F,T) i LAW bV ] CURVE i [ BS3C ] i";

        /// <summary>The subtypes a spline curve or surface holds between braces, each by its name: AutoCAD's names of R2004 and those of R2007 on.</summary>
        private static readonly Dictionary<string, string> Subtypes = new Dictionary<string, string>(
            StringComparer.Ordinal
        )
        {
            ["ref"] = "i",
            ["exactcur"] = IntCurve + " I I",
            // A curve carried on past its ends says so in AutoCAD's own word, as in a drawing saved again from an older one.
            ["exact_int_cur"] = "oi " + IntCurve + " / i I I o(0=UNEXTENDED,2=EXTEND_213) o(0=UNEXTENDED,2=EXTEND_213)",
            ["surfintcur"] = IntCurve,
            ["int_int_cur"] = "oi " + IntCurve + " / i",
            // A helix: its range of angles, the point it turns about, the radius vectors at its start, the pitch, its handedness
            // and its axis, then the surfaces and parameter curves it has none of. R2004 ends it before the axis.
            ["helixintcur"] = "I I / P / V / V / V / d /",
            ["helix_int_cur"] = "oi I I / P / V / V / V / d / V / SURF / SURF / PCUR / PCUR /",
            ["parcur"] = IntCurve + " b(surf2,surf1)",
            ["par_int_cur"] = "oi " + IntCurve + " / i b(surf2,surf1) ob",
            ["exppc"] = "BS2C d / SURF /",
            ["exp_par_cur"] = "BS2C d / SURF /",
            ["cylsur"] = "/ CURVE / V / P / CYLTAIL",
            ["cyl_spl_sur"] = "i / CURVE / V / P / CYLTAIL",
            ["exactsur"] = "e(0=full) BS3S d / / A / A / A / A / A / A / I I I I",
            ["exact_spl_sur"] = "i e(0=full) BS3S d / / A / A / A / A / A / A / ox I I I I o(0=UNEXTENDED)",
            ["sum_spl_sur"] = "i / CURVE / CURVE / P / " + ExactTail,
            ["sumsur"] = "/ CURVE / CURVE / P / " + ExactTail,
            // A surface turned about an axis ends as an extruded one does: with its exact spline, or with none.
            ["rot_spl_sur"] = "i / CURVE / P V / CYLTAIL",
            ["rotsur"] = "/ CURVE / P V / CYLTAIL",
            ["sweep_sur"] =
                "i b(not_on,on_xy) / i1 CURVE / I I b(!,is_planar) P U P V V V / i b(has_z,no_z) / CURVE / I I d b(no_scale,!) "
                + "/ RAIL / e(0=full) BS3S d / / A / A / A / A / A / A / b(F,T)",
            ["loft_spl_sur"] =
                "i i / [ d / "
                + LoftSection
                + " / ] i / [ d / "
                + LoftSection
                + " / ] I I I I b(F,T) "
                + "b(F,T) b(F,T) b(F,T) i e(0=full) BS3S d / / A / A / A / A / A / A / b(F,T)",
            // A loft that closes on itself: its spline first, then the first cross section, then the others, each before its
            // parameter.
            ["cl_loft_spl_sur"] =
                "i e(0=full) BS3S d / / A / A / A / A / A / A / b(F,T) / "
                + LoftSection
                + " / i / [ "
                + LoftSection
                + " / d / ] b(F,T) b(F,T) / i b(F,T) / b(F,T) / i / V / I I oBS3C /",
        };

        /// <summary>The surfaces a subtype holds in line, each by its name.</summary>
        private static readonly Dictionary<string, string> Surfaces = new Dictionary<string, string>(
            StringComparer.Ordinal
        )
        {
            ["null_surface"] = "",
            ["plane"] = "P U V b(forward_v,reverse_v) I I I I",
            ["cone"] = "P U V d I I d d d b(forward,reversed) I I I I",
            ["sphere"] = "P d V V b(forward_v,reverse_v) I I I I",
            ["torus"] = "P U d d V b(forward_v,reverse_v) I I I I",
            ["spline"] = "b(forward,reversed) {} I I I I",
        };

        /// <summary>The curves a subtype holds in line, each by its name.</summary>
        private static readonly Dictionary<string, string> Curves = new Dictionary<string, string>(
            StringComparer.Ordinal
        )
        {
            ["null_curve"] = "",
            ["straight"] = "P V I I",
            ["degenerate_curve"] = "P I I",
            ["intcurve"] = "b(forward,reversed) {} I I",
            ["ellipse"] = "P U V d I I",
        };

        private static readonly Dictionary<string, string[]> Parsed = new Dictionary<string, string[]>(
            StringComparer.Ordinal
        );

        private static readonly BigInteger[] Tens = TensUpTo(40);

        /// <summary>
        /// How many subtypes deep one is read: the deepest of 1 527 bodies of AutoCAD went three, and a made-up text of a thousand
        /// levels ended the program with its stack full.
        /// </summary>
        private const int Deepest = 64;

        /// <summary>The bytes that start every SAB.</summary>
        private static readonly byte[] Head = Encoding.ASCII.GetBytes("ACIS BinaryFile");

        /// <summary>The head of the SAB of R2018, of the same length.</summary>
        private static readonly byte[] AsmHead = Encoding.ASCII.GetBytes("ASM BinaryFile4");

        /// <summary>
        /// Reads SAB from <paramref name="data"/> where it stands, to the record that ends it (<c>End-of-ACIS-data</c> or
        /// <c>End-of-ASM-data</c>), byte by byte as the DWG keeps it; null where it is not SAB or holds a tag that is not
        /// known, the reader then standing past what it read.
        /// </summary>
        internal static byte[] Read(DwgBitReader data)
        {
            var bytes = new List<byte>();

            for (int i = 0; i < Head.Length + 16; i++)
            {
                bytes.Add(data.RawChar());

                if (i < Head.Length && bytes[i] != Head[i] && bytes[i] != AsmHead[i])
                {
                    return null;
                }
            }

            var name = new StringBuilder();

            while (true)
            {
                byte tag = data.RawChar();
                bytes.Add(tag);
                int size = Size(tag);

                if (size == -2)
                {
                    return null;
                }

                if (size == -1)
                {
                    // A text of a length of 1, 2 or 4 bytes before it.
                    int lengthBytes =
                        tag == 8 ? 2
                        : tag == 9 ? 4
                        : 1;
                    long length = 0;

                    for (int i = 0; i < lengthBytes; i++)
                    {
                        byte one = data.RawChar();
                        bytes.Add(one);
                        length |= (long)one << (8 * i);
                    }

                    if (length * 8 > data.Remaining)
                    {
                        return null;
                    }

                    byte[] text = data.Bytes((int)length);
                    bytes.AddRange(text);

                    if (tag == 0x0E)
                    {
                        name.Append(Encoding.ASCII.GetString(text)).Append('-');
                    }
                    else if (tag == 0x0D)
                    {
                        string whole = name.Append(Encoding.ASCII.GetString(text)).ToString();
                        name.Clear();

                        if (whole == "End-of-ACIS-data" || whole == "End-of-ASM-data")
                        {
                            return bytes.ToArray();
                        }
                    }

                    continue;
                }

                for (int i = 0; i < size; i++)
                {
                    bytes.Add(data.RawChar());
                }
            }
        }

        /// <summary>
        /// The number of bytes after a tag of SAB: -1 for a text whose length comes first, -2 for a tag not known.
        /// </summary>
        private static int Size(byte tag)
        {
            switch (tag)
            {
                case 0x02:
                    return 1;
                case 0x03:
                    return 2;
                case 0x04:
                case 0x0C:
                case 0x15:
                    return 4;
                case 0x06:
                case 0x17:
                    return 8;
                case 0x07:
                case 0x08:
                case 0x09:
                case 0x0D:
                case 0x0E:
                    return -1;
                case 0x0A:
                case 0x0B:
                case 0x0F:
                case 0x10:
                case 0x11:
                    return 0;
                case 0x13:
                case 0x14:
                    return 24;
                default:
                    return -2;
            }
        }

        /// <summary>
        /// The SAT AutoCAD writes in DXF of the SAB in <paramref name="sab"/>, its lines each ended by a line feed; null
        /// where the SAB holds a record, a subtype or a value the grammars do not place.
        /// </summary>
        internal static string ToSat(byte[] sab) => ToSat(sab, null);

        /// <summary>
        /// The SAT of the SAB in <paramref name="sab"/> in the form of <paramref name="form"/>: its head's version and flags
        /// those of the form, and the records given the numbers the form has, a coedge's of the binary form out and a vertex's
        /// in or out. A form of null leaves the SAB as it is (the SAT AutoCAD writes of a DWG's). Null where the SAB holds a
        /// record the grammars do not place or is of a version whose records are not known. With <paramref name="cached"/> a
        /// sweep or a loft going below R2010 is written as the surface that approximates it, else it is null.
        /// </summary>
        internal static string ToSat(byte[] sab, AcisFormat form, bool cached = false, bool laws = false)
        {
            if (sab == null)
            {
                return null;
            }

            List<List<Token>> records;

            try
            {
                records = Tokens(sab);
            }
            catch (FormatException)
            {
                return null;
            }

            if (records.Count < 2)
            {
                return null;
            }

            List<Token> head = records[0];
            int first = head.FindIndex(token => token.Kind == 'N' || token.Kind == 'n');

            if (first < 0)
            {
                return null;
            }

            var strings = new List<string>();
            var reals = new List<double>();

            for (int i = 0; i < first; i++)
            {
                if (head[i].Kind == 's')
                {
                    strings.Add(head[i].Text);
                }
                else if (head[i].Kind == 'd')
                {
                    reals.Add(head[i].Real);
                }
                else
                {
                    return null;
                }
            }

            if (strings.Count < 2 || reals.Count != 3)
            {
                return null;
            }

            records[0] = head.GetRange(first, head.Count - first);
            List<Token> last = records[records.Count - 1];

            // The last record is End-of-ACIS-data (or End-of-ASM-data), which DXF does not write.
            if (
                last.Count != 4
                || last[0].Text != "End"
                || last[1].Text != "of"
                || (last[2].Text != "ACIS" && last[2].Text != "ASM")
                || last[3].Kind != 'N'
                || last[3].Text != "data"
            )
            {
                return null;
            }

            // A body to be written again has to name what it should; one only read is taken as it is.
            if (form != null && !Sound(records.GetRange(0, records.Count - 1)))
            {
                return null;
            }

            if (form != null && !Adjust(records, Int(sab, 15), form, cached, laws))
            {
                return null;
            }

            try
            {
                string text = Print(
                    records,
                    records.Count - 1,
                    form == null ? Int(sab, 15) : form.Version,
                    form != null && form.Version == Acis4Version ? form.Roots : Int(sab, 23),
                    form == null ? Int(sab, 27) : form.Flags,
                    strings,
                    reals,
                    form != null && form.Version == Acis4Version
                );

                // Text of R2010 has no words for a sweep along a law: the body is turned again, the sweep as its surface. It
                // is asked only where the printing failed, so that no other sweep is printed twice.
                if (
                    text == null
                    && !laws
                    && form?.Version >= 21500
                    && !form.Binary
                    && records.Exists(r => r.Exists(t => t.Kind == 'N' && t.Text == "sweep_sur"))
                )
                {
                    return ToSat(sab, form, cached, laws: true);
                }

                return text;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        /// <summary>The SAT of the first <paramref name="count"/> records (the end of the data after them is not written) under the head of the version, roots and flags given, in the form of ACIS 4.00 where <paramref name="acis4"/>.</summary>
        private static string Print(
            List<List<Token>> records,
            int count,
            int version,
            int roots,
            int flags,
            List<string> strings,
            List<double> reals,
            bool acis4 = false
        )
        {
            var text = new StringBuilder();
            string counted = count.ToString(CultureInfo.InvariantCulture);
            text.Append(version.ToString(CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(counted)
                .Append(' ')
                .Append(roots.ToString(CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(flags.ToString(CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(' ', Math.Max(0, 11 - counted.Length))
                .Append('\n');

            for (int i = 0; i < 2; i++)
            {
                text.Append(strings[i].Length.ToString(CultureInfo.InvariantCulture))
                    .Append(' ')
                    .Append(strings[i])
                    .Append(' ');
            }

            text.Append("0  \n");

            foreach (double real in reals)
            {
                text.Append(Number(real)).Append(' ');
            }

            text.Append('\n');

            for (int i = 0; i < count; i++)
            {
                var writer = new Writer(records[i], text, version, acis4);

                if (!writer.Record())
                {
                    return null;
                }

                text.Append("#\n");
            }

            return text.ToString();
        }

        private static int Int(byte[] bytes, int at) => BitConverter.ToInt32(bytes, at);

        /// <summary>The records of SAB, the head's values before the first; throws <see cref="FormatException"/> where it is cut short or holds a tag not known.</summary>
        private static List<List<Token>> Tokens(byte[] sab)
        {
            var records = new List<List<Token>>();
            var record = new List<Token>();
            int at = Head.Length + 16;

            if (sab.Length < at)
            {
                throw new FormatException("The SAB is cut short.");
            }

            while (at < sab.Length)
            {
                byte tag = sab[at++];
                var token = new Token();

                switch (tag)
                {
                    case 0x02:
                        Need(sab, at, 1);
                        token.Kind = 'i';
                        token.Whole = sab[at];
                        at += 1;
                        break;
                    case 0x03:
                        Need(sab, at, 2);
                        token.Kind = 'i';
                        token.Whole = BitConverter.ToInt16(sab, at);
                        at += 2;
                        break;
                    case 0x04:
                    case 0x0C:
                    case 0x15:
                        Need(sab, at, 4);
                        token.Kind =
                            tag == 0x04 ? 'i'
                            : tag == 0x0C ? 'r'
                            : 'e';
                        token.Whole = BitConverter.ToInt32(sab, at);
                        at += 4;
                        break;
                    case 0x17:
                        Need(sab, at, 8);
                        token.Kind = 'L';
                        token.Whole = BitConverter.ToInt64(sab, at);
                        at += 8;
                        break;
                    case 0x06:
                        Need(sab, at, 8);
                        token.Kind = 'd';
                        token.Real = BitConverter.ToDouble(sab, at);
                        at += 8;
                        break;
                    case 0x07:
                    case 0x08:
                    case 0x09:
                    case 0x0D:
                    case 0x0E:
                    {
                        int lengthBytes =
                            tag == 8 ? 2
                            : tag == 9 ? 4
                            : 1;
                        Need(sab, at, lengthBytes);
                        long length =
                            lengthBytes == 1 ? sab[at]
                            : lengthBytes == 2 ? BitConverter.ToUInt16(sab, at)
                            : BitConverter.ToUInt32(sab, at);
                        at += lengthBytes;
                        Need(sab, at, length);
                        token.Kind =
                            tag == 0x0D ? 'N'
                            : tag == 0x0E ? 'n'
                            : 's';
                        token.Text = Encoding.ASCII.GetString(sab, at, (int)length);

                        for (int i = 0; i < length; i++)
                        {
                            // SAT is plain ASCII as AutoCAD writes it; a letter beyond it is not placed.
                            if (sab[at + i] < 0x20 || sab[at + i] > 0x7E)
                            {
                                throw new FormatException("The SAB holds a text beyond ASCII.");
                            }
                        }

                        at += (int)length;
                        break;
                    }
                    case 0x0A:
                    case 0x0B:
                        token.Kind = 'b';
                        token.Whole = tag == 0x0A ? 1 : 0;
                        break;
                    case 0x0F:
                        token.Kind = '{';
                        break;
                    case 0x10:
                        token.Kind = '}';
                        break;
                    case 0x11:
                        records.Add(record);
                        record = new List<Token>();
                        continue;
                    case 0x13:
                    case 0x14:
                        Need(sab, at, 24);
                        token.Kind = tag == 0x13 ? 'P' : 'V';
                        token.Triple = new[]
                        {
                            BitConverter.ToDouble(sab, at),
                            BitConverter.ToDouble(sab, at + 8),
                            BitConverter.ToDouble(sab, at + 16),
                        };
                        at += 24;
                        break;
                    default:
                        throw new FormatException("The SAB holds a tag that is not known.");
                }

                record.Add(token);
            }

            if (record.Count > 0)
            {
                records.Add(record);
            }

            return records;
        }

        private static void Need(byte[] bytes, int at, long count)
        {
            if (at + count > bytes.Length)
            {
                throw new FormatException("The SAB is cut short.");
            }
        }

        /// <summary>
        /// A real as C's <c>%.19g</c> writes it: 19 significant digits of its exact value, rounded half to even, the
        /// zeros at the end left off; in the form with an exponent (of at least two digits) where that exponent is under
        /// -4 or 19 and over.
        /// </summary>
        internal static string Number(double value)
        {
            if (value == 0.0)
            {
                return 1.0 / value < 0 ? "-0" : "0";
            }

            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new FormatException("The SAB holds a real that is no number.");
            }

            long bits = BitConverter.DoubleToInt64Bits(value);
            bool negative = bits < 0;
            int exponent = (int)((bits >> 52) & 0x7FF);
            long mantissa = bits & 0xFFFFFFFFFFFFFL;

            if (exponent == 0)
            {
                exponent = 1;
            }
            else
            {
                mantissa |= 1L << 52;
            }

            // The value is mantissa times 2 to the power two: its digits are those of mantissa times 2^two times 10^shift.
            int two = exponent - 1075;
            int ten = (int)Math.Floor(Math.Log10(Math.Abs(value)));
            BigInteger digits;

            while (true)
            {
                digits = Scaled(mantissa, two, 18 - ten);

                if (digits >= Tens[19])
                {
                    ten++;
                }
                else if (digits < Tens[18])
                {
                    ten--;
                }
                else
                {
                    break;
                }
            }

            string text = digits.ToString(CultureInfo.InvariantCulture);
            var written = new StringBuilder(negative ? "-" : string.Empty);

            if (ten < -4 || ten >= 19)
            {
                written.Append(text[0]);
                string rest = text.Substring(1).TrimEnd('0');

                if (rest.Length > 0)
                {
                    written.Append('.').Append(rest);
                }

                written
                    .Append(ten < 0 ? "e-" : "e+")
                    .Append(Math.Abs(ten).ToString("00", CultureInfo.InvariantCulture));
            }
            else if (ten >= 0)
            {
                written.Append(text, 0, ten + 1);
                string rest = text.Substring(ten + 1).TrimEnd('0');

                if (rest.Length > 0)
                {
                    written.Append('.').Append(rest);
                }
            }
            else
            {
                written.Append("0.").Append('0', -ten - 1).Append(text.TrimEnd('0'));
            }

            return written.ToString();
        }

        /// <summary>mantissa times 2^two times 10^shift, rounded half to even to a whole number.</summary>
        private static BigInteger Scaled(long mantissa, int two, int shift)
        {
            BigInteger top = mantissa;
            BigInteger bottom = BigInteger.One;

            if (two >= 0)
            {
                top <<= two;
            }
            else
            {
                bottom <<= -two;
            }

            if (shift >= 0)
            {
                top *= Ten(shift);
            }
            else
            {
                bottom *= Ten(-shift);
            }

            BigInteger whole = BigInteger.DivRem(top, bottom, out BigInteger rest);
            int half = (rest * 2).CompareTo(bottom);

            if (half > 0 || (half == 0 && !whole.IsEven))
            {
                whole += 1;
            }

            return whole;
        }

        private static BigInteger Ten(int power) => power < Tens.Length ? Tens[power] : BigInteger.Pow(10, power);

        private static BigInteger[] TensUpTo(int most)
        {
            var tens = new BigInteger[most + 1];
            tens[0] = BigInteger.One;

            for (int i = 1; i <= most; i++)
            {
                tens[i] = tens[i - 1] * 10;
            }

            return tens;
        }

        private static string[] Items(string grammar)
        {
            lock (Parsed)
            {
                if (!Parsed.TryGetValue(grammar, out string[] items))
                {
                    items = grammar.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    Parsed.Add(grammar, items);
                }

                return items;
            }
        }

        /// <summary>A value of SAB: its kind (as the grammars name them) and the value of that kind.</summary>
        private struct Token
        {
            /// <summary>
            /// i a whole number, L one of 64 bits, d a real, r a reference, e an enum, b a flag, s a text, N a name or the
            /// last part of one, n a part before it, P a position, V a vector, { and } a subtype's bounds.
            /// </summary>
            public char Kind;
            public long Whole;
            public double Real;
            public double[] Triple;
            public string Text;

            /// <summary>Whether a vector is already the unit vector SAT writes (read from SAT), which is not divided by its length again.</summary>
            public bool Exact;
        }

        /// <summary>Writes one record of SAT by its grammar; false where its values do not follow it.</summary>
        private sealed class Writer
        {
            private readonly List<Token> _tokens;
            private readonly StringBuilder _text;
            private readonly bool _acis4;
            private readonly int _version;
            private int _at;
            private int _depth;
            private long _last;

            public Writer(List<Token> tokens, StringBuilder text, int version, bool acis4 = false)
            {
                _tokens = tokens;
                _text = text;
                _version = version;
                _acis4 = acis4;
            }

            private char Next => _at < _tokens.Count ? _tokens[_at].Kind : '#';

            /// <summary>The record: its name, its parts joined by hyphens, then its values by the grammar of that name.</summary>
            public bool Record()
            {
                var name = new StringBuilder();

                while (Next == 'n')
                {
                    name.Append(_tokens[_at++].Text).Append('-');
                }

                if (Next != 'N')
                {
                    return false;
                }

                name.Append(_tokens[_at++].Text);

                if (!Records.TryGetValue(name.ToString(), out string grammar))
                {
                    return false;
                }

                if (_acis4)
                {
                    grammar = Acis4Grammar(name.ToString(), grammar);
                }

                Emit(name.ToString());
                return Run(Items(grammar), 0, Items(grammar).Length) && _at == _tokens.Count;
            }

            private void Emit(string value) => _text.Append(value).Append(' ');

            private bool Take(string kinds, out Token token)
            {
                token = default(Token);

                if (kinds.IndexOf(Next) < 0)
                {
                    return false;
                }

                token = _tokens[_at++];
                return true;
            }

            /// <summary>A value written as it is, of any kind but a flag, an enum or a bound.</summary>
            private bool Plain(Token token)
            {
                switch (token.Kind)
                {
                    case 'r':
                        Emit("$" + token.Whole.ToString(CultureInfo.InvariantCulture));
                        return true;
                    case 'i':
                    case 'L':
                        _last = token.Whole;
                        Emit(token.Whole.ToString(CultureInfo.InvariantCulture));
                        return true;
                    case 'd':
                        Emit(Number(token.Real));
                        return true;
                    case 'P':
                    case 'V':
                        Emit(Number(token.Triple[0]));
                        Emit(Number(token.Triple[1]));
                        Emit(Number(token.Triple[2]));
                        return true;
                    case 's':
                        Emit(
                            (_acis4 ? string.Empty : "@")
                                + token.Text.Length.ToString(CultureInfo.InvariantCulture)
                                + " "
                                + token.Text
                        );
                        return true;
                    case 'N':
                        Emit(token.Text);
                        return true;
                    default:
                        return false;
                }
            }

            private bool Run(string[] items, int from, int to)
            {
                for (int i = from; i < to; i++)
                {
                    if (items[i] != "[")
                    {
                        if (!Item(items[i]))
                        {
                            return false;
                        }

                        continue;
                    }

                    // [ ... ] repeats what it holds as many times as the whole number before it says.
                    int depth = 1;
                    int end = i + 1;

                    while (depth > 0)
                    {
                        depth +=
                            items[end] == "[" ? 1
                            : items[end] == "]" ? -1
                            : 0;
                        end++;
                    }

                    long times = _last;

                    if (times < 0 || times > _tokens.Count)
                    {
                        return false;
                    }

                    for (long n = 0; n < times; n++)
                    {
                        if (!Run(items, i + 1, end - 1))
                        {
                            return false;
                        }
                    }

                    i = end - 1;
                }

                return true;
            }

            /// <summary>The word for a flag or an enum of <paramref name="value"/>: "w0,w1" by place, or "2=w,4=v" by value; "!" or none is not known.</summary>
            private static string Word(string spec, long value)
            {
                foreach (string part in spec.Split(','))
                {
                    int equals = part.IndexOf('=');

                    if (equals < 0)
                    {
                        continue;
                    }

                    if (long.Parse(part.Substring(0, equals), CultureInfo.InvariantCulture) == value)
                    {
                        return part.Substring(equals + 1);
                    }
                }

                if (spec.IndexOf('=') >= 0)
                {
                    return null;
                }

                string[] words = spec.Split(',');
                return value >= 0 && value < words.Length && words[value] != "!" ? words[value] : null;
            }

            private bool Worded(string spec, string kinds)
            {
                if (!Take(kinds, out Token token))
                {
                    return false;
                }

                string word = Word(spec, token.Whole);

                if (word == null)
                {
                    return false;
                }

                Emit(word);
                return true;
            }

            private bool Item(string item)
            {
                Token token;

                switch (item)
                {
                    case "*":
                        while ("riLdPVsN".IndexOf(Next) >= 0)
                        {
                            Plain(_tokens[_at++]);
                        }

                        return true;
                    case "r":
                    case "d":
                    case "P":
                    case "V":
                    case "s":
                        return Take(item, out token) && Plain(token);
                    case "i":
                        return Take("i", out token) && Plain(token);
                    case "ox":
                        // A flag an exact spline surface of R2010 and later holds before its bounds, in SAB and text alike.
                        return _version < 21500 || Worded("F,T", "b");
                    case "ob":
                        return Next != 'b' || Take("b", out token);
                    case "i1":
                        // A whole number of -1 that AutoCAD writes as 1 in the text of R2010 (the first of a swept surface's profile).
                        if (!Take("i", out token))
                        {
                            return false;
                        }

                        _last = token.Whole;
                        Emit(token.Whole == -1 ? "1" : token.Whole.ToString(CultureInfo.InvariantCulture));
                        return true;
                    case "RAIL":
                        return Rail();
                    case "CYLTAIL":
                    {
                        // After the curve of an extruded or turned spline and where it goes: no surface (none), or its exact one (full).
                        if (Next != 'e')
                        {
                            return false;
                        }

                        string[] tail = Items(
                            _tokens[_at].Whole == 0 ? ExactTail : CylinderSurface.Substring("/ CURVE / V / P / ".Length)
                        );
                        return Run(tail, 0, tail.Length);
                    }
                    case "LAW":
                        // The count of the spans of a loft's law and n, then of each span 4 + 2n reals (its ends first).
                        if (!Take("i", out Token spans) || !Take("i", out token))
                        {
                            return false;
                        }

                        Plain(spans);
                        Plain(token);

                        if (spans.Whole < 0 || token.Whole < 0 || spans.Whole + token.Whole > _tokens.Count)
                        {
                            return false;
                        }

                        for (long n = spans.Whole * (4 + (2 * token.Whole)); n > 0; n--)
                        {
                            if (!Take("d", out Token real) || !Plain(real))
                            {
                                return false;
                            }
                        }

                        return true;
                    case "bV":
                        // Whether a loft takes a direction at a cross section, as at its point, and that direction.
                        bool directed = Next == 'b' && _tokens[_at].Whole == 1;
                        return Worded("F,T", "b") && (!directed || (Take("V", out token) && Plain(token)));
                    case "oi":
                        return Next != 'i' || (Take("i", out token) && Plain(token));
                    case "/":
                        _text.Append("\n ");
                        return true;
                    case "U":
                        if (!Take("V", out token))
                        {
                            return false;
                        }

                        double[] v = token.Triple;
                        double length = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);

                        // A normal read from SAT is the unit vector SAT writes. One read from SAB is divided by its length even where that is
                        // 0.9999999999999999, as AutoCAD writes a body it has read from a file (one it made in its memory it writes as it is).
                        if (token.Exact)
                        {
                            length = 1.0;
                        }

                        if (!token.Exact && (double.IsInfinity(length) || length == 0.0))
                        {
                            double scale = Math.Max(Math.Abs(v[0]), Math.Max(Math.Abs(v[1]), Math.Abs(v[2])));

                            if (!(scale > 0.0) || double.IsInfinity(scale))
                            {
                                return false;
                            }

                            double sx = v[0] / scale;
                            double sy = v[1] / scale;
                            double sz = v[2] / scale;
                            double norm = Math.Sqrt(sx * sx + sy * sy + sz * sz);

                            if (!(norm > 0.0) || double.IsInfinity(norm))
                            {
                                return false;
                            }

                            Emit(Number(sx / norm));
                            Emit(Number(sy / norm));
                            Emit(Number(sz / norm));
                            return true;
                        }

                        if (!(length > 0.0) || double.IsInfinity(length))
                        {
                            return false;
                        }

                        Emit(Number(v[0] / length));
                        Emit(Number(v[1] / length));
                        Emit(Number(v[2] / length));
                        return true;
                    case "I":
                        // A bound: I where there is none, F and the bound where there is.
                        if (!Take("b", out token))
                        {
                            return false;
                        }

                        if (token.Whole == 0)
                        {
                            Emit("I");
                            return true;
                        }

                        Emit("F");
                        return Take("d", out token) && Plain(token);
                    case "{}":
                        return Subtype();
                    case "o{}":
                        return Next != '{' || Subtype();
                    case "SURF":
                        return InLine(Surfaces);
                    case "CURVE":
                        return InLine(Curves);
                    case "PCUR":
                        if (Next == 'N' && _tokens[_at].Text == "nullbs")
                        {
                            Emit("nullbs");
                            _at++;
                            return true;
                        }

                        return Spline(2);
                    case "A":
                        // A count and that many reals, on one line.
                        if (!Take("i", out token) || token.Whole < 0 || token.Whole > _tokens.Count)
                        {
                            return false;
                        }

                        Plain(token);

                        for (long n = 0; n < token.Whole; n++)
                        {
                            if (!Take("d", out Token real))
                            {
                                return false;
                            }

                            Plain(real);
                        }

                        return true;
                    case "BS3C":
                        return Spline(3);
                    case "oBS3C":
                        // The spline of the scale along the path of a loft, where it has one.
                        return Next != 'N' || Spline(3);
                    case "BS2C":
                        return Spline(2);
                    case "BS3S":
                        return SplineSurface();
                }

                if (item.StartsWith("b(", StringComparison.Ordinal))
                {
                    return Worded(item.Substring(2, item.Length - 3), "b");
                }

                if (item.StartsWith("e(", StringComparison.Ordinal))
                {
                    return Worded(item.Substring(2, item.Length - 3), "e");
                }

                if (item.StartsWith("o(", StringComparison.Ordinal))
                {
                    return (Next != 'b' && Next != 'e') || Worded(item.Substring(2, item.Length - 3), "be");
                }

                throw new InvalidOperationException("The grammar of SAT names an item that is not known: " + item);
            }

            /// <summary>
            /// What a swept surface holds after its profile (<c>no_scale</c> and its flag): either the law of the sweep (a text)
            /// with the count of its edges, each an edge's name (a text), its curve and its two parameters, then a flag AutoCAD
            /// leaves out of the text of R2010; or <c>no_rail</c> and the curve the surface follows, its bounds, two whole numbers,
            /// six reals and three flags of a periodic law (<c>not_periodic yes_x_scaling yes_y_scaling</c> for a surface scaled
            /// along its path).
            /// </summary>
            private bool Rail()
            {
                if (Next != 's')
                {
                    if (!Worded("!,no_rail", "b") || !Item("CURVE"))
                    {
                        return false;
                    }

                    _text.Append("\n ");

                    if (!Item("I") || !Item("I"))
                    {
                        return false;
                    }

                    for (int n = 0; n < 2; n++)
                    {
                        if (!Take("i", out Token whole) || !Plain(whole))
                        {
                            return false;
                        }
                    }

                    for (int n = 0; n < 6; n++)
                    {
                        if (!Take("d", out Token real) || !Plain(real))
                        {
                            return false;
                        }
                    }

                    return Worded("not_periodic,periodic", "b")
                        && Worded("no_x_scaling,yes_x_scaling", "b")
                        && Worded("no_y_scaling,yes_y_scaling", "b");
                }

                if (!Take("s", out Token law) || !Plain(law))
                {
                    return false;
                }

                _text.Append("\n ");

                if (!Take("i", out Token count) || count.Whole < 0 || count.Whole > _tokens.Count)
                {
                    return false;
                }

                Plain(count);
                _text.Append("\n ");

                for (long n = 0; n < count.Whole; n++)
                {
                    if (!Take("s", out Token edge) || !Plain(edge))
                    {
                        return false;
                    }

                    _text.Append("\n ");

                    if (!Item("CURVE") || !Element())
                    {
                        return false;
                    }
                }

                return Next != 'b' || Take("b", out Token _);
            }

            /// <summary>The two parameters that end a curve of a rail, each on its own line.</summary>
            private bool Element()
            {
                _text.Append("\n ");

                if (!Take("d", out Token from) || !Plain(from))
                {
                    return false;
                }

                _text.Append("\n ");
                return Take("d", out Token to) && Plain(to);
            }

            private bool Subtype()
            {
                if (++_depth > Deepest || !Take("{", out Token _) || !Take("N", out Token name))
                {
                    return false;
                }

                if (!Subtypes.TryGetValue(name.Text, out string grammar))
                {
                    return false;
                }

                Emit("{");
                Emit(name.Text);

                // ACIS 4.00 has no word of fullness before the spline of an exact curve or surface.
                if (_acis4 && HasFullWord(name.Text))
                {
                    grammar = grammar.Substring("e(0=full) ".Length);
                }
                else if (_acis4 && (name.Text == "sumsur" || name.Text == "rotsur"))
                {
                    grammar = name.Text == "sumsur" ? Acis4Sum : Acis4Turn;
                }

                string[] items = Items(grammar);

                if (!Run(items, 0, items.Length) || !Take("}", out Token _))
                {
                    return false;
                }

                Emit("}");
                _depth--;
                return true;
            }

            private bool InLine(Dictionary<string, string> kinds)
            {
                if (!Take("N", out Token name) || !kinds.TryGetValue(name.Text, out string grammar))
                {
                    return false;
                }

                Emit(name.Text);
                string[] items = Items(grammar);
                return Run(items, 0, items.Length);
            }

            /// <summary>
            /// The knots of a spline, each a value and its multiplicity, five to a line; the sum of the multiplicities.
            /// </summary>
            private bool Knots(long count, out long sum)
            {
                sum = 0;

                for (long i = 0; i < count; i++)
                {
                    if (!Take("d", out Token knot) || !Take("i", out Token multiplicity) || multiplicity.Whole < 0)
                    {
                        return false;
                    }

                    Plain(knot);
                    Plain(multiplicity);
                    sum += multiplicity.Whole;

                    if (i % 5 == 4 || i == count - 1)
                    {
                        _text.Append("\n ");
                    }
                }

                return true;
            }

            private bool Head(out bool rational)
            {
                rational = false;

                if (!Take("N", out Token kind))
                {
                    return false;
                }

                Emit(kind.Text);
                rational = kind.Text == "nurbs";
                return kind.Text == "nubs" || rational;
            }

            /// <summary>
            /// A spline curve of <paramref name="dimension"/> (3 in space, 2 on a surface): nullbs, or nubs or nurbs, its
            /// degree, closure and count of knots, then its knots, then its control points one to a line, a weight after
            /// each of a nurbs. A spline of n knots of multiplicities summing to m and of degree d has m - d + 1 points.
            /// </summary>
            private bool Spline(int dimension)
            {
                if (Next == 'N' && _tokens[_at].Text == "nullbs")
                {
                    Emit("nullbs");
                    _at++;
                    return true;
                }

                if (!Head(out bool rational) || !Take("i", out Token degree))
                {
                    return false;
                }

                Plain(degree);

                if (
                    !Worded("0=open,1=closed,2=periodic", "e")
                    || !Take("i", out Token count)
                    || count.Whole < 0
                    || count.Whole > _tokens.Count
                )
                {
                    return false;
                }

                Plain(count);
                _text.Append("\n ");
                return Knots(count.Whole, out long sum)
                    && Points(sum - degree.Whole + 1, dimension + (rational ? 1 : 0));
            }

            /// <summary>
            /// A spline surface: nullbs, or nubs or nurbs, its degrees in u and v, closures, singularities and counts of
            /// knots, then the knots in u and in v, then the control points one to a line.
            /// </summary>
            private bool SplineSurface()
            {
                if (Next == 'N' && _tokens[_at].Text == "nullbs")
                {
                    Emit("nullbs");
                    _at++;
                    return true;
                }

                if (!Head(out bool rational) || !Take("i", out Token u) || !Take("i", out Token v))
                {
                    return false;
                }

                Plain(u);
                Plain(v);

                // A rational surface may name the direction its weights are in (u, v or both) after the degrees.
                if (
                    rational
                    && Next == 'N'
                    && (_tokens[_at].Text == "u" || _tokens[_at].Text == "v" || _tokens[_at].Text == "both")
                )
                {
                    Plain(_tokens[_at++]);
                }

                if (
                    !Worded("0=open,1=closed,2=periodic", "e")
                    || !Worded("0=open,1=closed,2=periodic", "e")
                    || !Worded("0=none,1=low,2=high,3=both", "e")
                    || !Worded("0=none,1=low,2=high,3=both", "e")
                    || !Take("i", out Token us)
                    || !Take("i", out Token vs)
                    || us.Whole < 0
                    || vs.Whole < 0
                    || us.Whole + vs.Whole > _tokens.Count
                )
                {
                    return false;
                }

                Plain(us);
                Plain(vs);
                _text.Append("\n ");

                if (!Knots(us.Whole, out long uSum) || !Knots(vs.Whole, out long vSum))
                {
                    return false;
                }

                long uCount = uSum - u.Whole + 1;
                long vCount = vSum - v.Whole + 1;
                int size = 3 + (rational ? 1 : 0);

                if (uCount <= 0 || vCount <= 0 || uCount > (_tokens.Count - _at) / vCount)
                {
                    return false;
                }

                return Points(uCount * vCount, size);
            }

            private bool Points(long count, int size)
            {
                if (count < 0 || count > (_tokens.Count - _at) / size)
                {
                    return false;
                }

                for (long i = 0; i < count; i++)
                {
                    for (int j = 0; j < size; j++)
                    {
                        if (!Take("d", out Token real))
                        {
                            return false;
                        }

                        Plain(real);
                    }

                    _text.Append("\n ");
                }

                return true;
            }
        }
    }
}
