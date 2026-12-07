using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace ArchitectureKit.Tests;

// A body that fails to be read with the given exception, as one that a middleware decompresses
// does, or one whose connection breaks.
public sealed class FailingStream(Exception failure) : Stream
{
    public CancellationToken HandedOver { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => throw failure;

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        HandedOver = cancellationToken;

        return ValueTask.FromException<int>(failure);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

// The limit of a server below that of the kit, as Kestrel sets it for a request, from its options
// or from the RequestSizeLimit of an endpoint, and fails with once a body exceeds it.
public static class ServerLimit
{
    public static void Set(HttpContext httpContext, long? limit)
    {
        httpContext.Features.Set<IHttpMaxRequestBodySizeFeature>(new MaxRequestBodySizeFeature { MaxRequestBodySize = limit });
    }

    public static Stream Exceeded(long limit) =>
        new FailingStream(new BadHttpRequestException($"Request body too large. The max request body size is {limit} bytes.", StatusCodes.Status413PayloadTooLarge));

    private sealed class MaxRequestBodySizeFeature : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;

        public long? MaxRequestBodySize { get; set; }
    }
}
