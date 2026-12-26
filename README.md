# SequenceRunner

A small Windows tool that waits for something to happen on the PC and then does something about it:
it walks a list of steps, where every step either **waits for a trigger** or **performs an action**, and it
can send a Telegram message when the wait is over.

Typical uses: "tell me when the game closes", "wait until the CPU drops below 10 % for a minute, then click
Save and shut the machine down", "when a progress bar region stops changing, send me a message".

## Requirements

* Windows 10 or 11, 64-bit.
* .NET 8 **Desktop** Runtime (the build is framework-dependent, the zip is small).

## Download and run

Take `SequenceRunner-win-x64.zip` from the latest green build in **Actions**, unpack it anywhere and start
`SequenceRunner.exe`. Nothing is installed; the app keeps its files under `%APPDATA%\SequenceRunner`.

## Concepts

A **sequence** is a named list of **steps**. The list is walked top to bottom; a trigger step holds the run
until its condition is met, an action step does its work immediately. That makes mixed lists possible:

| # | step | meaning |
|---|------|---------|
| 1 | wait until `notepad` closes | hold the run |
| 2 | click 640, 480 | do it |
| 3 | pause 2 s | do it |
| 4 | press Ctrl+S | do it |
| 5 | send Telegram "notepad is gone" | do it |

Triggers:

* **a number of seconds** passes,
* **a time of day** is reached — written on the 24-hour clock (`20:30`), so a sequence can sleep until an
  evening task. It waits across midnight, and a tick box makes it carry on at once when the time has already
  passed today instead of waiting for tomorrow; a PC that was asleep carries on right after waking,
* a **program closes** or **opens** (process name picked from a list, optionally only one window of it),
* **CPU / memory / disk / network / GPU** stays **below or above** a threshold for a number of seconds,
* a **rectangle of the screen** changes by a percentage of its pixels.

Actions:

* **mouse click** at a screen position (left/right/middle, single or double),
* **key combination** (for example `Ctrl+Shift+S`), repeated if wanted — the repeat count has **−** / **+**
  buttons and a **delay between presses** in milliseconds (30 by default, the gap the app always used; the wait
  is cancellable, so stopping a run ends a chain of presses at once). The combination is recorded by pressing
  it, or set by hand with the **Ctrl / Shift / Alt / Win** check boxes and a list of every key, which is the only
  way to get **Tab**, Enter, Esc and the arrow keys: pressing those moves the focus on instead of being
  recorded,
* **type a text**,
* **pause**,
* **switch to a window** of a running program — picked from the list of open windows, so the clicks and keys
  that follow land in that program instead of whatever had the focus,
* **open a program, document, folder or shortcut** (a `.ps1` goes to PowerShell, everything else through
  Explorer, so `.bat`, `.exe`, `.lnk` and folders behave like a double click),
* **run a command line command** through `cmd.exe`, optionally without a console and optionally waiting for
  the exit code,
* **click a button found on screen** — draw a rectangle around the button once, the app keeps that picture and
  clicks its middle when the sequence runs. The picture is looked for on the whole desktop, so the action also
  works when the window moved; "how alike" (90 % by default) and "keep looking for" (5 s) decide how strict the
  match is and how long it retries. The picture is compared at exactly its own size: leave the window as big as
  it was when the rectangle was drawn,
* **Telegram message** through your own bot,
* **notification** in the Windows notification area.

Every sequence has a **Loop** check box: with it the list starts over when it ends, until the run is stopped.

Every row in the sequence list has its own **Run/Stop** button, and **several sequences can run at the same
time** — a clicker and a watchdog, for example. The button above the step list always belongs to the selected
sequence. The **tray menu lists every sequence**: right-click the tray icon and click the one to start it,
without opening the window. A sequence that is already walking is left alone (it shows a tick) and the menu
also carries **Stop every running sequence**.

A sequence that is running is **highlighted** in the list and grows a small **arrow on its left**: click it to
fold out what that run is doing right now (the step it is on, and how long a wait still has to go). Click it
again to fold the box away. The line at the bottom of the window only tells what happened last — which sequence
was started, stopped or ended. The divider between the sequence list and the steps can be **dragged** to make
the Sequences panel wider or narrower; the width is remembered for the next start.

**Delete** removes the selected step, or the selected sequence after asking. **Ctrl+D** puts a copy of the
selected step — a wait or an action — right behind it and selects the copy, so a step that differs in one field
starts from a near-match. **Ctrl+Z** and **Ctrl+Y** undo and redo adding, removing, editing, duplicating and
moving steps (Ctrl+Shift+Z is a second redo); inside a text box those keys keep their usual meaning.

## Defining a click position (or a screen region) with the shortcut

The point of the whole capture shortcut is that it works **while another program has the focus**:

1. In the step editor press **Pick with …** (or leave the click step open).
2. Alt+Tab to the program you want to click in and move the cursor to the exact spot.
3. Press the shortcut — **Insert** by default.
4. The step editor comes back to the front with the position filled in. Save.

A screen-region trigger can also be defined without the keyboard: **Draw on screen** darkens the desktop,
drag the rectangle and let go, and the four numbers fill themselves in. **Show on screen** flashes the current
rectangle for two seconds so it can be checked against the real screen. The shortcut route still works: press
it once at the first corner and once at the opposite one. When no editor is open, the same shortcut adds a click step with the current
position to the selected sequence.

The shortcut is configurable in **Settings → Shortcuts**, together with the start/stop shortcut
(`Ctrl+Alt+F9` by default) that works from any window.

## The stop shortcut (the panic key)

One shortcut stops **every** running sequence, whatever has the focus and whether or not the window is open or
hidden in the tray — the way out when a run starts clicking or typing in the wrong place. It is
**Ctrl+Alt+Shift+P** by default and lives in **Settings → Shortcuts**, next to the other two:

* It ends a run **at once**: a sequence that is waiting out a pause or a trigger stops where it is instead of
  finishing that step, so nothing it was about to do happens.
* It needs three modifiers on purpose, so it cannot be pressed by accident, and it may not be the same
  combination as either of the other two shortcuts (Settings says so instead of saving).
* Clear the box to switch it off. The tray menu shows the combination next to **Stop every running sequence**,
  which does the same thing from the mouse.
* Like every other global shortcut it has to be registered with Windows: if another program already owns the
  combination, the line at the bottom of the window says which shortcut is taken.

## Settings

Everything sits behind the **Settings** button in the header:

* close to the notification area instead of quitting (with that off, closing the window really ends the
  app; the "still running in the tray" balloon is shown once per opt-in, and again only after the option
  is switched off and on again), always on top,
* start when Windows starts, start hidden in the notification area — the hidden option stands on its own: with
  it on the window goes to the tray on every start, by hand as well as at logon, and `--show` brings it up,
* all three global shortcuts (any combination, Backspace clears, empty switches one off),
* Telegram bot token and chat id, with a **Send a test message** button,
* the **settings file** location, with a **Default** button — leave it empty for `%APPDATA%\SequenceRunner\settings.json`,
* the location of the sequences file (empty means next to the settings file, `sequences.json`).

The version of the running build is shown next to the application name in the header.

## Portable use

The app touches `%APPDATA%\SequenceRunner` only for its default files. To carry it on a USB stick:

1. Copy the program files to the stick.
2. Put an empty file named `portable.flag` next to `SequenceRunner.exe`. That is the whole switch: both
   `settings.json` and `sequences.json` are then created and read in the program folder, and nothing outside
   it — including the path remembered in `%APPDATA%` — is looked at, so the stick carries everything to any
   PC. The two path boxes in Settings are locked while the flag is there and the window says where the files
   are. Delete the flag to go back to `%APPDATA%`.
   Without the flag a `settings.json` placed next to `SequenceRunner.exe` is still picked up on its own, no
   setting has to be changed (the footer of the Settings window shows which file is in use).
   A portable start begins from the files in its own folder, so bring an existing setup along: copy
   `settings.json` and `sequences.json` out of `%APPDATA%\SequenceRunner` into the folder before the first
   start.
3. Leave the two path boxes empty, or write a **relative** path such as `sequences.json` or `data\settings.json`:
   a relative settings path is taken from the program folder and a relative sequences path from the folder the
   settings file lives in. Nothing then depends on the drive letter, so `E:\` or `F:\` both work.

Moving the settings file with the box in Settings carries the default `sequences.json` along when the target
folder has none yet, and the choice is remembered in `%APPDATA%\SequenceRunner\settings-path.txt` so the next
start opens the same file. Delete that little file (or press **Default**) to go back to the normal location.

## Telegram

1. Create a bot with @BotFather if you do not have one, copy its token.
2. Write something to the bot from your account, then open
   `https://api.telegram.org/bot<token>/getUpdates` and copy the `chat.id` value (a group id is negative).
3. Paste both into **Settings → Telegram** and press **Send a test message**.

The token is stored in the settings file on this PC only and is sent to nothing but `api.telegram.org`.
No Telegram program has to be running on the PC for a step to send.

## Dark theme

The application is dark throughout: windows, buttons, lists, **drop-downs, their items, context menus and
tooltips** all come from one resource dictionary (`Themes/Dark.xaml`), which templates the controls rather
than only colouring them, because the default WPF templates paint their own light backgrounds.

## Limits worth knowing

* GPU and network counters come from Windows performance counters; on some machines the `GPU Engine`
  category is missing and the trigger then reports that it is unavailable instead of firing.
* Simulated clicks and keystrokes go to whatever window has the focus at that moment. The app does not
  activate a window for you, on purpose — see the notes in `Services/ActionExecutor.cs`.
* A screen region is captured pixel by pixel, so keep the sampling interval sane for large regions.
* Screen regions and clicks use physical pixels. On a mix of displays with different scaling factors the
  drag-a-rectangle sheet is exact on the monitor it is used on and may be off by the scaling ratio on the
  others.

## Building

The build runs on GitHub Actions (`.github/workflows/build.yml`, Windows runner): restore, build, publish
`win-x64` framework-dependent, package `SequenceRunner-win-x64.zip`, upload it as an artifact.
