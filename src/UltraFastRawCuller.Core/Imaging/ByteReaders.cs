using System.Buffers.Binary;
using Microsoft.Win32.SafeHandles;

namespace UltraFastRawCuller.Core.Imaging;

/// <summary>Wahlfreier Lesezugriff auf Bytes (Datei oder Speicher), ohne Positionszustand.</summary>
internal interface IByteReader
{
    long Length { get; }
    bool Read(long position, Span<byte> destination);
}

internal sealed class FileByteReader : IByteReader, IDisposable
{
    private readonly SafeFileHandle _handle;

    public FileByteReader(string path)
    {
        _handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, FileOptions.RandomAccess);
        Length = RandomAccess.GetLength(_handle);
    }

    public long Length { get; }

    public bool Read(long position, Span<byte> destination)
    {
        if (position < 0 || position + destination.Length > Length)
            return false;

        int total = 0;
        while (total < destination.Length)
        {
            int read = RandomAccess.Read(_handle, destination[total..], position + total);
            if (read <= 0)
                return false;
            total += read;
        }
        return true;
    }

    public void Dispose() => _handle.Dispose();
}

internal sealed class ArrayByteReader : IByteReader
{
    private readonly byte[] _data;
    private readonly int _offset;

    public ArrayByteReader(byte[] data, int offset = 0, int length = -1)
    {
        _data = data;
        _offset = offset;
        Length = length < 0 ? data.Length - offset : length;
    }

    public long Length { get; }

    public bool Read(long position, Span<byte> destination)
    {
        if (position < 0 || position + destination.Length > Length)
            return false;
        _data.AsSpan(_offset + (int)position, destination.Length).CopyTo(destination);
        return true;
    }
}

/// <summary>Ausschnitt eines anderen Readers (z. B. TIFF-Block innerhalb einer Datei).</summary>
internal sealed class SubByteReader : IByteReader
{
    private readonly IByteReader _inner;
    private readonly long _start;

    public SubByteReader(IByteReader inner, long start, long length)
    {
        _inner = inner;
        _start = start;
        Length = Math.Max(0, Math.Min(length, inner.Length - start));
    }

    public long Length { get; }

    public bool Read(long position, Span<byte> destination)
    {
        if (position < 0 || position + destination.Length > Length)
            return false;
        return _inner.Read(_start + position, destination);
    }
}

internal static class ReaderExtensions
{
    public static bool TryU16(this IByteReader r, long pos, bool bigEndian, out ushort value)
    {
        Span<byte> b = stackalloc byte[2];
        if (!r.Read(pos, b)) { value = 0; return false; }
        value = bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(b) : BinaryPrimitives.ReadUInt16LittleEndian(b);
        return true;
    }

    public static bool TryU32(this IByteReader r, long pos, bool bigEndian, out uint value)
    {
        Span<byte> b = stackalloc byte[4];
        if (!r.Read(pos, b)) { value = 0; return false; }
        value = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(b) : BinaryPrimitives.ReadUInt32LittleEndian(b);
        return true;
    }

    public static bool TryU64BigEndian(this IByteReader r, long pos, out ulong value)
    {
        Span<byte> b = stackalloc byte[8];
        if (!r.Read(pos, b)) { value = 0; return false; }
        value = BinaryPrimitives.ReadUInt64BigEndian(b);
        return true;
    }
}
