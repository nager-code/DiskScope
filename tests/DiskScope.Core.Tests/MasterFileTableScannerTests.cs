using System.IO.Compression;
using DiskScope.Core.Model;
using DiskScope.Core.Scanning;
using DiskScope.Core.Scanning.Ntfs;

namespace DiskScope.Core.Tests;

public sealed class MasterFileTableScannerTests
{
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x0040_0000;

    private static readonly byte[] Image = LoadImage();

    private static ScanOutcome Scan(byte[] volume, ScanProgress? progress = null, int sectorSize = 512) =>
        new MasterFileTableScanner(new MemoryVolumes(volume, sectorSize)).Scan("/", progress ?? new ScanProgress(), TestContext.Current.CancellationToken);

    /// <summary>See Fixtures/make-ntfs-image.sh for what is on it.</summary>
    private static byte[] LoadImage()
    {
        using var resource = typeof(MasterFileTableScannerTests).Assembly.GetManifestResourceStream("ntfs.img.br")!;
        using var brotli = new BrotliStream(resource, CompressionMode.Decompress);
        using var image = new MemoryStream();
        brotli.CopyTo(image);
        return image.ToArray();
    }

    // ---------------------------------------- A volume of a real NTFS driver

    [Fact]
    public void Reads_a_real_volume()
    {
        var progress = new ScanProgress();
        var (tree, unreadable) = Scan(Image, progress);

        Assert.Equal(0, unreadable);
        Assert.Equal(1, progress.Fraction);
        var root = tree.Folders[FileSystemTree.Root];
        Assert.Equal(["Documents", "Empty", "Pictures", "Tiny"],
            Enumerable.Range(root.FirstFolder, root.FolderCount).Select(tree.GetFolderName).Order(StringComparer.Ordinal));
        Assert.Equal((0, 6), (root.FileCount, root.TotalFolders)); // Without $MFT and the other files of NTFS itself
        Assert.Equal(3 + 60 + 2 + 1 + 1500, root.TotalFiles);

        Assert.Equal(5, tree.File("Documents/note.txt").Size); // The alternate data stream does not count
        Assert.Equal(30_000, tree.File("Pictures/Summer 🌞/Übung ß 写真.jpg").Size);
        Assert.Equal(5_000_000, tree.File("Documents/sparse.dat").Size);
        Assert.Equal(0, tree.File("Empty/zero.bin").Size);
        Assert.Equal(new DateTime(2024, 2, 29, 12, 34, 56, DateTimeKind.Utc).Ticks, tree.File("Documents/report.pdf").LastWriteTicks);
    }

    [Fact]
    public void Shows_every_hard_link()
    {
        var tree = Scan(Image).Tree;
        Assert.Equal(100_000, tree.File("Documents/report.pdf").Size);
        Assert.Equal(100_000, tree.File("Pictures/hard link.pdf").Size);

        // More names than fit into one record
        var links = tree.Folders[tree.Folder("Documents/Projects")];
        Assert.Equal((60, 60 * 5L), (links.FileCount, links.TotalSize));
    }

    [Fact]
    public void Leaves_out_deleted_files()
    {
        var tree = Scan(Image).Tree;
        var tiny = tree.Folders[tree.Folder("Tiny")];
        Assert.Equal(1500, tiny.FileCount);
        Assert.Equal(Enumerable.Range(0, 1500).Sum(i => (long)i.ToString().Length), tiny.TotalSize);
    }

    // ------------------------------------------- What that driver cannot write

    [Theory]
    [InlineData(4096, 1024, 512)]
    [InlineData(65536, 1024, 512)]
    [InlineData(131072, 1024, 512)]
    [InlineData(512, 1024, 512)]
    [InlineData(4096, 4096, 4096)]
    [InlineData(65536, 4096, 4096)]
    [InlineData(2 * 1024 * 1024, 1024, 512)]
    public void Reads_all_sizes_of_clusters_and_records(int clusterSize, int recordSize, int sectorSize)
    {
        var builder = new NtfsVolumeBuilder(clusterSize, recordSize, sectorSize);
        var folder = builder.AddFolder(NtfsVolumeBuilder.Root, "Folder");
        for (var i = 0; i < 100; i++) builder.AddFile(folder, $"{i}", i);

        var root = Scan(builder.Build(recordsPerPiece: 7), sectorSize: sectorSize).Tree.Folders[FileSystemTree.Root];
        Assert.Equal((100, 1, 4950L), (root.TotalFiles, root.TotalFolders, root.TotalSize));
    }

    /// <summary>The bytes that mkntfs writes for clusters of 4 KB, 64 KB, 128 KB and 1 MB, and for records of 1 KB.</summary>
    [Theory]
    [InlineData(0x08, 512, 4096)]
    [InlineData(0x80, 512, 65536)]
    [InlineData(0xF8, 512, 131072)]
    [InlineData(0xF5, 512, 1024 * 1024)]
    [InlineData(0x10, 4096, 65536)]
    public void Reads_the_cluster_size_as_a_real_volume_has_it(byte value, short sectorSize, int clusterSize)
    {
        var sector = new byte[NtfsBootSector.ReadLength];
        "NTFS    "u8.CopyTo(sector.AsSpan(3));
        BitConverter.TryWriteBytes(sector.AsSpan(0x0B), sectorSize);
        sector[0x0D] = value;
        BitConverter.TryWriteBytes(sector.AsSpan(0x28), 1L << 30);
        BitConverter.TryWriteBytes(sector.AsSpan(0x30), 4L);
        sector[0x40] = 0xF6;

        Assert.Equal((clusterSize, 1024), (NtfsBootSector.Parse(sector).ClusterSize, NtfsBootSector.Parse(sector).RecordSize));
    }

    [Theory]
    [InlineData(AttributeListKind.None, 40)]
    [InlineData(AttributeListKind.Resident, 4)]
    [InlineData(AttributeListKind.NonResident, 4)]
    public void Reads_a_table_in_many_pieces(object attributeList, int recordsPerPiece)
    {
        var builder = new NtfsVolumeBuilder();
        for (var i = 0; i < 500; i++) builder.AddFile(NtfsVolumeBuilder.Root, $"{i}", i);

        var (tree, unreadable) = Scan(builder.Build(recordsPerPiece, (AttributeListKind)attributeList));
        Assert.Equal((0, 500), (unreadable, tree.Files.Length));
        for (var i = 0; i < 500; i++) Assert.Equal(i, tree.File($"{i}").Size);
    }

    [Fact]
    public void Attributes_can_be_spread_over_several_records()
    {
        var builder = new NtfsVolumeBuilder();
        var file = builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation());
        builder.AddRecord(file, NtfsVolumeBuilder.Data(0, firstCluster: 100));
        builder.AddRecord(file, NtfsVolumeBuilder.Data(123_456));
        builder.AddRecord(file, NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "large.bin"));

        var tree = Scan(builder.Build()).Tree;
        Assert.Equal((1, 123_456L), (tree.Files.Length, tree.File("large.bin").Size));
    }

    [Fact]
    public void Short_names_and_named_streams_do_not_count()
    {
        var builder = new NtfsVolumeBuilder();
        builder.AddRecord(0,
            NtfsVolumeBuilder.StandardInformation(),
            NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "LONGNA~1.TXT", nameSpace: 2),
            NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "long name.txt"),
            NtfsVolumeBuilder.NamedStream("Zone.Identifier", 99),
            NtfsVolumeBuilder.Data(7));

        var tree = Scan(builder.Build()).Tree;
        Assert.Equal((1, 7L), (tree.Files.Length, tree.File("long name.txt").Size));
    }

    [Fact]
    public void Files_that_are_only_in_the_cloud_take_no_space()
    {
        var builder = new NtfsVolumeBuilder();
        builder.AddFile(NtfsVolumeBuilder.Root, "online.docx", 1000, RecallOnDataAccess | FileAttributes.Offline | FileAttributes.ReparsePoint);
        builder.AddFile(NtfsVolumeBuilder.Root, "local.docx", 1000, FileAttributes.ReparsePoint);

        var tree = Scan(builder.Build()).Tree;
        Assert.Equal((0L, 1000L), (tree.File("online.docx").Size, tree.File("local.docx").Size));
    }

    [Fact]
    public void Links_to_folders_are_marked()
    {
        const uint junction = 0xA000_0003, oneDrive = 0x9000_001A;
        var volume = new NtfsVolumeBuilder();
        volume.AddLink(NtfsVolumeBuilder.Root, "junction", junction);
        volume.AddFile(volume.AddLink(NtfsVolumeBuilder.Root, "OneDrive", oneDrive), "a.txt", 10);

        var tree = Scan(volume.Build()).Tree;
        Assert.Equal(FolderContent.Link, tree.Folders[tree.Folder("junction")].Content);
        Assert.Equal((FolderContent.Known, 1), (tree.Folders[tree.Folder("OneDrive")].Content, tree.Folders[tree.Folder("OneDrive")].TotalFiles));
    }

    [Fact]
    public void Damaged_and_deleted_records_are_left_out()
    {
        var builder = new NtfsVolumeBuilder();
        builder.AddFile(NtfsVolumeBuilder.Root, "good", 1);
        builder.Tear(builder.AddFile(NtfsVolumeBuilder.Root, "half written", 1));
        builder.AddDeleted(NtfsVolumeBuilder.Root, "deleted");

        var (tree, unreadable) = Scan(builder.Build());
        Assert.Equal((1, 1), (unreadable, tree.Files.Length));
        Assert.Equal("good", tree.GetFileName(0));
    }

    [Fact]
    public void Another_file_system_is_refused()
    {
        Assert.Throws<ScanFailedException>(() => Scan(new byte[1024 * 1024]));
        Assert.Throws<ScanFailedException>(() => Scan(new byte[100 * 512]));
        Assert.Throws<ScanFailedException>(() => Scan(Image[..100_000])); // Cut off
    }

    /// <summary>A damaged drive must lead to an incomplete result or an error, but never to a crash.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Damage_anywhere_does_no_harm(int seed)
    {
        var random = new Random(seed);
        for (var round = 0; round < 25; round++)
        {
            var builder = new NtfsVolumeBuilder();
            var folder = builder.AddFolder(NtfsVolumeBuilder.Root, "Folder");
            for (var i = 0; i < 200; i++) builder.AddFile(folder, $"{i}", i);
            var volume = builder.Build(4, (AttributeListKind)(1 + round % 2));

            // Many small damages everywhere, and a few in the records that describe the table
            var table = (int)BitConverter.ToInt64(volume, 0x30) * 4096;
            for (var i = 0; i < 500; i++) volume[random.Next(512, volume.Length)] = (byte)random.Next(256);
            for (var i = 0; i < 1 + round % 4; i++) volume[table + 0x30 + random.Next(400)] = (byte)random.Next(256);
            if (round % 5 == 0) volume[random.Next(0x0B, 0x48)] = (byte)random.Next(256);

            try
            {
                Assert.InRange(Scan(volume).Tree.Files.Length, 0, 300);
            }
            catch (ScanFailedException)
            {
                // Fine as well
            }
        }
    }

    [Fact]
    public void Can_be_cancelled() => Assert.ThrowsAny<OperationCanceledException>(() =>
        new MasterFileTableScanner(new MemoryVolumes(Image)).Scan("/", new ScanProgress(), new CancellationToken(true)));

    // ---------------------------------------------------------- Run lists

    [Fact]
    public void Decodes_run_lists()
    {
        var runs = new List<DataRun>();
        // 0x18 clusters at 0x5634, 0x10 clusters 0x100 before that, a hole of 5 clusters, 1 cluster 2 after the second run
        DataRun.Decode([0x21, 0x18, 0x34, 0x56, 0x21, 0x10, 0x00, 0xFF, 0x01, 0x05, 0x11, 0x01, 0x02, 0x00, 0xAA], 100, runs);
        Assert.Equal([new(100, 0x5634, 0x18), new(0x7C, 0x5534, 0x10), new(0x8C, -1, 5), new(0x91, 0x5536, 1)], runs);
    }

    [Theory]
    [InlineData(new byte[] { 0x21, 0x18 })]             // Ends too early
    [InlineData(new byte[] { 0x10, 0x18 })]             // Without a count
    [InlineData(new byte[] { 0x11, 0xFF, 0x01 })]       // A negative count
    [InlineData(new byte[] { 0x11, 0x01, 0xFF })]       // Before the start of the volume
    public void Refuses_damaged_run_lists(byte[] list) =>
        Assert.Throws<NtfsFormatException>(() => DataRun.Decode(list, 0, []));
}
