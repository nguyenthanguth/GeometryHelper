using System;
using System.IO;
using System.Threading;

namespace GeometryHelper.Dxf
{
    // A state of the undo list written by one who may give it up: an edit that must not wait for a large drawing.
    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// Writes the drawing as <see cref="SaveState(Stream)"/> does, giving it up with an
        /// <see cref="OperationCanceledException"/> when the token says so: before it starts, between one table made whole
        /// and the next, and between the runs of bytes, none longer than a mebibyte, the stream is handed. What the stream
        /// holds then is no drawing.
        /// </summary>
        /// <param name="stream">The stream; it is written to and left open.</param>
        /// <param name="stop">The token.</param>
        internal void SaveState(Stream stream, CancellationToken stop)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            stop.ThrowIfCancellationRequested();
            SaveStateUnless(stop.CanBeCanceled ? new Stopping(stream, stop) : stream, stop);
        }

        // The state of the drawing, completed as SaveState completes it, the token looked at while it is.
        private void SaveStateUnless(Stream stream, CancellationToken stop)
        {
            DxfFile file = Completed(0, true, 0, stop) ?? File;
            stop.ThrowIfCancellationRequested();

            using (file.AsRead())
            {
                file.SaveState(stream, File.SkippedNotKept);
            }
        }

        // A stream that only takes bytes, in pieces, and throws between two of them when the token says so.
        private sealed class Stopping : Stream
        {
            private const int Piece = 1 << 20;

            private readonly Stream _to;
            private readonly CancellationToken _stop;

            public Stopping(Stream to, CancellationToken stop)
            {
                _to = to;
                _stop = stop;
            }

            public override bool CanRead => false;

            public override bool CanSeek => false;

            public override bool CanWrite => true;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                for (int done = 0; done < count; done += Piece)
                {
                    _stop.ThrowIfCancellationRequested();
                    _to.Write(buffer, offset + done, Math.Min(Piece, count - done));
                }
            }

            public override void Flush() => _to.Flush();

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();
        }
    }
}
