using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ScreenSorter.Infrastructure.Intake;
using ScreenSorter.Infrastructure.Win32;
using AppClass = ScreenSorter.App.App;

namespace ScreenSorter.Tests.EndToEnd;

/// <summary>
/// The seams that let tests run the app's own start-up and intake without the user's machine:
/// the host-builder hook in the app and the folder watcher factory.
/// </summary>
[Trait("Category", "EndToEnd")]
public sealed class InjectableHostTests : IAsyncLifetime
{
    private readonly TempFolder _temp = new();
    private FakeLmStudio _lmStudio = null!;

    public async Task InitializeAsync() => _lmStudio = await FakeLmStudio.StartAsync();

    public async Task DisposeAsync()
    {
        await _lmStudio.DisposeAsync();
        _temp.Dispose();
    }

    [Fact]
    public async Task App_host_builder_hook_swaps_in_a_fake_watcher_for_the_apps_own_start_up()
    {
        var shots = Directory.CreateDirectory(Path.Combine(_temp.Path, "shots")).FullName;
        var data = Directory.CreateDirectory(Path.Combine(_temp.Path, "data")).FullName;
        var fake = new FakeFolderWatcherFactory();
        var hookRan = false;
        AppClass.ConfigureHost = builder =>
        {
            hookRan = true;
            builder.Services.AddSingleton<IFolderWatcherFactory>(fake);
            // Keep the real machine out: no focus hook, no model server, no downloads, no update check.
            builder.Services.Remove(builder.Services.Single(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(WindowsFocusTracker)));
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Paths:WatchFolders:0"] = shots,
                ["Paths:SortedRoot"] = shots,
                ["Paths:DatabasePath"] = Path.Combine(data, "test.db"),
                ["Paths:UserSettingsPath"] = Path.Combine(data, "settings.json"),
                ["LmStudio:BaseUrl"] = _lmStudio.BaseUrl,
                ["LmStudio:ManagementUrl"] = _lmStudio.ManagementUrl,
                ["LmStudio:AutoStartServer"] = "false",
                ["Clip:ModelUrl"] = "",
                ["Clip:ModelPath"] = Path.Combine(data, "none.onnx"),
                ["Updates:Enabled"] = "false",
            });
        };

        try
        {
            // The log folder is read before the hook runs, so it must come from the arguments.
            var (builder, _, _) = AppClass.CreateHostBuilder([$"--Paths:LogFolder={Path.Combine(data, "logs")}"]);
            using var host = builder.Build();

            Assert.True(hookRan);
            Assert.Same(fake, host.Services.GetRequiredService<IFolderWatcherFactory>());

            var intake = host.Services.GetServices<IHostedService>().OfType<IntakeService>().Single();
            await intake.StartAsync(CancellationToken.None);
            try
            {
                Assert.True(await AppHarness.Eventually(() => fake.Started.Count == 1));
                Assert.Equal([shots], fake.Folders);
            }
            finally
            {
                await intake.StopAsync(CancellationToken.None);
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            }
        }
        finally
        {
            AppClass.ConfigureHost = null;
        }
    }

    [Fact]
    public async Task Intake_sorts_a_file_the_fake_watcher_announces_without_any_disk_event()
    {
        var fake = new FakeFolderWatcherFactory();
        await using var app = await AppHarness.StartAsync(_temp.Path, _lmStudio,
            services => services.AddSingleton<IFolderWatcherFactory>(fake),
            ("Intake:RescanIntervalSeconds", "3600"));
        var watcher = Assert.Single(fake.Started);
        app.FocusOn("Discord.exe");

        // Written after start-up and before the announcement, so only the fake can have told intake about it.
        var file = app.NewScreenshot("Screenshot 2026-11-13 101500.png");
        Assert.Equal(["Screenshot 2026-11-13 101500.png"], app.Files());
        watcher.Appear(file);

        Assert.True(await AppHarness.Eventually(() => app.Files() is [var f] && f.StartsWith("Chat/Discord/")), app.Log);
    }
}
