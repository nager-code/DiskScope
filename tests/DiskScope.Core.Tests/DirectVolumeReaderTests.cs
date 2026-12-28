using DiskScope.Core.Scanning.Ntfs;

namespace DiskScope.Core.Tests;

public sealed class DirectVolumeReaderTests : IDisposable
{
    // Windows refuses reads that do not fit the sectors on a handle opened like this; elsewhere it has no effect
    private const FileOptions Direct = FileOptions.Asynchronous | (FileOptions)0x2000_0000;

    private readonly TempFolder _temp = new();
    private readonly byte[] _content = new byte[1024 * 1024 + 4096];
    private readonly DirectVolumeReader _reader;

    public DirectVolumeReaderTests()
    {
        new Random(1).NextBytes(_content);
        File.WriteAllBytes(_temp.Path("volume"), _content);
        _reader = new DirectVolumeReader(File.OpenHandle(_temp.Path("volume"), options: OperatingSystem.IsWindows() ? Direct : FileOptions.None));
    }

    public void Dispose()
    {
        _reader.Dispose();
        _temp.Dispose();
    }

    [Theory]
    [InlineData(0, 512)]
    [InlineData(1024, 1024)]
    [InlineData(4095, 2)]
    [InlineData(4096, 8192)]
    [InlineData(4096, 9000)]
    [InlineData(5000, 700_000)]
    [InlineData(0, 1024 * 1024 + 4096)]
    [InlineData(1024 * 1024 + 4095, 1)]
    public void Reads_any_part(int position, int length)
    {
        var aligned = AlignedBuffer.Allocate(length).Span;
        Assert.True(AlignedBuffer.IsAligned(aligned));
        _reader.ReadExactly(aligned, position);
        Assert.True(aligned.SequenceEqual(_content.AsSpan(position, length)));

        var shifted = AlignedBuffer.Allocate(length + 1).Span[1..];
        _reader.ReadExactly(shifted, position);
        Assert.True(shifted.SequenceEqual(_content.AsSpan(position, length)));
    }

    [Fact]
    public void Says_when_the_volume_is_too_short() =>
        Assert.Throws<EndOfStreamException>(() => _reader.ReadExactly(new byte[8192], _content.Length - 4096));
}
