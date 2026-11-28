using System.Security.Cryptography;

namespace Storefront.Services;

/// <summary>
/// Read-only pass-through over an upload (normally the request body) that counts bytes and computes the
/// SHA-256 as the data streams to storage, and lets the caller peek at the first bytes to check the file
/// signature before anything is uploaded.
/// </summary>
public sealed class BinaryUploadStream(Stream inner) : Stream
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private byte[] _peeked = [];
    private int _peekedOffset;

    public long BytesRead { get; private set; }

    /// <summary>Reads up to <paramref name="count"/> bytes from the start without consuming them.</summary>
    public async Task<ReadOnlyMemory<byte>> PeekAsync(int count, CancellationToken token = default)
    {
        if (BytesRead > 0 || _peeked.Length > 0)
        {
            throw new InvalidOperationException("PeekAsync must be called once, before reading.");
        }

        var buffer = new byte[count];
        var read = await inner.ReadAtLeastAsync(buffer, count, throwOnEndOfStream: false, token);
        _peeked = buffer[..read];
        return _peeked;
    }

    /// <summary>Lowercase hex SHA-256 of everything read. Call once, after the stream is fully read.</summary>
    public string GetSha256() => Convert.ToHexStringLower(_hash.GetHashAndReset());

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int read;
        if (_peekedOffset < _peeked.Length)
        {
            read = Math.Min(buffer.Length, _peeked.Length - _peekedOffset);
            _peeked.AsMemory(_peekedOffset, read).CopyTo(buffer);
            _peekedOffset += read;
        }
        else
        {
            read = await inner.ReadAsync(buffer, cancellationToken);
        }

        _hash.AppendData(buffer.Span[..read]);
        BytesRead += read;
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    // Request bodies only allow asynchronous reads, so the synchronous path is not offered.
    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException("Read the upload asynchronously.");

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => BytesRead; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hash.Dispose();
        }
        base.Dispose(disposing);
    }
}
