namespace DiskScope.Core.Model;

/// <summary>
/// The names of all files and folders of a scan in a few large blocks of characters. One string per file would cost
/// millions of objects on a large drive, and with them most of the time of a scan.
/// </summary>
internal sealed class NameStore
{
    private const int BlockBits = 17;
    private const int BlockLength = 1 << BlockBits;
    private const uint BlockMask = BlockLength - 1;
    private const int MaxBlocks = 1 << (32 - BlockBits);

    private readonly Lock _lock = new();
    private char[][] _blocks = new char[16][];
    private int _count;

    public ReadOnlySpan<char> Get(NameRef name) =>
        name.Length == 0
            ? default
            : _blocks[name.Offset >> BlockBits].AsSpan((int)(name.Offset & BlockMask), name.Length);

    /// <summary>A writer for one thread. Several threads write at the same time, each with its own.</summary>
    public Writer CreateWriter() => new(this);

    private (char[] Block, uint Offset) AddBlock()
    {
        var block = GC.AllocateUninitializedArray<char>(BlockLength);
        lock (_lock)
        {
            if (_count == MaxBlocks) throw new InvalidOperationException("Too many file names for one scan.");
            if (_count == _blocks.Length) Array.Resize(ref _blocks, _count * 2);
            _blocks[_count] = block;
            return (block, (uint)_count++ << BlockBits);
        }
    }

    public sealed class Writer(NameStore store)
    {
        private char[] _block = [];
        private uint _blockOffset;
        private int _used;

        public NameRef Write(ReadOnlySpan<char> name)
        {
            if (name.IsEmpty) return default;
            // File systems allow 255 characters; anything longer cannot be a name
            if (name.Length > ushort.MaxValue) throw new ArgumentException("The name is too long.", nameof(name));
            if (name.Length > _block.Length - _used)
            {
                (_block, _blockOffset) = store.AddBlock();
                _used = 0;
            }
            name.CopyTo(_block.AsSpan(_used));
            var result = new NameRef(_blockOffset + (uint)_used, (ushort)name.Length);
            _used += name.Length;
            return result;
        }
    }
}
