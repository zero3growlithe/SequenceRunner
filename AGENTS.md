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
* **`SequenceDefinition` raises `PropertyChanged`** for `IsRunning`, `RunLabel`, `Name` and `Summary`, so the
  row Run/Stop button and the summary line follow the model. Do not rebuild `SequencesListBox.ItemsSource`
  to refresh state — rebuilds are only for adding, renaming and deleting sequences.
* **The tray balloon is a one-time hint.** `AppSettings.TrayHintShown` is persisted and `SettingsWindow`
  clears it when "close to tray" is switched off and on again; never show it unconditionally in
  `HideToTray`.
* **Every sequence runs on its own.** `MainWindow.runs` maps a sequence id to a cancellation source; the
  per-row Run/Stop button, the header button, the global shortcut and the tray menu all go through
  `ToggleRun`/`StartSequence`/`StopSequence`. Never reintroduce a single "current run" field.
* **Step changes go through `PushUndo` first.** Every mutation of `sequence.Steps` (insert, edit, delete,
  move, drop) captures a deep copy of the list beforehand; `Undo`/`Redo` swap snapshots and reselect the
  sequence. A new mutation path that forgets `PushUndo` silently breaks Ctrl+Z.
* **The dark theme templates controls, not just colours them.** Adding a control that paints its own chrome
  (a new popup, a progress bar, a calendar) means adding an implicit `Style` in `Themes/Dark.xaml`, otherwise
  it comes out light.

* **The captured picture is data, not a file.** `ActionDefinition.TemplateImage` holds a base64 PNG, so a
  sequence file stays self-contained and portable. Keep it that way (no sidecar images, no extra folders):
  `MainWindow.Clone` copies every action field, and a new field that is not copied silently disappears the
  first time a step is edited, duplicated or undone.
* **The clock wait is local wall-clock time, one fixed target.** `TriggerWatcher.WaitForClockTimeAsync` works
  out the next `DateTime.Now.Date + HH:mm` once and then only re-reads the clock, so a PC that slept through
  the moment carries on right after waking (a recomputed "minutes from now" would slip to the next day) and a
  clock change is seen on the next look. `SkipIfPassedToday` is the "already passed" branch, evaluated once
  before the loop.
* **A Telegram step picks its transport.** `TelegramTransport.Bot` is the default (pure HTTP to
  `api.telegram.org`, no app needed) and `TelegramTransport.Desktop` drives the Telegram Desktop window:
  start `AppSettings.TelegramPath` when it is not running, hand it a `tg://resolve?domain=…&text=…` (or
  `phone=`) link so the chat opens with the message in the box, then Enter. The Enter keystroke is only sent
  after `GetForegroundWindow` belongs to the Telegram process — never send input to whatever window happens to
  be in front.
* **Screen matching is grey-value mean absolute difference** (`Services/ImageTemplate.cs`): a sparse seed pass,
  a coarse pass on every second/third pixel with early exit, then a full-resolution refinement around the
  candidates. Keep the early exit — without it a 4K screen takes seconds per look.

## Layout

* `Models/` — plain data: `SequenceModels` (sequence, step, row), `TriggerDefinition`, `ActionDefinition`,
  `AppSettings`, `HotkeyDefinition`. Serialised with `System.Text.Json` and enum names as strings, so
  renaming an enum member breaks existing files.
* `Services/` — `SequenceEngine` (walks the steps), `TriggerWatcher` (every trigger kind, including the
  wall-clock `ClockTime` wait), `MetricsSampler` (PerformanceCounter with optional categories), `ScreenRegionSampler`, `ActionExecutor`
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
* The window and taskbar icon comes from the executable: `<ApplicationIcon>app.ico</ApplicationIcon>` in the
  project file, plus `Window.Icon` on the main window (drawn at run time by `AppIcon`, like the tray icon).
  Without the first one WPF windows fall back to the generic icon even though the tray looks right.
* `ShutdownMode` is `OnMainWindowClose`. "Close to tray" works by *cancelling* the close in `OnClosing` and
  hiding; with the option off the window really closes and the app exits. A WPF window that has been closed
  cannot be shown again — `ShowMainWindow` therefore builds a replacement instead of poking the dead one,
  which is what used to make the tray icon look broken.
* `WindowEntry` is a namespace-level type in `SequenceRunner.Native`, not a nested one: refer to it as
  `WindowEntry`, never `Win32Input.WindowEntry`.
* The dark overlay that drags a screen region is positioned with `SetWindowPos` in **physical** pixels
  (`Win32Input.PlaceOnVirtualScreen`) because WPF's window coordinates are device independent; mouse points
  are converted back with the DPI scale of the sheet. The highlight overlay sets `WS_EX_TRANSPARENT` so it
  cannot swallow clicks while it flashes.
