using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ScreenSorter.Core.Settings;

namespace ScreenSorter.App;

/// <summary>
/// Edits a <see cref="SettingsEditModel"/>. Nothing is applied here: <see cref="SaveRequested"/> hands valid values to
/// the owner. Settings take effect on the restart that follows, because the services read them once at start.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsEditModel _model;

    /// <summary>Creates the window.</summary>
    /// <param name="model">The values to edit.</param>
    /// <param name="startWithWindows">Current state of the Start with Windows checkbox.</param>
    public SettingsWindow(SettingsEditModel model, bool startWithWindows)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        StartWithWindowsBox.IsChecked = startWithWindows;
    }

    /// <summary>Raised when the user saves valid values.</summary>
    public event EventHandler? SaveRequested;

    /// <summary>The state of the Start with Windows checkbox.</summary>
    public bool StartWithWindows => StartWithWindowsBox.IsChecked == true;

    /// <summary>Raised when the user asks for the guide.</summary>
    public event EventHandler? GuideRequested;

    /// <summary>Raised when the user asks to erase stored window titles. This acts at once; it is not part of saving.</summary>
    public event EventHandler? EraseWindowTitlesRequested;

    /// <summary>Shows the outcome of erasing window titles.</summary>
    /// <param name="message">One short sentence.</param>
    public void ShowEraseResult(string message) => EraseMessage.Text = message;

    private void OnEraseWindowTitles(object sender, RoutedEventArgs e) => EraseWindowTitlesRequested?.Invoke(this, EventArgs.Empty);

    private void OnOpenGuide(object sender, RoutedEventArgs e) => GuideRequested?.Invoke(this, EventArgs.Empty);

    private void OnSave(object sender, RoutedEventArgs e)
    {
        // A cell still in edit mode has not reached the model yet.
        foreach (var grid in new[] { RulesGrid, AliasesGrid, CategoriesGrid })
        {
            grid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);
            grid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);
        }

        var errors = SettingsValidator.Check(_model, new DiskPathProbe());
        ShowErrors(errors);
        if (errors.Count == 0)
            SaveRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ShowErrors(IReadOnlyList<SettingsError> errors)
    {
        Problems.Text = string.Join(Environment.NewLine, errors.Select(e => "• " + e.Message));
        ProblemStrip.Visibility = errors.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        ShowInline(WatchFoldersError, errors, nameof(SettingsEditModel.WatchFolders));
        ShowInline(SortedRootError, errors, nameof(SettingsEditModel.SortedRoot));
        ShowInline(ReviewFolderError, errors, nameof(SettingsEditModel.ReviewFolder));

        // Show the page of the first problem, so the user does not have to hunt for it.
        if (errors.Count > 0)
            Tabs.SelectedIndex = PageOf(errors[0].Field);
    }

    private static void ShowInline(TextBlock target, IReadOnlyList<SettingsError> errors, string field)
    {
        target.Text = string.Join(Environment.NewLine, errors.Where(e => e.Field == field).Select(e => e.Message));
        target.Visibility = target.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static int PageOf(string field) => field switch
    {
        nameof(SettingsEditModel.WatchFolders) or nameof(SettingsEditModel.SortedRoot) or nameof(SettingsEditModel.ReviewFolder) => 0,
        nameof(SettingsEditModel.Rules) => 1,
        nameof(SettingsEditModel.GameAliases) => 2,
        nameof(SettingsEditModel.WindowTitleDays) or nameof(SettingsEditModel.LogDays) => 4,
        _ => 3,
    };

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private void OnAddWatchFolder(object sender, RoutedEventArgs e)
    {
        if (PickFolder() is { } folder)
            _model.AddWatchFolder(folder);
    }

    private void OnRemoveWatchFolder(object sender, RoutedEventArgs e)
    {
        if (WatchFolderList.SelectedItem is string folder)
            _model.WatchFolders.Remove(folder);
    }

    private void OnBrowseSortedRoot(object sender, RoutedEventArgs e)
    {
        if (PickFolder() is { } folder)
            SortedRootBox.Text = folder;
    }

    private void OnAddRule(object sender, RoutedEventArgs e) => AddRow(RulesGrid, _model.Rules, new RuleRow());

    private void OnRemoveRule(object sender, RoutedEventArgs e) => RemoveSelectedRow(RulesGrid, _model.Rules);

    private void OnAddAlias(object sender, RoutedEventArgs e) => AddRow(AliasesGrid, _model.GameAliases, new AliasRow());

    private void OnRemoveAlias(object sender, RoutedEventArgs e) => RemoveSelectedRow(AliasesGrid, _model.GameAliases);

    private static void AddRow<T>(DataGrid grid, ICollection<T> rows, T row)
    {
        grid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);
        rows.Add(row);
        grid.SelectedItem = row;
        grid.ScrollIntoView(row);
        grid.CurrentCell = new DataGridCellInfo(row, grid.Columns[0]);
        grid.Focus();
        grid.BeginEdit();
    }

    private static void RemoveSelectedRow<T>(DataGrid grid, ICollection<T> rows)
    {
        // Cancel, not commit: a row in edit mode cannot be removed, and its edits are going away with it.
        grid.CancelEdit(DataGridEditingUnit.Row);
        if (grid.SelectedItem is T row)
            rows.Remove(row);
    }

    private void OnMoveRuleUp(object sender, RoutedEventArgs e) => MoveRule(-1);

    private void OnMoveRuleDown(object sender, RoutedEventArgs e) => MoveRule(1);

    private void MoveRule(int offset)
    {
        RulesGrid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);
        if (RulesGrid.SelectedItem is RuleRow rule && _model.MoveRule(rule, offset))
            RulesGrid.SelectedItem = rule;
    }

    private string? PickFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder" };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }
}
