using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using SequenceRunner.Models;

namespace SequenceRunner.Services;

/// <summary>
/// Blocks until one trigger's condition is met. Every wait is polled with <see cref="CancellationToken"/>
/// delays, so stopping a sequence interrupts a waiting trigger immediately.
/// </summary>
public sealed class TriggerWatcher
{
    private const int ProcessPollMilliseconds = 500;

    /// <summary>Waits for the trigger; the delegate receives human readable progress text.</summary>
    public async Task WaitAsync(TriggerDefinition trigger, Action<string> report, CancellationToken token)
    {
        switch (trigger.Kind)
        {
            case TriggerKind.TimeDelay:
                double seconds = Math.Max(0, trigger.DelaySeconds);
                if (seconds > 0)
                {
                    await DelayReporting(seconds, "Waiting " + Format(seconds) + " s", report, token).ConfigureAwait(false);
                }
                return;
            case TriggerKind.ClockTime:
                await WaitForClockTimeAsync(trigger, report, token).ConfigureAwait(false);
                return;
            case TriggerKind.ProcessClosed:
                await WaitForProcessCloseAsync(trigger, report, token).ConfigureAwait(false);
                return;
            case TriggerKind.ProcessOpened:
                await WaitForProcessOpenAsync(trigger, report, token).ConfigureAwait(false);
                return;
            case TriggerKind.MetricThreshold:
                await WaitForMetricAsync(trigger, report, token).ConfigureAwait(false);
                return;
            case TriggerKind.ScreenRegionChange:
                await WaitForRegionAsync(trigger, report, token).ConfigureAwait(false);
                return;
            default:
                throw new InvalidOperationException("Unknown trigger kind: " + trigger.Kind);
        }
    }

    /// <summary>
    /// Holds the sequence until the wall clock reaches a chosen time of day. The target is one fixed moment, so a
    /// PC that sleeps through it carries on right after waking instead of waiting for the next day, and a clock
    /// change is picked up on the next look instead of leaving a stale timer behind.
    /// </summary>
    private async Task WaitForClockTimeAsync(TriggerDefinition trigger, Action<string> report, CancellationToken token)
    {
        int minutes = TriggerDefinition.ParseClockTime(trigger.ClockTime);
        if (minutes < 0)
        {
            throw new InvalidOperationException("\"" + (trigger.ClockTime ?? string.Empty).Trim()
                + "\" is not a time of day; write it on the 24-hour clock, for example 20:30.");
        }
        string label = TriggerDefinition.ClockText(minutes);
        DateTime now = DateTime.Now;
        DateTime target = now.Date.AddMinutes(minutes);
        if (target <= now)
        {
            if (trigger.SkipIfPassedToday)
            {
                report(label + " has already passed today");
                return;
            }
            target = target.AddDays(1);
        }

        while (true)
        {
            double remaining = (target - DateTime.Now).TotalSeconds;
            if (remaining <= 0)
            {
                report("It is " + label);
                return;
            }
            report("Waiting until " + label + " — " + TriggerDefinition.DurationText(remaining) + " left");
            await Task.Delay(remaining > 2 ? 1000 : 250, token).ConfigureAwait(false);
        }
    }

    private async Task WaitForProcessCloseAsync(TriggerDefinition trigger, Action<string> report, CancellationToken token)
    {
        string name = TriggerDefinition.ShortProcessName(trigger.ProcessName);
        if (name.Length == 0)
        {
            throw new InvalidOperationException("The trigger has no process name to watch.");
        }
        string title = trigger.WindowTitleContains ?? string.Empty;
        bool seen = IsRunning(name, title);
        report(seen
            ? "Waiting for " + name + " to close"
            : "Waiting for " + name + " to start, then close");

        while (true)
        {
            await Task.Delay(ProcessPollMilliseconds, token).ConfigureAwait(false);
            bool running = IsRunning(name, title);
            if (!seen)
            {
                if (running)
                {
                    seen = true;
                    report(name + " is running; waiting for it to close");
                }
                continue;
            }
            if (!running)
            {
                report(name + " closed");
                return;
            }
        }
    }

    /// <summary>Fires when the program shows up; a program that is already running counts as opened.</summary>
    private async Task WaitForProcessOpenAsync(TriggerDefinition trigger, Action<string> report, CancellationToken token)
    {
        string name = TriggerDefinition.ShortProcessName(trigger.ProcessName);
        if (name.Length == 0)
        {
            throw new InvalidOperationException("The trigger has no process name to watch.");
        }
        string title = trigger.WindowTitleContains ?? string.Empty;
        if (IsRunning(name, title))
        {
            report(name + " is already running");
            return;
        }
        report("Waiting for " + name + " to start");
        while (true)
        {
            await Task.Delay(ProcessPollMilliseconds, token).ConfigureAwait(false);
            if (IsRunning(name, title))
            {
                report(name + " started");
                return;
            }
        }
    }

    private async Task WaitForMetricAsync(TriggerDefinition trigger, Action<string> report, CancellationToken token)
    {
        using MetricsSampler sampler = new MetricsSampler();
        int poll = Math.Max(50, trigger.PollMilliseconds);
        double threshold = trigger.Threshold;
        double sustained = Math.Max(0, trigger.SustainedSeconds);
        string unit = TriggerDefinition.Unit(trigger.Metric);
        DateTime? holdingSince = null;
        string lastText = string.Empty;

        while (true)
        {
            double? value = sampler.Sample(trigger.Metric);
            if (value is null)
            {
                string problem = sampler.LastError.Length > 0 ? sampler.LastError : "The counter is unavailable.";
                if (problem != lastText)
                {
                    lastText = problem;
                    report(problem);
                }
            }
            else
            {
                bool condition = trigger.Direction == ThresholdDirection.Below ? value.Value <= threshold : value.Value >= threshold;
                if (condition)
                {
                    holdingSince ??= DateTime.UtcNow;
                    double held = (DateTime.UtcNow - holdingSince.Value).TotalSeconds;
                    if (held >= sustained)
                    {
                        report(TriggerDefinition.MetricText(trigger.Metric) + " stayed "
                            + (trigger.Direction == ThresholdDirection.Below ? "below " : "above ")
                            + Format(threshold) + unit + " for " + Format(sustained) + " s");
                        return;
                    }
                    lastText = TriggerDefinition.MetricText(trigger.Metric) + " " + Format(value.Value) + unit
                        + " — condition holds, " + Format(Math.Max(0, sustained - held)) + " s to go";
                }
                else
                {
                    holdingSince = null;
                    lastText = TriggerDefinition.MetricText(trigger.Metric) + " " + Format(value.Value) + unit
                        + " — waiting for " + (trigger.Direction == ThresholdDirection.Below ? "below " : "above ")
                        + Format(threshold) + unit;
                }
                report(lastText);
            }
            await Task.Delay(poll, token).ConfigureAwait(false);
        }
    }

    private async Task WaitForRegionAsync(TriggerDefinition trigger, Action<string> report, CancellationToken token)
    {
        int poll = Math.Max(100, trigger.PollMilliseconds);
        using ScreenRegionSampler sampler = new ScreenRegionSampler(trigger.Region, trigger.PixelTolerance);
        // The first grab is only the baseline.
        string error;
        sampler.Capture(out error);
        report("Watching " + trigger.Region.Describe() + " for a " + Format(Math.Max(0.1, trigger.ChangePercent)) + "% change");

        while (true)
        {
            await Task.Delay(poll, token).ConfigureAwait(false);
            double changed = sampler.Capture(out error);
            if (error.Length > 0)
            {
                report(error);
                continue;
            }
            if (changed >= Math.Max(0.01, trigger.ChangePercent))
            {
                report(Format(changed) + "% of the region changed");
                return;
            }
            report(Format(changed) + "% of " + trigger.Region.Describe() + " changed — waiting for "
                + Format(trigger.ChangePercent) + "%");
        }
    }

    private static async Task DelayReporting(double seconds, string text, Action<string> report, CancellationToken token)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(seconds);
        report(text);
        while (true)
        {
            double remaining = (end - DateTime.UtcNow).TotalSeconds;
            if (remaining <= 0)
            {
                return;
            }
            report(text + " — " + Format(remaining) + " s left");
            await Task.Delay(500, token).ConfigureAwait(false);
        }
    }

    private static bool IsRunning(string processName, string titleFragment)
    {
        try
        {
            Process[] processes = Process.GetProcessesByName(processName);
            if (processes.Length == 0)
            {
                return false;
            }
            try
            {
                if (titleFragment.Length == 0)
                {
                    return true;
                }
                foreach (Process process in processes)
                {
                    try
                    {
                        if (process.MainWindowTitle.IndexOf(titleFragment, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return true;
                        }
                    }
                    catch (Exception)
                    {
                        // A process owned by another user or one that just exited: treat as no match.
                    }
                }
                return false;
            }
            finally
            {
                // Polling twice a second would leak one handle per running process otherwise.
                foreach (Process process in processes)
                {
                    process.Dispose();
                }
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string Format(double value)
    {
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
