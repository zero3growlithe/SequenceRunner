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

    /// <summary>Settings file this run reads and writes; the default sits in %APPDATA%.</summary>
    public static string SettingsPath { get; private set; } = DefaultSettingsPath;

    public static string DefaultSettingsPath => Path.Combine(DataDirectory, "settings.json");

    /// <summary>
    /// A settings.json placed beside the program is picked up on its own, so a copied folder (a USB stick, say)
    /// carries its settings and touches nothing in %APPDATA%.
    /// </summary>
    public static string PortableSettingsPath => Path.Combine(AppContext.BaseDirectory, "settings.json");

    /// <summary>Marker file that makes a folder portable. Its presence is the whole switch.</summary>
    public const string PortableFlagName = "portable.flag";

    public static string PortableFlagPath => Path.Combine(AppContext.BaseDirectory, PortableFlagName);

    /// <summary>
    /// True when portable.flag sits next to the program. An explicit marker rather than a guess: with it both
    /// files — settings.json and sequences.json — live in the program folder, they are created there even
    /// before they exist, and the remembered location in %APPDATA% is not read, so a copy of the whole folder
    /// carries everything and leaves no trace on the machine it ran on.
    /// </summary>
    public static bool IsPortable => File.Exists(PortableFlagPath);

    /// <summary>Remembers a settings file outside the default folder, so the next start finds it again.</summary>
    private static string PointerPath => Path.Combine(DataDirectory, "settings-path.txt");

    /// <summary>Folder the settings file lives in; relative paths and the default sequences file are taken from here.</summary>
    public static string SettingsFolder => Path.GetDirectoryName(SettingsPath) ?? DataDirectory;

    public static string DefaultSequencesPath => Path.Combine(SettingsFolder, "sequences.json");

    /// <summary>
    /// The settings file with no choice of the user's own: portable.flag or a settings.json beside the program,
    /// else the default in %APPDATA%.
    /// </summary>
    public static string AutomaticSettingsPath =>
        IsPortable || File.Exists(PortableSettingsPath) ? PortableSettingsPath : DefaultSettingsPath;

    /// <summary>
    /// Picks the settings file for this run, in this order: portable.flag next to the program, the path
    /// remembered from the settings window, a settings.json next to the program (portable), then the default in
    /// %APPDATA%. A remembered file whose folder is missing is skipped instead of holding the app hostage to a
    /// drive that is not plugged in.
    /// </summary>
    public static string ResolveSettingsPath()
    {
        // The flag is the user saying "this folder travels": nothing outside it is read, so a run from a USB
        // stick cannot pick up the path remembered on the machine it happens to be plugged into.
        if (IsPortable)
        {
            SettingsPath = PortableSettingsPath;
            return SettingsPath;
        }
        string remembered = string.Empty;
        try
        {
            if (File.Exists(PointerPath))
            {
                remembered = File.ReadAllText(PointerPath).Trim().Trim('"');
            }
        }
        catch (Exception)
        {
            // an unreadable pointer just means the default
        }
        if (remembered.Length > 0)
        {
            try
            {
                string full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(remembered));
                string? folder = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                {
                    SettingsPath = full;
                    return SettingsPath;
                }
            }
            catch (Exception)
            {
                // fall through to the remaining choices
            }
        }
        if (File.Exists(PortableSettingsPath))
        {
            SettingsPath = PortableSettingsPath;
            return SettingsPath;
        }
        SettingsPath = DefaultSettingsPath;
        return SettingsPath;
    }

    /// <summary>
    /// Points the app at the settings file picked in the settings window and remembers the choice for the next
    /// start. An empty choice goes back to the automatic one: a portable settings.json beside the program, else
    /// the default in %APPDATA%.
    /// </summary>
    public static void UseSettingsPath(string chosen)
    {
        if (IsPortable)
        {
            // portable.flag decides: a path typed into the settings window cannot move the file out of the
            // program folder, and no pointer is written to %APPDATA%.
            SettingsPath = PortableSettingsPath;
            return;
        }
        string text = (chosen ?? string.Empty).Trim().Trim('"');
        if (text.Length == 0)
        {
            DeletePointer();
            SettingsPath = AutomaticSettingsPath;
            return;
        }
        SettingsPath = ResolveSettingsFile(text);
        try
        {
            Directory.CreateDirectory(DataDirectory);
            File.WriteAllText(PointerPath, SettingsPath);
        }
        catch (Exception)
        {
            // the settings still move for this run; only the reminder for the next start is missing
        }
    }

    private static void DeletePointer()
    {
        try
        {
            if (File.Exists(PointerPath))
            {
                File.Delete(PointerPath);
            }
        }
        catch (Exception)
        {
            // nothing to clean up
        }
    }

    /// <summary>
    /// The full path a typed settings file stands for: empty is the automatic one, a relative path is taken from
    /// the program folder (which is what makes a copied folder portable) and a folder gets settings.json appended.
    /// </summary>
    public static string ResolveSettingsFile(string? chosen)
    {
        string text = (chosen ?? string.Empty).Trim().Trim('"');
        if (text.Length == 0)
        {
            return AutomaticSettingsPath;
        }
        try
        {
            string expanded = Environment.ExpandEnvironmentVariables(text);
            if (!Path.IsPathRooted(expanded))
            {
                expanded = Path.Combine(AppContext.BaseDirectory, expanded);
            }
            string full = Path.GetFullPath(expanded);
            if (Directory.Exists(full) || !string.Equals(Path.GetExtension(full), ".json", StringComparison.OrdinalIgnoreCase))
            {
                full = Path.Combine(full, "settings.json");
            }
            return full;
        }
        catch (Exception)
        {
            return AutomaticSettingsPath;
        }
    }

    /// <summary>The sequences file in use, honouring the location chosen in the settings.</summary>
    public static string ResolveSequencesPath(AppSettings settings)
    {
        // In a portable folder both files sit next to the program; a path typed on another machine must not
        // pull the sequences file out of it.
        if (IsPortable)
        {
            return DefaultSequencesPath;
        }
        return ResolveDataFile(settings.ConfigFilePath, DefaultSequencesPath);
    }

    /// <summary>
    /// A data file typed in the settings window: quotes dropped, environment variables expanded, and a relative
    /// path taken from the folder the settings file lives in, so the whole set can move to another drive.
    /// </summary>
    public static string ResolveDataFile(string? chosen, string fallback)
    {
        string text = (chosen ?? string.Empty).Trim().Trim('"');
        if (text.Length == 0)
        {
            return fallback;
        }
        try
        {
            string expanded = Environment.ExpandEnvironmentVariables(text);
            if (!Path.IsPathRooted(expanded))
            {
                expanded = Path.Combine(SettingsFolder, expanded);
            }
            return Path.GetFullPath(expanded);
        }
        catch (Exception)
        {
            // A path the shell cannot resolve falls back to the default instead of losing the file.
            return fallback;
        }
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
                    settings.PanicHotkey ??= new HotkeyDefinition
                    {
                        Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift,
                        Key = "P",
                    };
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
        string folder = Path.GetDirectoryName(SettingsPath) ?? DataDirectory;
        Directory.CreateDirectory(folder);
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
