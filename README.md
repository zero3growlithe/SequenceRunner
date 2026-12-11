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
* a **program closes** (process name, optionally only one window of it),
* **CPU / memory / disk / network / GPU** stays **below or above** a threshold for a number of seconds,
* a **rectangle of the screen** changes by a percentage of its pixels.

Actions:

* **mouse click** at a screen position (left/right/middle, single or double),
* **key combination** (for example `Ctrl+Shift+S`), repeated if wanted,
* **type a text**,
* **pause**,
* **Telegram message** through your own bot,
* **notification** in the Windows notification area.

Every sequence has a **Loop** check box: with it the list starts over when it ends, until the run is stopped.

## Defining a click position (or a screen region) with the shortcut

The point of the whole capture shortcut is that it works **while another program has the focus**:

1. In the step editor press **Pick with …** (or leave the click step open).
2. Alt+Tab to the program you want to click in and move the cursor to the exact spot.
3. Press the shortcut — **Insert** by default.
4. The step editor comes back to the front with the position filled in. Save.

The same shortcut takes the two corners of a screen-region trigger: press it once at the first corner and
once at the opposite one. When no editor is open, the same shortcut adds a click step with the current
position to the selected sequence.

The shortcut is configurable in **Settings → Shortcuts**, together with the start/stop shortcut
(`Ctrl+Alt+F9` by default) that works from any window.

## Settings

Everything sits behind the **Settings** button in the header:

* close to the notification area instead of quitting, always on top,
* start when Windows starts, start hidden in the notification area,
* both keyboard shortcuts (any combination, Backspace clears),
* Telegram bot token and chat id, with a **Send a test message** button,
* the location of the sequences file (empty means `%APPDATA%\SequenceRunner\sequences.json`).

The version of the running build is shown next to the application name in the header.

## Telegram

1. Create a bot with @BotFather if you do not have one, copy its token.
2. Write something to the bot from your account, then open
   `https://api.telegram.org/bot<token>/getUpdates` and copy the `chat.id` value (a group id is negative).
3. Paste both into **Settings → Telegram** and press **Send a test message**.

The token is stored in the settings file on this PC only and is sent to nothing but `api.telegram.org`.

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

## Building

The build runs on GitHub Actions (`.github/workflows/build.yml`, Windows runner): restore, build, publish
`win-x64` framework-dependent, package `SequenceRunner-win-x64.zip`, upload it as an artifact.
