using System;
using Microsoft.Win32;

namespace SequenceRunner.Services;

/// <summary>Writes the per-user Run entry used by "start with Windows".</summary>
public static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private const string ValueName = AppInfo.ProductName;

    public static bool IsRegistered()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(ValueName) is string stored && stored.Length > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Adds or removes the entry; startHidden appends --hidden so the login start lands in the tray.</summary>
    public static bool Apply(bool enabled, bool startHidden, out string error)
    {
        error = string.Empty;
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true)
                ?? throw new InvalidOperationException("The Run key could not be opened.");
            if (enabled)
            {
                string executable = Environment.ProcessPath ?? string.Empty;
                if (executable.Length == 0)
                {
                    throw new InvalidOperationException("The path of the running program is unknown.");
                }
                string command = "\"" + executable + "\"" + (startHidden ? " --hidden" : string.Empty);
                key.SetValue(ValueName, command, RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, false);
            }
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }

    /// <summary>Explorer needs a nudge before a freshly written Run entry is visible to it.</summary>
    public static void RefreshShell()
    {
        try
        {
            NativeMethods.SendMessageTimeout(
                new IntPtr(0xFFFF),
                0x001A,
                IntPtr.Zero,
                "Environment",
                0,
                3000,
                out _);
        }
        catch (Exception)
        {
            // Cosmetic only.
        }
    }

    private static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeout(
            IntPtr window,
            uint message,
            IntPtr wParam,
            string lParam,
            uint flags,
            uint timeout,
            out IntPtr result);
    }
}
