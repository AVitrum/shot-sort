using Microsoft.Extensions.Logging.Abstractions;
using ScreenSorter.Core.Configuration;
using ScreenSorter.Core.Examples;
using ScreenSorter.Core.Models;
using ScreenSorter.Core.Sorting;
using ScreenSorter.Infrastructure.Corrections;
using ScreenSorter.Infrastructure.Files;
using ScreenSorter.Infrastructure.Storage;
using static ScreenSorter.Tests.TestSupport;

namespace ScreenSorter.Tests;

/// <summary>
/// The embedder is the only thing that loads CLIP, so its call count is the load count. The watcher's periodic rescan
/// must not call it unless a file needs an example.
/// </summary>
public sealed class ClipLoadOnDemandTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly FakeEmbedder _embedder = new();
    private readonly FakeExampleStore _examples = new();
    private readonly SqliteDecisionLog _log;
    private readonly FileSystemScreenshotStore _files;
    private readonly CorrectionWatcher _watcher;

    public ClipLoadOnDemandTests()
    {
        var paths = Opt(new PathsOptions
        {
            SortedRoot = _temp.Path,
            ReviewFolder = "_Review",
            DatabasePath = Path.Combine(_temp.Path, "db", "test.db"),
        });
        _log = new SqliteDecisionLog(paths, Opt(new PrivacyOptions()));
        _files = new FileSystemScreenshotStore(Opt(new IntakeOptions { StabilityPollMilliseconds = 50, StabilityTimeoutSeconds = 5 }), TimeProvider.System);
        var corrections = Opt(new CorrectionsOptions { SettleSeconds = 0, RescanMinutes = 60 });
        var processor = new CorrectionProcessor(_files, _log, _embedder, _examples, paths, corrections, TimeProvider.System, NullLogger<CorrectionProcessor>.Instance);
        var rebuilder = new ExampleRebuilder(_log, _examples, _embedder, _files, paths, NullLogger<ExampleRebuilder>.Instance);
        _watcher = new CorrectionWatcher(processor, rebuilder, _log, new SortActivity(), paths,
            Opt(new IntakeOptions()), corrections, TimeProvider.System, NullLogger<CorrectionWatcher>.Instance);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Rescan_WithNothingChanged_DoesNotEmbed()
    {
        // Known to the log and already an example: nothing to learn, nothing to restore.
        var path = PlaceInFolder(@"Games\Hades", seed: 1);
        var hash = await _files.ComputeHashAsync(path, CancellationToken.None);
        await _log.RecordAsync(new SortRecord(@"C:\old.png", path, hash,
            new Classification("Games", "Hades", "Hades", 1, DecisionStage.UserCorrection), Focus("x.exe"), T0), CancellationToken.None);
        _examples.Stored[hash] = new Example(hash, "Games", "Hades", Example.UserSource, T0);

        await RunRescansAsync();

        Assert.Equal(0, _embedder.Calls);
    }

    [Fact]
    public async Task Rescan_WithNewFile_EmbedsOnce()
    {
        PlaceInFolder(@"Games\Deadlock", seed: 2);

        await RunRescansAsync(until: () => _examples.Stored.Count == 1);

        Assert.Equal(1, _embedder.Calls);
        Assert.Single(_examples.Stored);
    }

    [Fact]
    public async Task Rescan_WithMissingExample_RestoresItWithOneEmbed()
    {
        var path = PlaceInFolder(@"Games\Hades", seed: 3);
        var hash = await _files.ComputeHashAsync(path, CancellationToken.None);
        await _log.RecordAsync(new SortRecord(@"C:\old.png", path, hash,
            new Classification("Games", "Hades", "Hades", 1, DecisionStage.UserCorrection), Focus("x.exe"), T0), CancellationToken.None);

        await RunRescansAsync(until: () => _examples.Stored.Count == 1);

        Assert.Equal(1, _embedder.Calls);
    }

    private string PlaceInFolder(string relativeFolder, int seed)
    {
        var folder = Path.Combine(_temp.Path, relativeFolder);
        Directory.CreateDirectory(folder);
        var source = _temp.File(Guid.NewGuid().ToString("N") + ".png", seed);
        var target = Path.Combine(folder, "shot.png");
        File.Move(source, target);
        return target;
    }

    // The first tick runs the rescan; staying a little longer lets any extra embed show up before the count is read.
    private async Task RunRescansAsync(Func<bool>? until = null)
    {
        await _watcher.StartAsync(CancellationToken.None);
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (until is not null && !until() && DateTime.UtcNow < deadline)
                await Task.Delay(100);
            await Task.Delay(2500);
        }
        finally
        {
            await _watcher.StopAsync(CancellationToken.None);
        }
    }
}
