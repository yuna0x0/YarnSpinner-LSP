using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace YarnLanguageServer
{
    /// <summary>
    /// A read-only stream that passes on what another stream provides, and
    /// reports when that stream has ended.
    /// </summary>
    /// <remarks>
    /// The server reads the messages of the client from standard input. When
    /// the client ends without sending the <c>exit</c> notification, the
    /// end of that stream is the only sign that the server has to end too.
    /// </remarks>
    internal sealed class EndOfInputStream : Stream
    {
        private readonly Stream inner;
        private readonly TaskCompletionSource<bool> endOfInput = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public EndOfInputStream(Stream inner)
        {
            this.inner = inner;
        }

        /// <summary>
        /// Gets a task that completes when the stream has ended, or when
        /// reading from it has failed.
        /// </summary>
        public Task EndOfInput => endOfInput.Task;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            try
            {
                return Report(inner.Read(buffer, offset, count), count);
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException)
            {
                endOfInput.TrySetResult(true);
                throw;
            }
        }

        public override int Read(Span<byte> buffer)
        {
            try
            {
                return Report(inner.Read(buffer), buffer.Length);
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException)
            {
                endOfInput.TrySetResult(true);
                throw;
            }
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            try
            {
                return Report(await inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).ConfigureAwait(false), count);
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException)
            {
                endOfInput.TrySetResult(true);
                throw;
            }
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try
            {
                return Report(await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false), buffer.Length);
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException)
            {
                endOfInput.TrySetResult(true);
                throw;
            }
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        private int Report(int bytesRead, int bytesRequested)
        {
            // A read of zero bytes means the end of the stream, unless zero
            // bytes were asked for.
            if (bytesRead == 0 && bytesRequested > 0)
            {
                endOfInput.TrySetResult(true);
            }

            return bytesRead;
        }
    }
}
