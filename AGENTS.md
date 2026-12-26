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
* **Live step progress lives on the sequence, not in the status bar.** `SequenceEngine.Reported` is routed by
  `MainWindow.ShowSequenceStatus` into `SequenceDefinition.Status`, which the row shows in a fold-out under
  the sequence; `ShowsStatus` is `IsRunning && IsStatusOpen` so the arrow and the box exist only for a running
  sequence (never an open box that cannot be closed). `MainWindow.ReportStatus` is for events only — the last
  sequence started, stopped or ended — and must not be fed per-step text again.
* **The Sequences panel width is a splitter, not a fixed column.** `SequencesColumn` keeps a pixel width,
  `AppSettings.SequencesPanelWidth` stores it on `DragCompleted`, and `RestoreSequencesWidth` clamps it against
  the window size on `Loaded` (a width saved on a wide monitor must not squeeze the steps list off a small
  one).
* **The tray balloon is a one-time hint.** `AppSettings.TrayHintShown` is persisted and `SettingsWindow`
  clears it when "close to tray" is switched off and on again; never show it unconditionally in
  `HideToTray`.
* **The tray menu is rebuilt on every open** (`App.FillTrayMenu` from `ContextMenuStrip.Opening`): what is in
  it, the sequence names and which ones are walking all change while the app runs, so a menu built once at
  start-up would show a stale copy. Sequence lines go through `MainWindow.RunFromTray(id)`, which refuses to
  start a sequence that already runs (no second walk of the same list).
* **Which settings file is in use comes from outside the settings.** The path itself has to be found before
  the settings are read, so `StorageService.ResolveSettingsPath` decides once at start-up: the pointer file
  `%APPDATA%\SequenceRunner\settings-path.txt` (written when the location is changed in Settings), then a
  `settings.json` next to the program (portable), then the default in `%APPDATA%`. `AppSettings.SettingsFilePath`
  only records the user's text; `StorageService.UseSettingsPath` is what moves the file and updates the
  pointer. A relative path is resolved against the program folder (settings) or the settings folder
  (sequences), never against the current directory — the app is started from shortcuts with other working
  directories.
* **`portable.flag` next to the program outranks everything else.** An empty marker file, and its mere
  existence is the switch (`StorageService.IsPortable`): `ResolveSettingsPath`, `AutomaticSettingsPath`,
  `UseSettingsPath` and `ResolveSequencesPath` all return the program folder for both `settings.json` and
  `sequences.json` and the `%APPDATA%` pointer is neither read nor written, so a stick that was plugged into
  another PC cannot pick up that PC's remembered path. The Settings window locks the two location boxes while
  the flag is there and says so — do not let a typed path move the files out of a portable folder.
* **Every sequence runs on its own.** `MainWindow.runs` maps a sequence id to a cancellation source; the
  per-row Run/Stop button, the header button, the global shortcut and the tray menu all go through
  `ToggleRun`/`StartSequence`/`StopSequence`. Never reintroduce a single "current run" field.
* **Step changes go through `PushUndo` first.** Every mutation of `sequence.Steps` (insert, edit, delete,
  duplicate, move, drop) captures a deep copy of the list beforehand; `Undo`/`Redo` swap snapshots and
  reselect the sequence. A new mutation path that forgets `PushUndo` silently breaks Ctrl+Z. Ctrl+D
  (`MainWindow.DuplicateStep`) inserts the copy through `Clone`, so a field added to a step must be copied
  there too.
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
* `Controls/KeyboardKeyCatalog.cs` — the list of keys the step editor offers for a key-press action, in
  keyboard order (letters, the number row, F1–F24, then the rest). It is what makes **Tab**, Enter, Esc and
  the arrows selectable: they cannot be recorded by pressing them because the press moves the focus.
  Names are looked up in the `Key` enum at start-up and unknown ones are dropped, so the catalog holds no
  compile-time reference to an enum member that could differ between WPF versions; the step editor's four
  modifier check boxes and the list both write into `HotkeyTextBox.Hotkey`, which stays the one value the
  step is built from.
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
