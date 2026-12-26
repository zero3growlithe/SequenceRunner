using System;
using System.Collections.Generic;
using System.Windows.Input;

namespace SequenceRunner.Controls;

/// <summary>One entry of the key list: the <see cref="Key"/> behind it and the label the list shows.</summary>
public sealed class KeyboardKey
{
    public KeyboardKey(Key key, string label)
    {
        Key = key;
        Label = label;
    }

    public Key Key { get; }

    /// <summary>The Key enum name, which is exactly what a key-press action stores.</summary>
    public string Name => Key.ToString();

    public string Label { get; }

    public override string ToString()
    {
        return Label;
    }
}

/// <summary>
/// Every key a key-press action can be set to by hand, in keyboard order. The capture box cannot record Tab,
/// Enter, Esc or the arrow keys — pressing them moves the focus on instead of being recorded — and a modifier
/// it never sees cannot be added there either, so this list is the way to those combinations. Names are looked
/// up in the Key enum when the app starts, so a name this version does not know is left out rather than
/// breaking the step editor.
/// </summary>
public static class KeyboardKeyCatalog
{
    private static readonly (string Name, string Label)[] SpecialKeys =
    {
        ("Tab", "Tab"), ("Enter", "Enter"), ("Space", "Space"), ("Back", "Backspace"),
        ("Escape", "Esc"), ("Capital", "Caps Lock"), ("Insert", "Insert"), ("Delete", "Delete"),
        ("Home", "Home"), ("End", "End"), ("PageUp", "Page Up"), ("PageDown", "Page Down"),
        ("Left", "Left arrow"), ("Up", "Up arrow"), ("Right", "Right arrow"), ("Down", "Down arrow"),
        ("Snapshot", "Print Screen"), ("Pause", "Pause"), ("Apps", "Menu key"),
        ("NumLock", "Num Lock"), ("Scroll", "Scroll Lock"), ("Clear", "Clear"),
        ("NumPad0", "Num 0"), ("NumPad1", "Num 1"), ("NumPad2", "Num 2"), ("NumPad3", "Num 3"),
        ("NumPad4", "Num 4"), ("NumPad5", "Num 5"), ("NumPad6", "Num 6"), ("NumPad7", "Num 7"),
        ("NumPad8", "Num 8"), ("NumPad9", "Num 9"),
        ("Multiply", "Num *"), ("Add", "Num +"), ("Subtract", "Num -"), ("Decimal", "Num ."),
        ("Divide", "Num /"),
        ("OemMinus", "Minus"), ("OemPlus", "Plus"), ("OemOpenBrackets", "Left bracket"),
        ("OemCloseBrackets", "Right bracket"), ("OemPipe", "Backslash"), ("OemSemicolon", "Semicolon"),
        ("OemQuotes", "Quote"), ("OemComma", "Comma"), ("OemPeriod", "Period"),
        ("OemQuestion", "Slash"), ("OemTilde", "Tilde"), ("OemBackslash", "Oem backslash"),
    };

    /// <summary>The list, built once: letters, the number row, the function keys, then everything else.</summary>
    public static IReadOnlyList<KeyboardKey> All { get; } = Build();

    /// <summary>The list entry for a key name read from a sequence file, or null when it is not listed.</summary>
    public static KeyboardKey? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }
        foreach (KeyboardKey key in All)
        {
            if (string.Equals(key.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return key;
            }
        }
        return null;
    }

    private static IReadOnlyList<KeyboardKey> Build()
    {
        List<KeyboardKey> keys = new List<KeyboardKey>();
        for (char letter = 'A'; letter <= 'Z'; letter++)
        {
            Add(keys, letter.ToString(), letter.ToString());
        }
        for (int digit = 0; digit <= 9; digit++)
        {
            string number = digit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Add(keys, "D" + number, number);
        }
        for (int number = 1; number <= 24; number++)
        {
            string label = "F" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Add(keys, label, label);
        }
        foreach ((string name, string label) in SpecialKeys)
        {
            Add(keys, name, label);
        }
        return keys;
    }

    private static void Add(List<KeyboardKey> keys, string name, string label)
    {
        // Parsing is the whole test: a name this build of WPF does not know simply never reaches the list.
        if (Enum.TryParse(name, true, out Key key) && key != Key.None)
        {
            keys.Add(new KeyboardKey(key, label));
        }
    }
}
