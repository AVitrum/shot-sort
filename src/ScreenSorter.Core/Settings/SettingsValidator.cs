using System.Globalization;
using ScreenSorter.Core.Vision;

namespace ScreenSorter.Core.Settings;

/// <summary>One problem found in the settings, tied to the field that has it.</summary>
/// <param name="Field">The <see cref="SettingsEditModel"/> property the problem belongs to, for example <c>SortedRoot</c>.</param>
/// <param name="Message">A sentence the user can act on.</param>
public sealed record SettingsError(string Field, string Message);

/// <summary>What the validator needs to know about the file system. Faked in tests.</summary>
public interface IPathProbe
{
    /// <summary>Whether a folder exists.</summary>
    /// <param name="path">A full path.</param>
    /// <returns>True when it is an existing folder.</returns>
    bool DirectoryExists(string path);

    /// <summary>Whether a file exists.</summary>
    /// <param name="path">A full path.</param>
    /// <returns>True when it is an existing file.</returns>
    bool FileExists(string path);
}

/// <summary>The real file system.</summary>
public sealed class DiskPathProbe : IPathProbe
{
    /// <inheritdoc />
    public bool DirectoryExists(string path) => Directory.Exists(path);

    /// <inheritdoc />
    public bool FileExists(string path) => File.Exists(path);
}

/// <summary>
/// Checks a <see cref="SettingsEditModel"/> before it is saved. Pure apart from the optional <see cref="IPathProbe"/>.
/// A watch folder or sorted root that does not exist yet is accepted, because the app creates it; one that cannot
/// exist (relative, bad characters, missing drive, a file in the way) is not.
/// </summary>
public static class SettingsValidator
{
    /// <summary>Checks all values.</summary>
    /// <param name="model">The values to check.</param>
    /// <param name="probe">File system to consult for paths, or null to check only how a path is written.</param>
    /// <returns>The problems in the order the fields appear; empty when the model can be saved.</returns>
    public static IReadOnlyList<SettingsError> Check(SettingsEditModel model, IPathProbe? probe = null)
    {
        var errors = new List<SettingsError>();
        void Add(string field, string message) => errors.Add(new SettingsError(field, message));

        var folders = model.WatchFolders.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
        if (folders.Count == 0)
            Add(nameof(SettingsEditModel.WatchFolders), "Add at least one watch folder.");
        foreach (var folder in folders)
        {
            if (PathProblem(folder, probe) is { } problem)
                Add(nameof(SettingsEditModel.WatchFolders), $"Watch folder \"{folder.Trim()}\" {problem}");
        }

        if (string.IsNullOrWhiteSpace(model.SortedRoot))
            Add(nameof(SettingsEditModel.SortedRoot), "Choose the folder for sorted screenshots.");
        else if (PathProblem(model.SortedRoot, probe) is { } rootProblem)
            Add(nameof(SettingsEditModel.SortedRoot), $"The folder for sorted screenshots {rootProblem}");

        if (!SettingsEditModel.IsFolderName(model.ReviewFolder))
            Add(nameof(SettingsEditModel.ReviewFolder), "The review folder must be a plain folder name.");

        foreach (var rule in model.ActiveRules())
        {
            if (SettingsEditModel.Split(rule.Processes).Count == 0)
                Add(nameof(SettingsEditModel.Rules), $"Rule for \"{rule.Target}\" needs at least one process.");
            if (!SettingsEditModel.IsTarget(rule.Target))
                Add(nameof(SettingsEditModel.Rules), $"Rule for \"{rule.Processes}\" needs a target like Code or Chat/Discord.");
        }

        var aliases = model.GameAliases.Where(a => !SettingsEditModel.IsBlank(a.Key, a.Title)).ToList();
        if (aliases.Any(a => SettingsEditModel.IsBlank(a.Key) || SettingsEditModel.IsBlank(a.Title)))
            Add(nameof(SettingsEditModel.GameAliases), "Every game alias needs both a name and a title.");
        foreach (var duplicate in aliases.Where(a => !SettingsEditModel.IsBlank(a.Key))
                     .GroupBy(a => a.Key.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            Add(nameof(SettingsEditModel.GameAliases), $"Game alias \"{duplicate.Key}\" appears more than once.");

        foreach (var category in model.Categories.Where(c => !SettingsEditModel.IsFolderName(c.Folder)))
            Add(nameof(SettingsEditModel.Categories), $"Category \"{category.Key}\" needs a plain folder name.");

        CheckRange(errors, nameof(SettingsEditModel.ExampleSimilarity), model.ExampleSimilarity, "Example similarity", 0, 1);
        CheckRange(errors, nameof(SettingsEditModel.ExampleAgreement), model.ExampleAgreement, "Example agreement", 0, 1);
        CheckRange(errors, nameof(SettingsEditModel.VisionConfidence), model.VisionConfidence, "Vision confidence", 0, 1);
        CheckRange(errors, nameof(SettingsEditModel.NoInputMinutes), model.NoInputMinutes, "Minutes without input", 0, 1440);
        CheckRange(errors, nameof(SettingsEditModel.MaxGpuUtilPercent), model.MaxGpuUtilPercent, "Maximum GPU load", 0, 100);
        CheckRange(errors, nameof(SettingsEditModel.WindowTitleDays), model.WindowTitleDays, "Days to keep window titles", 0, 3650);
        CheckRange(errors, nameof(SettingsEditModel.LogDays), model.LogDays, "Days to keep logs", 1, 3650);

        if (LmStudioAddress.Problem(model.LmStudioUrl, model.LmStudioAllowRemote) is { } addressProblem)
            Add(nameof(SettingsEditModel.LmStudioUrl), addressProblem);
        if (string.IsNullOrWhiteSpace(model.LmStudioModel))
            Add(nameof(SettingsEditModel.LmStudioModel), "Enter the LM Studio model name.");

        return errors;
    }

    /// <summary>Says why a configured folder cannot be used, finishing the sentence "this folder ...".</summary>
    private static string? PathProblem(string configured, IPathProbe? probe)
    {
        // Environment variables are expanded the way the app expands them when it reads the setting.
        var expanded = Environment.ExpandEnvironmentVariables(configured.Trim());
        if (expanded.IndexOfAny([.. Path.GetInvalidPathChars(), '*', '?']) >= 0)
            return "contains characters a folder name cannot have.";
        if (!Path.IsPathFullyQualified(expanded))
            return "is not a full path such as D:\\Screenshots.";

        string full;
        try
        {
            full = Path.GetFullPath(expanded);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // The caller shows this text next to the field, so the error is reported, not lost.
            return "is not a valid path.";
        }

        if (probe is null)
            return null;
        if (probe.FileExists(full))
            return "is a file, not a folder.";
        if (Path.GetPathRoot(full) is { Length: > 0 } root && !probe.DirectoryExists(root))
            return $"is on a drive that is not available ({root}).";
        return null;
    }

    // Accepts a decimal comma too: this is typed by hand on machines with any locale.
    private static void CheckRange(List<SettingsError> errors, string field, string? text, string label, double min, double max)
    {
        if (!double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || !double.IsFinite(value) || value < min || value > max)
        {
            errors.Add(new SettingsError(field,
                $"{label} must be a number from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}."));
        }
    }
}
