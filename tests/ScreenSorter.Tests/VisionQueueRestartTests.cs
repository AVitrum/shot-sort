using Microsoft.Extensions.Logging.Abstractions;
using ScreenSorter.Core.Configuration;
using ScreenSorter.Core.Examples;
using ScreenSorter.Core.Focus;
using ScreenSorter.Core.Models;
using ScreenSorter.Core.Rules;
using ScreenSorter.Core.Sorting;
using ScreenSorter.Core.Vision;
using ScreenSorter.Infrastructure.Files;
using ScreenSorter.Infrastructure.Imaging;
using ScreenSorter.Infrastructure.Intake;
using ScreenSorter.Infrastructure.Storage;
using static ScreenSorter.Tests.TestSupport;

namespace ScreenSorter.Tests;

/// <summary>
/// What survives an app restart for files waiting on the vision model. Each "run" builds new service
/// instances (queue, focus history, intake, SQLite log) over the same temp folder and database file.
/// </summary>
/// <remarks>
/// Today's behaviour: <see cref="VisionQueue"/> is only in memory, so a restart starts with an empty queue; the file
/// itself stays in the watch folder and the first rescan queues it again. The focus hint (window) is saved by file
/// hash in the <c>waiting_focus</c> table and read back when the file is queued again. Retention
/// (<see cref="PrivacyOptions.WindowTitleDays"/>) is applied to that table too.
/// </remarks>
public sealed class VisionQueueRestartTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private readonly TempFolder _temp = new();
    private readonly List<IntakeService> _services = [];

    public void Dispose()
    {
        foreach (var service in _services)
        {
            service.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
            service.Dispose();
        }
        _temp.Dispose();
    }

    private PathsOptions Paths() => new()
    {
        WatchFolders = [_temp.Path],
        SortedRoot = _temp.Path,
        ReviewFolder = "_Review",
        DatabasePath = Path.Combine(_temp.Path, "db", "test.db"),
    };

    /// <summary>One app run: everything in memory is new, the folder and database file are shared.</summary>
    private sealed record Run(IntakeService Intake, VisionQueue Queue, SqliteDecisionLog Log, FocusHistory Focus);

    private Run StartRun(int windowTitleDays = 30)
    {
        var options = Opt(Paths());
        var rules = Opt(DefaultRules());
        var thresholds = Opt(new ThresholdsOptions());
        var lmStudio = Opt(SortPipelineTests.LmStudio());
        var focus = new FocusHistory(Opt(new FocusOptions()), new FakeTime(DateTimeOffset.UtcNow.AddMinutes(-5)));
        var log = new SqliteDecisionLog(options, Opt(new PrivacyOptions { WindowTitleDays = windowTitleDays }));
        var store = new FileSystemScreenshotStore(Opt(new IntakeOptions { StabilityPollMilliseconds = 50, StabilityTimeoutSeconds = 5 }), TimeProvider.System);
        var embedder = new FakeEmbedder();
        var pipeline = new SortPipeline(store, focus,
            new RulesEngine(rules, new GameDetector(rules, new NoTitles(), new FixedCatalog())),
            new ExampleClassifier(embedder, new FakeExampleStore(), Opt(new ExamplesOptions()), thresholds, NullLogger<ExampleClassifier>.Instance),
            new WicImageInspector(), new NoVision(), new VisionMapper(lmStudio, rules, thresholds, options, new FixedCatalog()),
            log, options, thresholds, Opt(new BacklogOptions()),
            new BurstMemory(Opt(new BurstOptions())), embedder, Opt(new BurstOptions { Enabled = false }), lmStudio,
            TimeProvider.System, NullLogger<SortPipeline>.Instance);
        var queue = new VisionQueue();
        var intake = new IntakeService(pipeline, new SortActivity(), queue, options,
            Opt(new IntakeOptions { Extensions = [".png"], RescanIntervalSeconds = 3600, BatchQuietSeconds = 1 }), NullLogger<IntakeService>.Instance);
        _services.Add(intake);
        return new Run(intake, queue, log, focus);
    }

    private static async Task<bool> Eventually(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return true;
            await Task.Delay(50);
        }
        return condition();
    }

    /// <summary>First run: a screenshot taken in a window no rule knows is queued with that window as the hint.</summary>
    private async Task<(Run Run, string File)> QueueOneInFirstRun(int windowTitleDays = 30)
    {
        var run = StartRun(windowTitleDays);
        run.Focus.Record(Focus("unknown.exe", title: "Secret Level 3", at: DateTimeOffset.UtcNow.AddMinutes(-1)));
        var file = _temp.File("Screenshot 2026-10-31 210412.png");
        await run.Intake.StartAsync(CancellationToken.None);
        Assert.True(await Eventually(() => run.Queue.Count == 1));
        return (run, file);
    }

    private static async Task StopAsync(Run run) => await run.Intake.StopAsync(CancellationToken.None);

    [Fact]
    public async Task Restart_QueueItself_IsNotSaved_ButTheFileIsQueuedAgainByTheFirstRescan()
    {
        var (first, file) = await QueueOneInFirstRun();
        await StopAsync(first);

        var second = StartRun();
        Assert.Equal(0, second.Queue.Count);
        await second.Intake.StartAsync(CancellationToken.None);

        // Nothing was read from disk for the queue: the file simply was never moved, so the rescan finds it.
        Assert.True(File.Exists(file));
        Assert.True(await Eventually(() => second.Queue.Count == 1));
        Assert.Equal(file, (await second.Queue.DequeueAsync(CancellationToken.None)).Path);
    }

    [Fact]
    public async Task Restart_WindowHint_IsKeptByFileHash_AndReturnsWithTheRequeuedItem()
    {
        var (first, _) = await QueueOneInFirstRun();
        await StopAsync(first);

        // New run: the in-memory focus history is empty, so only the database can supply the hint.
        var second = StartRun();
        await second.Intake.StartAsync(CancellationToken.None);
        Assert.True(await Eventually(() => second.Queue.Count == 1));

        var focus = (await second.Queue.DequeueAsync(CancellationToken.None)).Focus;
        Assert.NotNull(focus);
        Assert.Equal("unknown.exe", focus.ProcessName);
        Assert.Equal("Secret Level 3", focus.WindowTitle);
    }

    [Fact]
    public async Task Restart_WindowHint_IsGone_AfterTheRetentionPassErasedIt()
    {
        var (first, _) = await QueueOneInFirstRun();
        await StopAsync(first);
        var erased = await first.Log.EraseFocusDetailsAsync(DateTimeOffset.UtcNow.AddDays(1), CancellationToken.None);
        Assert.True(erased > 0);

        var second = StartRun();
        await second.Intake.StartAsync(CancellationToken.None);
        Assert.True(await Eventually(() => second.Queue.Count == 1));

        // The file is still queued, but as a backlog file without a hint.
        Assert.Null((await second.Queue.DequeueAsync(CancellationToken.None)).Focus);
    }

    [Fact]
    public async Task Restart_WithWindowTitleDaysZero_KeepsTheProcessButNotTheTitle()
    {
        var (first, _) = await QueueOneInFirstRun(windowTitleDays: 0);
        await StopAsync(first);

        var second = StartRun(windowTitleDays: 0);
        await second.Intake.StartAsync(CancellationToken.None);
        Assert.True(await Eventually(() => second.Queue.Count == 1));

        var focus = (await second.Queue.DequeueAsync(CancellationToken.None)).Focus;
        Assert.NotNull(focus);
        Assert.Equal("unknown.exe", focus.ProcessName);
        Assert.Equal("", focus.WindowTitle);
    }

    private sealed class NoTitles : IGameTitleProvider
    {
        public string? TryGetTitle(string exePath) => null;
    }

    private sealed class NoVision : IVisionClassifier
    {
        public Task<VisionResult?> ClassifyAsync(string imagePath, FocusSnapshot? hint, CancellationToken ct) => Task.FromResult<VisionResult?>(null);

        public Task ReleaseModelAsync(CancellationToken ct) => Task.CompletedTask;
    }
}
