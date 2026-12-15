using System;
using System.Globalization;

namespace SequenceRunner.Models;

/// <summary>What the sequencer does when it reaches an action step.</summary>
public enum ActionKind
{
    /// <summary>Click at a fixed screen position.</summary>
    MouseClick,

    /// <summary>Press a key combination once (or several times).</summary>
    KeyPress,

    /// <summary>Type a text through simulated keystrokes.</summary>
    TypeText,

    /// <summary>Pause, so a list of actions can be paced.</summary>
    Delay,

    /// <summary>Send a message through the configured Telegram bot.</summary>
    Telegram,

    /// <summary>Show a balloon in the notification area.</summary>
    Notification,

    /// <summary>Bring a window of a running program to the front, so the next clicks land in it.</summary>
    ActivateWindow,

    /// <summary>Start a program, document, folder or shortcut the way Explorer would.</summary>
    OpenTarget,

    /// <summary>Run a command through cmd.exe.</summary>
    RunCommand,

    /// <summary>Find a captured picture of a button on the screen and click its middle.</summary>
    ClickImage,
}

public enum MouseButton
{
    Left,

    Right,

    Middle,
}

/// <summary>How the Telegram action gets the message out of this PC.</summary>
public enum TelegramTransport
{
    /// <summary>Through the bot API with the token from the settings; nothing has to be running.</summary>
    Bot,

    /// <summary>
    /// Through the Telegram Desktop window of this PC, from the user's own account: Telegram is started from the
    /// path in the settings when it is not running.
    /// </summary>
    Desktop,
}

/// <summary>One step's work. Only the fields of <see cref="Kind"/> matter; the rest keep their defaults.</summary>
public sealed class ActionDefinition
{
    public ActionKind Kind { get; set; } = ActionKind.MouseClick;

    /// <summary>Screen position in virtual screen coordinates.</summary>
    public int X { get; set; }

    public int Y { get; set; }

    public MouseButton Button { get; set; } = MouseButton.Left;

    /// <summary>1 for a click, 2 for a double click.</summary>
    public int ClickCount { get; set; } = 1;

    /// <summary>A combination such as "Ctrl+Shift+S", "F5" or "Enter".</summary>
    public string Keys { get; set; } = string.Empty;

    /// <summary>How many times <see cref="Keys"/> is pressed.</summary>
    public int KeyRepeat { get; set; } = 1;

    public string Text { get; set; } = string.Empty;

    public double DelaySeconds { get; set; } = 1;

    /// <summary>Text of the Telegram message or of the balloon.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Title of the balloon; the Telegram action ignores it.</summary>
    public string Title { get; set; } = "SequenceRunner";

    /// <summary>When true the chat id of the settings is used; otherwise <see cref="TelegramChatId"/> is.</summary>
    public bool UseSettingsChat { get; set; } = true;

    public string TelegramChatId { get; set; } = string.Empty;

    public TelegramTransport TelegramTransport { get; set; } = TelegramTransport.Bot;

    /// <summary>Chat of the Telegram Desktop transport: "@username" or a phone number.</summary>
    public string TelegramDesktopChat { get; set; } = string.Empty;

    /// <summary>Process name of the window to activate, without the extension.</summary>
    public string TargetProcess { get; set; } = string.Empty;

    /// <summary>Optional part of the window title, so one document of a program can be chosen.</summary>
    public string TargetTitle { get; set; } = string.Empty;

    /// <summary>Program, document, folder or shortcut for the open action.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Command line arguments for <see cref="Path"/>.</summary>
    public string Arguments { get; set; } = string.Empty;

    /// <summary>Command passed to cmd.exe by the run-command action.</summary>
    public string CommandLine { get; set; } = string.Empty;

    /// <summary>Folder the command starts in; empty means the user's profile folder.</summary>
    public string WorkingDirectory { get; set; } = string.Empty;

    /// <summary>Run the command without a console window.</summary>
    public bool HideWindow { get; set; }

    /// <summary>Wait for the command to finish before the next step starts.</summary>
    public bool WaitForExit { get; set; }

    /// <summary>
    /// The area to look for, taken from the screen and stored as a base64 PNG so the sequences file stays
    /// self-contained and can be copied to another PC.
    /// </summary>
    public string TemplateImage { get; set; } = string.Empty;

    /// <summary>How alike the pixels have to be, from 0 (anything) to 1 (pixel perfect).</summary>
    public double MatchThreshold { get; set; } = 0.9;

    /// <summary>How long the action keeps looking for the picture before it gives up.</summary>
    public double SearchSeconds { get; set; } = 5;

    public string Describe()
    {
        switch (Kind)
        {
            case ActionKind.MouseClick:
                return ClickText(Button, ClickCount) + " at " + X.ToString(CultureInfo.InvariantCulture) + "," + Y.ToString(CultureInfo.InvariantCulture);
            case ActionKind.KeyPress:
                string keys = string.IsNullOrWhiteSpace(Keys) ? "a key" : Keys;
                return "Press " + keys + (KeyRepeat > 1 ? " ×" + KeyRepeat.ToString(CultureInfo.InvariantCulture) : string.Empty);
            case ActionKind.TypeText:
                string text = Text.Replace("\r", " ").Replace("\n", " ");
                if (text.Length > 40)
                {
                    text = text.Substring(0, 40) + "…";
                }
                return "Type \"" + text + "\"";
            case ActionKind.Delay:
                return "Pause " + DelaySeconds.ToString("0.##", CultureInfo.InvariantCulture) + " s";
            case ActionKind.Telegram:
                string message = Message.Replace("\r", " ").Replace("\n", " ");
                if (message.Length > 40)
                {
                    message = message.Substring(0, 40) + "…";
                }
                return (TelegramTransport == TelegramTransport.Desktop ? "Telegram Desktop: \"" : "Telegram: \"") + message + "\"";
            case ActionKind.Notification:
                return "Notify: \"" + (string.IsNullOrWhiteSpace(Title) ? Message : Title) + "\"";
            case ActionKind.ActivateWindow:
                string window = string.IsNullOrWhiteSpace(TargetProcess) ? "a window" : TargetProcess.Trim();
                string windowTitle = string.IsNullOrWhiteSpace(TargetTitle) ? string.Empty : " (title contains \"" + TargetTitle + "\")";
                return "Switch to " + window + windowTitle;
            case ActionKind.OpenTarget:
                return "Open " + Shorten(Path, 60);
            case ActionKind.RunCommand:
                return "Run " + Shorten(CommandLine, 60);
            case ActionKind.ClickImage:
                return TemplateImage.Length == 0
                    ? "Click a button on screen (no picture yet)"
                    : ClickText(Button, ClickCount) + " on a button found on screen (" + Percent(MatchThreshold) + " alike)";
            default:
                return "Action";
        }
    }

    private static string Percent(double value)
    {
        return (value * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
    }

    private static string Shorten(string text, int limit)
    {
        string oneLine = (text ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        if (oneLine.Length == 0)
        {
            return "nothing";
        }
        return oneLine.Length > limit ? oneLine.Substring(0, limit) + "…" : oneLine;
    }

    public static string ClickText(MouseButton button, int clickCount)
    {
        string name = button switch
        {
            MouseButton.Right => "Right click",
            MouseButton.Middle => "Middle click",
            _ => "Click",
        };
        if (clickCount >= 2)
        {
            return button == MouseButton.Left ? "Double click" : name + " ×2";
        }
        return name;
    }
}
