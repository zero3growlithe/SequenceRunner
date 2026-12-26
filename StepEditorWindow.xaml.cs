using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using SequenceRunner.Controls;
using SequenceRunner.Models;
using SequenceRunner.Native;
using SequenceRunner.Services;
using SequenceRunner.Views;

namespace SequenceRunner;

/// <summary>One entry of the kind drop-down: a readable name plus the enum value behind it.</summary>
public sealed class KindOption
{
    private KindOption(string name, TriggerKind trigger, ActionKind action, bool isTrigger)
    {
        Name = name;
        Trigger = trigger;
        Action = action;
        IsTrigger = isTrigger;
    }

    public string Name { get; }

    public TriggerKind Trigger { get; }

    public ActionKind Action { get; }

    public bool IsTrigger { get; }

    public static KindOption ForTrigger(TriggerKind kind, string name) => new KindOption(name, kind, ActionKind.MouseClick, true);

    public static KindOption ForAction(ActionKind kind, string name) => new KindOption(name, TriggerKind.TimeDelay, kind, false);

    public override string ToString() => Name;
}

/// <summary>
/// Edits one step. The window keeps the whole state of the step in its fields, so switching the kind back and
/// forth does not lose what was typed for another kind.
/// </summary>
public partial class StepEditorWindow : Window
{
    private readonly Func<Win32Input.Point, bool> captureHandler;

    private bool pickingRegion;

    private Win32Input.Point? firstCorner;

    private TriggerKind rememberedTrigger = TriggerKind.TimeDelay;

    private ActionKind rememberedAction = ActionKind.MouseClick;

    private bool suppressKindEvents;

    /// <summary>True while the key box and the hand-picked combination are being copied into each other.</summary>
    private bool suppressKeySync;

    /// <summary>Base64 PNG of the area to look for; edited only by the capture and clear buttons.</summary>
    private string templateImage = string.Empty;

    public StepEditorWindow(SequenceStep step)
    {
        InitializeComponent();
        KeyNameComboBox.ItemsSource = KeyboardKeyCatalog.All;

        captureHandler = OnCaptured;
        Title = step.Kind == StepKind.Trigger ? "Wait step" : "Action step";

        suppressKindEvents = true;
        GroupComboBox.ItemsSource = new[] { "Wait for a trigger", "Do an action" };
        GroupComboBox.SelectedIndex = step.Kind == StepKind.Trigger ? 0 : 1;
        if (step.Trigger is not null)
        {
            rememberedTrigger = step.Trigger.Kind;
        }
        if (step.Action is not null)
        {
            rememberedAction = step.Action.Kind;
        }
        suppressKindEvents = false;

        LoadStep(step);
        RebuildKinds();
        UpdateHints();
        UpdatePanels();

        KeyPressBox.HotkeyChanged += (_, _) => SyncManualKeysFromBox();

        // The pickers report what they hold, so a choice or a typed name is always visible.
        ProcessComboBox.SelectionChanged += (_, _) => UpdateProcessHint();
        ProcessComboBox.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => UpdateProcessHint()));
        WindowComboBox.SelectionChanged += (_, _) => UpdateWindowHint();
        WindowComboBox.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => UpdateWindowHint()));

        CaptureBus.Handler = captureHandler;
        Closed += (_, _) =>
        {
            if (CaptureBus.Handler == captureHandler)
            {
                CaptureBus.Handler = null;
            }
        };
    }

    /// <summary>The edited step, set when the dialog is confirmed.</summary>
    public SequenceStep? Result { get; private set; }

    // ── Loading ─────────────────────────────────────────────────────────────

    private void LoadStep(SequenceStep step)
    {
        TriggerDefinition trigger = step.Trigger ?? new TriggerDefinition();
        ActionDefinition action = step.Action ?? new ActionDefinition();

        TriggerDelayTextBox.Text = Text(trigger.DelaySeconds);
        ClockTimeTextBox.Text = TriggerDefinition.ParseClockTime(trigger.ClockTime) >= 0
            ? TriggerDefinition.ClockText(TriggerDefinition.ParseClockTime(trigger.ClockTime))
            : trigger.ClockTime;
        ClockSkipPassedCheckBox.IsChecked = trigger.SkipIfPassedToday;
        ProcessComboBox.Text = trigger.ProcessName;
        WindowTitleTextBox.Text = trigger.WindowTitleContains;
        ThresholdTextBox.Text = Text(trigger.Threshold);
        SustainedTextBox.Text = Text(trigger.SustainedSeconds);
        MetricPollTextBox.Text = trigger.PollMilliseconds.ToString(CultureInfo.InvariantCulture);
        RegionXTextBox.Text = trigger.Region.X.ToString(CultureInfo.InvariantCulture);
        RegionYTextBox.Text = trigger.Region.Y.ToString(CultureInfo.InvariantCulture);
        RegionWidthTextBox.Text = trigger.Region.Width.ToString(CultureInfo.InvariantCulture);
        RegionHeightTextBox.Text = trigger.Region.Height.ToString(CultureInfo.InvariantCulture);
        ChangePercentTextBox.Text = Text(trigger.ChangePercent);
        RegionPollTextBox.Text = trigger.PollMilliseconds.ToString(CultureInfo.InvariantCulture);

        MetricComboBox.ItemsSource = new[]
        {
            "CPU usage (%)", "Memory usage (%)", "Disk usage (%)", "Network transfer (MB/s)", "GPU usage (%)",
        };
        MetricComboBox.SelectedIndex = (int)trigger.Metric;
        DirectionComboBox.ItemsSource = new[] { "falls below the threshold", "rises above the threshold" };
        DirectionComboBox.SelectedIndex = trigger.Direction == ThresholdDirection.Below ? 0 : 1;

        ClickXTextBox.Text = action.X.ToString(CultureInfo.InvariantCulture);
        ClickYTextBox.Text = action.Y.ToString(CultureInfo.InvariantCulture);
        ClickCountTextBox.Text = action.ClickCount.ToString(CultureInfo.InvariantCulture);
        MouseButtonComboBox.ItemsSource = new[] { "Left", "Right", "Middle" };
        MouseButtonComboBox.SelectedIndex = (int)action.Button;
        KeyPressBox.Hotkey = HotkeyDefinition.ParseText(action.Keys);
        SyncManualKeysFromBox();
        KeyRepeatTextBox.Text = action.KeyRepeat.ToString(CultureInfo.InvariantCulture);
        KeyRepeatDelayTextBox.Text = action.KeyRepeatDelayMs.ToString(CultureInfo.InvariantCulture);
        TypeTextBox.Text = action.Text;
        ActionDelayTextBox.Text = Text(action.DelaySeconds);
        TelegramMessageTextBox.Text = action.Message;
        UseSettingsChatCheckBox.IsChecked = action.UseSettingsChat;
        TelegramChatOverrideTextBox.Text = action.TelegramChatId;
        NotifyTitleTextBox.Text = action.Title;
        NotifyMessageTextBox.Text = action.Message;
        templateImage = action.TemplateImage;
        MatchPercentTextBox.Text = (action.MatchThreshold * 100).ToString("0", CultureInfo.InvariantCulture);
        SearchSecondsTextBox.Text = action.SearchSeconds.ToString("0.#", CultureInfo.InvariantCulture);
        ImageButtonComboBox.ItemsSource = new[] { "Left", "Right", "Middle" };
        ImageButtonComboBox.SelectedIndex = (int)action.Button;
        ImageClickCountTextBox.Text = action.ClickCount.ToString(CultureInfo.InvariantCulture);
        UpdateTemplatePreview();
        WindowComboBox.Text = action.TargetProcess;
        ActivateTitleTextBox.Text = action.TargetTitle;
        OpenPathTextBox.Text = action.Path;
        OpenArgumentsTextBox.Text = action.Arguments;
        CommandLineTextBox.Text = action.CommandLine;
        WorkingFolderTextBox.Text = action.WorkingDirectory;
        HideWindowCheckBox.IsChecked = action.HideWindow;
        WaitForExitCheckBox.IsChecked = action.WaitForExit;
        LoadProcessList();
        LoadWindowList();
    }

    // ── Kind switching ──────────────────────────────────────────────────────

    private bool GroupIsTrigger => GroupComboBox.SelectedIndex == 0;

    private void GroupComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressKindEvents || KindComboBox is null)
        {
            return;
        }
        RebuildKinds();
        UpdatePanels();
    }

    private void KindComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressKindEvents)
        {
            return;
        }
        if (KindComboBox.SelectedItem is KindOption option)
        {
            if (option.IsTrigger)
            {
                rememberedTrigger = option.Trigger;
            }
            else
            {
                rememberedAction = option.Action;
            }
        }
        Title = GroupIsTrigger ? "Wait step" : "Action step";
        UpdatePanels();
    }

    private void RebuildKinds()
    {
        suppressKindEvents = true;
        List<KindOption> options = new List<KindOption>();
        if (GroupIsTrigger)
        {
            options.Add(KindOption.ForTrigger(TriggerKind.TimeDelay, "Wait a number of seconds"));
            options.Add(KindOption.ForTrigger(TriggerKind.ClockTime, "Wait until a time of day"));
            options.Add(KindOption.ForTrigger(TriggerKind.ProcessClosed, "Wait until a program closes"));
            options.Add(KindOption.ForTrigger(TriggerKind.ProcessOpened, "Wait until a program opens"));
            options.Add(KindOption.ForTrigger(TriggerKind.MetricThreshold, "Wait until a usage value crosses a threshold"));
            options.Add(KindOption.ForTrigger(TriggerKind.ScreenRegionChange, "Wait until a screen region changes"));
        }
        else
        {
            options.Add(KindOption.ForAction(ActionKind.MouseClick, "Click at a screen position"));
            options.Add(KindOption.ForAction(ActionKind.ClickImage, "Click a button found on screen"));
            options.Add(KindOption.ForAction(ActionKind.KeyPress, "Press a key combination"));
            options.Add(KindOption.ForAction(ActionKind.TypeText, "Type a text"));
            options.Add(KindOption.ForAction(ActionKind.Delay, "Pause"));
            options.Add(KindOption.ForAction(ActionKind.ActivateWindow, "Switch to a window"));
            options.Add(KindOption.ForAction(ActionKind.OpenTarget, "Open a program, file, folder or shortcut"));
            options.Add(KindOption.ForAction(ActionKind.RunCommand, "Run a command line command"));
            options.Add(KindOption.ForAction(ActionKind.Telegram, "Send a Telegram message"));
            options.Add(KindOption.ForAction(ActionKind.Notification, "Show a notification"));
        }
        KindComboBox.ItemsSource = options;
        KindComboBox.SelectedIndex = IndexOfKind(options);
        suppressKindEvents = false;
        Title = GroupIsTrigger ? "Wait step" : "Action step";
    }

    private int IndexOfKind(List<KindOption> options)
    {
        for (int index = 0; index < options.Count; index++)
        {
            KindOption option = options[index];
            if (option.IsTrigger && option.Trigger == rememberedTrigger)
            {
                return index;
            }
            if (!option.IsTrigger && option.Action == rememberedAction)
            {
                return index;
            }
        }
        return 0;
    }

    private TriggerKind CurrentTrigger =>
        KindComboBox.SelectedItem is KindOption option && option.IsTrigger ? option.Trigger : rememberedTrigger;

    private ActionKind CurrentAction =>
        KindComboBox.SelectedItem is KindOption option && !option.IsTrigger ? option.Action : rememberedAction;

    private void UpdatePanels()
    {
        bool trigger = GroupIsTrigger;
        TriggerKind triggerKind = CurrentTrigger;
        ActionKind actionKind = CurrentAction;

        SetVisible(TriggerDelayPanel, trigger && triggerKind == TriggerKind.TimeDelay);
        SetVisible(TriggerClockPanel, trigger && triggerKind == TriggerKind.ClockTime);
        SetVisible(TriggerProcessPanel, trigger && triggerKind is TriggerKind.ProcessClosed or TriggerKind.ProcessOpened);
        SetVisible(TriggerMetricPanel, trigger && triggerKind == TriggerKind.MetricThreshold);
        SetVisible(TriggerRegionPanel, trigger && triggerKind == TriggerKind.ScreenRegionChange);
        SetVisible(ActionClickPanel, !trigger && actionKind == ActionKind.MouseClick);
        SetVisible(ActionKeyPanel, !trigger && actionKind == ActionKind.KeyPress);
        SetVisible(ActionTextPanel, !trigger && actionKind == ActionKind.TypeText);
        SetVisible(ActionDelayPanel, !trigger && actionKind == ActionKind.Delay);
        SetVisible(ActionImagePanel, !trigger && actionKind == ActionKind.ClickImage);
        SetVisible(ActionActivatePanel, !trigger && actionKind == ActionKind.ActivateWindow);
        SetVisible(ActionOpenPanel, !trigger && actionKind == ActionKind.OpenTarget);
        SetVisible(ActionCommandPanel, !trigger && actionKind == ActionKind.RunCommand);
        SetVisible(ActionTelegramPanel, !trigger && actionKind == ActionKind.Telegram);
        SetVisible(ActionNotifyPanel, !trigger && actionKind == ActionKind.Notification);

        TelegramChatOverrideTextBox.IsEnabled = UseSettingsChatCheckBox.IsChecked != true;
        UpdateClockHint();
        ThresholdLabel.Text = "Threshold ("
            + TriggerDefinition.Unit((MonitorMetric)Math.Max(0, MetricComboBox.SelectedIndex)).Trim() + ")";
        MessageTextBlock.Text = string.Empty;
        if (trigger && triggerKind == TriggerKind.ScreenRegionChange && !pickingRegion)
        {
            pickingRegion = false;
            firstCorner = null;
        }
    }

    private static void SetVisible(UIElement element, bool visible)
    {
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateHints()
    {
        string shortcut = App.Settings.CapturePositionHotkey.Describe();
        TriggerDelayHint.Text = "The sequence waits this long before the next step. Fractions are allowed.";
        ProcessHint.Text = "Without .exe: for example notepad, chrome or game. A path is reduced to the file name.";
        WindowTitleHint.Text = "Leave empty to watch the process alone, or type part of a title to watch one window of it.";
        MetricHint.Text = "Sampled from Windows performance counters.";
        RegionHint.Text = pickingRegion
            ? "Now move the cursor to the opposite corner and press " + shortcut + "."
            : "Press " + shortcut + " anywhere for the first corner, then again for the opposite corner.";
        ClickHint.Text = "Press " + shortcut + " anywhere with the cursor where the click belongs; the window comes back by itself.";
        KeyHint.Text = "Click the box, then press the combination. Backspace clears it. The list underneath sets the keys the box cannot catch.";
        TelegramHint.Text = "Uses the bot token from the settings. Leave the chat id empty to use the one from the settings.";
        UpdateProcessHint();
        UpdateWindowHint();
        PickClickButton.Content = "Pick with " + shortcut;
        PickRegionButton.Content = pickingRegion ? "Waiting for the second corner…" : "Pick with " + shortcut;
    }

    // ── Cursor capture ──────────────────────────────────────────────────────

    private bool OnCaptured(Win32Input.Point point)
    {
        if (!IsVisible)
        {
            return false;
        }
        // Any capture while this dialog is open belongs to the dialog: falling through would append a click
        // to the sequence that sits behind a modal window.
        if (GroupIsTrigger && CurrentTrigger == TriggerKind.ScreenRegionChange)
        {
            if (!pickingRegion || firstCorner is null)
            {
                firstCorner = point;
                pickingRegion = true;
                RegionXTextBox.Text = point.X.ToString(CultureInfo.InvariantCulture);
                RegionYTextBox.Text = point.Y.ToString(CultureInfo.InvariantCulture);
                RegionWidthTextBox.Text = "0";
                RegionHeightTextBox.Text = "0";
            }
            else
            {
                Win32Input.Point corner = firstCorner.Value;
                RegionXTextBox.Text = Math.Min(corner.X, point.X).ToString(CultureInfo.InvariantCulture);
                RegionYTextBox.Text = Math.Min(corner.Y, point.Y).ToString(CultureInfo.InvariantCulture);
                RegionWidthTextBox.Text = Math.Abs(point.X - corner.X).ToString(CultureInfo.InvariantCulture);
                RegionHeightTextBox.Text = Math.Abs(point.Y - corner.Y).ToString(CultureInfo.InvariantCulture);
                firstCorner = null;
                pickingRegion = false;
            }
            UpdateHints();
            BringToFront();
            return true;
        }

        if (!GroupIsTrigger && CurrentAction == ActionKind.MouseClick)
        {
            ClickXTextBox.Text = point.X.ToString(CultureInfo.InvariantCulture);
            ClickYTextBox.Text = point.Y.ToString(CultureInfo.InvariantCulture);
            MessageTextBlock.Text = "Position taken: " + point.X + ", " + point.Y;
            BringToFront();
            return true;
        }

        MessageTextBlock.Text = "This step does not use the cursor position.";
        BringToFront();
        return true;
    }

    private void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
        Focus();
    }

    private void PickClick_Click(object sender, RoutedEventArgs e)
    {
        MessageTextBlock.Text = "Move the cursor where the click belongs and press "
            + App.Settings.CapturePositionHotkey.Describe() + ".";
    }

    private void PickRegion_Click(object sender, RoutedEventArgs e)
    {
        pickingRegion = true;
        firstCorner = null;
        UpdateHints();
        MessageTextBlock.Text = "Move the cursor to the first corner and press "
            + App.Settings.CapturePositionHotkey.Describe() + ".";
    }

    private void WholeScreen_Click(object sender, RoutedEventArgs e)
    {
        RegionXTextBox.Text = System.Windows.Forms.SystemInformation.VirtualScreen.X.ToString(CultureInfo.InvariantCulture);
        RegionYTextBox.Text = System.Windows.Forms.SystemInformation.VirtualScreen.Y.ToString(CultureInfo.InvariantCulture);
        RegionWidthTextBox.Text = System.Windows.Forms.SystemInformation.VirtualScreen.Width.ToString(CultureInfo.InvariantCulture);
        RegionHeightTextBox.Text = System.Windows.Forms.SystemInformation.VirtualScreen.Height.ToString(CultureInfo.InvariantCulture);
        pickingRegion = false;
        firstCorner = null;
        UpdateHints();
    }

    // ── Pickers ─────────────────────────────────────────────────────────────

    private void UpdateProcessHint()
    {
        string chosen = TriggerDefinition.ShortProcessName(ProcessComboBox.Text ?? string.Empty);
        ProcessHint.Text = chosen.Length == 0
            ? "Nothing chosen yet: pick a process above, or type its name (without .exe) — a program that is not running yet cannot be listed."
            : "\"" + chosen + "\" will be watched. Type another name or pick from the list at any time.";
    }

    private void UpdateWindowHint()
    {
        string chosen = (WindowComboBox.Text ?? string.Empty).Trim();
        ActivateHint.Text = chosen.Length == 0
            ? "Pick a window above, or type the name of the program — the title box is not needed then."
            : "Chosen: " + chosen + ". The title box narrows it down when the program has several windows.";
    }

    private void LoadProcessList()
    {
        string current = (ProcessComboBox.Text ?? string.Empty).Trim();
        ProcessComboBox.ItemsSource = ProcessCatalog.RunningProcessNames();
        ProcessComboBox.Text = current;
    }

    private void LoadWindowList()
    {
        string current = (WindowComboBox.Text ?? string.Empty).Trim();
        WindowComboBox.ItemsSource = ProcessCatalog.OpenWindows();
        WindowComboBox.Text = current;
    }

    private void RefreshProcesses_Click(object sender, RoutedEventArgs e)
    {
        LoadProcessList();
        MessageTextBlock.Text = "The process list was read again.";
    }

    private void RefreshWindows_Click(object sender, RoutedEventArgs e)
    {
        LoadWindowList();
        MessageTextBlock.Text = "The window list was read again.";
    }

    private void BrowseOpen_Click(object sender, RoutedEventArgs e)
    {
        Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "What should the step open?",
            Filter = "Programs and shortcuts (*.exe;*.lnk;*.bat;*.cmd;*.ps1)|*.exe;*.lnk;*.bat;*.cmd;*.ps1|All files (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) == true)
        {
            OpenPathTextBox.Text = dialog.FileName;
        }
    }

    private void BrowseOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Microsoft.Win32.OpenFolderDialog dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Which folder should the step open?",
        };
        if (dialog.ShowDialog(this) == true)
        {
            OpenPathTextBox.Text = dialog.FolderName;
        }
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        Microsoft.Win32.OpenFolderDialog dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Where should the command start?",
        };
        if (dialog.ShowDialog(this) == true)
        {
            WorkingFolderTextBox.Text = dialog.FolderName;
        }
    }

    // ── Screen region ───────────────────────────────────────────────────────

    /// <summary>The rectangle written in the four boxes, or an empty one when the text is not a number.</summary>
    private ScreenRegion RegionFromFields()
    {
        return new ScreenRegion
        {
            X = ReadInteger(RegionXTextBox),
            Y = ReadInteger(RegionYTextBox),
            Width = ReadInteger(RegionWidthTextBox),
            Height = ReadInteger(RegionHeightTextBox),
        };
    }

    private static int ReadInteger(TextBox box)
    {
        return int.TryParse((box.Text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : 0;
    }

    private void DrawRegion_Click(object sender, RoutedEventArgs e)
    {
        // The editor steps aside so the rectangle can be dragged over the very thing it covers.
        Hide();
        RegionSelectorWindow selector = new RegionSelectorWindow();
        bool accepted = selector.ShowDialog() == true;
        ScreenRegion? region = selector.Result;
        Show();
        Activate();
        if (!accepted || region is null)
        {
            MessageTextBlock.Text = "The region was not changed.";
            return;
        }
        RegionXTextBox.Text = region.X.ToString(CultureInfo.InvariantCulture);
        RegionYTextBox.Text = region.Y.ToString(CultureInfo.InvariantCulture);
        RegionWidthTextBox.Text = region.Width.ToString(CultureInfo.InvariantCulture);
        RegionHeightTextBox.Text = region.Height.ToString(CultureInfo.InvariantCulture);
        pickingRegion = false;
        firstCorner = null;
        UpdateHints();
        MessageTextBlock.Text = "Region taken: " + region.Describe() + ".";
    }

    private void CaptureImage_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        RegionSelectorWindow selector = new RegionSelectorWindow();
        bool accepted = selector.ShowDialog() == true;
        ScreenRegion? region = selector.Result;
        Show();
        Activate();
        if (!accepted || region is null)
        {
            MessageTextBlock.Text = "Nothing was captured.";
            return;
        }
        try
        {
            templateImage = ImageTemplate.Capture(region);
        }
        catch (Exception exception)
        {
            MessageTextBlock.Text = "The screen could not be captured: " + exception.Message;
            return;
        }
        UpdateTemplatePreview();
        MessageTextBlock.Text = "Captured " + region.Width + "×" + region.Height + " at "
            + region.X + ", " + region.Y + ".";
    }

    private void ClearImage_Click(object sender, RoutedEventArgs e)
    {
        templateImage = string.Empty;
        UpdateTemplatePreview();
        MessageTextBlock.Text = "The picture was cleared.";
    }

    /// <summary>Shows the captured area and says how big it is, so the user can see what will be looked for.</summary>
    private void UpdateTemplatePreview()
    {
        if (templateImage.Length == 0)
        {
            TemplatePreviewImage.Source = null;
            ImageHint.Text = "No picture yet: press \"Draw on screen and capture\" and drag a rectangle around the button.";
            CaptureImageButton.Content = "Draw on screen and capture";
            return;
        }
        try
        {
            byte[] bytes = Convert.FromBase64String(templateImage);
            BitmapImage image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new System.IO.MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            TemplatePreviewImage.Source = image;
            ImageHint.Text = "Picture taken: " + image.PixelWidth + "×" + image.PixelHeight
                + " pixels. Take it again if the window changes size.";
            CaptureImageButton.Content = "Draw on screen and capture again";
        }
        catch (Exception)
        {
            TemplatePreviewImage.Source = null;
            ImageHint.Text = "The stored picture cannot be read; capture it again.";
        }
    }

    private void ShowRegion_Click(object sender, RoutedEventArgs e)
    {
        ScreenRegion region = RegionFromFields();
        if (region.Width < 2 || region.Height < 2)
        {
            MessageTextBlock.Text = "Draw or pick a region first.";
            return;
        }
        RegionHighlightWindow.Flash(this, region);
        MessageTextBlock.Text = "The rectangle is drawn on the screen for two seconds.";
    }

    private void UseSettingsChat_Click(object sender, RoutedEventArgs e)
    {
        TelegramChatOverrideTextBox.IsEnabled = UseSettingsChatCheckBox.IsChecked != true;
    }

    private void ClockTime_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ClockHint is null)
        {
            return;
        }
        UpdateClockHint();
    }

    private void ClockSkipPassed_Click(object sender, RoutedEventArgs e)
    {
        UpdateClockHint();
    }

    /// <summary>Says when the typed time comes around next, so a typo shows up straight away.</summary>
    private void UpdateClockHint()
    {
        if (ClockHint is null)
        {
            return;
        }
        int minutes = TriggerDefinition.ParseClockTime(ClockTimeTextBox.Text);
        if (minutes < 0)
        {
            ClockHint.Text = "Write the time on the 24-hour clock, for example 20:30 or 08:15.";
            return;
        }
        string label = TriggerDefinition.ClockText(minutes);
        DateTime now = DateTime.Now;
        DateTime target = now.Date.AddMinutes(minutes);
        if (target <= now)
        {
            if (ClockSkipPassedCheckBox.IsChecked == true)
            {
                ClockHint.Text = label + " has already passed today, so the sequence carries on straight away and the next step runs now.";
                return;
            }
            target = target.AddDays(1);
        }
        string day = target.Date == now.Date ? "today" : "tomorrow";
        ClockHint.Text = "Next " + label + " is " + day + ", " + TriggerDefinition.DurationText((target - now).TotalSeconds)
            + " from now. The wait holds across midnight, and a PC that slept through the time carries on right after waking.";
    }

    // ── Key combination by hand ─────────────────────────────────────────────

    /// <summary>Copies what the capture box holds into the modifier boxes and the key list.</summary>
    private void SyncManualKeysFromBox()
    {
        suppressKeySync = true;
        try
        {
            HotkeyDefinition hotkey = KeyPressBox.Hotkey;
            KeyCtrlCheckBox.IsChecked = (hotkey.Modifiers & HotkeyModifiers.Control) != 0;
            KeyShiftCheckBox.IsChecked = (hotkey.Modifiers & HotkeyModifiers.Shift) != 0;
            KeyAltCheckBox.IsChecked = (hotkey.Modifiers & HotkeyModifiers.Alt) != 0;
            KeyWinCheckBox.IsChecked = (hotkey.Modifiers & HotkeyModifiers.Windows) != 0;
            // A recorded key that is not in the list clears the choice: leaving the previous entry selected
            // would let the next tick of a modifier box silently write that stale key into the combination.
            KeyNameComboBox.SelectedItem = KeyboardKeyCatalog.Find(hotkey.Key);
        }
        finally
        {
            suppressKeySync = false;
        }
    }

    /// <summary>
    /// Writes the hand-picked combination into the capture box, which is the one place the step is built from,
    /// so the two ways of setting a key can never disagree.
    /// </summary>
    private void ApplyManualKeys()
    {
        if (suppressKeySync)
        {
            return;
        }
        HotkeyModifiers modifiers = HotkeyModifiers.None;
        if (KeyCtrlCheckBox.IsChecked == true)
        {
            modifiers |= HotkeyModifiers.Control;
        }
        if (KeyShiftCheckBox.IsChecked == true)
        {
            modifiers |= HotkeyModifiers.Shift;
        }
        if (KeyAltCheckBox.IsChecked == true)
        {
            modifiers |= HotkeyModifiers.Alt;
        }
        if (KeyWinCheckBox.IsChecked == true)
        {
            modifiers |= HotkeyModifiers.Windows;
        }
        string keyName = (KeyNameComboBox.SelectedItem as KeyboardKey)?.Name ?? string.Empty;
        if (keyName.Length == 0 && modifiers == HotkeyModifiers.None)
        {
            return;
        }
        KeyPressBox.Hotkey = new HotkeyDefinition { Modifiers = modifiers, Key = keyName };
    }

    private void ManualKeys_Changed(object sender, RoutedEventArgs e)
    {
        ApplyManualKeys();
    }

    private void KeyNameComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyManualKeys();
    }

    // ── Repeat count ────────────────────────────────────────────────────────

    /// <summary>
    /// Moves the repeat count by one, between the same limits the Save check enforces, so the box always holds a
    /// number that can be saved. Text that is not a number counts as one.
    /// </summary>
    private void StepKeyRepeat(int offset)
    {
        string text = (KeyRepeatTextBox.Text ?? string.Empty).Trim();
        int current = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : 1;
        int value = Math.Clamp(current + offset, 1, 1000);
        KeyRepeatTextBox.Text = value.ToString(CultureInfo.InvariantCulture);
    }

    private void KeyRepeatDown_Click(object sender, RoutedEventArgs e)
    {
        StepKeyRepeat(-1);
    }

    private void KeyRepeatUp_Click(object sender, RoutedEventArgs e)
    {
        StepKeyRepeat(1);
    }

    // ── Saving ──────────────────────────────────────────────────────────────

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        MessageTextBlock.Text = string.Empty;
        try
        {
            SequenceStep step = BuildStep();
            string problem = DescribeProblem(step);
            if (problem.Length > 0)
            {
                MessageTextBlock.Text = problem;
                return;
            }
            Result = step;
            DialogResult = true;
        }
        catch (FormatException exception)
        {
            MessageTextBlock.Text = exception.Message;
        }
    }

    private SequenceStep BuildStep()
    {
        if (GroupIsTrigger)
        {
            TriggerDefinition trigger = new TriggerDefinition
            {
                Kind = CurrentTrigger,
                DelaySeconds = Number(TriggerDelayTextBox, "Seconds to wait", 0, 86400 * 30),
                ClockTime = ClockTextFromField(),
                SkipIfPassedToday = ClockSkipPassedCheckBox.IsChecked == true,
                ProcessName = TriggerDefinition.ShortProcessName(ProcessComboBox.Text ?? string.Empty),
                WindowTitleContains = WindowTitleTextBox.Text.Trim(),
                Metric = (MonitorMetric)Math.Max(0, MetricComboBox.SelectedIndex),
                Direction = DirectionComboBox.SelectedIndex == 1 ? ThresholdDirection.Above : ThresholdDirection.Below,
                Threshold = Number(ThresholdTextBox, "Threshold", 0, 100000),
                SustainedSeconds = Number(SustainedTextBox, "Seconds to hold", 0, 86400),
                PollMilliseconds = (int)Number(MetricPollTextBox, "Sample interval", 50, 60000),
                ChangePercent = Number(ChangePercentTextBox, "Changed pixels", 0.01, 100),
                PixelTolerance = 16,
                Region = new ScreenRegion
                {
                    X = (int)Number(RegionXTextBox, "Region X", -100000, 100000),
                    Y = (int)Number(RegionYTextBox, "Region Y", -100000, 100000),
                    Width = (int)Number(RegionWidthTextBox, "Region width", 0, 100000),
                    Height = (int)Number(RegionHeightTextBox, "Region height", 0, 100000),
                },
            };
            // The trigger carries one sample interval; the region panel shows the same value under its own name.
            if (trigger.Kind == TriggerKind.ScreenRegionChange)
            {
                trigger.PollMilliseconds = (int)Number(RegionPollTextBox, "Sample interval", 100, 60000);
            }
            return new SequenceStep { Kind = StepKind.Trigger, Trigger = trigger };
        }

        ActionDefinition action = new ActionDefinition
        {
            Kind = CurrentAction,
            X = (int)Number(ClickXTextBox, "Click X", -100000, 100000),
            Y = (int)Number(ClickYTextBox, "Click Y", -100000, 100000),
            Button = (MouseButton)Math.Max(0, MouseButtonComboBox.SelectedIndex),
            ClickCount = (int)Number(ClickCountTextBox, "Click count", 1, 10),
            Keys = KeyPressBox.Hotkey.IsEmpty ? string.Empty : KeyPressBox.Hotkey.Describe(),
            KeyRepeat = (int)Number(KeyRepeatTextBox, "Repeat", 1, 1000),
            KeyRepeatDelayMs = (int)Number(KeyRepeatDelayTextBox, "Delay between presses", 0, 60000),
            Text = TypeTextBox.Text,
            DelaySeconds = Number(ActionDelayTextBox, "Pause", 0, 86400),
            Message = CurrentAction == ActionKind.Telegram ? TelegramMessageTextBox.Text : NotifyMessageTextBox.Text,
            Title = NotifyTitleTextBox.Text.Trim(),
            UseSettingsChat = UseSettingsChatCheckBox.IsChecked == true,
            TelegramChatId = TelegramChatOverrideTextBox.Text.Trim(),
            Path = OpenPathTextBox.Text.Trim(),
            Arguments = OpenArgumentsTextBox.Text.Trim(),
            CommandLine = CommandLineTextBox.Text.Trim(),
            WorkingDirectory = WorkingFolderTextBox.Text.Trim(),
            HideWindow = HideWindowCheckBox.IsChecked == true,
            WaitForExit = WaitForExitCheckBox.IsChecked == true,
        };
        if (action.Kind == ActionKind.ClickImage)
        {
            action.TemplateImage = templateImage;
            action.MatchThreshold = Number(MatchPercentTextBox, "How alike", 30, 100) / 100.0;
            action.SearchSeconds = Number(SearchSecondsTextBox, "Keep looking for", 0.5, 600);
            action.Button = (MouseButton)Math.Max(0, ImageButtonComboBox.SelectedIndex);
            action.ClickCount = (int)Number(ImageClickCountTextBox, "Clicks", 1, 10);
        }
        if (action.Kind == ActionKind.ActivateWindow)
        {
            action.TargetTitle = ActivateTitleTextBox.Text.Trim();
            string chosen = (WindowComboBox.Text ?? string.Empty).Trim();
            int separator = chosen.IndexOf(" — ", StringComparison.Ordinal);
            if (separator > 0)
            {
                action.TargetProcess = chosen.Substring(0, separator).Trim();
                if (action.TargetTitle.Length == 0)
                {
                    action.TargetTitle = chosen.Substring(separator + 3).Trim();
                }
            }
            else
            {
                action.TargetProcess = TriggerDefinition.ShortProcessName(chosen);
            }
        }
        return new SequenceStep { Kind = StepKind.Action, Action = action };
    }

    /// <summary>Checks the parts the numeric parsers cannot judge.</summary>
    private string DescribeProblem(SequenceStep step)
    {
        if (step.Kind == StepKind.Trigger)
        {
            TriggerDefinition trigger = step.Trigger!;
            if ((trigger.Kind is TriggerKind.ProcessClosed or TriggerKind.ProcessOpened) && trigger.ProcessName.Length == 0)
            {
                return "Type the process to watch, for example notepad.";
            }
            if (trigger.Kind == TriggerKind.ScreenRegionChange && (trigger.Region.Width < 2 || trigger.Region.Height < 2))
            {
                return "The region needs a width and a height of at least two pixels.";
            }
            if (trigger.Kind == TriggerKind.ClockTime && TriggerDefinition.ParseClockTime(trigger.ClockTime) < 0)
            {
                return "Write the time on the 24-hour clock, for example 20:30.";
            }
            return string.Empty;
        }

        ActionDefinition action = step.Action!;
        if (action.Kind == ActionKind.KeyPress && action.Keys.Length == 0)
        {
            return "Click the key box and press the combination to send.";
        }
        if (action.Kind == ActionKind.ClickImage && action.TemplateImage.Length == 0)
        {
            return "Draw a rectangle around the button first: the step clicks what that picture shows.";
        }
        if (action.Kind == ActionKind.ActivateWindow && action.TargetProcess.Length == 0)
        {
            return "Pick the window to switch to, or type the name of its program.";
        }
        if (action.Kind == ActionKind.OpenTarget && action.Path.Length == 0)
        {
            return "Choose what the step should open.";
        }
        if (action.Kind == ActionKind.RunCommand && action.CommandLine.Length == 0)
        {
            return "Type the command to run.";
        }
        if (action.Kind == ActionKind.Telegram)
        {
            if (App.Settings.TelegramBotToken.Trim().Length == 0)
            {
                return "Add a Telegram bot token in the Settings window first.";
            }
            string chat = action.UseSettingsChat ? App.Settings.TelegramChatId : action.TelegramChatId;
            if (chat.Trim().Length == 0)
            {
                return "Type the chat id, or take the one from the settings.";
            }
        }
        if (action.Kind == ActionKind.TypeText && action.Text.Length == 0)
        {
            return "Type the text this step should write.";
        }
        return string.Empty;
    }

    /// <summary>The typed time as "20:30"; anything that is not a time is kept as typed so the check can complain.</summary>
    private string ClockTextFromField()
    {
        string typed = (ClockTimeTextBox.Text ?? string.Empty).Trim();
        int minutes = TriggerDefinition.ParseClockTime(typed);
        return minutes >= 0 ? TriggerDefinition.ClockText(minutes) : typed;
    }

    private static double Number(TextBox box, string label, double minimum, double maximum)
    {
        string text = (box.Text ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return minimum;
        }
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
        {
            throw new FormatException(label + " has to be a number.");
        }
        if (value < minimum || value > maximum)
        {
            throw new FormatException(label + " has to be between "
                + minimum.ToString("0.##", CultureInfo.InvariantCulture) + " and "
                + maximum.ToString("0.##", CultureInfo.InvariantCulture) + ".");
        }
        return value;
    }

    private static string Text(double value)
    {
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
