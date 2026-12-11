using System;
using System.Windows.Controls;
using System.Windows.Input;
using SequenceRunner.Models;

namespace SequenceRunner.Controls;

/// <summary>
/// A read-only box that records the next key combination pressed while it has the focus. Backspace or Delete
/// clears it. Modifier keys alone only update the preview, so "Ctrl" then "S" records Ctrl+S.
/// </summary>
public sealed class HotkeyTextBox : TextBox
{
    private HotkeyDefinition hotkey = new HotkeyDefinition();

    public HotkeyTextBox()
    {
        IsReadOnly = true;
        Cursor = Cursors.Arrow;
        ToolTip = "Click here, then press the combination. Backspace clears it.";
        PreviewKeyDown += OnPreviewKeyDown;
        GotKeyboardFocus += (_, _) => ShowPreview();
        LostKeyboardFocus += (_, _) => Text = hotkey.Describe();
        Text = hotkey.Describe();
    }

    /// <summary>Raised after the recorded combination changed.</summary>
    public event EventHandler? HotkeyChanged;

    public HotkeyDefinition Hotkey
    {
        get => hotkey;
        set
        {
            hotkey = value ?? new HotkeyDefinition();
            Text = hotkey.Describe();
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None)
        {
            ShowPreview();
            return;
        }
        if (key == Key.Tab)
        {
            // Let the focus move on, otherwise a keyboard-only user cannot leave the box.
            return;
        }

        e.Handled = true;
        if (key is Key.Back or Key.Delete or Key.Escape)
        {
            hotkey = new HotkeyDefinition();
            Text = hotkey.Describe();
            HotkeyChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        HotkeyModifiers modifiers = HotkeyModifiers.None;
        ModifierKeys pressed = Keyboard.Modifiers;
        if ((pressed & ModifierKeys.Control) != 0)
        {
            modifiers |= HotkeyModifiers.Control;
        }
        if ((pressed & ModifierKeys.Alt) != 0)
        {
            modifiers |= HotkeyModifiers.Alt;
        }
        if ((pressed & ModifierKeys.Shift) != 0)
        {
            modifiers |= HotkeyModifiers.Shift;
        }
        if ((pressed & ModifierKeys.Windows) != 0)
        {
            modifiers |= HotkeyModifiers.Windows;
        }

        hotkey = new HotkeyDefinition { Modifiers = modifiers, Key = key.ToString() };
        Text = hotkey.Describe();
        HotkeyChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowPreview()
    {
        HotkeyModifiers modifiers = HotkeyModifiers.None;
        ModifierKeys pressed = Keyboard.Modifiers;
        if ((pressed & ModifierKeys.Control) != 0)
        {
            modifiers |= HotkeyModifiers.Control;
        }
        if ((pressed & ModifierKeys.Alt) != 0)
        {
            modifiers |= HotkeyModifiers.Alt;
        }
        if ((pressed & ModifierKeys.Shift) != 0)
        {
            modifiers |= HotkeyModifiers.Shift;
        }
        if ((pressed & ModifierKeys.Windows) != 0)
        {
            modifiers |= HotkeyModifiers.Windows;
        }
        Text = modifiers == HotkeyModifiers.None ? "Press a combination…" : new HotkeyDefinition { Modifiers = modifiers }.Describe() + "…";
    }
}
