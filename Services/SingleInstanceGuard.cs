using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace SequenceRunner.Services;

/// <summary>
/// Keeps the app to one copy per user session. Two copies would fight over the same sequences file and both
/// would answer the same global hotkeys, so the second launch rings the running copy and exits.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    /// <summary>Named event the running copy waits on to show a window that may be hidden in the tray.</summary>
    public const string ShowEventName = @"Local\SequenceRunner.Show";

    private Mutex? mutex;

    public SingleInstanceGuard(string mutexName)
    {
        mutex = new Mutex(initiallyOwned: false, mutexName, out bool createdNew);
        IsFirstInstance = createdNew;
    }

    public bool IsFirstInstance { get; }

    /// <summary>Asks the running copy to show itself. Does nothing when no copy is listening.</summary>
    public static void SignalRunningInstance()
    {
        try
        {
            using EventWaitHandle handle = EventWaitHandle.OpenExisting(ShowEventName);
            handle.Set();
        }
        catch (Exception)
        {
            // no listener, or no rights: the caller is shutting down anyway
        }
    }

    /// <summary>Brings the window of the copy that is already running to the front.</summary>
    public static void ActivateRunningInstance(string processName)
    {
        try
        {
            foreach (Process process in Process.GetProcessesByName(processName))
            {
                if (process.MainWindowHandle != IntPtr.Zero)
                {
                    ShowWindow(process.MainWindowHandle, 9);
                    SetForegroundWindow(process.MainWindowHandle);
                    break;
                }
            }
        }
        catch (Exception)
        {
            // nothing to activate
        }
    }

    public void Dispose()
    {
        mutex?.Dispose();
        mutex = null;
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);
}
