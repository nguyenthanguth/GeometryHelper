using System;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A line of words measured in an SHX or TrueType font, along its own x from the start of its baseline, in the drawing's
    /// units and upright: the pen's last place and the box of the ink, each letter's points placed as AutoCAD 2021 places them
    /// (checks F1a and F2), x the pen plus the width factor times the scale times the point's x, y the scale times its y, the
    /// scale the height over the font's height above its baseline. txt "ABC" 4 high is inked from 0 to 10.667 and moves the
    /// pen 12.
    /// </summary>
    internal sealed class DxfTextLine
    {
        private readonly DxfFont _font;
        private readonly bool _vertical;
        private readonly double _slant;

        // The ink up to the last letter that is no space, for the width of an MTEXT, which leaves the spaces after it out.
        private bool _wordsInked;
        private double _wordsLeft;
        private double _wordsRight;

        // How far the halves of the stacks of ~ before the pen moved it past their widths, which the width of the line leaves out,
        // where it is held and where it wraps alike.
        private double _overhang;

        // The ink from the first letter that is no space to the last, the spaces between them counted, for the height of an
        // MTEXT of a TrueType font, which leaves the spaces before and after them out; and that of the spaces since the last.
        private bool _wordsHigh;
        private double _wordsBottom;
        private double _wordsTop;
        private bool _gapInked;
        private double _gapBottom;
        private double _gapTop;

        // The least x of the first letter's ink and the greatest of the last one's, which box a TEXT of a TrueType font and give
        // the width of its words; not a number where the line begins with a stack or a tab.
        private double _firstLeft = double.NaN;
        private double _lastRight;

        // The greatest x of the first letter's ink, and whether tracking moved a letter of a TrueType font, which can put the
        // right of the words left of their left.
        private double _firstRight = double.NaN;
        private bool _tracked;

        // Whether no letter but spaces has come since a run of another look began, or the line did.
        private bool _runBegins = true;

        /// <summary>
        /// Where the pen stands for a run of another look that follows the letters so far: of a TrueType line, where the last
        /// letter is inked to where that is past the pen, as AutoCAD 2021 places it (Arial's A is inked to 1370 units of the
        /// font and moves the pen 1366; its italic f overhangs far more).
        /// </summary>
        internal double RunEnd => PastPen ? _lastRight : Advance;

        /// <summary>Whether the last letter of a TrueType line is inked past the pen.</summary>
        internal bool PastPen => _lastRight > Advance && _font is DxfTrueTypeFont;

        /// <summary>Begins a run of another look: the pen goes to <see cref="RunEnd"/>.</summary>
        internal void NewRun()
        {
            Advance = RunEnd;
            _runBegins = true;
        }

        // Where the pen stood at the start of the last word, and the ink of its letters, for where an MTEXT wraps; the last letter.
        private double _fitPen;
        private bool _fitInked;
        private double _fitLeft;
        private double _fitRight;
        private int _previous = ' ';

        // How far below and above the baseline the lines drawn under and over letters of an MTEXT reach, where any is.
        private bool _marked;
        private double _markLow;
        private double _markHigh;

        // Whether the line was drawn beside a big font, and how far the pen stood below and above the baseline in its letters.
        private bool _besideBig;

        // Whether the line holds a stack, whose line is as wide as the ink counted from where it begins even left of the start.
        private bool _stacked;
        private double _penLow;
        private double _penHigh;

        internal DxfTextLine(DxfFont font, bool vertical = false, double slant = 0.0)
        {
            _font = font;
            _vertical = vertical;
            _slant = vertical ? slant : 0.0;
        }

        /// <summary>Whether the line's font is a TrueType font.</summary>
        internal bool IsTrueType => _font is DxfTrueTypeFont;

        // Whether the first and the last letter that is no space or tab are of Hebrew or Arabic, whether any such letter has
        // come; and, where the last is, the pen after it and after the spaces and tabs of its look that follow.
        private bool _hasWord;
        private bool _startsRightToLeft;
        private bool _endsRightToLeft;
        private bool _runOpen;
        private double _runPen;
        private double _letterPen;

        /// <summary>The pen's place along x after the last letter.</summary>
        internal double Advance { get; private set; }

        /// <summary>The pen's place along y after the last letter when laid out vertically (nought for horizontal).</summary>
        internal double AdvanceY { get; private set; }

        /// <summary>Whether any letter leaves ink.</summary>
        internal bool HasInk { get; private set; }

        /// <summary>The least x of the ink.</summary>
        internal double InkLeft { get; private set; }

        /// <summary>The greatest x of the ink.</summary>
        internal double InkRight { get; private set; }

        /// <summary>The least y of the ink.</summary>
        internal double InkBottom { get; private set; }

        /// <summary>The greatest y of the ink.</summary>
        internal double InkTop { get; private set; }

        /// <summary>The greatest height of the letters, that of the line where no code changes it.</summary>
        internal double Height { get; private set; }

        /// <summary>How many letters the line holds.</summary>
        internal int Count { get; private set; }

        /// <summary>Whether the first letter is a space (U+0020).</summary>
        internal bool StartsWithSpace { get; private set; }

        /// <summary>Whether the last letter is a space (U+0020).</summary>
        internal bool EndsWithSpace { get; private set; }

        /// <summary>Whether every letter is a space (U+0020).</summary>
        internal bool AllSpaces { get; private set; } = true;

        /// <summary>
        /// Adds a letter of a number at a width factor and a height, the font's question mark where it has no letter of it, as
        /// a TEXT draws one; strict, false where it has none instead, for a letter another font would draw: a big font beside
        /// it, or the font an MTEXT draws such a letter from. False too for a letter a TrueType font has not, which Windows may
        /// draw from another font (check F2): Arial "中" 4 high is 5.514 wide in a TEXT of AutoCAD 2021, not the 4.191 of
        /// Arial's own stand-in. A letter of an MTEXT is given too the factor its pen's move is spread by and the lines drawn
        /// with it, as <see cref="DxfFonts.Letter"/> holds them, and the tangent of the angle it is slanted by.
        /// </summary>
        internal bool Add(
            int number,
            double widthFactor,
            double height,
            bool strict,
            double track = 1.0,
            int marks = 0,
            double slant = 0.0
        )
        {
            // A TEXT's letter the font has not may be one of a font Windows links to it.
            DxfFont.Glyph glyph =
                number == DxfFonts.Diameter ? (_font as DxfTrueTypeFont)?.OwnDiameter()
                : !strict && _font is DxfTrueTypeFont face ? face.TextGlyphOf(number)
                : _font.GlyphOf(number, _vertical);

            if (glyph == null)
            {
                if (strict || _font is DxfTrueTypeFont)
                {
                    return false;
                }

                glyph = _font.GlyphOf('?', _vertical);
            }

            Add(_font, glyph, number, widthFactor, height, track, marks, slant);
            return true;
        }

        /// <summary>
        /// Adds a letter of a number drawn from a font, the line's or the big font beside it, at a width factor and a height,
        /// scaled by the height over that font's height above its baseline: gbcbig.shx's 中 4 high by 4 over 8; a letter of no
        /// glyph taken in with no ink and no width. A letter of an MTEXT spreads the pen's move after it by a factor
        /// (<c>\T</c>), and is lined under, over or through (<c>\L</c>, <c>\O</c>, <c>\K</c>, marks 1, 2 and 4): the line under it a fifth of its
        /// height below the baseline, the line over it a fifth above its height, as AutoCAD 2021 measures an MTEXT (check F4).
        /// </summary>
        internal void Add(
            DxfFont font,
            DxfFont.Glyph glyph,
            int number,
            double widthFactor,
            double height,
            double track = 1.0,
            int marks = 0,
            double slant = 0.0
        )
        {
            double scale = height / font.Above;
            double across = scale * widthFactor;

            if ((marks & 3) != 0)
            {
                _markLow = (marks & 1) != 0 ? Math.Min(_markLow, -height / 5.0) : _markLow;
                _markHigh = (marks & 2) != 0 ? Math.Max(_markHigh, height * 6.0 / 5.0) : _markHigh;
                _marked = true;
            }

            Height = Count == 0 ? height : Math.Max(Height, height);
            StartsWithSpace = Count == 0 ? number == ' ' : StartsWithSpace;
            EndsWithSpace = number == ' ';
            AllSpaces &= EndsWithSpace;
            Count++;

            // A word begins where a line of an MTEXT may break: after a space, and at most letters of Chinese, Japanese or Korean.
            if (!EndsWithSpace && (Count == 1 || DxfMTextLayout.Breaks(_previous, number)))
            {
                _fitPen = Advance;
                _fitInked = false;
            }

            _previous = number;

            if (glyph == null)
            {
                return;
            }

            // A slanted letter of TrueType, whose ink is two corners of its box, slants all four of them.
            int corners = slant != 0.0 && font is DxfTrueTypeFont ? 2 : 1;

            double left = double.PositiveInfinity;
            double right = double.NegativeInfinity;

            // Tracking (\T) moves a TrueType letter's ink and its pen on by a share of the font's average width, as AutoCAD
            // 2021 spreads it, in whole units of the font (\\T0.8 of Arial's 904 is 180, of Tahoma's 920 is 184: a share a
            // hair off a whole one in binary is the whole one), not by a share of the letter's own advance as an SHX letter's.
            double spread = 0.0;

            if (track != 1.0 && font is DxfTrueTypeFont tracked)
            {
                // The diameter sign AutoCAD draws itself is spread by its own width, in units of its own.
                double average = tracked.AverageWidth;
                double unit = 1.0;

                if (number == DxfFonts.Diameter)
                {
                    tracked.OwnDiameterSpread(out average, out unit);
                }

                double units = (track - 1.0) * average;
                double whole = Math.Round(units);
                spread = (Math.Abs(units - whole) < 1E-6 ? whole : Math.Truncate(units)) * unit * across;
                _tracked = true;
            }

            for (int k = 0; k < glyph.Xs.Length * corners; k++)
            {
                int at = k / corners;
                int up = corners == 1 ? at : k % corners;
                double x = Advance + (across * glyph.Xs[at]);
                double y = _vertical ? AdvanceY + (scale * glyph.Ys[up]) : scale * glyph.Ys[up];
                x += slant * scale * glyph.Ys[up];

                // The right of the ink alone is moved by the spread, and can end up left of the left.
                bool ofRight = spread != 0.0 && at == glyph.Xs.Length - 1;
                x += ofRight ? spread : 0.0;
                Dot(x, y);
                left = spread == 0.0 || !ofRight ? Math.Min(left, x) : left;
                right = spread == 0.0 || ofRight ? Math.Max(right, x) : right;

                if (!EndsWithSpace)
                {
                    _fitLeft = _fitInked ? Math.Min(_fitLeft, x) : x;
                    _fitRight = _fitInked ? Math.Max(_fitRight, x - _overhang) : x - _overhang;
                    _fitInked = true;
                }
            }

            // The first and last letters of TrueType bound the words by their own ink, in a line of any font.
            if (Count == 1 && font is DxfTrueTypeFont)
            {
                _firstLeft = glyph.HasInk ? left : Advance;
                _firstRight = glyph.HasInk ? right : Advance;
            }

            _lastRight = glyph.HasInk ? right : Advance;

            // The letter that begins a run is measured by both its sides, which tracking can put the wrong way about.
            double reach = _runBegins && font is DxfTrueTypeFont ? Math.Max(_lastRight, left) : _lastRight;
            _runBegins &= EndsWithSpace || !glyph.HasInk;

            if (font is DxfShxFont shx && shx.IsBig)
            {
                _penLow = Math.Min(_penLow, _vertical ? AdvanceY + (scale * glyph.PenBottom) : scale * glyph.PenBottom);
                _penHigh = Math.Max(_penHigh, _vertical ? AdvanceY + (scale * glyph.PenTop) : scale * glyph.PenTop);
            }

            if (!EndsWithSpace && HasInk)
            {
                _wordsInked = true;
                _wordsLeft = double.IsNaN(_firstLeft) ? InkLeft : _firstLeft;
                _wordsRight = (font is DxfTrueTypeFont ? reach : InkRight) - _overhang;
            }

            if (_font is DxfTrueTypeFont && font is DxfTrueTypeFont && glyph.HasInk)
            {
                Words(scale * glyph.Ys[0], scale * glyph.Ys[1]);
            }

            Advance +=
                track == 1.0 ? glyph.Advance * across
                : font is DxfTrueTypeFont ? (glyph.Advance * across) + spread
                : glyph.Advance * across * track;

            if (_vertical)
            {
                AdvanceY += track == 1.0 ? glyph.AdvanceY * scale : glyph.AdvanceY * scale * track;
            }

            if (!EndsWithSpace && number != '\t')
            {
                _endsRightToLeft = _runOpen = IsRightToLeft(number);
                _startsRightToLeft = _hasWord ? _startsRightToLeft : _endsRightToLeft;
                _hasWord = true;
                _letterPen = Advance;
            }

            _runPen = _runOpen ? Advance : _runPen;
        }

        /// <summary>
        /// Ends the run of the letters so far: a space of another look does not go with the Hebrew or Arabic letters before it,
        /// and is not counted in the width of their line.
        /// </summary>
        internal void EndRun() => _runOpen = false;

        /// <summary>
        /// Whether a letter is one of Hebrew or Arabic, the digits and marks of their blocks and the Arabic presentation forms
        /// B among them, or the right-to-left mark. Not the Hebrew presentation forms and the Arabic forms A, which AutoCAD 2021
        /// measures by their ink: U+FB1D alone in Arial 100 high 13.302 wide, U+FDF2 103.479.
        /// </summary>
        internal static bool IsRightToLeft(int number) =>
            (number >= 0x0590 && number <= 0x08FF) || number == 0x200F || (number >= 0xFE70 && number <= 0xFEFF);

        // An end of a TrueType line that is of Hebrew or Arabic letters AutoCAD 2021 takes by the pen, not by the ink of the
        // letter there: it measures their run as one.
        private bool ByPenAtStart => _startsRightToLeft && !_stacked && _font is DxfTrueTypeFont;

        private bool ByPenAtEnd => _endsRightToLeft && !_stacked && _font is DxfTrueTypeFont;

        /// <summary>How high the tallest stack of the line reaches above its baseline; nought where the line holds none.</summary>
        internal double StackReach { get; private set; }

        /// <summary>
        /// Adds a stack (<c>\S1/2;</c>) as <see cref="DxfStackShape"/> lays it out: its ink the box from the pen to the
        /// width of its ink and from the baseline to <see cref="DxfStackShape.Top"/>, the pen moved by its width and a third
        /// of its height. False where a letter of its halves is not measured.
        /// </summary>
        internal bool AddStack(DxfFonts.Letter letter, DxfFonts.Big big = null)
        {
            DxfStackShape shape = DxfStackShape.Of(_font, letter, big);

            if (shape == null)
            {
                return false;
            }

            _stacked = true;
            Height = Count == 0 ? letter.Height : Math.Max(Height, letter.Height);
            StartsWithSpace = Count != 0 && StartsWithSpace;
            EndsWithSpace = false;
            AllSpaces = false;
            Count++;

            if (Count == 1 || DxfMTextLayout.Breaks(_previous, DxfFonts.Stacked))
            {
                _fitPen = Advance;
                _fitInked = false;
            }

            _previous = DxfFonts.Stacked;
            Dot(Advance, 0.0);
            Dot(Advance + shape.Ink, shape.Top);
            _fitLeft = _fitInked ? Math.Min(_fitLeft, Advance) : Advance;
            double reach = Advance + shape.Ink - _overhang;
            _fitRight = _fitInked ? Math.Max(_fitRight, reach) : reach;
            _fitInked = true;
            _wordsInked = true;
            _wordsLeft = double.IsNaN(_firstLeft) ? InkLeft : _firstLeft;
            _wordsRight = InkRight - _overhang;
            _overhang += shape.Overhang;

            // A TrueType line is as high as the ink of its words: the stack's reaches as high as the stack does.
            if (_font is DxfTrueTypeFont)
            {
                Words(0.0, shape.Top);
            }

            StackReach = Math.Max(StackReach, shape.Top);
            Advance += shape.Advance;
            return true;
        }

        /// <summary>
        /// Moves the pen on to the next tab stop past it, as AutoCAD 2021 sets the stops of an MTEXT: every four times its text
        /// height. A tab counts as a letter that leaves no ink, and the word after it is measured from the stop.
        /// </summary>
        internal void Tab(double stop, double height)
        {
            Height = Count == 0 ? height : Math.Max(Height, height);
            EndsWithSpace = false;
            StartsWithSpace = Count != 0 && StartsWithSpace;
            AllSpaces = false;
            Count++;
            _previous = DxfFonts.CellTab;
            Advance = (Math.Floor((Advance + (Tolerance.Default.EqualPoint / 1000.0)) / stop) + 1.0) * stop;
            _fitPen = Advance;
            _fitInked = false;
        }

        /// <summary>Marks the line drawn beside a big font, which <see cref="AlignmentBox"/> boxes as AutoCAD 2021 boxes one (check F3).</summary>
        internal void BesideBig() => _besideBig = true;

        /// <summary>Takes a point, in the drawing's units along the line, into the box of the ink (slanting by <see cref="_slant"/> for vertical text).</summary>
        internal void Dot(double x, double y)
        {
            if (_vertical && _slant != 0.0)
            {
                x += y * _slant;
            }

            if (!HasInk)
            {
                InkLeft = InkRight = x;
                InkBottom = InkTop = y;
                HasInk = true;
            }
            else
            {
                InkLeft = Math.Min(InkLeft, x);
                InkRight = Math.Max(InkRight, x);
                InkBottom = Math.Min(InkBottom, y);
                InkTop = Math.Max(InkTop, y);
            }
        }

        /// <summary>Takes a letter's ink, from its bottom to its top, into the ink of the words: a space's into that of the spaces since the last letter, which the next letter that is no space takes in.</summary>
        private void Words(double bottom, double top)
        {
            if (EndsWithSpace)
            {
                if (_wordsHigh)
                {
                    _gapBottom = _gapInked ? Math.Min(_gapBottom, bottom) : bottom;
                    _gapTop = _gapInked ? Math.Max(_gapTop, top) : top;
                    _gapInked = true;
                }

                return;
            }

            if (!_wordsHigh)
            {
                _wordsBottom = bottom;
                _wordsTop = top;
                _wordsHigh = true;
                return;
            }

            if (_gapInked)
            {
                bottom = Math.Min(bottom, _gapBottom);
                top = Math.Max(top, _gapTop);
                _gapInked = false;
            }

            _wordsBottom = Math.Min(_wordsBottom, bottom);
            _wordsTop = Math.Max(_wordsTop, top);
        }

        /// <summary>
        /// The box a TEXT is justified by, as AutoCAD 2021's <c>AdjustAlignment</c> takes it: the ink's, but for a line whose last
        /// letter is a space, whose box reaches from the start of its baseline to its last pen and takes in the baseline, so that
        /// romans "A " is centred on 0 to 7.429 and not 0.190 to 7.429; false for a line of no ink that ends in no space. A line
        /// of a TrueType font is boxed by <see cref="Box"/>, its ink from the start of its baseline to its last pen. A line drawn
        /// beside a big font takes in too, where it ends in a space, where the pen stood in its letters of the big font, so that
        /// gbcbig.shx's "中 " 4 high reaches 0.221 below the baseline, not its ink's 0.176; and where it has no ink and ends in no
        /// space it is boxed at the start of its baseline, as AutoCAD 2021 boxes a lone ideographic space (check F3).
        /// </summary>
        internal bool AlignmentBox(out double left, out double right, out double bottom, out double top)
        {
            if (_font is DxfTrueTypeFont)
            {
                return Box(out left, out right, out bottom, out top);
            }

            left = InkLeft;
            right = InkRight;
            bottom = InkBottom;
            top = InkTop;

            if (Count > 0 && EndsWithSpace)
            {
                if (_vertical)
                {
                    left = HasInk ? Math.Min(0.0, Math.Min(Advance, InkLeft)) : Math.Min(0.0, Advance);
                    right = HasInk ? Math.Max(0.0, Math.Max(Advance, InkRight)) : Math.Max(0.0, Advance);
                    bottom = HasInk ? Math.Min(0.0, Math.Min(AdvanceY, InkBottom)) : Math.Min(0.0, AdvanceY);
                    top = HasInk ? Math.Max(0.0, Math.Max(AdvanceY, InkTop)) : Math.Max(0.0, AdvanceY);
                }
                else
                {
                    left = HasInk ? Math.Min(0.0, InkLeft) : 0.0;
                    right = HasInk ? Math.Max(Advance, InkRight) : Advance;
                    bottom = HasInk ? Math.Min(0.0, InkBottom) : 0.0;
                    top = HasInk ? Math.Max(0.0, InkTop) : 0.0;
                }

                if (_besideBig)
                {
                    bottom = Math.Min(bottom, _penLow);
                    top = Math.Max(top, _penHigh);
                }

                return true;
            }

            if (!HasInk && _besideBig && Count > 0)
            {
                left = right = bottom = top = 0.0;
                return true;
            }

            return HasInk;
        }

        /// <summary>
        /// The box of a TEXT's words, as AutoCAD 2021's <c>GeometricExtents</c> takes it, upright: the ink's for an SHX font; for
        /// a TrueType font the ink's up and down, and across from the start of the baseline, or the first letter's ink left of it,
        /// to the last pen, or the last letter's ink past it (check F2), Arial "H" 4 high from 0 to 4.035, its advance, though
        /// inked from 0.447 to 3.585. The letters between are not asked: Times New Roman's "f" before a combining hook (U+0309)
        /// reaches past the pen's last place and is not counted. False for a line of no ink.
        /// </summary>
        internal bool Box(out double left, out double right, out double bottom, out double top)
        {
            bool trueType = _font is DxfTrueTypeFont;
            left = trueType ? Math.Min(0.0, double.IsNaN(_firstLeft) ? InkLeft : _firstLeft) : InkLeft;
            right = trueType ? Math.Max(Advance, _lastRight) : InkRight;
            bottom = InkBottom;
            top = InkTop;
            return HasInk;
        }

        /// <summary>
        /// How far the ink of the words reaches below the baseline, as <see cref="ActualHeight"/> counts it, a line under them
        /// taken in; nought where it does not.
        /// </summary>
        internal double Depth => _marked ? Math.Max(InkDepth, -_markLow) : InkDepth;

        private double InkDepth =>
            _font is DxfTrueTypeFont
                ? (_wordsHigh && _wordsBottom < 0.0 ? -_wordsBottom : 0.0)
                : (HasInk && InkBottom < 0.0 ? -InkBottom : 0.0);

        /// <summary>
        /// The width of an MTEXT of this one line, as AutoCAD 2021's <c>ActualWidth</c>: from the first ink, or the start of the
        /// line where it starts with a space, to the ink of its last letter that is no space, its spaces after it left out; a
        /// line of spaces alone as wide as they move the pen. romans "A" is 3.048 wide at 4 high, not its advance of 3.238, and
        /// txt "   ABC" 22.667. Of a TrueType font, ink left of the start of the line is not counted (check F1a): Arial "A" 4
        /// high is 3.735 wide, from 0 to its ink's right; nor of a line drawn beside a big font (check F3): whgdtxt.shx's
        /// "한국어" 4 high 14.083 wide, though inked from -0.208. Of a TrueType font the ink is the first letter's on the left and
        /// the last letter's on the right, as <see cref="Box"/> takes them: the letters between are not asked. An end of a
        /// TrueType line that is of Hebrew or Arabic letters is taken by the pen instead: three letters of Hebrew in Arial 100
        /// high are 210.095 wide, though inked from 7.162 to 205.116, "abc " before them makes 469.1, and a space after them,
        /// of their look, is counted, 248.909; a mark inked past the pen there is counted to its ink.
        /// </summary>
        internal double ActualWidth
        {
            get
            {
                if (AllSpaces)
                {
                    return Advance;
                }

                if (!_wordsInked)
                {
                    return 0.0;
                }

                // A mark inked past the pen is counted to its ink where no space of its run follows it.
                double right =
                    !ByPenAtEnd ? _wordsRight
                    : _runPen > _letterPen ? _runPen
                    : Math.Max(_runPen, _wordsRight);
                double left =
                    StartsWithSpace || ByPenAtStart ? 0.0
                    : ((_font is DxfTrueTypeFont || !double.IsNaN(_firstLeft)) && !_stacked) || _besideBig
                        ? Math.Max(0.0, _wordsLeft)
                    : _wordsLeft;

                // Letters tracked close together can put their right left of their left: AutoCAD 2021 takes the box of the two,
                // Arial "\T0.75;I" 100 high 2.18 wide.
                return _tracked && !double.IsNaN(_firstRight)
                    ? Math.Max(right, left) - Math.Min(StartsWithSpace ? right : Math.Min(right, _firstRight), left)
                    : right - left;
            }
        }

        /// <summary>
        /// The height of an MTEXT of this one line, as AutoCAD 2021's <c>ActualHeight</c>: from the lower of the baseline and the
        /// ink's bottom up to the higher of the letters' height and the ink's top; of a TrueType font, the ink of the letters from
        /// the first that is no space to the last (check F2), Arial "A B" 4 high 4.003 high, its space boxed a unit below the
        /// baseline, and "A " 4. A line drawn under or over letters is taken in: txt "\LABC" 4 high is 4.8 high.
        /// </summary>
        internal double ActualHeight =>
            _marked ? Top + Depth
            : _font is DxfTrueTypeFont
                ? Math.Max(Height, _wordsHigh ? _wordsTop : 0.0) - Math.Min(0.0, _wordsHigh ? _wordsBottom : 0.0)
            : Math.Max(Height, HasInk ? InkTop : 0.0) - Math.Min(0.0, HasInk ? InkBottom : 0.0);

        /// <summary>
        /// How high the line of an MTEXT reaches above its baseline, as <see cref="ActualHeight"/> counts it: the higher of the
        /// letters' height and the top of their ink, of a TrueType font of the ink of the letters from the first that is no
        /// space to the last, a line over them taken in.
        /// </summary>
        internal double Top => _marked ? Math.Max(Rise, _markHigh) : Rise;

        private double Rise =>
            _font is DxfTrueTypeFont
                ? Math.Max(Height, _wordsHigh ? _wordsTop : 0.0)
                : Math.Max(Height, HasInk ? InkTop : 0.0);

        /// <summary>
        /// How wide the line is as AutoCAD 2021 tells whether it fits the width of an MTEXT (check F4): from the start of the line
        /// to where the pen stands at its last word, and the ink of that word, as if it had no bearing on its left; a word the
        /// letters from where a line may break (<see cref="DxfMTextLayout.Breaks"/>), and of a TrueType font or beside a big font
        /// its ink left of that pen not counted. romans "H H t" 4 high is 17.905, not its ink's 17.524, and moves t down at a
        /// width of 17.9; a line of spaces alone is as wide as they move the pen.
        /// </summary>
        internal double FitWidth =>
            AllSpaces ? Advance
            : !_fitInked ? _fitPen
            : _fitRight - ((_font is DxfTrueTypeFont || _besideBig ? Math.Max(_fitPen, _fitLeft) : _fitLeft) - _fitPen);

        /// <summary>
        /// Where along the line its <see cref="ActualWidth"/> is measured from: its first ink, or the start of the line where it
        /// starts with a space or is of spaces alone, ink left of the start not counted of a TrueType font or beside a big font;
        /// romans "A" 4 high from 0.190, where AutoCAD 2021 puts the ink of a line of an MTEXT at its left edge. Where letters
        /// tracked close put the right of the words or of the first letter left of that, from there, as
        /// <see cref="ActualWidth"/> takes them: an MTEXT of Arial "\T0.75;i" 9 high draws its letter 0.553 left of its corner,
        /// not by the 0.835 its ink begins at.
        /// </summary>
        internal double WordsStart
        {
            get
            {
                if (AllSpaces || !_wordsInked || StartsWithSpace || ByPenAtStart)
                {
                    return 0.0;
                }

                double left =
                    _font is DxfTrueTypeFont || !double.IsNaN(_firstLeft) || _besideBig
                        ? Math.Max(0.0, _wordsLeft)
                        : _wordsLeft;

                return _tracked && !double.IsNaN(_firstRight)
                    ? Math.Min(left, Math.Min(_wordsRight, _firstRight))
                    : left;
            }
        }
    }
}
