# Notes for agents working on this repository

## Build authority

There is no .NET SDK and no Windows runtime on the development host used so far, so **GitHub Actions is the
only real compiler**: `.github/workflows/build.yml` on `windows-latest`. Local checks are limited to

* parsing every `.cs` with tree-sitter (`tree_sitter_c_sharp`),
* parsing every `.xaml`/`.csproj` as XML,
* cross-checking every `Click=`/`SelectionChanged=`/`Drop=` handler and every `x:Name` against the
  code-behind,
* reading published assemblies for strings after a green run.

Do not add a build step that needs a locally installed SDK; push and read the CI log instead.

## Invariants

* **One process.** `Services/SingleInstanceGuard` owns a named mutex and the `Local\SequenceRunner.Show`
  event; a second launch rings the event and exits. Anything that opens the sequences file or registers a
  hotkey must run only in the first instance.
* **Hotkeys live on a message-only window** (`Services/HotkeyService`), not on the main window, so they keep
  working while the window is hidden in the tray.
* **`Services/CaptureBus`** is the single owner of the capture shortcut: an open step editor assigns
  `CaptureBus.Handler` and consumes the position; without a handler `App` adds a click step to the selected
  sequence. Never register a second capture shortcut elsewhere.
* **Settings are edited as a copy.** `SettingsWindow` works on `AppSettings.Clone()` and only `App.ApplySettings`
  replaces the live object and persists it, so Cancel really cancels.
* **Storage never throws at start-up.** A malformed file is copied to `<name>.broken` and defaults are used.
* **The dark theme templates controls, not just colours them.** Adding a control that paints its own chrome
  (a new popup, a progress bar, a calendar) means adding an implicit `Style` in `Themes/Dark.xaml`, otherwise
  it comes out light.

## Layout

* `Models/` — plain data: `SequenceModels` (sequence, step, row), `TriggerDefinition`, `ActionDefinition`,
  `AppSettings`, `HotkeyDefinition`. Serialised with `System.Text.Json` and enum names as strings, so
  renaming an enum member breaks existing files.
* `Services/` — `SequenceEngine` (walks the steps), `TriggerWatcher` (all four trigger kinds),
  `MetricsSampler` (PerformanceCounter with optional categories), `ScreenRegionSampler`, `ActionExecutor`
  (SendInput, key chords, text, Telegram), `HotkeyService`, `CaptureBus`, `StorageService`,
  `SingleInstanceGuard`, `StartupRegistration` (Run key), `AppIcon` (drawn at run time), `AppInfo`.
* `Controls/HotkeyTextBox.cs` — read-only capture box used by the settings and by the key-press action.
* `*.xaml` at the root — main window, step editor, settings, text prompt.
* `Native/Win32Input.cs` — every P/Invoke in one place (`SendInput`, `GetCursorPos`, `RegisterHotKey`,
  `GetForegroundWindow`, …).

## Pitfalls already paid for

* `MonitorMetric.Gpu` needs the `GPU Engine` performance-counter category, which does not exist on every
  machine — every counter accessor returns `null` instead of throwing.
* `System.Windows.Forms` is enabled for the tray icon and `SystemInformation`, so `MouseButton`,
  `Application` and `MessageBox` are ambiguous names; qualify them (this is why the model enum is
  `SequenceRunner.Models.MouseButton` and no file imports both UI namespaces).
* Alt arrives as `Key.System`; `HotkeyTextBox` reads `e.SystemKey` in that case, otherwise the recorded
  shortcut would be the Alt key itself.
* A modal step editor must consume **every** capture press (even ones it does not use), or the position
  leaks into the sequence behind the dialog.
