using System;
using System.Collections.Generic;
using System.IO;

namespace SequenceRunner.Models;

/// <summary>Everything the Settings window edits. Stored next to the sequences by default.</summary>
public sealed class AppSettings
{
    /// <summary>Where the sequences live. Empty means next to the settings file.</summary>
    public string ConfigFilePath { get; set; } = string.Empty;

    /// <summary>
    /// Where this settings file lives. Empty means %APPDATA%\SequenceRunner\settings.json; a path outside it is
    /// remembered in a small pointer file so the next start opens the same file again.
    /// </summary>
    public string SettingsFilePath { get; set; } = string.Empty;

    public bool CloseToTray { get; set; } = true;

    public bool AlwaysOnTop { get; set; }

    public bool StartWithWindows { get; set; }

    /// <summary>Start minimised to the notification area instead of showing the window.</summary>
    public bool StartHidden { get; set; }

    public HotkeyDefinition CapturePositionHotkey { get; set; } = new HotkeyDefinition { Modifiers = HotkeyModifiers.None, Key = "Insert" };

    public HotkeyDefinition ToggleRunHotkey { get; set; } = new HotkeyDefinition { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt, Key = "F9" };

    /// <summary>
    /// Stops every running sequence from any program, whatever has the focus — the way out when a run starts
    /// clicking or typing in the wrong place. Three modifiers so it cannot be hit by accident.
    /// </summary>
    public HotkeyDefinition PanicHotkey { get; set; } = new HotkeyDefinition
    {
        Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift,
        Key = "P",
    };

    /// <summary>Bot token of the Telegram bot used by the notification action.</summary>
    public string TelegramBotToken { get; set; } = string.Empty;

    /// <summary>Chat the bot writes to; a negative number for a group.</summary>
    public string TelegramChatId { get; set; } = string.Empty;

    /// <summary>Id of the sequence the window had selected, so the selection survives a restart.</summary>
    public string LastSequenceId { get; set; } = string.Empty;

    /// <summary>Width of the Sequences panel in pixels, dragged with the splitter; 0 means the default.</summary>
    public double SequencesPanelWidth { get; set; }

    /// <summary>
    /// True once the "still running in the notification area" balloon has been shown. It stays set until
    /// "close to tray" is switched off and on again, so the hint is seen exactly once per opt-in.
    /// </summary>
    public bool TrayHintShown { get; set; }

    public AppSettings Clone()
    {
        return new AppSettings
        {
            ConfigFilePath = ConfigFilePath,
            SettingsFilePath = SettingsFilePath,
            CloseToTray = CloseToTray,
            AlwaysOnTop = AlwaysOnTop,
            StartWithWindows = StartWithWindows,
            StartHidden = StartHidden,
            CapturePositionHotkey = CapturePositionHotkey.Clone(),
            ToggleRunHotkey = ToggleRunHotkey.Clone(),
            PanicHotkey = PanicHotkey.Clone(),
            TelegramBotToken = TelegramBotToken,
            TelegramChatId = TelegramChatId,
            LastSequenceId = LastSequenceId,
            SequencesPanelWidth = SequencesPanelWidth,
            TrayHintShown = TrayHintShown,
        };
    }
}
