using System;
using System.Threading;

namespace GeometryHelper
{
    /// <summary>
    /// How far a long reading or writing has got, told to an <see cref="IProgress{T}"/> as a share from 0 to 1: the work cut
    /// into stages, each a span of that share, and the share told only when it has grown by a thousandth, so that a loop over
    /// a million records tells it a thousand times at most and the share told never goes back. Work that may be given up
    /// carries its token here too, looked at where the loops tell how far they are (<see cref="At(int, int)"/>).
    /// </summary>
    internal sealed class ProgressSteps
    {
        private readonly IProgress<double> _progress;
        private double _outerFrom;
        private double _outerTo = 1.0;
        private double _from;
        private double _to = 1.0;
        private int _told = -1;
        private CancellationToken _stop;

        private ProgressSteps(IProgress<double> progress) => _progress = progress;

        /// <summary>The steps of a progress; null for none, so that a caller with none pays only a test for null.</summary>
        internal static ProgressSteps Of(IProgress<double> progress) =>
            progress == null ? null : new ProgressSteps(progress);

        /// <summary>The steps of a progress and a token; null where there is neither.</summary>
        internal static ProgressSteps Of(IProgress<double> progress, CancellationToken stop) =>
            progress == null && !stop.CanBeCanceled ? null : new ProgressSteps(progress) { _stop = stop };

        /// <summary>The share of the whole told so far.</summary>
        internal double Told => Math.Max(0, _told) / 1000.0;

        /// <summary>The token; one that never stops where there is none, or after <see cref="Commit"/>.</summary>
        internal CancellationToken Stop => _stop;

        /// <summary>Throws an <see cref="OperationCanceledException"/> where the token is stopped.</summary>
        internal void Check() => _stop.ThrowIfCancellationRequested();

        /// <summary>
        /// Looks at the token a last time, and no more after: what follows changes the drawing and is not given up half done.
        /// </summary>
        internal void Commit()
        {
            Check();
            _stop = default;
        }

        /// <summary>
        /// At the step <paramref name="index"/> of a loop of <paramref name="count"/>: every 1 024th looks at the token and
        /// tells how far the stage is.
        /// </summary>
        internal void At(int index, int count) => At(index, index, count);

        /// <summary>As <see cref="At(int, int)"/>, how far told by another measure than the steps counted.</summary>
        internal void At(int index, long done, long total)
        {
            if ((index & 1023) == 0)
            {
                Check();
                Report(done, total);
            }
        }

        /// <summary>
        /// Puts the stages that follow within what is left of the whole: after a try that told some of it and is made again
        /// another way.
        /// </summary>
        internal void Rest() => Within(Told, 1.0);

        /// <summary>
        /// Puts the stages that follow, each still from 0 to 1, within the share from <paramref name="from"/> to
        /// <paramref name="to"/> of the whole: a DWG's own stages within the first 0.9 of its opening, the reading of the DXF
        /// it is made into the rest.
        /// </summary>
        internal void Within(double from, double to)
        {
            _outerFrom = from;
            _outerTo = to;
            _from = 0.0;
            _to = 1.0;
        }

        /// <summary>Starts the stage that takes the share from <paramref name="from"/> to <paramref name="to"/>, telling its start.</summary>
        internal void Stage(double from, double to)
        {
            _from = from;
            _to = to;
            Report(0.0);
        }

        /// <summary>Tells that <paramref name="done"/> of the <paramref name="total"/> steps of the stage are done.</summary>
        internal void Report(long done, long total) => Report(total > 0 ? (double)done / total : 1.0);

        /// <summary>Tells the share of the stage done, 0 to 1.</summary>
        internal void Report(double share)
        {
            if (_progress == null)
            {
                return;
            }

            double clamped =
                share > 1.0 ? 1.0
                : share > 0.0 ? share
                : 0.0;
            double value = _outerFrom + (_outerTo - _outerFrom) * (_from + (_to - _from) * clamped);
            int thousandths = (int)(value * 1000.0);

            if (thousandths <= _told)
            {
                return;
            }

            _told = thousandths;
            _progress.Report(thousandths / 1000.0);
        }

        /// <summary>Tells that the whole work is done: a share of 1.</summary>
        internal void Done()
        {
            _outerFrom = 1.0;
            _outerTo = 1.0;
            _from = 1.0;
            _to = 1.0;
            Report(1.0);
        }
    }
}
