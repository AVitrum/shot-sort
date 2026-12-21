namespace ScreenSorter.Infrastructure.Intake;

/// <summary>Reports files that appear in the top level of one folder.</summary>
public interface IFolderWatcher : IDisposable
{
    /// <summary>Raised with the full path of a file that was created in, or renamed into, the folder.</summary>
    event Action<string>? FileAppeared;

    /// <summary>Raised when the watcher may have missed events (for example its buffer overflowed).</summary>
    event Action<Exception>? Failed;

    /// <summary>Begins raising events.</summary>
    void Start();
}

/// <summary>Creates <see cref="IFolderWatcher"/>s; replaced in tests so intake can run without disk events.</summary>
public interface IFolderWatcherFactory
{
    /// <summary>Creates a watcher for the top level of <paramref name="folder"/>; it raises nothing until started.</summary>
    /// <param name="folder">An existing folder.</param>
    IFolderWatcher Create(string folder);
}

/// <summary>The real watcher: a <see cref="FileSystemWatcher"/> on the top level of the folder.</summary>
public sealed class FileSystemFolderWatcherFactory : IFolderWatcherFactory
{
    /// <inheritdoc />
    public IFolderWatcher Create(string folder) => new Watcher(folder);

    private sealed class Watcher : IFolderWatcher
    {
        private readonly FileSystemWatcher _watcher;

        public Watcher(string folder)
        {
            // Subfolders are excluded because the category folders live inside the watch folder.
            _watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                InternalBufferSize = 64 * 1024,
            };
            _watcher.Created += (_, e) => FileAppeared?.Invoke(e.FullPath);
            _watcher.Renamed += (_, e) => FileAppeared?.Invoke(e.FullPath);
            _watcher.Error += (_, e) => Failed?.Invoke(e.GetException());
        }

        public event Action<string>? FileAppeared;

        public event Action<Exception>? Failed;

        public void Start() => _watcher.EnableRaisingEvents = true;

        public void Dispose() => _watcher.Dispose();
    }
}
