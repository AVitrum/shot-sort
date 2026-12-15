# Code map

- `src/ScreenSorter.Core` - pipeline, rules, examples, settings models, configuration option classes (`Configuration/`)
  - `Settings/SettingsEditModel.cs` - what the Settings window edits; `Settings/SettingsValidator.cs` - pure checks returning field + message errors (paths, ranges)
- `src/ScreenSorter.Infrastructure` - Win32, file system, SQLite, LM Studio client, CLIP
- `src/ScreenSorter.App` - WPF tray host, windows (`ActivityWindow`, `SettingsWindow`, `GuideWindow`), `appsettings.json`
- `tests/ScreenSorter.Tests` - xUnit; `EndToEnd/` runs the host in-process with `FakeLmStudio` and `AppHarness`
- `tests/e2e` - PowerShell scripts driving the real app through UI Automation
  - `common.ps1` - shared helpers: `Start-App`, `Find-Window`, `Invoke-Named`, `Save-Shot`, `Start-FakeLmStudio`
  - `ui-tour.ps1` - hands-on UI tour with a fake LM Studio; pictures in `%TEMP%\ScreenSorterE2E\ui`
  - `settings-validation.ps1` - enters a bad folder in Settings, checks the message and that nothing is saved
  - `run-all.ps1` - runs the checking scripts (not the tour)
- `tools/ScreenSorter.Probe` - dev console for the model and rules

Skip: `bin/`, `obj/`, `*.log`.
