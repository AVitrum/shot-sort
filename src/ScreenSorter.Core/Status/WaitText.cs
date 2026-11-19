namespace ScreenSorter.Core.Status;

/// <summary>
/// The words the Status page uses to say why screenshots or a downloaded update wait. Turns the short reasons of
/// <see cref="Idle.IdleStatus"/> and the updater into plain sentences.
/// </summary>
public static class WaitText
{
    /// <summary>Turns a short wait reason into a phrase that reads after "because" or a colon.</summary>
    /// <param name="reason">
    /// A reason as the idle check or the updater gives it: "fullscreen app", "input 1.5 min ago", "GPU 85%",
    /// "sorting stopped" or "files waiting".
    /// </param>
    /// <returns>A short phrase without a final period. An unknown reason is returned as it is.</returns>
    public static string Phrase(string reason)
    {
        if (reason == "fullscreen app")
            return "a fullscreen app is in front";
        if (reason == "sorting stopped")
            return "sorting is paused";
        if (reason == "files waiting")
            return "screenshots are still waiting to be sorted";
        if (reason.StartsWith("input ", StringComparison.Ordinal))
        {
            var ago = reason["input ".Length..];
            return ago.EndsWith(" ago", StringComparison.Ordinal) ? $"you used the keyboard or mouse {ago}" : "you used the keyboard or mouse a moment ago";
        }
        if (reason.StartsWith("GPU ", StringComparison.Ordinal))
            return $"the GPU is busy ({reason["GPU ".Length..]})";
        return reason;
    }

    /// <summary>Says that screenshots wait for the vision model and why the PC does not count as idle.</summary>
    /// <param name="files">Short count, such as "2 screenshots wait".</param>
    /// <param name="reason">The idle check's reason, see <see cref="Phrase"/>.</param>
    /// <returns>One or two short sentences.</returns>
    public static string FilesWaiting(string files, string reason) =>
        $"{files} for the vision model. The PC is not idle: {Phrase(reason)}.";

    /// <summary>Says that an update is downloaded and when it installs, and why it waits right now.</summary>
    /// <param name="version">The downloaded version.</param>
    /// <param name="reason">The updater's wait reason, or <see langword="null"/> when this is a good moment.</param>
    /// <returns>One or two short sentences.</returns>
    public static string UpdateReady(string version, string? reason)
    {
        var text = $"Version {version} is ready and installs when the PC is idle, or now with Install and restart.";
        return reason is null ? text : $"{text} It waits now: {Phrase(reason)}.";
    }
}
