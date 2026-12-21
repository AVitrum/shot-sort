using ScreenSorter.Infrastructure.Intake;

namespace ScreenSorter.Tests.EndToEnd;

/// <summary>A folder watcher factory whose watchers raise only what the test tells them to; no disk events.</summary>
internal sealed class FakeFolderWatcherFactory : IFolderWatcherFactory
{
    private readonly List<FakeFolderWatcher> _watchers = [];

    /// <summary>The folders a watcher was created for, in order.</summary>
    public IReadOnlyList<string> Folders
    {
        get { lock (_watchers) return _watchers.Select(w => w.Folder).ToList(); }
    }

    /// <summary>The watchers that were started.</summary>
    public IReadOnlyList<FakeFolderWatcher> Started
    {
        get { lock (_watchers) return _watchers.Where(w => w.IsStarted).ToList(); }
    }

    public IFolderWatcher Create(string folder)
    {
        var watcher = new FakeFolderWatcher(folder);
        lock (_watchers)
            _watchers.Add(watcher);
        return watcher;
    }
}

internal sealed class FakeFolderWatcher(string folder) : IFolderWatcher
{
    public string Folder { get; } = folder;

    public bool IsStarted { get; private set; }

    public event Action<string>? FileAppeared;

    public event Action<Exception>? Failed;

    public void Start() => IsStarted = true;

    /// <summary>Pretends the file system reported a new file.</summary>
    public void Appear(string path) => FileAppeared?.Invoke(path);

    /// <summary>Pretends the watcher's buffer overflowed.</summary>
    public void Fail(Exception error) => Failed?.Invoke(error);

    public void Dispose() { }
}
