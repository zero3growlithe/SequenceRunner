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
}

public enum MouseButton
{
    Left,

    Right,

    Middle,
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
                return "Telegram: \"" + message + "\"";
            case ActionKind.Notification:
                return "Notify: \"" + (string.IsNullOrWhiteSpace(Title) ? Message : Title) + "\"";
            default:
                return "Action";
        }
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
