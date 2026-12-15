using Microsoft.Win32;

namespace ScreenSorter.Infrastructure.Win32;

/// <summary>The colour scheme the windows are drawn in.</summary>
public enum AppTheme
{
    /// <summary>Dark text on light surfaces.</summary>
    Light,

    /// <summary>Light text on dark surfaces.</summary>
    Dark,
}

/// <summary>
/// Chooses the light or dark scheme from the Windows "apps use light/dark" setting and reports when it changes.
/// The registry read is a delegate so tests do not touch the real setting.
/// </summary>
/// <param name="readAppsUseLightTheme">
/// Returns the setting's value (0 = dark, 1 = light), or null when it is not set; defaults to the registry.
/// </param>
public sealed class ThemeService(Func<int?>? readAppsUseLightTheme = null) : IDisposable
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string ValueName = "AppsUseLightTheme";
    private readonly Func<int?> _read = readAppsUseLightTheme ?? ReadRegistry;
    private bool _watching;

    /// <summary>Raised when the setting is re-read and the scheme differs; may come from a non-UI thread.</summary>
    public event EventHandler<AppTheme>? Changed;

    /// <summary>The scheme as of the last read.</summary>
    public AppTheme Current { get; private set; }

    /// <summary>Maps the raw setting to a scheme. Light is the fallback because that is what Windows does without the value.</summary>
    /// <param name="appsUseLightTheme">0 for dark; anything else, or null, for light.</param>
    /// <returns>The scheme to draw.</returns>
    public static AppTheme Select(int? appsUseLightTheme) => appsUseLightTheme == 0 ? AppTheme.Dark : AppTheme.Light;

    /// <summary>Reads the setting now, without raising <see cref="Changed"/>.</summary>
    /// <returns>The scheme to start with.</returns>
    public AppTheme Load()
    {
        Current = Select(_read());
        return Current;
    }

    /// <summary>Reads the setting again and raises <see cref="Changed"/> if the scheme moved.</summary>
    /// <returns>True when the scheme changed.</returns>
    public bool Refresh()
    {
        var next = Select(_read());
        if (next == Current)
            return false;
        Current = next;
        Changed?.Invoke(this, next);
        return true;
    }

    /// <summary>Starts re-reading the setting whenever Windows reports a changed user preference.</summary>
    public void Watch()
    {
        if (_watching)
            return;
        _watching = true;
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }

    /// <summary>Stops watching.</summary>
    public void Dispose()
    {
        if (!_watching)
            return;
        _watching = false;
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
    }

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => Refresh();

    private static int? ReadRegistry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue(ValueName) as int?;
    }
}
