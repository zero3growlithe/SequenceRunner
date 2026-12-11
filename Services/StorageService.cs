using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using SequenceRunner.Models;

namespace SequenceRunner.Services;

/// <summary>
/// Reads and writes the settings and the sequences file. A broken file is never fatal: it is moved aside
/// as ".broken" and an empty document is used, so a half-written file cannot lock the user out of the app.
/// </summary>
public static class StorageService
{
    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppInfo.ProductName);

    public static string SettingsPath => Path.Combine(DataDirectory, "settings.json");

    public static string DefaultSequencesPath => Path.Combine(DataDirectory, "sequences.json");

    /// <summary>The sequences file in use, honouring the location chosen in the settings.</summary>
    public static string ResolveSequencesPath(AppSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.ConfigFilePath))
        {
            try
            {
                return Path.GetFullPath(Environment.ExpandEnvironmentVariables(settings.ConfigFilePath.Trim().Trim('"')));
            }
            catch (Exception)
            {
                // A path the shell cannot resolve falls back to the default instead of losing the file.
            }
        }
        return DefaultSequencesPath;
    }

    public static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                AppSettings? settings = JsonSerializer.Deserialize<AppSettings>(json, Options);
                if (settings is not null)
                {
                    settings.CapturePositionHotkey ??= new HotkeyDefinition { Modifiers = HotkeyModifiers.None, Key = "Insert" };
                    settings.ToggleRunHotkey ??= new HotkeyDefinition();
                    return settings;
                }
            }
        }
        catch (Exception)
        {
            TryMoveAside(SettingsPath);
        }
        return new AppSettings();
    }

    public static void SaveSettings(AppSettings settings)
    {
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, Options));
    }

    public static SequenceCollection LoadSequences(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                SequenceCollection? collection = JsonSerializer.Deserialize<SequenceCollection>(json, Options);
                if (collection is not null && collection.Sequences is not null)
                {
                    Normalize(collection);
                    return collection;
                }
            }
        }
        catch (Exception)
        {
            TryMoveAside(path);
        }
        return new SequenceCollection();
    }

    public static void SaveSequences(string path, SequenceCollection collection)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
        File.WriteAllText(path, JsonSerializer.Serialize(collection, Options));
    }

    /// <summary>Fills in what a hand-edited or older file may be missing.</summary>
    private static void Normalize(SequenceCollection collection)
    {
        foreach (SequenceDefinition sequence in collection.Sequences)
        {
            sequence.Steps ??= new System.Collections.Generic.List<SequenceStep>();
            if (string.IsNullOrWhiteSpace(sequence.Id))
            {
                sequence.Id = Guid.NewGuid().ToString("N");
            }
            if (string.IsNullOrWhiteSpace(sequence.Name))
            {
                sequence.Name = "Untitled sequence";
            }
            foreach (SequenceStep step in sequence.Steps)
            {
                if (step.Kind == StepKind.Trigger)
                {
                    step.Trigger ??= new TriggerDefinition();
                    step.Trigger.Region ??= new ScreenRegion();
                    if (step.Trigger.PollMilliseconds < 50)
                    {
                        step.Trigger.PollMilliseconds = 250;
                    }
                }
                else
                {
                    step.Action ??= new ActionDefinition();
                }
            }
        }
    }

    private static void TryMoveAside(string path)
    {
        try
        {
            string target = path + ".broken";
            File.Copy(path, target, true);
            File.Delete(path);
        }
        catch (Exception)
        {
            // Nothing to recover from: the caller carries on with the defaults.
        }
    }
}
