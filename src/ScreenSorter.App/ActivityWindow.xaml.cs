using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Extensions.Options;
using Microsoft.Win32;
using ScreenSorter.Core.Configuration;
using ScreenSorter.Core.Sorting;
using ScreenSorter.Infrastructure.Status;
using ScreenSorter.Infrastructure.Updates;
// The window has a list box named HistoryFilter, which hides the type of the same name.
using HistoryKind = ScreenSorter.Core.Sorting.HistoryFilter;

namespace ScreenSorter.App;

/// <summary>
/// Shows what the app is doing and has done: whether its helpers run, where each screenshot went and why, and how
/// often the user disagreed. The history page can undo a move or correct it; everything else only reads.
/// </summary>
public partial class ActivityWindow : Window
{
    private const int HistoryLimit = 2000;
    private const int PreviewWidth = 520;
    // The correction watcher waits for the file to settle before it learns from a move, then renames it.
    private const int SecondsAfterSettling = 2;

    private readonly StatusMonitor _monitor;
    private readonly UpdateService _updates;
    private readonly DecisionHistory _history;
    private readonly IDecisionLog _log;
    private readonly string _reviewFolder;
    private readonly string _sortedRoot;
    private readonly TimeSpan _learningDelay;
    private IReadOnlyList<HistoryItem> _items = [];
    private int _previewRequest;

    // The newest batch move, kept so one click can undo it; it is gone once the window closes.
    private BatchResult? _lastBatch;

    /// <summary>Creates the window and follows the status monitor until it closes.</summary>
    /// <param name="monitor">Source of the status page.</param>
    /// <param name="history">Source of the history page.</param>
    /// <param name="log">Source of the accuracy page.</param>
    /// <param name="paths">Folder settings.</param>
    /// <param name="corrections">How long a moved file takes to be learned.</param>
    /// <param name="updates">Looks for and holds new versions for the update buttons.</param>
    public ActivityWindow(StatusMonitor monitor, DecisionHistory history, IDecisionLog log, IOptions<PathsOptions> paths, IOptions<CorrectionsOptions> corrections,
        UpdateService updates)
    {
        InitializeComponent();
        _monitor = monitor;
        _updates = updates;
        _history = history;
        _log = log;
        _reviewFolder = paths.Value.ReviewFolder;
        _sortedRoot = PathsOptions.Expand(paths.Value.SortedRoot);
        _learningDelay = TimeSpan.FromSeconds(corrections.Value.SettleSeconds + SecondsAfterSettling);

        var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        VersionText.Text = $"ScreenSorter {version.Split('+')[0]}";

        ShowUpdate(_updates.Current);
        ShowStatus();
        _monitor.Changed += OnStatusChanged;
        Closed += (_, _) => _monitor.Changed -= OnStatusChanged;
        Tabs.SelectionChanged += OnPageChanged;
    }

    /// <summary>Brings the status page to the front.</summary>
    public void ShowStatusPage() => Tabs.SelectedItem = StatusTab;

    /// <summary>Brings the history page to the front.</summary>
    public void ShowHistoryPage() => Tabs.SelectedItem = HistoryTab;

    /// <summary>
    /// Raised on the UI thread with the path of a verified installer when the user picks "Install and restart". The
    /// handler closes the app and runs it.
    /// </summary>
    public event EventHandler<string>? InstallUpdateRequested;

    /// <summary>
    /// Brings the status page to the front and looks for a new version, as "Check for updates" does. Does nothing while
    /// a look runs or in a copy that was not installed. Never throws: a failed look is shown on the page.
    /// </summary>
    /// <returns>Completes when the result is shown.</returns>
    public async Task CheckForUpdatesAsync()
    {
        ShowStatusPage();
        if (!CheckUpdatesButton.IsEnabled)
            return;
        CheckUpdatesButton.IsEnabled = false;
        InstallUpdateButton.Visibility = Visibility.Collapsed;
        UpdateText.Text = "Checking...";
        try
        {
            ShowUpdate(await _updates.CheckNowAsync(CancellationToken.None));
            await _monitor.RefreshAsync(CancellationToken.None);
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = _updates.IsInstalled;
        }
    }

    private async void OnCheckForUpdates(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync();

    private void ShowUpdate(UpdateCheckResult result)
    {
        UpdateText.Text = result.Message;
        CheckUpdatesButton.IsEnabled = result.Outcome != UpdateCheckOutcome.NotInstalled;
        InstallUpdateButton.Visibility = result.Outcome == UpdateCheckOutcome.Ready ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnInstallUpdate(object sender, RoutedEventArgs e)
    {
        if (_updates.WaitingSetup is { } setup)
            InstallUpdateRequested?.Invoke(this, setup);
    }

    private async void OnPageChanged(object sender, SelectionChangedEventArgs e)
    {
        // Selection events from the grids and the filter inside a page bubble up to here.
        if (e.OriginalSource != Tabs)
            return;
        if (Tabs.SelectedItem == HistoryTab)
            await LoadHistoryAsync();
        else if (Tabs.SelectedItem == AccuracyTab)
            await LoadAccuracyAsync();
    }

    private void OnStatusChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(ShowStatus);

    private void ShowStatus() => StatusList.ItemsSource = _monitor.Latest;

    private async void OnCheckNow(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.IsEnabled = false;
        try
        {
            await _monitor.RefreshAsync(CancellationToken.None);
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private void OnCopyCommand(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is string command)
            Clipboard.SetText(command);
    }

    private async Task LoadHistoryAsync()
    {
        var selected = (HistoryGrid.SelectedItem as HistoryItem)?.Decisions.Latest.FileHash;
        _items = await Task.Run(() => _history.ListAsync(HistoryLimit, CancellationToken.None));
        ApplyHistoryFilter();
        if (HistoryView.FindSameFile(HistoryGrid.Items.OfType<HistoryItem>(), selected) is { } same)
            HistoryGrid.SelectedItem = same;
    }

    private void ApplyHistoryFilter()
    {
        var kind = (HistoryKind)HistoryFilter.SelectedIndex;
        HistoryGrid.ItemsSource = HistoryView.Filter(_items, kind, HistorySearch.Text, _reviewFolder);

        var inReview = kind == HistoryKind.NeedsReview;
        RowMoveColumn.Visibility = inReview ? Visibility.Visible : Visibility.Collapsed;
        ReviewBar.Visibility = inReview ? Visibility.Visible : Visibility.Collapsed;
        var waiting = HistoryView.CountInReview(_items, _reviewFolder);
        ReviewCount.Text = waiting == 0
            ? "Nothing is waiting for review."
            : $"{waiting} {(waiting == 1 ? "screenshot is" : "screenshots are")} waiting for a folder.";
    }

    private void OnRowMoveTo(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: HistoryItem item } button)
            return;
        // A row that is part of the selection moves with the rest; any other row is a single move.
        if (!HistoryGrid.SelectedItems.Contains(item))
            HistoryGrid.SelectedItem = item;
        var chosen = HistoryGrid.SelectedItems.OfType<HistoryItem>().ToList();

        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var folder in HistoryView.TargetFolders(_sortedRoot, _reviewFolder))
        {
            var target = folder;
            var entry = new MenuItem { Header = Path.GetFileName(target) };
            entry.Click += async (_, _) => await MoveSelectedAsync(chosen, target);
            menu.Items.Add(entry);
        }
        if (menu.Items.Count > 0)
            menu.Items.Add(new Separator());
        var other = new MenuItem { Header = "Other folder..." };
        other.Click += async (_, _) => await ChooseFolderAndMoveAsync(chosen);
        menu.Items.Add(other);
        menu.IsOpen = true;
    }

    private async void OnRefreshHistory(object sender, RoutedEventArgs e) => await LoadHistoryAsync();

    private void OnHistoryFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded)
            ApplyHistoryFilter();
    }

    private void OnHistorySearchChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
            ApplyHistoryFilter();
    }

    private void OnHistorySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        HistoryMessage.Text = HistoryView.SelectionSummary(HistoryGrid.SelectedItems.Count);
        if (HistoryGrid.SelectedItem is not HistoryItem item)
        {
            HistoryDetails.Visibility = Visibility.Collapsed;
            HistoryPreview.Source = null;
            return;
        }

        HistoryDetails.Visibility = Visibility.Visible;
        HistoryName.Text = item.FileName;
        HistoryWhy.Text = item.Why;
        HistoryMissing.Visibility = item.FileExists ? Visibility.Collapsed : Visibility.Visible;
        UndoButton.IsEnabled = item.CanUndo;
        MoveButton.IsEnabled = item.FileExists;
        ShowButton.IsEnabled = item.FileExists;
        _ = ShowPreviewAsync(item);
    }

    private async Task ShowPreviewAsync(HistoryItem item)
    {
        var request = ++_previewRequest;
        HistoryPreview.Source = null;
        if (!item.FileExists)
            return;

        var image = await Task.Run(() => LoadPreview(item.Path));
        // A newer selection may have finished first.
        if (request == _previewRequest)
            HistoryPreview.Source = image;
    }

    private static BitmapImage? LoadPreview(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = PreviewWidth;
            // OnLoad reads the file now and releases it; otherwise the preview would keep the user from moving it.
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            // The file was moved, deleted or is not an image; the row simply shows no preview.
            return null;
        }
    }

    private async void OnUndo(object sender, RoutedEventArgs e)
    {
        if (HistoryGrid.SelectedItem is not HistoryItem item)
            return;
        var result = await _history.UndoAsync(item, CancellationToken.None);
        await LoadHistoryAsync();
        HistoryMessage.Text = HistoryView.UndoMessage(result);
    }

    private async void OnMoveTo(object sender, RoutedEventArgs e)
    {
        var chosen = HistoryGrid.SelectedItems.OfType<HistoryItem>().ToList();
        if (chosen.Count > 0)
            await ChooseFolderAndMoveAsync(chosen);
    }

    private void OnSelectAll(object sender, RoutedEventArgs e) => HistoryGrid.SelectAll();

    private async Task ChooseFolderAndMoveAsync(IReadOnlyList<HistoryItem> chosen)
    {
        var dialog = new OpenFolderDialog { Title = "Move the screenshot to", InitialDirectory = _sortedRoot };
        if (dialog.ShowDialog(this) == true)
            await MoveSelectedAsync(chosen, dialog.FolderName);
    }

    private async Task MoveSelectedAsync(IReadOnlyList<HistoryItem> chosen, string folder)
    {
        if (chosen.Count == 1)
        {
            await MoveAsync(chosen[0], folder);
            return;
        }

        var result = _history.MoveMany(chosen, folder);
        _lastBatch = result.Moved > 0 ? result : null;
        await LoadHistoryAsync();
        UndoBatchButton.Visibility = _lastBatch is null ? Visibility.Collapsed : Visibility.Visible;
        HistoryMessage.Text = HistoryView.BatchMessage(result, undo: false);
        if (result.Moved > 0)
            ReloadAfterLearning();
    }

    private async void OnUndoBatch(object sender, RoutedEventArgs e)
    {
        if (_lastBatch is null)
            return;
        var result = _history.UndoBatch(_lastBatch);
        // Files that failed to move back stay where they are; the batch is over either way.
        _lastBatch = null;
        UndoBatchButton.Visibility = Visibility.Collapsed;
        await LoadHistoryAsync();
        HistoryMessage.Text = HistoryView.BatchMessage(result, undo: true);
        ReloadAfterLearning();
    }

    private void ReloadAfterLearning()
    {
        // The log changes only when the watcher has learned from the move.
        var timer = new DispatcherTimer { Interval = _learningDelay };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            await LoadHistoryAsync();
        };
        timer.Start();
    }

    private async Task MoveAsync(HistoryItem item, string folder)
    {
        var result = _history.MoveTo(item, folder);
        var message = HistoryView.MoveMessage(result);
        HistoryMessage.Text = message;
        if (result != HistoryChange.Done)
            return;

        await LoadHistoryAsync();
        HistoryMessage.Text = message;
        // The log changes only when the watcher has learned from the move.
        var timer = new DispatcherTimer { Interval = _learningDelay };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            await LoadHistoryAsync();
        };
        timer.Start();
    }

    private void OnShowInFolder(object sender, RoutedEventArgs e)
    {
        if (HistoryGrid.SelectedItem is HistoryItem item && File.Exists(item.Path))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.Path}\"") { UseShellExecute = true });
    }

    private async Task LoadAccuracyAsync()
    {
        var facts = await Task.Run(() => _log.ListFactsAsync(CancellationToken.None));
        var report = AccuracyReport.Build(facts, _reviewFolder);
        AccuracyGrid.ItemsSource = AccuracyView.Rows(report);
        CorrectionsGrid.ItemsSource = report.Corrections;
        ReviewedText.Text = AccuracyView.ReviewedSentence(report.ReviewedByUser);
    }
}
