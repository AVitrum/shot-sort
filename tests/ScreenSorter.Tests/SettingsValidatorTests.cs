using ScreenSorter.Core.Settings;

namespace ScreenSorter.Tests;

public class SettingsValidatorTests
{
    private sealed class FakeProbe(HashSet<string>? folders = null, HashSet<string>? files = null) : IPathProbe
    {
        public bool DirectoryExists(string path) => folders?.Contains(path) ?? true;

        public bool FileExists(string path) => files?.Contains(path) ?? false;
    }

    private static SettingsEditModel Model() => SettingsEditModelTests.Model();

    [Fact]
    public void Defaults_HaveNoErrors() => Assert.Empty(SettingsValidator.Check(Model(), new FakeProbe()));

    [Theory]
    [InlineData("", nameof(SettingsEditModel.SortedRoot))]
    [InlineData("   ", nameof(SettingsEditModel.SortedRoot))]
    [InlineData("Pictures\\Shots", nameof(SettingsEditModel.SortedRoot))]
    [InlineData("%NO_SUCH_VARIABLE_FOR_TEST%\\x", nameof(SettingsEditModel.SortedRoot))]
    [InlineData("C:Shots", nameof(SettingsEditModel.SortedRoot))]
    [InlineData("D:\\a|b", nameof(SettingsEditModel.SortedRoot))]
    [InlineData("D:\\a*", nameof(SettingsEditModel.SortedRoot))]
    public void SortedRoot_BadValueIsReportedOnThatField(string value, string field)
    {
        var model = Model();
        model.SortedRoot = value;

        var error = Assert.Single(SettingsValidator.Check(model, new FakeProbe()));
        Assert.Equal(field, error.Field);
    }

    [Fact]
    public void WatchFolders_EmptyListAndBlankEntriesAreReported()
    {
        var model = Model();
        model.WatchFolders.Clear();
        model.WatchFolders.Add("  ");

        var error = Assert.Single(SettingsValidator.Check(model));
        Assert.Equal(nameof(SettingsEditModel.WatchFolders), error.Field);
        Assert.Contains("at least one", error.Message);
    }

    [Theory]
    [InlineData("relative\\folder", "full path")]
    [InlineData("D:\\what?", "characters")]
    public void WatchFolders_UnusableWrittenPathIsReportedWithoutProbe(string folder, string expected)
    {
        var model = Model();
        model.WatchFolders.Add(folder);

        var error = Assert.Single(SettingsValidator.Check(model));
        Assert.Equal(nameof(SettingsEditModel.WatchFolders), error.Field);
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public void WatchFolders_AFileInTheWayAndAMissingDriveAreReported()
    {
        var model = Model();
        model.WatchFolders.Clear();
        model.WatchFolders.Add(@"D:\notes.txt");
        model.WatchFolders.Add(@"Q:\Shots");
        var probe = new FakeProbe(folders: [@"D:\"], files: [@"D:\notes.txt"]);

        var errors = SettingsValidator.Check(model, probe).Where(e => e.Field == nameof(SettingsEditModel.WatchFolders)).ToList();

        Assert.Equal(2, errors.Count);
        Assert.Contains("a file", errors[0].Message);
        Assert.Contains("not available", errors[1].Message);
    }

    [Fact]
    public void FolderThatDoesNotExistYetIsAccepted_BecauseTheAppCreatesIt()
    {
        var model = Model();
        model.WatchFolders.Clear();
        model.WatchFolders.Add(@"D:\Not\Yet\Created");
        model.SortedRoot = @"D:\Sorted\New";

        Assert.Empty(SettingsValidator.Check(model, new FakeProbe(folders: [@"D:\"])));
    }

    [Theory]
    [InlineData(nameof(SettingsEditModel.ExampleSimilarity), "1.01")]
    [InlineData(nameof(SettingsEditModel.ExampleSimilarity), "-0.1")]
    [InlineData(nameof(SettingsEditModel.ExampleAgreement), "2")]
    [InlineData(nameof(SettingsEditModel.VisionConfidence), "")]
    [InlineData(nameof(SettingsEditModel.VisionConfidence), "NaN")]
    [InlineData(nameof(SettingsEditModel.NoInputMinutes), "-5")]
    [InlineData(nameof(SettingsEditModel.NoInputMinutes), "1441")]
    [InlineData(nameof(SettingsEditModel.MaxGpuUtilPercent), "101")]
    [InlineData(nameof(SettingsEditModel.MaxGpuUtilPercent), "abc")]
    [InlineData(nameof(SettingsEditModel.WindowTitleDays), "-1")]
    [InlineData(nameof(SettingsEditModel.WindowTitleDays), "3651")]
    [InlineData(nameof(SettingsEditModel.LogDays), "0")]
    [InlineData(nameof(SettingsEditModel.LogDays), "Infinity")]
    public void Numbers_OutOfRangeOrNotNumbersAreReportedOnTheirField(string field, string value)
    {
        var model = Model();
        typeof(SettingsEditModel).GetProperty(field)!.SetValue(model, value);

        var error = Assert.Single(SettingsValidator.Check(model, new FakeProbe()));
        Assert.Equal(field, error.Field);
        Assert.Contains("must be a number from", error.Message);
    }

    [Theory]
    [InlineData(nameof(SettingsEditModel.ExampleSimilarity), "0")]
    [InlineData(nameof(SettingsEditModel.ExampleSimilarity), "1")]
    [InlineData(nameof(SettingsEditModel.NoInputMinutes), "0")]
    [InlineData(nameof(SettingsEditModel.MaxGpuUtilPercent), "100")]
    [InlineData(nameof(SettingsEditModel.WindowTitleDays), "0")]
    [InlineData(nameof(SettingsEditModel.LogDays), "1")]
    public void Numbers_AtTheLimitsAreAccepted(string field, string value)
    {
        var model = Model();
        typeof(SettingsEditModel).GetProperty(field)!.SetValue(model, value);

        Assert.Empty(SettingsValidator.Check(model, new FakeProbe()));
    }

    [Fact]
    public void SeveralProblemsAreAllReported()
    {
        var model = Model();
        model.SortedRoot = "";
        model.LogDays = "0";
        model.ReviewFolder = "a/b";

        var fields = SettingsValidator.Check(model).Select(e => e.Field).ToList();

        Assert.Equal([nameof(SettingsEditModel.SortedRoot), nameof(SettingsEditModel.ReviewFolder), nameof(SettingsEditModel.LogDays)], fields);
    }
}
