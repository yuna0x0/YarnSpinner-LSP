using FluentAssertions;
using System;
using System.IO;
using System.IO.Pipelines;
using System.Threading.Tasks;
using Xunit;

namespace YarnLanguageServer.Tests
{
    public class EndOfInputStreamTests
    {
        [Fact]
        public async Task EndOfInputStream_WhileDataIsRead_DoesNotReportTheEnd()
        {
            var stream = new EndOfInputStream(new MemoryStream(new byte[] { 1, 2, 3, 4 }));
            var buffer = new byte[2];

            (await stream.ReadAsync(buffer.AsMemory())).Should().Be(2);
            stream.Read(buffer, 0, 2).Should().Be(2);

            buffer.Should().Equal(3, 4);
            stream.EndOfInput.IsCompleted.Should().BeFalse("all data was read, but the end was not reached by a read yet");
        }

        [Fact]
        public async Task EndOfInputStream_OnReadOfZeroBytes_DoesNotReportTheEnd()
        {
            var stream = new EndOfInputStream(new MemoryStream(new byte[] { 1 }));

            (await stream.ReadAsync(Memory<byte>.Empty)).Should().Be(0);

            stream.EndOfInput.IsCompleted.Should().BeFalse("nothing was asked for");
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public async Task EndOfInputStream_AtTheEnd_ReportsTheEnd(int readMethod)
        {
            var stream = new EndOfInputStream(new MemoryStream(Array.Empty<byte>()));
            var buffer = new byte[8];

            var bytesRead = readMethod switch
            {
                0 => stream.Read(buffer, 0, buffer.Length),
                1 => stream.Read(buffer.AsSpan()),
                2 => await stream.ReadAsync(buffer, 0, buffer.Length),
                _ => await stream.ReadAsync(buffer.AsMemory()),
            };

            bytesRead.Should().Be(0);
            (await Task.WhenAny(stream.EndOfInput, Task.Delay(2000))).Should().Be(stream.EndOfInput);
        }

        [Fact]
        public async Task EndOfInputStream_ReadThroughAPipeReader_ReportsTheEndAfterTheData()
        {
            // The language server library reads its input through a pipe
            // reader.
            var stream = new EndOfInputStream(new MemoryStream(new byte[] { 1, 2, 3 }));
            var reader = PipeReader.Create(stream);

            long total = 0;
            while (true)
            {
                var result = await reader.ReadAsync();
                total += result.Buffer.Length;
                reader.AdvanceTo(result.Buffer.End);
                if (result.IsCompleted)
                {
                    break;
                }
            }

            total.Should().Be(3);
            (await Task.WhenAny(stream.EndOfInput, Task.Delay(2000))).Should().Be(stream.EndOfInput);
        }

        [Fact]
        public async Task EndOfInputStream_WhenTheStreamIsClosed_ReportsTheEnd()
        {
            var inner = new MemoryStream(new byte[] { 1 });
            var stream = new EndOfInputStream(inner);
            inner.Dispose();

            var read = async () => await stream.ReadAsync(new byte[1].AsMemory());

            await read.Should().ThrowAsync<ObjectDisposedException>();
            stream.EndOfInput.IsCompleted.Should().BeTrue();
        }
    }
}
