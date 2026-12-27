using System;
using System.Globalization;
using System.Text;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The text of a dimension's measurement, as AutoCAD writes it from the variables of its style: a length by DIMLFAC,
    /// DIMRND, DIMLUNIT, DIMDEC, DIMZIN, DIMDSEP, DIMFRAC and DIMPOST, with tolerances or limits by DIMTOL, DIMLIM, DIMTP,
    /// DIMTM, DIMTOLJ, DIMTDEC, DIMTZIN, DIMTFAC, DIMTXT and DIMSCALE, and its alternate units after it in brackets where
    /// DIMALT is on (with DIMALTTD and DIMALTTZ for alternate tolerances and limits); an angle by DIMAUNIT, DIMADEC,
    /// DIMAZIN, DIMDSEP and DIMPOST. A length under one is written in sub-units by DIMMZF and DIMMZS (DIMALTMZF and DIMALTMZS
    /// in alternate units), and DIMTALN lines tolerances up at their decimal separators.
    /// </summary>
    /// <remarks>
    /// A number is rounded as a .NET decimal of its 15 significant figures, half away from nought for decimal places (so that
    /// 2.675 to two places is 2.68 under .NET Framework and .NET alike) and half to even for DIMRND and DIMALTRND steps (so
    /// that 2.5 to a step of 5 is 0 and 7.5 is 10, as AutoCAD 2021 rounds them).
    /// </remarks>
    internal static class DxfDimFormat
    {
        private const string Degree = "\u00B0";

        /// <summary>
        /// Multiplies a length measurement by DIMLFAC as AutoCAD 2021 does: a negative factor applies its magnitude in paper
        /// space and acts as 1 in model space.
        /// </summary>
        internal static double ScaleLength(double measurement, double factor, bool paperSpace) =>
            measurement
            * (
                factor >= 0.0 ? factor
                : paperSpace ? -factor
                : 1.0
            );

        /// <summary>
        /// The text a dimension of the variables given writes for a measurement and a text of its own: the measurement for an
        /// empty or null text, none for a single space, else the text with its first <c>&lt;&gt;</c> made the measurement. An
        /// angle, in radians, is written by the angular variables; a length is multiplied by DIMLFAC (a negative one taken as its
        /// size in paper space and as 1 elsewhere, as AutoCAD takes it), rounded by DIMRND (half to even) and written in
        /// DIMLUNIT. Tolerances (DIMTOL) and limits (DIMLIM) use DIMTP, DIMTM, DIMTDEC, DIMTZIN, DIMTFAC (as absolute MTEXT
        /// height from the text style's fixed height when positive, else DIMTXT * DIMSCALE) and DIMTOLJ (prepending
        /// <c>\A1;</c> or <c>\A2;</c> only when tolerances or limits are on). Where DIMALT is on, alternate units follow after a
        /// space in brackets (scaled brackets when stacked and taller than the text), or replace the first <c>[]</c> when the
        /// text also holds <c>&lt;&gt;</c>; a <c>[]</c> without <c>&lt;&gt;</c> is left literal.
        /// </summary>
        /// <param name="dimensionText">The text of the dimension's own.</param>
        /// <param name="measurement">The measurement, finite.</param>
        /// <param name="angular">Whether it is an angle.</param>
        /// <param name="paperSpace">Whether the dimension is in a layout of paper space.</param>
        /// <param name="value">The value of a variable by its name as AutoCAD's .NET gives it, <c>Dimdec</c>.</param>
        internal static string Text(
            string dimensionText,
            double measurement,
            bool angular,
            bool paperSpace,
            Func<string, object> value
        ) => Text(dimensionText, measurement, angular, paperSpace, value, null);

        /// <summary>
        /// Formats a measurement as <see cref="Text(string, double, bool, bool, Func{string, object})"/> does, placing an
        /// optional dimension-kind prefix (<c>R</c>, <c>∅</c>) before the formatted measurement (after any leading <c>\A</c>
        /// alignment code) unless the post string contains its placeholder (<c>&lt;&gt;</c> / <c>[]</c>).
        /// </summary>
        internal static string Text(
            string dimensionText,
            double measurement,
            bool angular,
            bool paperSpace,
            Func<string, object> value,
            string prefix
        )
        {
            if (dimensionText == " ")
            {
                return string.Empty;
            }

            string post = (string)value("Dimpost");
            char separator = (char)value("Dimdsep");
            bool tol = (bool)value("Dimtol");
            bool lim = !tol && (bool)value("Dimlim");
            double tp = tol || lim ? (double)value("Dimtp") : 0.0;
            double tm = tol || lim ? (double)value("Dimtm") : 0.0;
            double tfac = (double)value("Dimtfac");
            double scale = tol || lim ? (double)value("Dimscale") : 1.0;
            double fixedHeight =
                (tol || lim) && value("Dimtxsty") is DxfTextStyleTableRecord textStyle && textStyle.TextSize > 0.0
                    ? textStyle.TextSize
                    : 0.0;
            double textHeight =
                !(tol || lim) ? 0.0
                : fixedHeight > 0.0 ? fixedHeight
                : (double)value("Dimtxt") * (scale > 0.0 ? scale : 1.0);
            double tolHeight = textHeight * tfac;
            bool symmetric = tol && Math.Abs(tp - tm) <= 1E-12;
            bool stacked = lim || (tol && !symmetric);
            // DIMTALN stacks tolerances at their decimal separators (\S+0.2~.-0.1;), where 0 or 2 stacks them at their signs.
            string sign = (tol || lim) && (int)value("Dimtaln") == 1 ? "~" + separator : "^";
            string primary;
            string alternate = null;

            if (angular)
            {
                int angUnits = (int)value("Dimaunit");
                int places = (int)value("Dimadec");
                places = places < 0 ? (int)value("Dimdec") : places;
                int azin = (int)value("Dimazin");
                double toRad =
                    angUnits == 2 ? Math.PI / 200.0
                    : angUnits == 3 ? 1.0
                    : Math.PI / 180.0;
                Func<double, string> formatAngle = v => Angle(v, angUnits, places, azin, separator);
                primary = FormatWithTolerance(
                    formatAngle,
                    formatAngle,
                    FuzzedAngle(measurement, places),
                    tp * toRad,
                    tm * toRad,
                    tol,
                    lim,
                    symmetric,
                    tfac,
                    tolHeight,
                    post,
                    "<>",
                    prefix,
                    sign
                );
            }
            else
            {
                double length = ScaleLength(measurement, (double)value("Dimlfac"), paperSpace);
                double rounded = Round(length, (double)value("Dimrnd"));
                int lunit = (int)value("Dimlunit");
                int dec = (int)value("Dimdec");
                int zin = (int)value("Dimzin");
                int fraction = (int)value("Dimfrac");
                int tdec = tol || lim ? (int)value("Dimtdec") : dec;
                int tzin = tol || lim ? (int)value("Dimtzin") : zin;
                string suffixed = post;
                string under = (string)value("Dimmzs");

                // Sub-units, as AutoCAD 2021 writes them: a decimal length under one, its leading zeros left out by DIMZIN, is
                // multiplied by DIMMZF before DIMRND rounds it, and DIMMZS takes the place of the suffix of DIMPOST. The
                // tolerances are not multiplied; limits are added to the length in sub-units.
                if (InSubUnits(under, lunit, zin, rounded, (double)value("Dimmzf")))
                {
                    rounded = RoundSubUnits(length * (double)value("Dimmzf"), (double)value("Dimrnd"));
                    suffixed = Suffixed(post, "<>", under);
                }

                // AutoCAD 2021 writes scientific and engineering units with a point, whatever DIMDSEP says.
                char own = lunit == 1 || lunit == 3 ? '.' : separator;
                // In a dimension of the Windows desktop's units (DIMLUNIT 6), AutoCAD 2021 groups the figures of every number of
                // the words, the alternate units' among them whatever they are, 1,524,067 3/8 and 127,005'-7 3/8"; in any other,
                // of none, the alternate desktop units' neither.
                bool grouped = lunit == 6;

                primary = FormatWithTolerance(
                    v => Length(v, lunit, dec, zin, own, fraction, tfac),
                    v => Length(v, lunit, tdec, tzin, own, 2, tfac),
                    Fuzzed(rounded),
                    tp,
                    tm,
                    tol,
                    lim,
                    symmetric,
                    tfac,
                    tolHeight,
                    suffixed,
                    "<>",
                    prefix,
                    sign
                );

                if ((bool)value("Dimalt"))
                {
                    // DIMALTU: 1 scientific, 2 decimal, 3 engineering, 4 architectural and 5 fractional stacked as DIMFRAC stacks
                    // them (across the line, as 1, where it stacks none), 6 and 7 the same not stacked, 8 the Windows desktop.
                    int alternateUnits = (int)value("Dimaltu");
                    int units =
                        alternateUnits == 6 ? 4
                        : alternateUnits == 7 ? 5
                        : alternateUnits == 8 ? 6
                        : alternateUnits;
                    int alternateFraction =
                        alternateUnits == 6 || alternateUnits == 7 ? 2
                        : fraction == 2 ? 1
                        : fraction;
                    double altFactor = (double)value("Dimaltf");
                    double size = Round(length * altFactor, (double)value("Dimaltrnd"));
                    int altd = (int)value("Dimaltd");
                    int altz = (int)value("Dimaltz");
                    int alttd = tol || lim ? (int)value("Dimalttd") : altd;
                    int alttz = tol || lim ? (int)value("Dimalttz") : altz;
                    string alternatePost = (string)value("Dimapost");
                    string alternateUnder = (string)value("Dimaltmzs");
                    double alternateFactor = (double)value("Dimaltmzf");

                    // AutoCAD 2021 multiplies an alternate length in sub-units by DIMALTMZF twice, before DIMALTRND rounds it
                    // and after: 0.508 with a factor of 7 is written 24.89.
                    if (InSubUnits(alternateUnder, units, altz, size, alternateFactor))
                    {
                        size =
                            Round(length * altFactor * alternateFactor, (double)value("Dimaltrnd")) * alternateFactor;
                        alternatePost = Suffixed(alternatePost, "[]", alternateUnder);
                    }

                    // AutoCAD 2021 gives the alternate units DIMDSEP where the dimension's own are decimal (DIMLUNIT 2), and
                    // only there (checked on every DIMLUNIT and DIMALTU with "." and ","): 70,4380 [1789,125], but
                    // 7.0438E+01 [1789.125] under DIMLUNIT 1. Beside the Windows desktop's units (6) they take Windows'.
                    char other =
                        lunit == 2 ? separator
                        : lunit == 6 ? CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator[0]
                        : '.';

                    // The Windows desktop's units take it too where they are the alternate ones.
                    Func<string, string> separated =
                        units == 6
                            ? text =>
                                text.Replace(
                                    CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator,
                                    other.ToString()
                                )
                            : (Func<string, string>)(text => text);
                    string Other(double v, int places, int zeros, int stacking)
                    {
                        string text = separated(
                            Length(v, units == 6 && !grouped ? 2 : units, places, zeros, other, stacking, tfac)
                        );
                        return grouped && units != 6 ? Grouped(text) : text;
                    }

                    // AutoCAD 2021 writes the tolerances and limits of the alternate units 7 (fractional, not stacked) and 8
                    // (the Windows desktop) as architectural ones, not stacked, whatever the dimension's own units: 1789 1/8
                    // with +1'-0 3/4" and -6 3/8".
                    string Tolerated(double v)
                    {
                        if (alternateUnits != 7 && alternateUnits != 8)
                        {
                            return Other(v, alttd, alttz, 2);
                        }

                        string text = Length(v, 4, alttd, alttz, other, 2, tfac);
                        return grouped ? Grouped(text) : text;
                    }

                    alternate = FormatWithTolerance(
                        v => Other(v, altd, altz, alternateFraction),
                        Tolerated,
                        Fuzzed(size),
                        tp * altFactor,
                        tm * altFactor,
                        tol,
                        lim,
                        symmetric,
                        tfac,
                        tolHeight,
                        alternatePost,
                        "[]",
                        prefix,
                        sign
                    );
                }
            }

            string alternateText = null;

            if (alternate != null)
            {
                double bracketHeight = 2.4 * tolHeight;

                if (stacked && bracketHeight > textHeight && Guard.IsFinite(bracketHeight))
                {
                    string tag = "{\\o\\l\\H" + HeightText(bracketHeight) + ";";
                    alternateText = " " + tag + "[}" + alternate + tag + "]}";
                }
                else
                {
                    alternateText = " [" + alternate + "]";
                }
            }

            string result;

            if (string.IsNullOrEmpty(dimensionText))
            {
                result = alternateText == null ? primary : primary + alternateText;
            }
            else
            {
                int primaryAt = dimensionText.IndexOf("<>", StringComparison.Ordinal);

                if (primaryAt < 0)
                {
                    result = dimensionText;
                }
                else
                {
                    int alternateAt =
                        alternateText == null ? -1 : dimensionText.IndexOf("[]", StringComparison.Ordinal);

                    if (alternateAt < 0)
                    {
                        string measured = alternateText == null ? primary : primary + alternateText;
                        result =
                            dimensionText.Substring(0, primaryAt) + measured + dimensionText.Substring(primaryAt + 2);
                    }
                    else if (alternateAt < primaryAt)
                    {
                        result =
                            dimensionText.Substring(0, alternateAt)
                            + alternateText
                            + dimensionText.Substring(alternateAt + 2, primaryAt - alternateAt - 2)
                            + primary
                            + dimensionText.Substring(primaryAt + 2);
                    }
                    else
                    {
                        result =
                            dimensionText.Substring(0, primaryAt)
                            + primary
                            + dimensionText.Substring(primaryAt + 2, alternateAt - primaryAt - 2)
                            + alternateText
                            + dimensionText.Substring(alternateAt + 2);
                    }
                }
            }

            if (tol || lim)
            {
                int just = (int)value("Dimtolj");

                if (just == 1)
                {
                    return "\\A1;" + result;
                }

                if (just == 2)
                {
                    return "\\A2;" + result;
                }
            }

            return result;
        }

        /// <summary>
        /// A measurement as AutoCAD 2021 rounds it in a dimension's words: 1E-10 further from nought, and by one part in 1E10
        /// under one, so that 4.4999999999, a length of two points 4.5 apart but for their arithmetic, is written 5 at no
        /// places, and 4.49999999985 is written 4. From 1E5 on it is moved further by one and a half units of its sixteenth
        /// figure: 100000.49999999975 is written 100001 and 1000000.499999999 1000001. The tolerances of DIMTOL take no such
        /// step; limits are added to it.
        /// </summary>
        private static double Fuzzed(double value)
        {
            double size = Math.Abs(value);
            double step = 1E-10 * Math.Min(1.0, size);

            if (size >= Large && Guard.IsFinite(size))
            {
                step += 1.5E-15 * Math.Pow(10.0, Math.Floor(Math.Log10(size)));
            }

            return value + Math.Sign(value) * step;
        }

        /// <summary>The size from which a number's fifteen figures are too few to round it as AutoCAD 2021 does.</summary>
        private const double Large = 1E5;

        /// <summary>
        /// An angle in radians as AutoCAD 2021 rounds it in a dimension's words: up to six places, 1E-10 radians further from
        /// nought, and by one part in 1E10 under one degree, whatever units it is written in; at seven places and more as it is,
        /// 45 degrees at eight places being 45.00000000.
        /// </summary>
        private static double FuzzedAngle(double radians, int places) =>
            places > 6 ? radians
            : Math.Abs(radians) < Math.PI / 180.0 ? radians * (1.0 + 1E-10)
            : radians + Math.Sign(radians) * 1E-10;

        /// <summary>
        /// Formats a measurement together with its tolerance or limits, optional kind prefix and prefix/suffix as AutoCAD 2021
        /// does: a post containing its placeholder wraps the whole result (replacing the kind prefix), while a pure suffix is
        /// appended to each number.
        /// </summary>
        private static string FormatWithTolerance(
            Func<double, string> formatMain,
            Func<double, string> formatTol,
            double baseValue,
            double tp,
            double tm,
            bool tol,
            bool lim,
            bool symmetric,
            double tfac,
            double tolHeight,
            string post,
            string mark,
            string prefix,
            string sign
        )
        {
            bool hasMark = !string.IsNullOrEmpty(post) && post.IndexOf(mark, StringComparison.Ordinal) >= 0;
            string suffix = !string.IsNullOrEmpty(post) && !hasMark ? post : string.Empty;
            string body;

            if (tol)
            {
                string main = formatMain(baseValue) + suffix;

                if (symmetric)
                {
                    body = main + Scaled("\u00B1" + formatTol(Math.Abs(tp)) + suffix, tfac, tolHeight);
                }
                else
                {
                    string upper = (tp < 0.0 ? "-" : "+") + formatTol(Math.Abs(tp)) + suffix;
                    string lower = (tm < 0.0 ? "+" : "-") + formatTol(Math.Abs(tm)) + suffix;
                    body = main + Scaled("\\S" + EscapeStack(upper) + sign + EscapeStack(lower) + ";", tfac, tolHeight);
                }
            }
            else if (lim)
            {
                // A limit below nought that stands on a half is rounded towards nought, as AutoCAD 2021 writes 100 less 100.375 as
                // -0.37, where a tolerance of -0.375 is written -0.38, its sign apart from its figures.
                string Limit(double limit) => formatTol(limit < 0.0 ? limit * (1.0 - 1E-11) : limit);
                string upper = Limit(baseValue + tp) + suffix;
                string lower = Limit(baseValue - tm) + suffix;
                body = Scaled("\\S" + EscapeStack(upper) + sign + EscapeStack(lower) + ";", tfac, tolHeight);
            }
            else
            {
                body = formatMain(baseValue) + suffix;
            }

            if (!hasMark && !string.IsNullOrEmpty(prefix))
            {
                body = prefix + body;
            }

            return hasMark ? Post(body, post, mark) : body;
        }

        /// <summary>
        /// Whether a length is written in sub-units: with a suffix for them and a factor other than nought, in decimal or
        /// desktop units, the leading zeros left out (4), and under one as rounded.
        /// </summary>
        private static bool InSubUnits(string suffix, int units, int zin, double rounded, double factor) =>
            !string.IsNullOrEmpty(suffix)
            && factor != 0.0
            && (units == 2 || units == 6)
            && (zin & 4) != 0
            && Math.Abs(rounded) < 1.0;

        /// <summary>A prefix and suffix with another suffix: what stands before the mark kept, the rest given up.</summary>
        private static string Suffixed(string post, string mark, string suffix)
        {
            int at = string.IsNullOrEmpty(post) ? -1 : post.IndexOf(mark, StringComparison.Ordinal);
            return at < 0 ? suffix : post.Substring(0, at + mark.Length) + suffix;
        }

        /// <summary>Wraps a tolerance or limits fragment in an MTEXT absolute-height override when DIMTFAC differs from 1.</summary>
        private static string Scaled(string text, double tfac, double tolHeight) =>
            Math.Abs(tfac - 1.0) > 1E-12 && tolHeight > 0.0 && Guard.IsFinite(tolHeight)
                ? "{\\H" + HeightText(tolHeight) + ";" + text + "}"
                : text;

        /// <summary>Formats an MTEXT height value as AutoCAD writes it (six significant digits, invariant culture).</summary>
        private static string HeightText(double height) => height.ToString("G6", CultureInfo.InvariantCulture);

        /// <summary>Escapes literal fraction slashes inside an MTEXT <c>\S...^...;</c> stack.</summary>
        private static string EscapeStack(string text) => text.Replace("/", "\\/");

        /// <summary>
        /// A length in units of DIMLUNIT: 1 scientific, 2 decimal, 3 engineering (feet and decimal inches), 4 architectural (feet
        /// and inches with a fraction), 5 fractional, 6 the Windows desktop's; any other as decimal. Places run from 0 to 8.
        /// </summary>
        internal static string Length(
            double value,
            int units,
            int places,
            int zin,
            char separator,
            int fraction,
            double stack
        )
        {
            places = Math.Max(0, Math.Min(8, places));
            double size = Math.Abs(value);
            string text;

            switch (units)
            {
                case 1:
                    text = Scientific(size, places, separator);
                    break;
                case 3:
                    text = Engineering(size, places, zin, separator);
                    break;
                case 4:
                    text = Architectural(size, places, zin, fraction, stack);
                    break;
                case 5:
                    text = Fractional(size, places, fraction, stack);
                    break;
                case 6:
                    text = Desktop(size, places, zin);
                    break;
                default:
                    text = Decimal(size, places, zin, separator);
                    break;
            }

            return value < 0.0 && HasValue(text) ? "-" + text : text;
        }

        /// <summary>
        /// An angle, in radians, in units of DIMAUNIT: 0 decimal degrees, 1 degrees, minutes and seconds, 2 grads, 3 radians;
        /// any other as decimal degrees. DIMAZIN leaves out leading (1) and trailing (2) zeros.
        /// </summary>
        internal static string Angle(double radians, int units, int places, int azin, char separator)
        {
            places = Math.Max(0, Math.Min(8, places));
            int zin = ((azin & 1) != 0 ? 4 : 0) | ((azin & 2) != 0 ? 8 : 0);
            double size = Math.Abs(radians);
            string text;

            switch (units)
            {
                case 1:
                    text = Sexagesimal(size * 180.0 / Math.PI, places, separator);
                    break;
                case 2:
                    text = Decimal(size * 200.0 / Math.PI, places, zin, separator) + "g";
                    break;
                case 3:
                    text = Decimal(size, places, zin, separator) + "r";
                    break;
                default:
                    text = Decimal(size * 180.0 / Math.PI, places, zin, separator) + Degree;
                    break;
            }

            return radians < 0.0 && HasValue(text) ? "-" + text : text;
        }

        /// <summary>
        /// A length in sub-units rounded by DIMRND as AutoCAD 2021 rounds it: to the nearest multiple, and one a negative
        /// DIMMZF makes to the multiple towards nought, -53 to -49 by 7.
        /// </summary>
        private static double RoundSubUnits(double value, double step)
        {
            double nearest = Round(value, step);
            return value < 0.0 && nearest < value - (Math.Abs(value) * 1E-12) ? nearest + step : nearest;
        }

        /// <summary>A value rounded to the nearest whole multiple of a step, half to even as AutoCAD rounds DIMRND and DIMALTRND; the value itself for a step of nought or less.</summary>
        internal static double Round(double value, double step)
        {
            if (!(step > 0.0) || !(Math.Abs(value / step) < 1E15) || !(Math.Abs(value) < 1E27) || !(step < 1E27))
            {
                return value;
            }

            decimal stepExact = Exact(step);

            if (stepExact == 0m)
            {
                return value;
            }

            // AutoCAD 2021 allows nothing here from 1E5 up to 1E7 (100001.4999999999 by 1 is 100001); beyond, about what the
            // fifteen figures of a decimal do.
            decimal exact = Math.Abs(value) < 1E7 ? Exact(value) : (decimal)value;
            decimal steps = Math.Round(exact / stepExact, 0, MidpointRounding.ToEven);
            return (double)(steps * stepExact);
        }

        /// <summary>The text of a prefix and suffix about a measurement: the mark replaced by it where the text holds one, else the text after it.</summary>
        private static string Post(string measurement, string post, string mark)
        {
            if (string.IsNullOrEmpty(post))
            {
                return measurement;
            }

            int at = post.IndexOf(mark, StringComparison.Ordinal);
            return at < 0 ? measurement + post : post.Substring(0, at) + measurement + post.Substring(at + mark.Length);
        }

        /// <summary>A decimal of a number of 0 to 8 places, DIMZIN's 4 leaving out the nought before the point and its 8 the noughts after the last figure.</summary>
        private static string Decimal(double size, int places, int zin, char separator) =>
            Zeros(Fixed(size, places), (zin & 4) != 0, (zin & 8) != 0).Replace('.', separator);

        /// <summary>
        /// A number as 1.5500E+01: one figure before the point, the places after it, the power of ten of two figures at least,
        /// 1.0E-20 and 1.0E+300 alike. Its noughts stay whatever DIMZIN says, as AutoCAD 2021 writes 1.20E+01 under DIMZIN 8.
        /// </summary>
        private static string Scientific(double size, int places, char separator)
        {
            decimal mantissa;
            int power = 0;

            if (size != 0.0 && !(size >= 1E-12 && size < 1E27))
            {
                // Past what a decimal holds to 15 significant figures: the power of ten of the double, its mantissa from 1 to 10.
                power = (int)Math.Floor(Math.Log10(size));
                double scaled = size / Math.Pow(10.0, power);
                mantissa = Exact(Guard.IsFinite(scaled) && scaled > 0.0 ? scaled : 1.0);
            }
            else
            {
                mantissa = Exact(size);
            }

            while (mantissa >= 10m)
            {
                mantissa /= 10m;
                power++;
            }

            while (mantissa != 0m && mantissa < 1m)
            {
                mantissa *= 10m;
                power--;
            }

            mantissa = Math.Round(mantissa, places, MidpointRounding.AwayFromZero);

            if (mantissa >= 10m)
            {
                mantissa /= 10m;
                power++;
            }

            string figures = mantissa
                .ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
                .Replace('.', separator);
            return figures
                + "E"
                + (power < 0 ? "-" : "+")
                + Math.Abs(power).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>Feet and decimal inches, 1'-3.50": the whole rounded to the places in inches first, so that 11.9999 inches to two places is 1'.</summary>
        private static string Engineering(double size, int places, int zin, char separator)
        {
            if (!(size < 1E27))
            {
                return Decimal(size, places, zin, separator) + "\"";
            }

            decimal inches = Math.Round(Exact(size), places, MidpointRounding.AwayFromZero);
            decimal feet = Math.Floor(inches / 12m);
            inches -= feet * 12m;
            string text = Zeros(
                    inches.ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture),
                    (zin & 4) != 0,
                    (zin & 8) != 0
                )
                .Replace('.', separator);
            return FeetAndInches(feet.ToString("0", CultureInfo.InvariantCulture), feet == 0m, inches == 0m, text, zin);
        }

        /// <summary>Feet and inches with a fraction of a 2 to the power of the places, 1'-3 1/2" not stacked: 1/256 at 8 places, whole inches at nought.</summary>
        private static string Architectural(double size, int places, int zin, int fraction, double stack)
        {
            long denominator = 1L << places;

            if (!(size * denominator < 9E15))
            {
                return Decimal(size, 0, 0, '.') + "\"";
            }

            long parts = (long)Math.Round(Exact(size) * denominator, 0, MidpointRounding.AwayFromZero);
            long foot = 12L * denominator;
            long feet = parts / foot;
            long rest = parts % foot;
            bool feetShown = feet != 0 || (zin & 3) == 1 || (zin & 3) == 2;
            string inches = Mixed(rest / denominator, rest % denominator, denominator, fraction, stack, feetShown);
            return FeetAndInches(feet.ToString(CultureInfo.InvariantCulture), feet == 0, rest == 0, inches, zin);
        }

        /// <summary>A whole number and a fraction of a 2 to the power of the places, 15 1/2 not stacked.</summary>
        private static string Fractional(double size, int places, int fraction, double stack)
        {
            long denominator = 1L << places;

            if (!(size * denominator < 9E15))
            {
                return Decimal(size, 0, 0, '.');
            }

            long parts = (long)Math.Round(Exact(size) * denominator, 0, MidpointRounding.AwayFromZero);
            return Mixed(parts / denominator, parts % denominator, denominator, fraction, stack, false);
        }

        /// <summary>
        /// A decimal as the Windows desktop writes one under the culture of the thread, its separator and groups of figures,
        /// 12 345,50 under one that writes them so; DIMZIN's 4 and 8 leave out the zeros as of a decimal.
        /// </summary>
        private static string Desktop(double size, int places, int zin)
        {
            string text = Zeros(Fixed(size, places), (zin & 4) != 0, (zin & 8) != 0);
            int point = text.IndexOf('.');
            return point < 0
                ? Grouped(text)
                : Grouped(text.Substring(0, point))
                    + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator
                    + text.Substring(point + 1);
        }

        /// <summary>
        /// A number's first figures, after its sign, grouped as the culture of the thread groups them: the feet of 127005'-7" and
        /// the whole of 1524067 3/8; a number that begins with no figure as it is.
        /// </summary>
        private static string Grouped(string number)
        {
            NumberFormatInfo format = CultureInfo.CurrentCulture.NumberFormat;
            int first = number.Length > 0 && number[0] == '-' ? 1 : 0;
            int end = first;

            while (end < number.Length && number[end] >= '0' && number[end] <= '9')
            {
                end++;
            }

            int[] sizes = format.NumberGroupSizes;
            var grouped = new StringBuilder();
            int index = 0;
            int last = end;

            while (end > first)
            {
                int group = sizes.Length == 0 ? 0 : sizes[Math.Min(index, sizes.Length - 1)];
                int start = group <= 0 ? first : Math.Max(first, end - group);
                grouped.Insert(0, number.Substring(start, end - start));

                if (start > first)
                {
                    grouped.Insert(0, format.NumberGroupSeparator);
                }

                end = start;
                index++;
            }

            return number.Substring(0, first) + grouped + number.Substring(last);
        }

        /// <summary>
        /// Degrees, minutes and seconds: whole degrees at nought places, minutes at one or two, seconds at three or four, and
        /// seconds of one to four places at five to eight, 45°30'15.5" at five; the whole rounded in the last unit shown first.
        /// The noughts of the seconds stay whatever DIMAZIN says, 14°0'0.0" at five.
        /// </summary>
        private static string Sexagesimal(double degrees, int places, char separator)
        {
            if (!(degrees < 1E20))
            {
                return Decimal(degrees, 0, 0, separator) + Degree;
            }

            decimal whole = Exact(degrees);

            if (places == 0)
            {
                return Math.Round(whole, 0, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)
                    + Degree;
            }

            if (places <= 2)
            {
                decimal minutes = Math.Round(whole * 60m, 0, MidpointRounding.AwayFromZero);
                decimal d = Math.Floor(minutes / 60m);
                return d.ToString("0", CultureInfo.InvariantCulture)
                    + Degree
                    + (minutes - d * 60m).ToString("0", CultureInfo.InvariantCulture)
                    + "'";
            }

            int decimals = Math.Max(0, places - 4);
            decimal seconds = Math.Round(whole * 3600m, decimals, MidpointRounding.AwayFromZero);
            decimal deg = Math.Floor(seconds / 3600m);
            decimal min = Math.Floor((seconds - deg * 3600m) / 60m);
            decimal sec = seconds - deg * 3600m - min * 60m;
            string secs = sec.ToString(
                "F" + decimals.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture
            );
            secs = secs.Replace('.', separator);
            return deg.ToString("0", CultureInfo.InvariantCulture)
                + Degree
                + min.ToString("0", CultureInfo.InvariantCulture)
                + "'"
                + secs
                + "\"";
        }

        /// <summary>
        /// Feet and inches as DIMZIN's two low bits keep them: 0 leaves out nought feet and nought inches, 1 shows both, 2 shows
        /// nought feet and leaves out nought inches, 3 shows nought inches and leaves out nought feet. Where both would be left
        /// out, the inches are shown.
        /// </summary>
        private static string FeetAndInches(string feet, bool noFeet, bool noInches, string inches, int zin)
        {
            int mode = zin & 3;
            bool feetShown = !noFeet || mode == 1 || mode == 2;
            bool inchesShown = !noInches || mode == 1 || mode == 3 || !feetShown;

            if (feetShown && inchesShown)
            {
                return feet + "'-" + inches + "\"";
            }

            return feetShown ? feet + "'" : inches + "\"";
        }

        /// <summary>
        /// A whole number and a fraction, reduced, as DIMFRAC writes the fraction: 0 stacked across and 1 stacked aslant in
        /// AutoCAD's codes of an MTEXT (<c>{\H0.7x;\S1/2;}</c>, <c>{\H0.7x;\S1#2;}</c>), its height DIMTFAC times the text's; 2
        /// not stacked, after a space. The whole is left out where it is nought, unless it is to be written.
        /// </summary>
        private static string Mixed(
            long whole,
            long numerator,
            long denominator,
            int fraction,
            double stack,
            bool wholeShown
        )
        {
            if (numerator == 0)
            {
                return whole.ToString(CultureInfo.InvariantCulture);
            }

            long divisor = Divisor(numerator, denominator);
            string top = (numerator / divisor).ToString(CultureInfo.InvariantCulture);
            string bottom = (denominator / divisor).ToString(CultureInfo.InvariantCulture);
            string part =
                fraction == 2
                    ? top + "/" + bottom
                    : "{\\H" + Numbers.Exact(stack) + "x;\\S" + top + (fraction == 1 ? "#" : "/") + bottom + ";}";

            if (whole == 0 && !wholeShown)
            {
                return part;
            }

            return whole.ToString(CultureInfo.InvariantCulture) + (fraction == 2 ? " " : string.Empty) + part;
        }

        private static long Divisor(long a, long b)
        {
            while (b != 0)
            {
                long t = a % b;
                a = b;
                b = t;
            }

            return a;
        }

        /// <summary>A number of nought or more to the places, rounded half away from nought, with a point; as .NET writes it past what a decimal holds.</summary>
        private static string Fixed(double size, int places)
        {
            string format = "F" + places.ToString(CultureInfo.InvariantCulture);

            if (!(size < 7.9E27))
            {
                return size.ToString(format, CultureInfo.InvariantCulture);
            }

            return Math.Round(Exact(size), places, MidpointRounding.AwayFromZero)
                .ToString(format, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The .NET decimal of a double: its 15 significant figures, and from 1E5 on those of its whole part and of what is left
        /// apart, so that 100000.49999999975 is not made 100000.5.
        /// </summary>
        private static decimal Exact(double value)
        {
            double size = Math.Abs(value);

            if (!(size >= Large && size < 1E15))
            {
                return (decimal)value;
            }

            double whole = Math.Truncate(value);
            return (decimal)whole + (decimal)(value - whole);
        }

        /// <summary>
        /// The noughts left out of a decimal written with a point, as AutoCAD 2021 leaves them out: leading suppression alone on
        /// a zero value with decimals leaves the decimal part (<c>0.0000</c> is <c>.0000</c>), while trailing suppression or no
        /// decimal point leaves <c>0</c>; non-zero leading zeros are dropped (<c>0.50</c> is <c>.50</c>) and trailing zeros with
        /// their point are dropped (<c>12.50</c> is <c>12.5</c>).
        /// </summary>
        private static string Zeros(string text, bool leading, bool trailing)
        {
            if (!leading && !trailing)
            {
                return text;
            }

            if (!HasValue(text))
            {
                return !trailing && text.IndexOf('.') >= 0 ? text.TrimStart('0') : "0";
            }

            if (leading)
            {
                text = text.TrimStart('0');
            }

            if (trailing && text.IndexOf('.') >= 0)
            {
                text = text.TrimEnd('0');
            }

            return text.EndsWith(".", StringComparison.Ordinal) ? text.Substring(0, text.Length - 1) : text;
        }

        /// <summary>Whether a text of a number has a figure other than nought.</summary>
        private static bool HasValue(string text)
        {
            foreach (char c in text)
            {
                if (c >= '1' && c <= '9')
                {
                    return true;
                }
            }

            return false;
        }
    }
}
