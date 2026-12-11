using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Input;

namespace SequenceRunner.Models;

/// <summary>
/// Win32 modifier bits, so the value can be handed to RegisterHotKey without a translation table:
/// MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8.
/// </summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Windows = 8,
}

/// <summary>One global keyboard shortcut: modifier bits plus a System.Windows.Input.Key name.</summary>
public sealed class HotkeyDefinition
{
    public HotkeyModifiers Modifiers { get; set; }

    /// <summary>Name of a <see cref="Key"/>, stored as text so the settings file stays readable.</summary>
    public string Key { get; set; } = string.Empty;

    public bool IsEmpty => string.IsNullOrWhiteSpace(Key) || string.Equals(Key, "None", StringComparison.OrdinalIgnoreCase);

    /// <summary>The key as an enum value, or null when the stored name no longer parses.</summary>
    public Key? ResolveKey()
    {
        if (IsEmpty)
        {
            return null;
        }
        if (Enum.TryParse(Key, true, out Key parsed) && parsed != System.Windows.Input.Key.None)
        {
            return parsed;
        }
        return null;
    }

    public HotkeyDefinition Clone()
    {
        return new HotkeyDefinition { Modifiers = Modifiers, Key = Key };
    }

    /// <summary>Text for a text box or a tooltip, for example "Ctrl+Alt+F9" or "Insert".</summary>
    public string Describe()
    {
        if (IsEmpty)
        {
            return "Not set";
        }
        StringBuilder text = new StringBuilder();
        foreach (HotkeyModifiers modifier in new[] { HotkeyModifiers.Control, HotkeyModifiers.Alt, HotkeyModifiers.Shift, HotkeyModifiers.Windows })
        {
            if ((Modifiers & modifier) == modifier)
            {
                text.Append(Name(modifier)).Append('+');
            }
        }
        Key? key = ResolveKey();
        text.Append(key is null ? "…" : key.Value.ToString());
        return text.ToString();
    }

    private static string Name(HotkeyModifiers modifier)
    {
        return modifier switch
        {
            HotkeyModifiers.Control => "Ctrl",
            HotkeyModifiers.Alt => "Alt",
            HotkeyModifiers.Shift => "Shift",
            HotkeyModifiers.Windows => "Win",
            _ => "None",
        };
    }
}

/// <summary>Named shortcuts the app listens for; one id per registration slot.</summary>
public enum GlobalHotkey
{
    /// <summary>Reads the mouse position, used while defining a click or a screen region.</summary>
    CapturePosition = 1,

    /// <summary>Starts the selected sequence, or stops the one that is running.</summary>
    ToggleRun = 2,
}
