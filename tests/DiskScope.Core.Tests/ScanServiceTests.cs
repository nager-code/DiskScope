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
        Assert.Equal("Failed on purpose", result.FasterWayFailed);
        Assert.Equal(1, progress.Files); // Not what the failed scanner had counted before
    }

    [Fact]
    public async Task Says_nothing_about_other_ways_when_the_first_one_works()
    {
        var result = await new ScanService([new FakeScanner(ScanMethod.MasterFileTable), new FakeScanner(ScanMethod.Folders)])
            .ScanAsync(".", new ScanProgress(), TestContext.Current.CancellationToken);
        Assert.Equal((ScanMethod.MasterFileTable, null), (result.Method, result.FasterWayFailed));
    }

    [Fact]
    public async Task A_mistake_in_a_scanner_is_a_failed_scan()
    {
        var broken = new FakeScanner(ScanMethod.MasterFileTable) { Error = new AggregateException(new InvalidOperationException("Out of range")) };

        var result = await new ScanService([broken, new FakeScanner(ScanMethod.Folders)]).ScanAsync(".", new ScanProgress(), TestContext.Current.CancellationToken);
        Assert.Contains("Out of range", result.FasterWayFailed);

        var ex = await Assert.ThrowsAsync<ScanFailedException>(() => new ScanService([broken]).ScanAsync(".", new ScanProgress(), TestContext.Current.CancellationToken));
        Assert.Contains("Out of range", ex.Message);
    }

    [Fact]
    public async Task A_cancelled_scan_does_not_go_on_with_the_next_scanner()
    {
        using var cancellation = new CancellationTokenSource();
        var cancelling = new FakeScanner(ScanMethod.MasterFileTable) { Error = new OperationCanceledException(), Before = cancellation.Cancel };
        var next = new FakeScanner(ScanMethod.Folders);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ScanService([cancelling, next]).ScanAsync(".", new ScanProgress(), cancellation.Token));
        Assert.Equal(0, next.Calls);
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
        public Exception? Error { get; init; }
        public Action? Before { get; init; }
        public int Calls { get; private set; }
        public ScanMethod Method => method;

        public bool CanScan(string path) => Able;

        public ScanOutcome Scan(string path, ScanProgress progress, CancellationToken cancellationToken)
        {
            Calls++;
            progress.Add(1, 0, 0);
            Before?.Invoke();
            if (Error is not null) throw Error;
            if (Fails) throw new ScanFailedException("Failed on purpose");
            return new ScanOutcome(TestTrees.Create(("a", 1)), 0);
        }
    }
}
