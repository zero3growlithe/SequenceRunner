using System;
using System.Globalization;

namespace SequenceRunner.Models;

/// <summary>What the sequencer waits for before it runs the next action.</summary>
public enum TriggerKind
{
    /// <summary>A fixed number of seconds passes.</summary>
    TimeDelay,

    /// <summary>A process (and optionally a window of it) that was running is gone.</summary>
    ProcessClosed,

    /// <summary>A process starts, or is already running when the wait begins.</summary>
    ProcessOpened,

    /// <summary>A measured value stays below or above a threshold for a while.</summary>
    MetricThreshold,

    /// <summary>A rectangle of the screen changes by a percentage of its pixels.</summary>
    ScreenRegionChange,
}

/// <summary>Measured values the metric trigger can watch.</summary>
public enum MonitorMetric
{
    Cpu,

    Memory,

    Disk,

    /// <summary>Bytes per second over every network interface, shown in MB/s.</summary>
    Network,

    Gpu,
}

public enum ThresholdDirection
{
    Below,

    Above,
}

/// <summary>A rectangle in virtual screen coordinates, so secondary monitors work too.</summary>
public sealed class ScreenRegion
{
    public int X { get; set; }

    public int Y { get; set; }

    public int Width { get; set; } = 200;

    public int Height { get; set; } = 200;

    public string Describe()
    {
        return Width.ToString(CultureInfo.InvariantCulture) + "×" + Height.ToString(CultureInfo.InvariantCulture)
            + " at " + X.ToString(CultureInfo.InvariantCulture) + "," + Y.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>One wait condition. Only the fields of <see cref="Kind"/> matter; the rest keep their defaults.</summary>
public sealed class TriggerDefinition
{
    public TriggerKind Kind { get; set; } = TriggerKind.TimeDelay;

    public double DelaySeconds { get; set; } = 5;

    /// <summary>Process name without the extension; a path is accepted and reduced to its file name.</summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>Optional part of the window title, so one process can be watched per document.</summary>
    public string WindowTitleContains { get; set; } = string.Empty;

    public MonitorMetric Metric { get; set; } = MonitorMetric.Cpu;

    public ThresholdDirection Direction { get; set; } = ThresholdDirection.Below;

    /// <summary>Percent for CPU, memory, disk and GPU; megabytes per second for the network.</summary>
    public double Threshold { get; set; } = 10;

    /// <summary>How long the value has to stay on the chosen side of the threshold before the trigger fires.</summary>
    public double SustainedSeconds { get; set; } = 5;

    public ScreenRegion Region { get; set; } = new ScreenRegion();

    /// <summary>Percentage of the region's pixels that have to change to fire the trigger.</summary>
    public double ChangePercent { get; set; } = 10;

    /// <summary>How often the value is sampled. Screen regions capture the whole rectangle, so keep it slow.</summary>
    public int PollMilliseconds { get; set; } = 250;

    /// <summary>Per-channel difference a pixel may show before it counts as changed.</summary>
    public double PixelTolerance { get; set; } = 16;

    public string Describe()
    {
        switch (Kind)
        {
            case TriggerKind.TimeDelay:
                return "Wait " + Number(DelaySeconds) + " s";
            case TriggerKind.ProcessClosed:
                string watched = string.IsNullOrWhiteSpace(ProcessName) ? "a process" : ShortProcessName(ProcessName);
                string title = string.IsNullOrWhiteSpace(WindowTitleContains) ? string.Empty : " (title contains \"" + WindowTitleContains + "\")";
                return "Wait until " + watched + title + " closes";
            case TriggerKind.ProcessOpened:
                string opened = string.IsNullOrWhiteSpace(ProcessName) ? "a process" : ShortProcessName(ProcessName);
                string openedTitle = string.IsNullOrWhiteSpace(WindowTitleContains) ? string.Empty : " (title contains \"" + WindowTitleContains + "\")";
                return "Wait until " + opened + openedTitle + " opens";
            case TriggerKind.MetricThreshold:
                return "Wait until " + MetricText(Metric) + " stays " + (Direction == ThresholdDirection.Below ? "below " : "above ")
                    + Number(Threshold) + Unit(Metric) + " for " + Number(SustainedSeconds) + " s";
            case TriggerKind.ScreenRegionChange:
                return "Wait until " + Number(ChangePercent) + "% of " + Region.Describe() + " changes";
            default:
                return "Wait";
        }
    }

    public static string MetricText(MonitorMetric metric)
    {
        return metric switch
        {
            MonitorMetric.Cpu => "CPU usage",
            MonitorMetric.Memory => "memory usage",
            MonitorMetric.Disk => "disk usage",
            MonitorMetric.Network => "network transfer",
            MonitorMetric.Gpu => "GPU usage",
            _ => "usage",
        };
    }

    public static string Unit(MonitorMetric metric)
    {
        return metric == MonitorMetric.Network ? " MB/s" : "%";
    }

    /// <summary>"C:\Games\game.exe" becomes "game", matching how the trigger looks the process up.</summary>
    public static string ShortProcessName(string processName)
    {
        string name = processName.Trim().Trim('"');
        int slash = name.LastIndexOfAny(new[] { '\\', '/' });
        if (slash >= 0 && slash < name.Length - 1)
        {
            name = name.Substring(slash + 1);
        }
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name.Substring(0, name.Length - 4);
        }
        return name;
    }

    private static string Number(double value)
    {
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
