using ScreenSorter.Core.Models;

namespace ScreenSorter.Core.Sorting;

/// <summary>Which files the history page lists. The values follow the order of the page's filter list.</summary>
public enum HistoryFilter
{
    /// <summary>Every file.</summary>
    All = 0,

    /// <summary>Files that are still in the review folder.</summary>
    NeedsReview = 1,

    /// <summary>Files whose latest move was made by the app.</summary>
    PlacedByApp = 2,

    /// <summary>Files the user moved or sent back.</summary>
    PlacedByYou = 3,
}

/// <summary>What the history page shows: which items match, and what each change outcome tells the user.</summary>
public static class HistoryView
{
    /// <summary>Lists the items that match a filter and a search text, in their original order.</summary>
    /// <param name="items">The items to choose from.</param>
    /// <param name="filter">Which kind of item to keep.</param>
    /// <param name="search">Text the file name or folder must contain, any case; null or blank keeps all.</param>
    /// <param name="reviewFolder">Name of the review folder, compared without regard to case.</param>
    /// <returns>A new list; <paramref name="items"/> is not changed.</returns>
    public static IReadOnlyList<HistoryItem> Filter(IEnumerable<HistoryItem> items, HistoryFilter filter, string? search, string reviewFolder)
    {
        var text = search?.Trim() ?? "";
        return items.Where(item => Matches(item, filter, reviewFolder)
            && (text.Length == 0
                || item.FileName.Contains(text, StringComparison.OrdinalIgnoreCase)
                || item.Folder.Contains(text, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>Counts the files that wait in the review folder.</summary>
    /// <param name="items">The items to count.</param>
    /// <param name="reviewFolder">Name of the review folder, compared without regard to case.</param>
    /// <returns>How many items the "In review" filter shows.</returns>
    public static int CountInReview(IEnumerable<HistoryItem> items, string reviewFolder) =>
        items.Count(item => Matches(item, HistoryFilter.NeedsReview, reviewFolder));

    /// <summary>Lists the folders a reviewed file can go to with one click: the sub-folders of the sorted root.</summary>
    /// <param name="sortedRoot">The sorted root folder.</param>
    /// <param name="reviewFolder">Name of the review folder, which is left out.</param>
    /// <returns>Full folder paths in name order; empty when the root does not exist.</returns>
    public static IReadOnlyList<string> TargetFolders(string sortedRoot, string reviewFolder)
    {
        if (!Directory.Exists(sortedRoot))
            return [];
        return Directory.EnumerateDirectories(sortedRoot)
            .Where(dir => !string.Equals(Path.GetFileName(dir), reviewFolder, StringComparison.OrdinalIgnoreCase))
            .OrderBy(dir => Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Finds the item for a file, so a selection survives reloading the list.</summary>
    /// <param name="items">The reloaded items.</param>
    /// <param name="fileHash">Hash of the file that was selected; null when nothing was.</param>
    /// <returns>The item whose latest decision has that hash, or null.</returns>
    public static HistoryItem? FindSameFile(IEnumerable<HistoryItem> items, string? fileHash) =>
        fileHash is null ? null : items.FirstOrDefault(i => i.Decisions.Latest.FileHash == fileHash);

    /// <summary>Tells the user what came of undoing a move.</summary>
    /// <param name="result">The outcome from <see cref="DecisionHistory.UndoAsync"/>.</param>
    /// <returns>One sentence.</returns>
    public static string UndoMessage(HistoryChange result) => result switch
    {
        HistoryChange.Done => "Moved back. The app leaves it alone until you move it yourself.",
        HistoryChange.Missing => "The file is no longer in this folder.",
        HistoryChange.Changed => "A different file has this name now, so it was left alone.",
        HistoryChange.NotAllowed => "This one cannot be undone.",
        _ => "It could not be moved. It may be open in another app.",
    };

    /// <summary>Tells the user what came of moving a file to a folder they chose.</summary>
    /// <param name="result">The outcome from <see cref="DecisionHistory.MoveTo"/>.</param>
    /// <returns>One sentence.</returns>
    public static string MoveMessage(HistoryChange result) => result switch
    {
        HistoryChange.Done => "Moved. The app is learning from it, the same as when you drag a file.",
        HistoryChange.NotAllowed => "Choose a folder inside the sorted folders, not the top level or a folder elsewhere.",
        HistoryChange.Missing => "The file is no longer in this folder.",
        _ => "It could not be moved. It may be open in another app.",
    };

    /// <summary>Tells the user what a batch move or batch undo did, naming each file that did not move.</summary>
    /// <param name="result">The outcome of the batch.</param>
    /// <param name="undo">True for a batch undo, false for a batch move.</param>
    /// <returns>A summary line, then one line per failure.</returns>
    public static string BatchMessage(BatchResult result, bool undo)
    {
        var verb = undo ? "Moved back" : "Moved";
        var total = result.Files.Count;
        var summary = result.Failures.Count == 0
            ? $"{verb} {result.Moved} {(result.Moved == 1 ? "screenshot" : "screenshots")}."
            : $"{verb} {result.Moved} of {total}. {result.Failures.Count} could not be moved:";
        var lines = result.Failures.Select(f => $"{f.FileName}: {FailureReason(f.Result)}");
        return string.Join(Environment.NewLine, new[] { summary }.Concat(lines));
    }

    /// <summary>Says what the Move to buttons will act on.</summary>
    /// <param name="selected">How many rows are selected.</param>
    /// <returns>A caption for the selection; empty when fewer than two rows are selected.</returns>
    public static string SelectionSummary(int selected) =>
        selected < 2 ? "" : $"{selected} screenshots selected. Move to puts them all in one folder.";

    private static string FailureReason(HistoryChange result) => result switch
    {
        HistoryChange.Missing => "no longer in this folder",
        HistoryChange.NotAllowed => "folder not allowed",
        _ => "could not be moved, it may be open in another app",
    };

    private static bool Matches(HistoryItem item, HistoryFilter filter, string reviewFolder) => filter switch
    {
        // Still in review: a file the user already took out of the folder needs nothing more.
        HistoryFilter.NeedsReview => item.FileExists
            && string.Equals(item.Decisions.Latest.Classification.Category, reviewFolder, StringComparison.OrdinalIgnoreCase),
        HistoryFilter.PlacedByApp => item.Stage is not (DecisionStage.UserCorrection or DecisionStage.Undone),
        HistoryFilter.PlacedByYou => item.Stage is DecisionStage.UserCorrection or DecisionStage.Undone,
        _ => true,
    };
}
