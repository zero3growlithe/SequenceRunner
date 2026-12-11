using System;
using System.Collections.Generic;
using System.Diagnostics;
using SequenceRunner.Native;

namespace SequenceRunner.Services;

/// <summary>Names offered by the pickers, so a process never has to be typed by hand.</summary>
public static class ProcessCatalog
{
    /// <summary>
    /// Every running process name, without the extension, sorted. Processes without a window are included
    /// because "wait until it opens" is most useful for programs that start in the background.
    /// </summary>
    public static List<string> RunningProcessNames()
    {
        SortedSet<string> names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Win32Input.WindowEntry entry in Win32Input.ListWindows())
        {
            if (entry.ProcessName.Length > 0)
            {
                names.Add(entry.ProcessName);
            }
        }
        try
        {
            foreach (Process process in Process.GetProcesses())
            {
                try
                {
                    names.Add(process.ProcessName);
                }
                catch (Exception)
                {
                    // a process that exited between the enumeration and the read
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        catch (Exception)
        {
            // the window list is still useful without the process list
        }
        return new List<string>(names);
    }

    /// <summary>The windows that are open right now, for the switch-window action.</summary>
    public static List<Win32Input.WindowEntry> OpenWindows()
    {
        return Win32Input.ListWindows();
    }
}
