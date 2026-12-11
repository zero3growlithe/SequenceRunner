using System;
using System.Collections.Generic;
using System.Diagnostics;
using SequenceRunner.Models;

namespace SequenceRunner.Services;

/// <summary>
/// Reads the usage numbers behind the metric trigger from Windows performance counters.
/// Every counter is created defensively: a machine without the GPU Engine category (old Windows, a server
/// build, a broken counter registry) reports null for that metric instead of stopping the sequence.
/// </summary>
public sealed class MetricsSampler : IDisposable
{
    private readonly PerformanceCounter? cpu;

    private readonly PerformanceCounter? memory;

    private readonly PerformanceCounter? disk;

    private List<PerformanceCounter> network = new List<PerformanceCounter>();

    private List<PerformanceCounter> gpu = new List<PerformanceCounter>();

    private DateTime networkRefreshed = DateTime.MinValue;

    private DateTime gpuRefreshed = DateTime.MinValue;

    public MetricsSampler()
    {
        cpu = TryCreate("Processor", "% Processor Time", "_Total");
        memory = TryCreate("Memory", "% Committed Bytes In Use", string.Empty);
        disk = TryCreate("PhysicalDisk", "% Disk Time", "_Total");
        RefreshNetworkCounters();
        RefreshGpuCounters();
    }

    /// <summary>Human readable problem of the last sample, empty when everything worked.</summary>
    public string LastError { get; private set; } = string.Empty;

    /// <summary>
    /// The current value: a percentage for CPU, memory, disk and GPU, megabytes per second for the network.
    /// Null means the counter is missing on this machine.
    /// </summary>
    public double? Sample(MonitorMetric metric)
    {
        LastError = string.Empty;
        switch (metric)
        {
            case MonitorMetric.Cpu:
                return Read(cpu, 0, 100, "CPU usage");
            case MonitorMetric.Memory:
                return Read(memory, 0, 100, "memory usage");
            case MonitorMetric.Disk:
                return Read(disk, 0, 100, "disk usage");
            case MonitorMetric.Network:
                return ReadNetwork();
            case MonitorMetric.Gpu:
                return ReadGpu();
            default:
                return null;
        }
    }

    private double? Read(PerformanceCounter? counter, double minimum, double maximum, string label)
    {
        if (counter is null)
        {
            LastError = label + " is not available on this machine.";
            return null;
        }
        try
        {
            double value = counter.NextValue();
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return null;
            }
            return Math.Clamp(value, minimum, maximum);
        }
        catch (Exception exception)
        {
            LastError = label + " could not be read: " + exception.Message;
            return null;
        }
    }

    private double? ReadNetwork()
    {
        if ((DateTime.UtcNow - networkRefreshed).TotalSeconds > 5)
        {
            RefreshNetworkCounters();
        }
        if (network.Count == 0)
        {
            LastError = "No network interface counter was found.";
            return null;
        }
        double bytesPerSecond = 0;
        foreach (PerformanceCounter counter in network)
        {
            try
            {
                double value = counter.NextValue();
                if (!double.IsNaN(value) && !double.IsInfinity(value) && value > 0)
                {
                    bytesPerSecond += value;
                }
            }
            catch (Exception)
            {
                // an adapter that disappeared mid-sample is simply not counted
            }
        }
        return bytesPerSecond / (1024.0 * 1024.0);
    }

    private double? ReadGpu()
    {
        if ((DateTime.UtcNow - gpuRefreshed).TotalSeconds > 5)
        {
            RefreshGpuCounters();
        }
        if (gpu.Count == 0)
        {
            LastError = "The GPU Engine counters are not available on this machine.";
            return null;
        }
        double total = 0;
        foreach (PerformanceCounter counter in gpu)
        {
            try
            {
                double value = counter.NextValue();
                if (!double.IsNaN(value) && !double.IsInfinity(value) && value > 0)
                {
                    total += value;
                }
            }
            catch (Exception)
            {
                // a process that ended between the enumeration and the read
            }
        }
        return Math.Clamp(total, 0, 100);
    }

    private void RefreshNetworkCounters()
    {
        DisposeAll(network);
        network = new List<PerformanceCounter>();
        networkRefreshed = DateTime.UtcNow;
        const string category = "Network Interface";
        try
        {
            if (!PerformanceCounterCategory.Exists(category))
            {
                return;
            }
            PerformanceCounterCategory interfaceCategory = new PerformanceCounterCategory(category);
            foreach (string instance in interfaceCategory.GetInstanceNames())
            {
                if (instance.IndexOf("Loopback", StringComparison.OrdinalIgnoreCase) >= 0
                    || instance.IndexOf("isatap", StringComparison.OrdinalIgnoreCase) >= 0
                    || instance.IndexOf("Teredo", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }
                PerformanceCounter? counter = TryCreate(category, "Bytes Total/sec", instance);
                if (counter is not null)
                {
                    network.Add(counter);
                }
            }
        }
        catch (Exception)
        {
            DisposeAll(network);
            network = new List<PerformanceCounter>();
        }
    }

    private void RefreshGpuCounters()
    {
        DisposeAll(gpu);
        gpu = new List<PerformanceCounter>();
        gpuRefreshed = DateTime.UtcNow;
        const string category = "GPU Engine";
        try
        {
            if (!PerformanceCounterCategory.Exists(category))
            {
                return;
            }
            PerformanceCounterCategory engineCategory = new PerformanceCounterCategory(category);
            foreach (string instance in engineCategory.GetInstanceNames())
            {
                PerformanceCounter? counter = TryCreate(category, "Utilization Percentage", instance);
                if (counter is not null)
                {
                    gpu.Add(counter);
                }
            }
        }
        catch (Exception)
        {
            DisposeAll(gpu);
            gpu = new List<PerformanceCounter>();
        }
    }

    private static PerformanceCounter? TryCreate(string category, string counter, string? instance)
    {
        try
        {
            if (!PerformanceCounterCategory.Exists(category))
            {
                return null;
            }
            PerformanceCounter created = instance is null
                ? new PerformanceCounter(category, counter, readOnly: true)
                : new PerformanceCounter(category, counter, instance, readOnly: true);
            // First read initialises the counter, the second one after it has an interval is the real sample.
            _ = created.NextValue();
            return created;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void DisposeAll(List<PerformanceCounter> counters)
    {
        foreach (PerformanceCounter counter in counters)
        {
            try
            {
                counter.Dispose();
            }
            catch (Exception)
            {
                // nothing left to release
            }
        }
        counters.Clear();
    }

    public void Dispose()
    {
        DisposeAll(network);
        DisposeAll(gpu);
        cpu?.Dispose();
        memory?.Dispose();
        disk?.Dispose();
    }
}
