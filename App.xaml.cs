using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using SequenceRunner.Models;
using SequenceRunner.Native;
using SequenceRunner.Services;

namespace SequenceRunner;

public partial class App : Application
{
    private SingleInstanceGuard? guard;

    private EventWaitHandle? showEvent;

    private Thread? showListener;

    private System.Windows.Forms.NotifyIcon? tray;

    private System.Drawing.Icon? trayIcon;

    private HotkeyService? hotkeys;

    private bool exiting;

    /// <summary>Settings as last saved; every window edits a copy and calls <see cref="ApplySettings"/>.</summary>
    public static AppSettings Settings { get; private set; } = new AppSettings();

    /// <summary>Path of the sequences file in use, recomputed whenever the settings change.</summary>
    public static string SequencesPath { get; private set; } = string.Empty;

    public static ActionExecutor Executor { get; private set; } = new ActionExecutor(() => Settings);

    public static App Instance => (App)Current;

    /// <summary>The window, or null when it has been closed for good.</summary>
    public MainWindow? Shell => base.MainWindow as MainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        guard = new SingleInstanceGuard(@"Local\SequenceRunner.SingleInstance");
        if (!guard.IsFirstInstance)
        {
            SingleInstanceGuard.ActivateRunningInstance("SequenceRunner");
            SingleInstanceGuard.SignalRunningInstance();
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // Before anything is read: which settings file this run uses (remembered choice, portable settings.json
        // beside the program, or the default in %APPDATA%).
        StorageService.ResolveSettingsPath();
        Settings = StorageService.LoadSettings();
        SequencesPath = StorageService.ResolveSequencesPath(Settings);

        hotkeys = new HotkeyService(Settings);
        hotkeys.PositionCaptured += OnPositionCaptured;
        hotkeys.ToggleRunPressed += OnToggleRunPressed;
        hotkeys.PanicPressed += OnPanicPressed;

        // The tray icon exists before the window: "--hidden" start-ups and a run that finishes while the window
        // is minimised both need somewhere to report.
        CreateTrayIcon();

        MainWindow window = new MainWindow();
        MainWindow = window;

        bool startHidden = Settings.StartHidden && !HasArgument(e.Args, "--show");
        if (!startHidden)
        {
            window.Show();
        }
        if (hotkeys.LastError.Length > 0)
        {
            window.ReportStatus(hotkeys.LastError);
        }

        ListenForShowRequests(window);
    }

    /// <summary>Saves the settings, re-registers the shortcuts and re-points the sequences file if needed.</summary>
    public void ApplySettings(AppSettings updated, bool reapplyStartup)
    {
        string previousSettingsPath = StorageService.SettingsPath;
        string previousSequencesPath = SequencesPath;
        Settings = updated;
        StorageService.UseSettingsPath(updated.SettingsFilePath);
        StorageService.SaveSettings(updated);
        SequencesPath = StorageService.ResolveSequencesPath(updated);

        // The settings file moved (a portable folder, say) and the sequences lived beside it: they come along
        // instead of looking lost. Only when the target is empty, so nothing that is already there is touched.
        if (!string.Equals(previousSettingsPath, StorageService.SettingsPath, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(previousSequencesPath, SequencesPath, StringComparison.OrdinalIgnoreCase)
            && !File.Exists(SequencesPath)
            && File.Exists(previousSequencesPath))
        {
            try
            {
                string? folder = Path.GetDirectoryName(SequencesPath);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }
                File.Copy(previousSequencesPath, SequencesPath);
            }
            catch (Exception)
            {
                // the copy is a convenience; the old file is still where it was
            }
        }

        hotkeys?.Apply(updated);

        if (Shell is not null)
        {
            Shell.ApplyWindowOptions();
            Shell.ReloadSequences();
            if (hotkeys is not null && hotkeys.LastError.Length > 0)
            {
                Shell?.ReportStatus(hotkeys.LastError);
            }
        }

        if (reapplyStartup)
        {
            if (!StartupRegistration.Apply(updated.StartWithWindows, updated.StartHidden, out string error))
            {
                Shell?.ReportStatus("The login entry could not be changed: " + error);
            }
            else
            {
                StartupRegistration.RefreshShell();
            }
        }
    }

    /// <summary>Hides the window into the notification area; explains itself the first time only.</summary>
    public void HideToTray()
    {
        Shell?.Hide();
        if (Settings.TrayHintShown)
        {
            return;
        }
        ShowBalloon(AppInfo.ProductName, "Still running — double-click the tray icon to come back.");
        Settings.TrayHintShown = true;
        StorageService.SaveSettings(Settings);
    }

    public void ShowBalloon(string title, string message)
    {
        // NotifyIcon belongs to the UI thread; actions report from a worker.
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => ShowBalloon(title, message)));
            return;
        }
        tray?.ShowBalloonTip(5000, title, message, System.Windows.Forms.ToolTipIcon.Info);
    }

    /// <summary>Shows and focuses the window, including when it is hidden or minimised.</summary>
    public void ShowMainWindow()
    {
        MainWindow? window = Shell;
        if (window is null || !window.IsLoaded)
        {
            // The window can only be gone if it was closed for real; a closed WPF window cannot be shown
            // again, so a fresh one takes its place instead of leaving the tray icon doing nothing.
            MainWindow replacement = new MainWindow();
            MainWindow = replacement;
            replacement.Show();
            replacement.Activate();
            return;
        }
        window.Show();
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }
        window.Activate();
        window.Focus();
    }

    /// <summary>Closes for real: used by the tray menu and by the window when the user asks to exit.</summary>
    public void ExitApplication()
    {
        exiting = true;
        Shell?.AllowRealClose();
        Shutdown();
    }

    public bool IsExiting => exiting;

    private void OnPositionCaptured(object? sender, Win32Input.Point point)
    {
        bool usedByEditor = CaptureBus.Handler?.Invoke(point) ?? false;
        if (!usedByEditor)
        {
            Shell?.AddClickAtCursor(point.X, point.Y);
        }
    }

    private void OnToggleRunPressed(object? sender, EventArgs e)
    {
        Shell?.ToggleRun();
    }

    /// <summary>
    /// The stop shortcut. A global hotkey is delivered to the app no matter which program has the focus and even
    /// when the window is hidden in the tray, and cancelling a run's token ends its wait or trigger at once, so
    /// nothing the sequence was about to do happens.
    /// </summary>
    private void OnPanicPressed(object? sender, EventArgs e)
    {
        int stopped = Shell?.StopAll() ?? 0;
        Shell?.ReportStatus(stopped == 0
            ? "Stop shortcut (" + Settings.PanicHotkey.Describe() + "): nothing was running."
            : "Stop shortcut (" + Settings.PanicHotkey.Describe() + "): stopping " + stopped + " sequence(s).");
    }

    private void CreateTrayIcon()
    {
        try
        {
            trayIcon = AppIcon.Create(32);
            tray = new System.Windows.Forms.NotifyIcon
            {
                Icon = trayIcon,
                Text = AppInfo.ProductName + " " + AppInfo.DisplayVersion,
                Visible = true,
            };

            System.Windows.Forms.ContextMenuStrip menu = new System.Windows.Forms.ContextMenuStrip();
            // Rebuilt on every open: the list of sequences, their running state and the names all change while the
            // app runs, and a menu built once would keep showing a stale copy.
            menu.Opening += (_, _) => FillTrayMenu(menu);
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (_, _) => ShowMainWindow();
        }
        catch (Exception exception)
        {
            Shell?.ReportStatus("The tray icon could not be created: " + exception.Message);
        }
    }

    /// <summary>The shortcut written after a tray menu entry, or nothing when that shortcut is switched off.</summary>
    private static string ShortcutText(HotkeyDefinition hotkey)
    {
        return hotkey.IsEmpty ? string.Empty : " (" + hotkey.Describe() + ")";
    }

    /// <summary>
    /// Fills the tray menu: the window and the run controls, one line per sequence (ticked while it walks) and
    /// Exit. A sequence line starts that sequence; one that is already running is left untouched.
    /// </summary>
    private void FillTrayMenu(System.Windows.Forms.ContextMenuStrip menu)
    {
        menu.Items.Clear();
        menu.Items.Add("Show " + AppInfo.ProductName, null, (_, _) => ShowMainWindow());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        List<(string Id, string Name, bool Running)> entries = Shell?.TrayEntries() ?? new List<(string Id, string Name, bool Running)>();
        if (entries.Count == 0)
        {
            System.Windows.Forms.ToolStripMenuItem none = new System.Windows.Forms.ToolStripMenuItem("No sequences yet");
            none.Enabled = false;
            menu.Items.Add(none);
        }
        foreach ((string Id, string Name, bool Running) entry in entries)
        {
            string id = entry.Id;
            System.Windows.Forms.ToolStripMenuItem item = new System.Windows.Forms.ToolStripMenuItem(entry.Name);
            item.Checked = entry.Running;
            item.ToolTipText = entry.Running ? "Already running" : "Run this sequence";
            item.Click += (_, _) => RunSequenceFromTray(id);
            menu.Items.Add(item);
        }

        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Start / stop the selected sequence" + ShortcutText(Settings.ToggleRunHotkey), null, (_, _) => Shell?.ToggleRun());
        menu.Items.Add("Stop every running sequence" + ShortcutText(Settings.PanicHotkey), null, (_, _) => Shell?.StopAll());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApplication());
    }

    /// <summary>Runs one sequence from the tray; the click arrives on the UI thread, the guard keeps it there.</summary>
    private void RunSequenceFromTray(string sequenceId)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => RunSequenceFromTray(sequenceId)));
            return;
        }
        Shell?.RunFromTray(sequenceId);
    }

    /// <summary>
    /// A second launch cannot poke a hidden window, so it rings this event and the owning process shows itself.
    /// </summary>
    private void ListenForShowRequests(MainWindow window)
    {
        showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SingleInstanceGuard.ShowEventName);
        showListener = new Thread(() =>
        {
            try
            {
                EventWaitHandle handle = showEvent;
                while (handle.WaitOne())
                {
                    window.Dispatcher.BeginInvoke(new Action(ShowMainWindow));
                }
            }
            catch (ObjectDisposedException)
            {
                // normal shutdown
            }
        })
        {
            IsBackground = true,
            Name = "SequenceRunner show listener",
        };
        showListener.Start();
    }

    private static bool HasArgument(string[] arguments, string expected)
    {
        foreach (string argument in arguments)
        {
            if (string.Equals(argument, expected, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        hotkeys?.Dispose();
        hotkeys = null;
        Executor.Dispose();
        if (tray is not null)
        {
            tray.Visible = false;
            tray.Dispose();
            tray = null;
        }
        trayIcon?.Dispose();
        trayIcon = null;
        showEvent?.Set();
        showEvent?.Dispose();
        showEvent = null;
        guard?.Dispose();
        guard = null;
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            string logPath = Path.Combine(StorageService.DataDirectory, "crash.log");
            Directory.CreateDirectory(StorageService.DataDirectory);
            File.AppendAllText(logPath, DateTime.Now.ToString("s") + "  " + AppInfo.Version + "\n" + e.Exception + "\n\n");
        }
        catch (Exception)
        {
            // reporting a crash must not crash
        }
        MessageBox.Show(
            "Unexpected error:\n\n" + e.Exception.Message,
            AppInfo.ProductName,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
