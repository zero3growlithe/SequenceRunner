using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Input;

namespace SequenceRunner.Native;

/// <summary>
/// The whole of the app's Win32 surface: simulated mouse and keyboard input, the cursor position, global
/// hotkeys and the two window calls that bring a dialog back to the front.
/// </summary>
public static class Win32Input
{
    public const uint InputMouse = 0;
    public const uint InputKeyboard = 1;

    public const uint MouseMove = 0x0001;
    public const uint MouseLeftDown = 0x0002;
    public const uint MouseLeftUp = 0x0004;
    public const uint MouseRightDown = 0x0008;
    public const uint MouseRightUp = 0x0010;
    public const uint MouseMiddleDown = 0x0020;
    public const uint MouseMiddleUp = 0x0040;
    public const uint MouseAbsolute = 0x8000;
    public const uint MouseVirtualDesk = 0x4000;

    public const uint KeyUp = 0x0002;
    public const uint KeyUnicode = 0x0004;

    public const int VirtualScreenLeft = 76;
    public const int VirtualScreenTop = 77;
    public const int VirtualScreenWidth = 78;
    public const int VirtualScreenHeight = 79;

    public const int SwShow = 5;
    public const int SwRestore = 9;

    public const uint SwpNoActivate = 0x0010;
    public const uint SwpShowWindow = 0x0040;
    public const int GwlExStyle = -20;
    public const int WsExTransparent = 0x00000020;
    public const int WsExLayered = 0x00080000;
    public const int WsExNoActivate = 0x08000000;
    public static readonly IntPtr HwndTopmost = new IntPtr(-1);

    /// <summary>Places a window on the virtual screen rectangle, in physical pixels, without resizing the app.</summary>
    public static void PlaceOnVirtualScreen(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return;
        }
        int left = GetSystemMetrics(VirtualScreenLeft);
        int top = GetSystemMetrics(VirtualScreenTop);
        int width = Math.Max(1, GetSystemMetrics(VirtualScreenWidth));
        int height = Math.Max(1, GetSystemMetrics(VirtualScreenHeight));
        SetWindowPos(window, HwndTopmost, left, top, width, height, SwpShowWindow | SwpNoActivate);
    }

    /// <summary>Lets the mouse through, so an overlay that only draws a frame does not swallow clicks.</summary>
    public static void MakeClickThrough(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return;
        }
        int style = GetWindowLong(window, GwlExStyle);
        SetWindowLong(window, GwlExStyle, style | WsExTransparent | WsExLayered | WsExNoActivate);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion
    {
        [FieldOffset(0)]
        public MouseInput Mouse;

        [FieldOffset(0)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint inputCount, Input[] inputs, int size);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    public static extern bool BringWindowToTop(IntPtr window);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int maximum);

    [DllImport("user32.dll")]
    public static extern int GetWindowTextLength(IntPtr window);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool AttachThreadInput(uint attachTo, uint attachFrom, bool attach);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int SetWindowLong(IntPtr window, int index, int newValue);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr window, int id);

    /// <summary>Restore, raise and focus a window; returns false when Windows refused the focus change.</summary>
    public static bool ActivateWindow(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return false;
        }
        try
        {
            ShowWindow(window, IsIconic(window) ? SwRestore : SwShow);
            uint targetThread = GetWindowThreadProcessId(window, out _);
            uint thisThread = GetCurrentThreadId();
            IntPtr foreground = GetForegroundWindow();
            uint foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out _);
            bool attached = false;
            if (foregroundThread != 0 && foregroundThread != thisThread)
            {
                // Windows only lets the foreground thread hand the focus over, so join it for the call.
                attached = AttachThreadInput(thisThread, foregroundThread, true);
            }
            bool raised = SetForegroundWindow(window);
            BringWindowToTop(window);
            if (attached)
            {
                AttachThreadInput(thisThread, foregroundThread, false);
            }
            return raised;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Callback shape of <see cref="EnumWindows"/>.</summary>
    public delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);

    /// <summary>Every visible top-level window that has a title, which is what the pickers show.</summary>
    public static List<WindowEntry> ListWindows()
    {
        List<WindowEntry> entries = new List<WindowEntry>();
        EnumWindows((window, _) =>
        {
            try
            {
                if (!IsWindowVisible(window))
                {
                    return true;
                }
                int length = GetWindowTextLength(window);
                if (length <= 0)
                {
                    return true;
                }
                System.Text.StringBuilder builder = new System.Text.StringBuilder(length + 1);
                if (GetWindowText(window, builder, builder.Capacity) <= 0)
                {
                    return true;
                }
                string title = builder.ToString();
                if (title.Length == 0)
                {
                    return true;
                }
                GetWindowThreadProcessId(window, out uint processId);
                string process = string.Empty;
                try
                {
                    using System.Diagnostics.Process owner = System.Diagnostics.Process.GetProcessById((int)processId);
                    process = owner.ProcessName;
                }
                catch (Exception)
                {
                    // A window whose process is already gone still shows a title; keep it without a name.
                }
                entries.Add(new WindowEntry(window, process, title));
            }
            catch (Exception)
            {
                // a window that vanished between the enumeration and the read
            }
            return true;
        }, IntPtr.Zero);
        entries.Sort((left, right) => string.Compare(left.Display, right.Display, StringComparison.OrdinalIgnoreCase));
        return entries;
    }

    /// <summary>Current cursor position in virtual screen coordinates.</summary>
    public static Point CursorPosition()
    {
        GetCursorPos(out Point point);
        return point;
    }

    /// <summary>
    /// Presses and releases the mouse at a virtual screen coordinate. The move is part of the same
    /// SendInput batch as the button, which is what applications that look at the message queue expect.
    /// </summary>
    public static void Click(int x, int y, bool rightButton, bool middleButton, int clickCount)
    {
        int left = GetSystemMetrics(VirtualScreenLeft);
        int top = GetSystemMetrics(VirtualScreenTop);
        int width = Math.Max(1, GetSystemMetrics(VirtualScreenWidth));
        int height = Math.Max(1, GetSystemMetrics(VirtualScreenHeight));

        int normalizedX = (int)Math.Round((x - left) * 65535.0 / Math.Max(1, width - 1));
        int normalizedY = (int)Math.Round((y - top) * 65535.0 / Math.Max(1, height - 1));

        uint down = middleButton ? MouseMiddleDown : rightButton ? MouseRightDown : MouseLeftDown;
        uint up = middleButton ? MouseMiddleUp : rightButton ? MouseRightUp : MouseLeftUp;
        int repeats = Math.Max(1, clickCount);

        for (int click = 0; click < repeats; click++)
        {
            Input move = MouseEvent(normalizedX, normalizedY, 0, MouseMove | MouseAbsolute | MouseVirtualDesk);
            Input press = MouseEvent(normalizedX, normalizedY, 0, down);
            Input release = MouseEvent(normalizedX, normalizedY, 0, up);
            SendInput(3, new[] { move, press, release }, Marshal.SizeOf<Input>());
            if (repeats > 1)
            {
                System.Threading.Thread.Sleep(60);
            }
        }
    }

    /// <summary>
    /// Sends a combination such as "Ctrl+Shift+S" or "Enter" once per repeat. Unparsable parts are skipped
    /// rather than thrown, so a mistyped step does not stop the rest of the sequence.
    /// </summary>
    public static bool SendKeyCombination(string combination, int repeat)
    {
        List<ushort> modifiers = new List<ushort>();
        string keyName = combination ?? string.Empty;
        foreach (string part in keyName.Split('+'))
        {
            string token = part.Trim();
            if (token.Length == 0)
            {
                continue;
            }
            switch (token.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers.Add(0x11);
                    break;
                case "alt":
                    modifiers.Add(0x12);
                    break;
                case "shift":
                    modifiers.Add(0x10);
                    break;
                case "win":
                case "windows":
                    modifiers.Add(0x5B);
                    break;
                default:
                    keyName = token;
                    break;
            }
        }

        if (!Enum.TryParse(keyName, true, out Key key) || key == Key.None)
        {
            return false;
        }
        ushort virtualKey = (ushort)KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == 0)
        {
            return false;
        }

        for (int press = 0; press < Math.Max(1, repeat); press++)
        {
            List<Input> batch = new List<Input>();
            foreach (ushort modifier in modifiers)
            {
                batch.Add(KeyboardEvent(modifier, 0));
            }
            batch.Add(KeyboardEvent(virtualKey, 0));
            batch.Add(KeyboardEvent(virtualKey, KeyUp));
            for (int index = modifiers.Count - 1; index >= 0; index--)
            {
                batch.Add(KeyboardEvent(modifiers[index], KeyUp));
            }
            SendInput((uint)batch.Count, batch.ToArray(), Marshal.SizeOf<Input>());
            if (repeat > 1)
            {
                System.Threading.Thread.Sleep(30);
            }
        }
        return true;
    }

    /// <summary>Types a text as unicode keystrokes; newlines and tabs become Enter and Tab.</summary>
    public static void TypeText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }
        foreach (char character in text)
        {
            if (character == '\r')
            {
                continue;
            }
            List<Input> batch = new List<Input>();
            if (character == '\n')
            {
                batch.Add(KeyboardEvent(0x0D, 0));
                batch.Add(KeyboardEvent(0x0D, KeyUp));
            }
            else if (character == '\t')
            {
                batch.Add(KeyboardEvent(0x09, 0));
                batch.Add(KeyboardEvent(0x09, KeyUp));
            }
            else
            {
                batch.Add(KeyboardEvent(character, KeyUnicode));
                batch.Add(KeyboardEvent(character, KeyUnicode | KeyUp));
            }
            SendInput((uint)batch.Count, batch.ToArray(), Marshal.SizeOf<Input>());
            System.Threading.Thread.Sleep(8);
        }
    }

    private static Input MouseEvent(int dx, int dy, uint data, uint flags)
    {
        Input input = new Input { Type = InputMouse };
        input.Data.Mouse = new MouseInput { Dx = dx, Dy = dy, MouseData = data, Flags = flags };
        return input;
    }

    private static Input KeyboardEvent(ushort virtualKey, uint flags)
    {
        Input input = new Input { Type = InputKeyboard };
        input.Data.Keyboard = new KeyboardInput { VirtualKey = virtualKey, ScanCode = 0, Flags = flags };
        return input;
    }

    /// <summary>Reads "Ctrl+Shift+S" into modifier bits plus a key, for the settings and the editors.</summary>
    public static string DescribePosition(int x, int y)
    {
        return x.ToString(CultureInfo.InvariantCulture) + ", " + y.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>One visible window: its handle, the process that owns it and the title the user sees.</summary>
public sealed class WindowEntry
{
    public WindowEntry(IntPtr handle, string processName, string title)
    {
        Handle = handle;
        ProcessName = processName;
        Title = title;
    }

    public IntPtr Handle { get; }

    public string ProcessName { get; }

    public string Title { get; }

    /// <summary>Text for the pickers: the program first, then the window title.</summary>
    public string Display => ProcessName.Length > 0 ? ProcessName + " — " + Title : Title;

    public override string ToString() => Display;
}
