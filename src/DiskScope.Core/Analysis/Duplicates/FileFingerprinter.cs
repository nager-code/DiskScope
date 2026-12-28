using System.Buffers;
using System.IO.Hashing;
using DiskScope.Core.Scanning;
using Microsoft.Win32.SafeHandles;

namespace DiskScope.Core.Analysis.Duplicates;

/// <summary>
/// Compares files by their XXH128 hash: 128 bits, so that two different files do not get the same one by chance, and
/// faster than any drive can read.
/// </summary>
public sealed class FileFingerprinter(IFileIdentityReader identities) : IFileFingerprinter
{
    private const int PartLength = 16 * 1024;
    private const int BufferLength = 1024 * 1024;
    private const int ProbeCount = 8;

    public long SampleLength => 2 * PartLength;

    // The probes are 128 KB: little next to a file of this size, which is read as a whole if they are the same
    public long ProbedFrom => 4 * 1024 * 1024;

    public FileSample? ReadSample(string path, long expectedSize)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(2 * PartLength);
        try
        {
            using var file = Open(path, expectedSize, FileOptions.RandomAccess);
            if (file is null) return null;

            var length = (int)Math.Min(expectedSize, SampleLength);
            var data = buffer.AsSpan(0, length);
            if (expectedSize <= SampleLength)
            {
                if (!Fill(file, data, 0)) return null;
            }
            else if (!Fill(file, data[..PartLength], 0) || !Fill(file, data[PartLength..], expectedSize - PartLength))
            {
                return null;
            }
            return new FileSample(XxHash128.HashToUInt128(data), identities.Read(file));
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public UInt128? ReadProbes(string path, long expectedSize)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(PartLength);
        try
        {
            using var file = Open(path, expectedSize, FileOptions.RandomAccess);
            if (file is null) return null;

            var hash = new XxHash128();
            var part = buffer.AsSpan(0, (int)Math.Min(PartLength, expectedSize));
            for (var i = 1; i <= ProbeCount; i++)
            {
                // At even distances between the start and the end, which the sample has covered already
                var position = Math.Min(expectedSize / (ProbeCount + 1) * i, expectedSize - part.Length);
                if (!Fill(file, part, position)) return null;
                hash.Append(part);
            }
            return hash.GetCurrentHashAsUInt128();
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public UInt128? ReadAll(string path, long expectedSize, Action<long> bytesRead, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(BufferLength);
        try
        {
            using var file = Open(path, expectedSize, FileOptions.SequentialScan);
            if (file is null) return null;

            var hash = new XxHash128();
            for (long position = 0; position < expectedSize;)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var piece = buffer.AsSpan(0, (int)Math.Min(BufferLength, expectedSize - position));
                if (!Fill(file, piece, position)) return null;
                hash.Append(piece);
                position += piece.Length;
                bytesRead(piece.Length);
            }
            return hash.GetCurrentHashAsUInt128();
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Opens a file so that other programs can still change or delete it.</summary>
    private static SafeFileHandle? Open(string path, long expectedSize, FileOptions options)
    {
        // Asked before opening, because reading the file would download it
        if (CloudFiles.IsOnlineOnly(File.GetAttributes(path))) return null;

        var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, options);
        if (RandomAccess.GetLength(file) == expectedSize) return file;
        file.Dispose();
        return null;
    }

    private static bool Fill(SafeFileHandle file, Span<byte> buffer, long position)
    {
        while (!buffer.IsEmpty)
        {
            var read = RandomAccess.Read(file, buffer, position);
            if (read == 0) return false;
            buffer = buffer[read..];
            position += read;
        }
        return true;
    }

    private static bool IsUnreadable(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException;
}
