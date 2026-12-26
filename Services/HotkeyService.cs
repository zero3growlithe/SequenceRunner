using System;
using System.Windows.Input;
using System.Windows.Interop;
using SequenceRunner.Models;
using SequenceRunner.Native;

namespace SequenceRunner.Services;

/// <summary>
/// Owns the global shortcuts. They live on a message-only window, so they keep working while the main window
/// is hidden in the tray, and they are registered again whenever the Settings window changes them.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;

    private const int MessageOnlyWindowParent = -3;

    private HwndSource? source;

    private AppSettings settings;

    /// <summary>Raised for the capture shortcut with the cursor position at the moment of the press.</summary>
    public event EventHandler<Win32Input.Point>? PositionCaptured;

    public event EventHandler? ToggleRunPressed;

    /// <summary>Raised for the stop shortcut, which ends every running sequence.</summary>
    public event EventHandler? PanicPressed;

    public HotkeyService(AppSettings settings)
    {
        this.settings = settings;
        HwndSourceParameters parameters = new HwndSourceParameters("SequenceRunnerHotkeys")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = new IntPtr(MessageOnlyWindowParent),
        };
        source = new HwndSource(parameters);
        source.AddHook(WindowProcedure);
        Register(settings);
    }

    /// <summary>Last registration problem, shown in the status bar so a conflicting shortcut is not silent.</summary>
    public string LastError { get; private set; } = string.Empty;

    /// <summary>Applies a new set of shortcuts; the old ones are released first.</summary>
    public void Apply(AppSettings updated)
    {
        settings = updated;
        Unregister();
        Register(updated);
    }

    private void Register(AppSettings current)
    {
        LastError = string.Empty;
        RegisterOne(GlobalHotkey.CapturePosition, current.CapturePositionHotkey, "capture position");
        RegisterOne(GlobalHotkey.ToggleRun, current.ToggleRunHotkey, "start/stop");
        RegisterOne(GlobalHotkey.PanicStop, current.PanicHotkey, "stop everything");
    }

    private void RegisterOne(GlobalHotkey id, HotkeyDefinition definition, string label)
    {
        if (source is null || definition.IsEmpty)
        {
            return;
        }
        Key? key = definition.ResolveKey();
        if (key is null)
        {
            LastError = "The " + label + " shortcut has no usable key.";
            return;
        }
        uint virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key.Value);
        if (virtualKey == 0)
        {
            LastError = "The " + label + " shortcut key is unknown to Windows.";
            return;
        }
        if (!Win32Input.RegisterHotKey(source.Handle, (int)id, (uint)definition.Modifiers, virtualKey))
        {
            LastError = "The " + label + " shortcut (" + definition.Describe() + ") is already taken by another program.";
        }
    }

    private void Unregister()
    {
        if (source is null)
        {
            return;
        }
        Win32Input.UnregisterHotKey(source.Handle, (int)GlobalHotkey.CapturePosition);
        Win32Input.UnregisterHotKey(source.Handle, (int)GlobalHotkey.ToggleRun);
        Win32Input.UnregisterHotKey(source.Handle, (int)GlobalHotkey.PanicStop);
    }

    private IntPtr WindowProcedure(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmHotkey)
        {
            return IntPtr.Zero;
        }
        int id = wParam.ToInt32();
        if (id == (int)GlobalHotkey.CapturePosition)
        {
            handled = true;
            PositionCaptured?.Invoke(this, Win32Input.CursorPosition());
        }
        else if (id == (int)GlobalHotkey.ToggleRun)
        {
            handled = true;
            ToggleRunPressed?.Invoke(this, EventArgs.Empty);
        }
        else if (id == (int)GlobalHotkey.PanicStop)
        {
            handled = true;
            PanicPressed?.Invoke(this, EventArgs.Empty);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        if (source is not null)
        {
            source.RemoveHook(WindowProcedure);
            source.Dispose();
            source = null;
        }
    }
}
