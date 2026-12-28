using DiskScope.Core.Scanning;

namespace DiskScope.Core.Tests;

public sealed class ScanServiceTests
{
    [Fact]
    public async Task Takes_the_first_scanner_that_can_and_does()
    {
        var unable = new FakeScanner(ScanMethod.MasterFileTable) { Able = false };
        var failing = new FakeScanner(ScanMethod.MasterFileTable) { Fails = true };
        var working = new FakeScanner(ScanMethod.Folders);
        var progress = new ScanProgress();

        var result = await new ScanService([unable, failing, working]).ScanAsync(".", progress, TestContext.Current.CancellationToken);

        Assert.Equal((0, 1, 1), (unable.Calls, failing.Calls, working.Calls));
        Assert.Equal(ScanMethod.Folders, result.Method);
        Assert.Equal(1, progress.Files); // Not what the failed scanner had counted before
    }

    [Fact]
    public async Task Reports_when_no_scanner_works()
    {
        var service = new ScanService([new FakeScanner(ScanMethod.Folders) { Fails = true }]);
        var ex = await Assert.ThrowsAsync<ScanFailedException>(() => service.ScanAsync(".", new ScanProgress(), TestContext.Current.CancellationToken));
        Assert.Equal("Failed on purpose", ex.Message);
    }

    private sealed class FakeScanner(ScanMethod method) : IFileSystemScanner
    {
        public bool Able { get; init; } = true;
        public bool Fails { get; init; }
        public int Calls { get; private set; }
        public ScanMethod Method => method;

        public bool CanScan(string path) => Able;

        public ScanOutcome Scan(string path, ScanProgress progress, CancellationToken cancellationToken)
        {
            Calls++;
            progress.Add(1, 0, 0);
            if (Fails) throw new ScanFailedException("Failed on purpose");
            return new ScanOutcome(TestTrees.Create(("a", 1)), 0);
        }
    }
}
