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
    public void Shows_every_hard_link_and_counts_its_space_once()
    {
        var tree = Scan(Image).Tree;
        Assert.True(tree.KnowsSizeOnDrive);
        Assert.Equal(100_000, tree.File("Documents/report.pdf").Size);
        Assert.Equal(100_000, tree.File("Pictures/hard link.pdf").Size);
        // 25 clusters of 4 KB, for the name that comes first in the table
        Assert.Equal((102_400L, 0L), (tree.File("Documents/report.pdf").SizeOnDrive, tree.File("Pictures/hard link.pdf").SizeOnDrive));

        // More names than fit into one record
        var projects = tree.Folder("Documents/Projects");
        Assert.Equal((60, 60 * 5L), (tree.Folders[projects].FileCount, tree.ContentSize(projects)));
    }

    [Fact]
    public void Knows_the_space_on_the_drive()
    {
        var tree = Scan(Image).Tree;
        Assert.Equal(0, tree.File("Documents/note.txt").SizeOnDrive); // So small that it lies in its record
        Assert.Equal(0, tree.File("Documents/sparse.dat").SizeOnDrive); // Nothing but a hole
        Assert.Equal(32_768, tree.File("Pictures/Summer 🌞/Übung ß 写真.jpg").SizeOnDrive);

        // The files, and the lists of entries of the folders that have many
        var files = Enumerable.Range(0, tree.Files.Length).Sum(i => tree.Files[i].SizeOnDrive);
        Assert.Equal(102_400 + 32_768, files);
        Assert.InRange(tree.Folders[FileSystemTree.Root].TotalSize, files + 4096, files + 1024 * 1024);
        Assert.Equal(tree.Folders[tree.Folder("Tiny")].TotalSize, tree.Folders[FileSystemTree.Root].TotalSize - files - tree.Folders[tree.Folder("Documents")].TotalSize + 102_400);
    }

    /// <summary>Which thread reads which part of the table differs from scan to scan; the result must not.</summary>
    [Fact]
    public void Gives_the_same_tree_every_time()
    {
        // In parts of 16 records, so that every thread gets some
        var builder = new NtfsVolumeBuilder();
        var folders = Enumerable.Range(0, 40).Select(i => builder.AddFolder(NtfsVolumeBuilder.Root, $"folder {i}")).ToArray();
        for (var i = 0; i < 20_000; i++)
        {
            builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(), NtfsVolumeBuilder.FileName(folders[i % 40], $"file {i}"),
                NtfsVolumeBuilder.FileName(folders[(i * 7 + 3) % 40], $"link {i}"), NtfsVolumeBuilder.Data(5000));
        }
        var volume = builder.Build();

        var first = Paths(Scan(volume).Tree);
        Assert.Equal(40_000, first.Count);
        for (var round = 0; round < 5; round++) Assert.Equal(first, Paths(Scan(volume).Tree));

        static List<string> Paths(FileSystemTree tree) =>
            Enumerable.Range(0, tree.Files.Length).Select(i => $"{tree.GetFilePath(i)} {tree.Files[i].SizeOnDrive}").ToList();
    }

    [Fact]
    public void Leaves_out_deleted_files()
    {
        var tree = Scan(Image).Tree;
        var tiny = tree.Folders[tree.Folder("Tiny")];
        Assert.Equal(1500, tiny.FileCount);
        Assert.Equal(Enumerable.Range(0, 1500).Sum(i => (long)i.ToString().Length), tree.ContentSize(tree.Folder("Tiny")));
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

        var tree = Scan(builder.Build(recordsPerPiece: 7), sectorSize: sectorSize).Tree;
        var root = tree.Folders[FileSystemTree.Root];
        Assert.Equal((100, 1, 4950L), (root.TotalFiles, root.TotalFolders, tree.ContentSize()));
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
    public void Space_is_what_the_file_really_takes()
    {
        var builder = new NtfsVolumeBuilder();
        builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(), NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "plain.bin"),
            NtfsVolumeBuilder.Data(10_000, allocated: 12_288));
        builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(), NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "compressed.bin"),
            NtfsVolumeBuilder.Data(1_000_000, allocated: 1_003_520, compressed: 65_536));
        // As Windows compresses its own files: the contents are a hole, and what is stored lies in a named stream
        builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(), NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "system.dll"),
            NtfsVolumeBuilder.Data(500_000, allocated: 503_808, compressed: 0), NtfsVolumeBuilder.Data(200_000, allocated: 204_800, name: "WofCompressedData"));
        // The parts of a file in pieces know nothing about its sizes
        var pieces = builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(), NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "pieces.bin"));
        builder.AddRecord(pieces, NtfsVolumeBuilder.Data(0, firstCluster: 100));
        builder.AddRecord(pieces, NtfsVolumeBuilder.Data(123_456, allocated: 126_976));

        var tree = Scan(builder.Build()).Tree;
        Assert.Equal((10_000L, 12_288L), (tree.File("plain.bin").Size, tree.File("plain.bin").SizeOnDrive));
        Assert.Equal((1_000_000L, 65_536L), (tree.File("compressed.bin").Size, tree.File("compressed.bin").SizeOnDrive));
        Assert.Equal((500_000L, 204_800L), (tree.File("system.dll").Size, tree.File("system.dll").SizeOnDrive));
        Assert.Equal((123_456L, 126_976L), (tree.File("pieces.bin").Size, tree.File("pieces.bin").SizeOnDrive));
        Assert.Equal(12_288 + 65_536 + 204_800 + 126_976, tree.Folders[FileSystemTree.Root].TotalSize);
    }

    [Fact]
    public void A_file_with_several_names_takes_its_space_once()
    {
        var builder = new NtfsVolumeBuilder();
        var deep = builder.AddFolder(builder.AddFolder(NtfsVolumeBuilder.Root, "a"), "b");
        // Two names in the record of the file, and a third one in a further record
        var file = builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(), NtfsVolumeBuilder.FileName(deep, "deep name"),
            NtfsVolumeBuilder.FileName(deep, "DEEPNA~1", nameSpace: 2), NtfsVolumeBuilder.Data(8192));
        builder.AddRecord(file, NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "name in the root"));
        // A long and a short name are one name
        builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(), NtfsVolumeBuilder.FileName(deep, "single file"),
            NtfsVolumeBuilder.FileName(deep, "SINGLE~1", nameSpace: 2), NtfsVolumeBuilder.Data(4096));

        var tree = Scan(builder.Build()).Tree;
        Assert.Equal(3, tree.Files.Length);
        Assert.Equal((8192L, 8192L), (tree.File("name in the root").Size, tree.File("name in the root").SizeOnDrive));
        Assert.Equal((8192L, 0L), (tree.File("a/b/deep name").Size, tree.File("a/b/deep name").SizeOnDrive));
        Assert.Equal(4096, tree.File("a/b/single file").SizeOnDrive);
        Assert.Equal((8192L + 4096, 4096L), (tree.Folders[FileSystemTree.Root].TotalSize, tree.Folders[tree.Folder("a")].TotalSize));
    }

    [Fact]
    public void Folders_take_the_space_of_their_list_of_entries()
    {
        var builder = new NtfsVolumeBuilder();
        var large = builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(), NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "large"),
            NtfsVolumeBuilder.IndexAllocation(16_384));
        builder.MakeFolder(large);
        builder.AddFile(large, "file", 100);
        builder.AddFolder(NtfsVolumeBuilder.Root, "small");

        var tree = Scan(builder.Build()).Tree;
        Assert.Equal((16_384L + 4096, 0L), (tree.Folders[tree.Folder("large")].TotalSize, tree.Folders[tree.Folder("small")].TotalSize));
    }

    [Fact]
    public void Files_that_are_only_in_the_cloud_take_no_space()
    {
        const uint oneDrive = 0x9000_701A;
        var builder = new NtfsVolumeBuilder();
        builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(RecallOnDataAccess | FileAttributes.Offline | FileAttributes.ReparsePoint),
            NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "online.docx"), NtfsVolumeBuilder.Data(1000, allocated: 0));
        builder.AddFile(NtfsVolumeBuilder.Root, "local.docx", 1000, FileAttributes.ReparsePoint);

        // Should the attributes not say so: a file of a cloud provider without any space on the drive
        builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(FileAttributes.ReparsePoint), NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "by its tag.docx"),
            NtfsVolumeBuilder.Data(1000, allocated: 4096, compressed: 0), NtfsVolumeBuilder.ReparsePoint(oneDrive));
        builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(FileAttributes.ReparsePoint), NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "downloaded.docx"),
            NtfsVolumeBuilder.Data(1000), NtfsVolumeBuilder.ReparsePoint(oneDrive));
        // So small that the contents lie in the record: no space on the drive, and all there
        builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(FileAttributes.ReparsePoint), NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "small and downloaded.txt"),
            NtfsVolumeBuilder.ResidentData(300), NtfsVolumeBuilder.ReparsePoint(oneDrive));
        // The tag in a further record of the file
        var spread = builder.AddRecord(0, NtfsVolumeBuilder.StandardInformation(FileAttributes.ReparsePoint), NtfsVolumeBuilder.FileName(NtfsVolumeBuilder.Root, "spread.docx"),
            NtfsVolumeBuilder.Data(1000, allocated: 4096, compressed: 0));
        builder.AddRecord(spread, NtfsVolumeBuilder.ReparsePoint(oneDrive));

        var tree = Scan(builder.Build()).Tree;
        Assert.Equal((0L, 1000L), (tree.File("online.docx").Size, tree.File("local.docx").Size));
        Assert.Equal((0L, 0L, 1000L), (tree.File("by its tag.docx").Size, tree.File("spread.docx").Size, tree.File("downloaded.docx").Size));
        Assert.Equal((300L, 0L), (tree.File("small and downloaded.txt").Size, tree.File("small and downloaded.txt").SizeOnDrive));
        Assert.Equal(2 * 4096, tree.Folders[FileSystemTree.Root].TotalSize);
    }

    [Fact]
    public void Links_to_folders_are_marked()
    {
        const uint junction = 0xA000_0003, oneDrive = 0x9000_001A;
        var volume = new NtfsVolumeBuilder();
        volume.AddLink(NtfsVolumeBuilder.Root, "junction", junction);
        var spread = volume.AddFolder(NtfsVolumeBuilder.Root, "junction in a further record");
        volume.AddRecord(spread, NtfsVolumeBuilder.ReparsePoint(junction));
        volume.AddFile(volume.AddLink(NtfsVolumeBuilder.Root, "OneDrive", oneDrive), "a.txt", 10);

        var tree = Scan(volume.Build()).Tree;
        Assert.Equal(FolderContent.Link, tree.Folders[tree.Folder("junction")].Content);
        Assert.Equal(FolderContent.Link, tree.Folders[tree.Folder("junction in a further record")].Content);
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
