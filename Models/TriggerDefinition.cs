using System;
using System.Globalization;

namespace SequenceRunner.Models;

/// <summary>What the sequencer waits for before it runs the next action.</summary>
public enum TriggerKind
{
    /// <summary>A fixed number of seconds passes.</summary>
    TimeDelay,

    /// <summary>The wall clock reaches a chosen time of day, such as 20:30.</summary>
    ClockTime,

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

    /// <summary>Time of day the wait ends, written as 24-hour "HH:mm" such as "20:30".</summary>
    public string ClockTime { get; set; } = "20:00";

    /// <summary>
    /// When the chosen time has already passed today: true carries on straight away, false waits for the same
    /// time tomorrow.
    /// </summary>
    public bool SkipIfPassedToday { get; set; }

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
            case TriggerKind.ClockTime:
                int clock = ParseClockTime(ClockTime);
                string when = clock >= 0 ? ClockText(clock) : (string.IsNullOrWhiteSpace(ClockTime) ? "a time" : "\"" + ClockTime.Trim() + "\"");
                return "Wait until " + when + (SkipIfPassedToday ? " (at once if it has already passed)" : string.Empty);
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

    /// <summary>
    /// Reads a time of day written as "20:30", "9:05" or "2030" into minutes after midnight; -1 when the text
    /// is not a time on a 24-hour clock.
    /// </summary>
    public static int ParseClockTime(string? text)
    {
        string value = (text ?? string.Empty).Trim().Replace('.', ':');
        if (value.Length == 0)
        {
            return -1;
        }
        string hoursText;
        string minutesText;
        int separator = value.IndexOf(':');
        if (separator < 0)
        {
            // "2030" is twenty thirty, "20" is twenty hundred.
            if (value.Length > 4)
            {
                return -1;
            }
            if (value.Length <= 2)
            {
                hoursText = value;
                minutesText = "0";
            }
            else
            {
                hoursText = value.Substring(0, value.Length - 2);
                minutesText = value.Substring(value.Length - 2);
            }
        }
        else
        {
            hoursText = value.Substring(0, separator);
            minutesText = value.Substring(separator + 1);
        }
        if (!int.TryParse(hoursText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hours)
            || !int.TryParse(minutesText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes))
        {
            return -1;
        }
        if (hours < 0 || hours > 23 || minutes < 0 || minutes > 59)
        {
            return -1;
        }
        return (hours * 60) + minutes;
    }

    /// <summary>"20:30" from minutes after midnight, so the steps always read the same way.</summary>
    public static string ClockText(int minutesAfterMidnight)
    {
        int value = Math.Max(0, minutesAfterMidnight);
        return (value / 60).ToString("00", CultureInfo.InvariantCulture) + ":"
            + (value % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>"3 h 12 min" or "45 s" for the progress line of a wait.</summary>
    public static string DurationText(double seconds)
    {
        int total = (int)Math.Ceiling(Math.Max(0, seconds));
        if (total < 60)
        {
            return total.ToString(CultureInfo.InvariantCulture) + " s";
        }
        int hours = total / 3600;
        int minutes = (total % 3600) / 60;
        if (hours == 0)
        {
            return minutes.ToString(CultureInfo.InvariantCulture) + " min";
        }
        return hours.ToString(CultureInfo.InvariantCulture) + " h " + minutes.ToString(CultureInfo.InvariantCulture) + " min";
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
