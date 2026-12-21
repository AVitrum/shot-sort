# Code map

- `src/ScreenSorter.Core` - pipeline, rules, examples, settings models, configuration option classes (`Configuration/`)
  - `Settings/SettingsEditModel.cs` - what the Settings window edits; `Settings/SettingsValidator.cs` - pure checks returning field + message errors (paths, ranges)
  - `Sorting/HistoryView.cs` - pure History page logic: filters (incl. In review), review count, one-click target folders, messages, batch summary
  - `Sorting/DecisionHistory.cs` - History data and changes: single undo/move, `MoveMany`/`UndoBatch` for multi-select (batch kept in memory, no SQLite change)
- `src/ScreenSorter.Infrastructure` - Win32, file system, SQLite, LM Studio client, CLIP
  - `Intake/IFolderWatcher.cs` - `IFolderWatcher` / `IFolderWatcherFactory` seam for intake and the default `FileSystemWatcher` wrapper
- `src/ScreenSorter.App` - WPF tray host, windows (`ActivityWindow`, `SettingsWindow`, `GuideWindow`), `appsettings.json`
  - `App.xaml.cs` - `CreateHostBuilder` builds the host; the internal `ConfigureHost` hook (null in the shipped app) lets tests replace services
- `tests/ScreenSorter.Tests` - xUnit; `EndToEnd/` runs the host in-process with `FakeLmStudio` and `AppHarness`
  - `EndToEnd/InjectableHostTests.cs` - app start-up via the `ConfigureHost` hook, and intake driven by `FakeFolderWatcher` (no disk events)
  - `VisionQueueRestartTests.cs` - what the vision queue and its window hint keep across a simulated restart
- `tests/e2e` - PowerShell scripts driving the real app through UI Automation
  - `common.ps1` - shared helpers: `Start-App`, `Find-Window`, `Invoke-Named`, `Save-Shot`, `Start-FakeLmStudio`
  - `ui-tour.ps1` - hands-on UI tour with a fake LM Studio; pictures in `%TEMP%\ScreenSorterE2E\ui`
  - `history-review.ps1` - History "In review" filter, count, and the row "Move to" into a game folder
  - `settings-validation.ps1` - enters a bad folder in Settings, checks the message and that nothing is saved
  - `run-all.ps1` - runs the checking scripts (not the tour)
- `tools/ScreenSorter.Probe` - dev console for the model and rules

Skip: `bin/`, `obj/`, `*.log`.
