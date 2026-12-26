using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SequenceRunner.Models;
using SequenceRunner.Services;

namespace SequenceRunner;

/// <summary>
/// Everything the app can be told to do differently, in one window. It edits a copy of the settings and hands
/// the copy back on Save, so Cancel really cancels.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings draft;

    private readonly bool startupWasEnabled;

    /// <summary>True when "close to tray" was off at some point in this visit: switching it back on earns a
    /// fresh explanation in the notification area.</summary>
    private bool closeToTrayWasOff;

    public SettingsWindow(AppSettings current)
    {
        InitializeComponent();

        draft = current.Clone();
        startupWasEnabled = current.StartWithWindows;
        closeToTrayWasOff = !current.CloseToTray;

        CloseToTrayCheckBox.IsChecked = draft.CloseToTray;
        AlwaysOnTopCheckBox.IsChecked = draft.AlwaysOnTop;
        StartWithWindowsCheckBox.IsChecked = draft.StartWithWindows;
        StartHiddenCheckBox.IsChecked = draft.StartHidden;
        CaptureHotkeyBox.Hotkey = draft.CapturePositionHotkey.Clone();
        ToggleRunHotkeyBox.Hotkey = draft.ToggleRunHotkey.Clone();
        PanicHotkeyBox.Hotkey = draft.PanicHotkey.Clone();
        BotTokenTextBox.Text = draft.TelegramBotToken;
        ChatIdTextBox.Text = draft.TelegramChatId;
        SettingsPathTextBox.Text = draft.SettingsFilePath;
        ConfigPathTextBox.Text = draft.ConfigFilePath;

        DefaultSettingsPathTextBlock.Text = "Default: " + StorageService.DefaultSettingsPath;
        DefaultPathTextBlock.Text = "Default: " + StorageService.DefaultSequencesPath;
        FooterHintTextBlock.Text = AppInfo.ProductName + " " + AppInfo.DisplayVersion
            + " — settings are stored in " + StorageService.SettingsPath;
        StartHiddenCheckBox.IsEnabled = StartWithWindowsCheckBox.IsChecked == true;

        if (StorageService.IsPortable)
        {
            // portable.flag next to the program decides where both files live, so the two location boxes show
            // that instead of a choice: typing a path here could not move anything anyway.
            SettingsPathTextBox.IsEnabled = false;
            BrowseSettingsButton.IsEnabled = false;
            DefaultSettingsButton.IsEnabled = false;
            ConfigPathTextBox.IsEnabled = false;
            BrowseConfigButton.IsEnabled = false;
            DefaultConfigButton.IsEnabled = false;
            DefaultSettingsPathTextBlock.Text = "portable.flag is next to the program: settings stay at " + StorageService.PortableSettingsPath;
            DefaultPathTextBlock.Text = "sequences stay at " + StorageService.DefaultSequencesPath;
        }
    }

    /// <summary>The edited settings, set when the dialog is confirmed.</summary>
    public AppSettings? Result { get; private set; }

    /// <summary>True when the login entry has to be written or removed.</summary>
    public bool StartupChanged { get; private set; }

    private void CloseToTray_Click(object sender, RoutedEventArgs e)
    {
        if (CloseToTrayCheckBox.IsChecked != true)
        {
            closeToTrayWasOff = true;
        }
    }

    private void StartWithWindows_Click(object sender, RoutedEventArgs e)
    {
        StartHiddenCheckBox.IsEnabled = StartWithWindowsCheckBox.IsChecked == true;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        Microsoft.Win32.SaveFileDialog dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Where should the sequences live?",
            Filter = "Sequences (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = false,
            FileName = "sequences.json",
        };
        string current = (ConfigPathTextBox.Text ?? string.Empty).Trim();
        if (current.Length > 0)
        {
            try
            {
                string? folder = Path.GetDirectoryName(Environment.ExpandEnvironmentVariables(current));
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                {
                    dialog.InitialDirectory = folder;
                }
            }
            catch (Exception)
            {
                // an unparsable path just means the dialog opens on the last used folder
            }
        }
        if (dialog.ShowDialog(this) == true)
        {
            ConfigPathTextBox.Text = dialog.FileName;
            MessageTextBlock.Text = string.Empty;
        }
    }

    private void DefaultPath_Click(object sender, RoutedEventArgs e)
    {
        ConfigPathTextBox.Text = string.Empty;
        MessageTextBlock.Text = string.Empty;
    }

    private void SettingsPath_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (DefaultPathTextBlock is null || FooterHintTextBlock is null || SettingsPathTextBox is null)
        {
            return;
        }
        string resolved = StorageService.ResolveSettingsFile(SettingsPathTextBox.Text);
        string folder = Path.GetDirectoryName(resolved) ?? StorageService.DataDirectory;
        // The default sequences file follows the settings file, so both hints move together.
        DefaultPathTextBlock.Text = "Default: " + Path.Combine(folder, "sequences.json");
        FooterHintTextBlock.Text = AppInfo.ProductName + " " + AppInfo.DisplayVersion
            + " — settings are stored in " + resolved;
    }

    private void BrowseSettings_Click(object sender, RoutedEventArgs e)
    {
        Microsoft.Win32.SaveFileDialog dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Where should the settings live?",
            Filter = "Settings (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = false,
            FileName = "settings.json",
        };
        string folder = Path.GetDirectoryName(StorageService.ResolveSettingsFile(SettingsPathTextBox.Text));
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
        {
            dialog.InitialDirectory = folder;
        }
        if (dialog.ShowDialog(this) == true)
        {
            SettingsPathTextBox.Text = dialog.FileName;
            MessageTextBlock.Text = string.Empty;
        }
    }

    private void DefaultSettings_Click(object sender, RoutedEventArgs e)
    {
        SettingsPathTextBox.Text = string.Empty;
        MessageTextBlock.Text = string.Empty;
    }

    private async void TestTelegram_Click(object sender, RoutedEventArgs e)
    {
        string token = (BotTokenTextBox.Text ?? string.Empty).Trim();
        string chat = (ChatIdTextBox.Text ?? string.Empty).Trim();
        if (token.Length == 0 || chat.Length == 0)
        {
            TelegramResultTextBlock.Text = "Both the token and the chat id are needed for a test.";
            return;
        }
        TestTelegramButton.IsEnabled = false;
        TelegramResultTextBlock.Text = "Sending…";
        try
        {
            await App.Executor.TestTelegramAsync(token, chat);
            TelegramResultTextBlock.Text = "Sent — look at Telegram on your phone.";
        }
        catch (Exception exception)
        {
            TelegramResultTextBlock.Text = "The test failed: " + exception.Message;
        }
        finally
        {
            TestTelegramButton.IsEnabled = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    /// <summary>True when two shortcuts are the same combination; an empty one never clashes with anything.</summary>
    private static bool SameShortcut(HotkeyDefinition first, HotkeyDefinition second)
    {
        return !first.IsEmpty
            && !second.IsEmpty
            && first.Modifiers == second.Modifiers
            && string.Equals(first.Key, second.Key, StringComparison.OrdinalIgnoreCase);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        MessageTextBlock.Text = string.Empty;

        HotkeyDefinition capture = CaptureHotkeyBox.Hotkey;
        HotkeyDefinition toggle = ToggleRunHotkeyBox.Hotkey;
        HotkeyDefinition panic = PanicHotkeyBox.Hotkey;
        if (capture.IsEmpty)
        {
            MessageTextBlock.Text = "Set the cursor-position shortcut: the click positions depend on it.";
            return;
        }
        // Two shortcuts on one combination would fight over the same key: Windows hands a global hotkey to the
        // first program that asks, so the second one silently never arrives.
        if (SameShortcut(toggle, capture) || SameShortcut(panic, capture) || SameShortcut(panic, toggle))
        {
            MessageTextBlock.Text = "Two shortcuts cannot use the same combination.";
            return;
        }

        string settingsChoice = (SettingsPathTextBox.Text ?? string.Empty).Trim();
        if (settingsChoice.Length > 0)
        {
            try
            {
                string resolved = StorageService.ResolveSettingsFile(settingsChoice);
                string settingsFolder = Path.GetDirectoryName(resolved) ?? string.Empty;
                if (settingsFolder.Length == 0)
                {
                    MessageTextBlock.Text = "The settings file needs a folder, for example D:\\SequenceRunner\\settings.json.";
                    return;
                }
                // The folder is created here and now, so a typo is caught by the dialog instead of the save.
                Directory.CreateDirectory(settingsFolder);
            }
            catch (Exception exception)
            {
                MessageTextBlock.Text = "That settings file cannot be used: " + exception.Message;
                return;
            }
        }

        string path = (ConfigPathTextBox.Text ?? string.Empty).Trim();
        if (path.Length > 0)
        {
            try
            {
                string expanded = Environment.ExpandEnvironmentVariables(path);
                if (!Path.IsPathRooted(expanded))
                {
                    // A relative path belongs next to the settings file.
                    string settingsFolder = Path.GetDirectoryName(StorageService.ResolveSettingsFile(settingsChoice))
                        ?? StorageService.DataDirectory;
                    expanded = Path.Combine(settingsFolder, expanded);
                }
                string folder = Path.GetDirectoryName(Path.GetFullPath(expanded)) ?? string.Empty;
                if (folder.Length == 0)
                {
                    MessageTextBlock.Text = "The sequences file needs a folder, for example C:\\Tools\\sequences.json.";
                    return;
                }
                if (!Directory.Exists(folder))
                {
                    MessageTextBlock.Text = "That folder does not exist: " + folder;
                    return;
                }
            }
            catch (Exception exception)
            {
                MessageTextBlock.Text = "That path cannot be used: " + exception.Message;
                return;
            }
        }

        draft.CloseToTray = CloseToTrayCheckBox.IsChecked == true;
        draft.AlwaysOnTop = AlwaysOnTopCheckBox.IsChecked == true;
        draft.StartWithWindows = StartWithWindowsCheckBox.IsChecked == true;
        draft.StartHidden = StartHiddenCheckBox.IsChecked == true;
        draft.CapturePositionHotkey = capture.Clone();
        draft.ToggleRunHotkey = toggle.Clone();
        draft.PanicHotkey = panic.Clone();
        draft.TelegramBotToken = (BotTokenTextBox.Text ?? string.Empty).Trim();
        draft.TelegramChatId = (ChatIdTextBox.Text ?? string.Empty).Trim();
        draft.SettingsFilePath = settingsChoice;
        draft.ConfigFilePath = path;

        if (draft.CloseToTray && closeToTrayWasOff)
        {
            // Switched off and on again: the "still running" balloon explains itself once more.
            draft.TrayHintShown = false;
        }

        StartupChanged = draft.StartWithWindows != startupWasEnabled;
        Result = draft;
        DialogResult = true;
    }
}
