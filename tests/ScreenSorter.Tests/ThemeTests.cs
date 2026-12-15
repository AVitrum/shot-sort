using System.Globalization;
using System.Xml.Linq;
using ScreenSorter.Infrastructure.Win32;

namespace ScreenSorter.Tests;

public class ThemeTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Theory]
    [InlineData(0, AppTheme.Dark)]
    [InlineData(1, AppTheme.Light)]
    [InlineData(null, AppTheme.Light)]
    public void SelectsTheSchemeFromTheWindowsSetting(int? setting, AppTheme expected)
    {
        var service = new ThemeService(() => setting);

        Assert.Equal(expected, service.Load());
        Assert.Equal(expected, service.Current);
    }

    [Fact]
    public void RaisesChangedOnlyWhenTheSettingMovesTheScheme()
    {
        int? setting = 1;
        var service = new ThemeService(() => setting);
        service.Load();
        var seen = new List<AppTheme>();
        service.Changed += (_, theme) => seen.Add(theme);

        Assert.False(service.Refresh());
        setting = 0;
        Assert.True(service.Refresh());
        Assert.False(service.Refresh());
        setting = 1;
        Assert.True(service.Refresh());

        Assert.Equal([AppTheme.Dark, AppTheme.Light], seen);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void TextReadsAtLeast4Point5To1OnEverySurface(string theme)
    {
        var colors = LoadPalette(theme);
        var textPairs = new[]
        {
            ("Text", "Bg"), ("Text", "Panel"), ("Text", "Panel2"),
            ("Muted", "Bg"), ("Muted", "Panel"), ("Muted", "Panel2"),
            ("BrandText", "Bg"), ("BrandText", "Panel"), ("BrandText", "Panel2"),
            ("Danger", "Bg"), ("Danger", "Panel"),
            ("OnBrand", "Brand"), ("OnBrand", "Lime"), ("OnBrand", "Gold"),
            ("OnDanger", "Danger"),
        };

        foreach (var (foreground, background) in textPairs)
        {
            var ratio = Contrast(colors[foreground], colors[background]);
            Assert.True(ratio >= 4.5, $"{theme}: {foreground} on {background} is {ratio:F2}:1");
        }
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void FocusRingAndBordersAreVisibleAgainstTheSurfaces(string theme)
    {
        var colors = LoadPalette(theme);

        foreach (var surface in new[] { "Bg", "Panel", "Panel2" })
        {
            var ratio = Contrast(colors["BrandText"], colors[surface]);
            Assert.True(ratio >= 3.0, $"{theme}: focus ring on {surface} is {ratio:F2}:1");
        }
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void DefinesTheStatusBrushes(string theme)
    {
        var keys = LoadKeys(theme);

        foreach (var key in new[] { "StatusRunningBrush", "StatusDoneBrush", "StatusWaitingBrush", "StatusFailedBrush" })
            Assert.Contains(key, keys);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void ControlOutlinesReach3To1OnThePanels(string theme)
    {
        var colors = LoadPalette(theme);

        foreach (var surface in new[] { "Panel", "Panel2" })
        {
            // The checkbox border is drawn in the muted color on these surfaces.
            Assert.True(Contrast(colors["Muted"], colors[surface]) >= 3.0, $"{theme}: checkbox border on {surface}");
        }
    }

    [Fact]
    public void BothThemesDefineTheSameKeys()
    {
        Assert.Equal(LoadKeys("Light").Order(), LoadKeys("Dark").Order());
    }

    private static HashSet<string> LoadKeys(string theme) =>
        Load(theme).Root!.Elements().Select(e => (string?)e.Attribute(Xaml + "Key")).OfType<string>().ToHashSet();

    private static Dictionary<string, (double R, double G, double B)> LoadPalette(string theme) =>
        Load(theme).Root!.Elements().Where(e => e.Name.LocalName == "Color")
            .ToDictionary(e => (string)e.Attribute(Xaml + "Key")!, e => Parse(e.Value.Trim()));

    private static XDocument Load(string theme) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Themes", theme + ".xaml"));

    private static (double R, double G, double B) Parse(string hex) =>
        (byte.Parse(hex[1..3], NumberStyles.HexNumber), byte.Parse(hex[3..5], NumberStyles.HexNumber), byte.Parse(hex[5..7], NumberStyles.HexNumber));

    // WCAG 2.x relative luminance and contrast ratio.
    private static double Contrast((double R, double G, double B) a, (double R, double G, double B) b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance((double R, double G, double B) c)
    {
        static double Channel(double v)
        {
            v /= 255;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }
}
