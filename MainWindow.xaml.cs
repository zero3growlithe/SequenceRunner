using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SequenceRunner.Models;
using SequenceRunner.Services;

namespace SequenceRunner;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<SequenceDefinition> sequences = new ObservableCollection<SequenceDefinition>();

    private readonly ObservableCollection<StepRow> rows = new ObservableCollection<StepRow>();

    private SequenceCollection collection = new SequenceCollection();

    private CancellationTokenSource? runCancellation;

    private bool allowClose;

    private Point dragStart;

    private int dragIndex = -1;

    public MainWindow()
    {
        InitializeComponent();

        AppNameTextBlock.Text = AppInfo.ProductName;
        VersionTextBlock.Text = AppInfo.DisplayVersion;
        HeaderIconImage.Source = LoadHeaderIcon();
        Title = AppInfo.ProductName + " " + AppInfo.DisplayVersion;

        SequencesListBox.ItemsSource = sequences;
        StepsListBox.ItemsSource = rows;
        HintTextBlock.Text = App.Settings.CapturePositionHotkey.Describe() + " adds a click at the cursor — change it in Settings";

        ApplyWindowOptions();
        ReloadSequences();
    }

    // ── Loading and saving ──────────────────────────────────────────────────

    /// <summary>Re-reads the file from disk: used at start-up and after the settings change its location.</summary>
    public void ReloadSequences()
    {
        string path = App.SequencesPath;
        string keepId = SelectedSequence?.Id ?? App.Settings.LastSequenceId;

        collection = StorageService.LoadSequences(path);
        sequences.Clear();
        foreach (SequenceDefinition sequence in collection.Sequences)
        {
            sequences.Add(sequence);
        }

        if (sequences.Count == 0)
        {
            SequenceDefinition starter = new SequenceDefinition { Name = "New sequence" };
            sequences.Add(starter);
            collection.Sequences.Add(starter);
        }

        SequenceDefinition? restored = null;
        foreach (SequenceDefinition sequence in sequences)
        {
            if (sequence.Id == keepId)
            {
                restored = sequence;
                break;
            }
        }
        SequencesListBox.SelectedItem = restored ?? sequences[0];
        RefreshSteps();
        ReportStatus("Loaded " + sequences.Count + " sequence(s) from " + path);
    }

    private void SaveSequences()
    {
        try
        {
            StorageService.SaveSequences(App.SequencesPath, collection);
        }
        catch (Exception exception)
        {
            ReportStatus("The sequences could not be saved: " + exception.Message);
        }
    }

    private SequenceDefinition? SelectedSequence => SequencesListBox.SelectedItem as SequenceDefinition;

    private StepRow? SelectedRow => StepsListBox.SelectedItem as StepRow;

    private void RefreshSteps()
    {
        rows.Clear();
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is not null)
        {
            for (int index = 0; index < sequence.Steps.Count; index++)
            {
                rows.Add(new StepRow(index, sequence.Steps[index]));
            }
        }
        StepsHeaderTextBlock.Text = sequence is null ? "Steps" : sequence.Name + " — " + sequence.Steps.Count + " step(s)";
        LoopCheckBox.IsChecked = sequence?.Loop ?? false;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        SequenceDefinition? sequence = SelectedSequence;
        AddClickButton.IsEnabled = sequence is not null;
        LoopCheckBox.IsEnabled = sequence is not null;
        RunButton.IsEnabled = sequence is not null && sequence.Steps.Count > 0;
    }

    /// <summary>Applies the window options the settings own.</summary>
    public void ApplyWindowOptions()
    {
        Topmost = App.Settings.AlwaysOnTop;
    }

    /// <summary>Lets the close button really close the window; the tray "Exit" command calls this first.</summary>
    public void AllowRealClose()
    {
        allowClose = true;
    }

    /// <summary>Thread-safe status line; safe to call before the window is shown.</summary>
    public void ReportStatus(string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => ReportStatus(text)));
            return;
        }
        StatusTextBlock.Text = text;
    }

    // ── Window lifetime ─────────────────────────────────────────────────────

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!allowClose && App.Settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            App.Instance.HideToTray();
            return;
        }
        if (runCancellation is not null)
        {
            runCancellation.Cancel();
        }
        base.OnClosing(e);
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        SettingsWindow window = new SettingsWindow(App.Settings.Clone()) { Owner = this };
        if (window.ShowDialog() == true && window.Result is not null)
        {
            App.Instance.ApplySettings(window.Result, window.StartupChanged);
            ReportStatus("Settings saved.");
        }
    }

    // ── Sequences ───────────────────────────────────────────────────────────

    private void SequencesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is not null)
        {
            App.Settings.LastSequenceId = sequence.Id;
            StorageService.SaveSettings(App.Settings);
        }
        RefreshSteps();
    }

    private void SequencesListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        RenameSequence_Click(sender, e);
    }

    private void NewSequence_Click(object sender, RoutedEventArgs e)
    {
        SequenceDefinition sequence = new SequenceDefinition { Name = UniqueName("New sequence") };
        collection.Sequences.Add(sequence);
        sequences.Add(sequence);
        SequencesListBox.SelectedItem = sequence;
        SaveSequences();
        RefreshSteps();
        ReportStatus("Added " + sequence.Name + ".");
    }

    private void RenameSequence_Click(object sender, RoutedEventArgs e)
    {
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is null)
        {
            return;
        }
        string? name = TextPromptWindow.Ask(this, "Rename sequence", "Name of the sequence:", sequence.Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }
        sequence.Name = name.Trim();
        SaveSequences();
        RefreshSequencesInPlace();
        ReportStatus("Renamed to " + sequence.Name + ".");
    }

    private void DuplicateSequence_Click(object sender, RoutedEventArgs e)
    {
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is null)
        {
            return;
        }
        SequenceDefinition copy = new SequenceDefinition
        {
            Name = UniqueName(sequence.Name + " copy"),
            Loop = sequence.Loop,
            Steps = new System.Collections.Generic.List<SequenceStep>(),
        };
        foreach (SequenceStep step in sequence.Steps)
        {
            copy.Steps.Add(Clone(step));
        }
        collection.Sequences.Add(copy);
        sequences.Add(copy);
        SequencesListBox.SelectedItem = copy;
        SaveSequences();
        RefreshSteps();
        ReportStatus("Duplicated the sequence as " + copy.Name + ".");
    }

    private void DeleteSequence_Click(object sender, RoutedEventArgs e)
    {
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is null)
        {
            return;
        }
        MessageBoxResult answer = MessageBox.Show(
            this,
            "Delete the sequence \"" + sequence.Name + "\" and its " + sequence.Steps.Count + " step(s)?",
            AppInfo.ProductName,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }
        collection.Sequences.Remove(sequence);
        sequences.Remove(sequence);
        if (sequences.Count == 0)
        {
            SequenceDefinition replacement = new SequenceDefinition { Name = "New sequence" };
            collection.Sequences.Add(replacement);
            sequences.Add(replacement);
        }
        SequencesListBox.SelectedIndex = 0;
        SaveSequences();
        RefreshSteps();
        ReportStatus("Deleted the sequence.");
    }

    private void RefreshSequencesInPlace()
    {
        // The list shows name and summary through bindings on plain objects, so it has to be rebuilt.
        SequenceDefinition? selected = SelectedSequence;
        SequencesListBox.ItemsSource = null;
        SequencesListBox.ItemsSource = sequences;
        SequencesListBox.SelectedItem = selected;
        RefreshSteps();
    }

    private string UniqueName(string wanted)
    {
        string candidate = wanted;
        int suffix = 2;
        while (Contains(candidate))
        {
            candidate = wanted + " " + suffix;
            suffix++;
        }
        return candidate;
    }

    private bool Contains(string name)
    {
        foreach (SequenceDefinition sequence in sequences)
        {
            if (string.Equals(sequence.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    // ── Steps ───────────────────────────────────────────────────────────────

    private void AddTrigger_Click(object sender, RoutedEventArgs e)
    {
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is null)
        {
            return;
        }
        StepEditorWindow window = new StepEditorWindow(SequenceStep.CreateTrigger(TriggerKind.TimeDelay))
        {
            Owner = this,
        };
        if (window.ShowDialog() == true && window.Result is not null)
        {
            InsertStep(sequence, window.Result);
        }
    }

    private void AddAction_Click(object sender, RoutedEventArgs e)
    {
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is null)
        {
            return;
        }
        StepEditorWindow window = new StepEditorWindow(SequenceStep.CreateAction(ActionKind.MouseClick))
        {
            Owner = this,
        };
        if (window.ShowDialog() == true && window.Result is not null)
        {
            InsertStep(sequence, window.Result);
        }
    }

    private void EditStep_Click(object sender, RoutedEventArgs e)
    {
        StepRow? row = SelectedRow;
        SequenceDefinition? sequence = SelectedSequence;
        if (row is null || sequence is null)
        {
            return;
        }
        StepEditorWindow window = new StepEditorWindow(row.Step) { Owner = this };
        if (window.ShowDialog() == true && window.Result is not null)
        {
            sequence.Steps[row.Index] = window.Result;
            SaveSequences();
            RefreshSteps();
            StepsListBox.SelectedIndex = Math.Min(row.Index, rows.Count - 1);
            ReportStatus("Step " + (row.Index + 1) + " updated.");
        }
    }

    private void DeleteStep_Click(object sender, RoutedEventArgs e)
    {
        StepRow? row = SelectedRow;
        SequenceDefinition? sequence = SelectedSequence;
        if (row is null || sequence is null)
        {
            return;
        }
        sequence.Steps.RemoveAt(row.Index);
        SaveSequences();
        RefreshSteps();
        if (rows.Count > 0)
        {
            StepsListBox.SelectedIndex = Math.Min(row.Index, rows.Count - 1);
        }
        ReportStatus("Removed the step.");
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        Move(-1);
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        Move(1);
    }

    private void Move(int offset)
    {
        StepRow? row = SelectedRow;
        SequenceDefinition? sequence = SelectedSequence;
        if (row is null || sequence is null)
        {
            return;
        }
        int target = row.Index + offset;
        if (target < 0 || target >= sequence.Steps.Count)
        {
            return;
        }
        SequenceStep moved = sequence.Steps[row.Index];
        sequence.Steps.RemoveAt(row.Index);
        sequence.Steps.Insert(target, moved);
        SaveSequences();
        RefreshSteps();
        StepsListBox.SelectedIndex = target;
    }

    private void StepsListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        EditStep_Click(sender, e);
    }

    private void StepsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateButtons();
    }

    private void LoopCheckBox_Click(object sender, RoutedEventArgs e)
    {
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is null)
        {
            return;
        }
        sequence.Loop = LoopCheckBox.IsChecked == true;
        SaveSequences();
        RefreshSequencesInPlace();
        ReportStatus(sequence.Loop ? "The sequence will loop." : "The sequence will run once.");
    }

    private void InsertStep(SequenceDefinition sequence, SequenceStep step)
    {
        int at = rows.Count;
        StepRow? row = SelectedRow;
        if (row is not null)
        {
            at = row.Index + 1;
        }
        sequence.Steps.Insert(at, step);
        SaveSequences();
        RefreshSteps();
        StepsListBox.SelectedIndex = at;
        ReportStatus("Step " + (at + 1) + " added: " + step.Describe());
    }

    /// <summary>
    /// The capture shortcut with no editor open: the position becomes a click step in the selected sequence.
    /// Called from the hotkey handler, which arrives on the UI thread.
    /// </summary>
    public void AddClickAtCursor(int x, int y)
    {
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is null)
        {
            return;
        }
        SequenceStep step = SequenceStep.CreateAction(ActionKind.MouseClick);
        if (step.Action is not null)
        {
            step.Action.X = x;
            step.Action.Y = y;
        }
        InsertStep(sequence, step);
        ShowAndFocus();
        ReportStatus("Added a click at " + x + ", " + y + " to " + sequence.Name + ".");
    }

    private void AddClickHere_Click(object sender, RoutedEventArgs e)
    {
        Native.Win32Input.Point point = Native.Win32Input.CursorPosition();
        AddClickAtCursor(point.X, point.Y);
    }

    public void ShowAndFocus()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
    }

    // ── Drag and drop reordering ────────────────────────────────────────────

    private void StepsListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        dragStart = e.GetPosition(null);
        dragIndex = IndexUnder(e.OriginalSource as DependencyObject);
    }

    private void StepsListBox_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || dragIndex < 0)
        {
            return;
        }
        Point current = e.GetPosition(null);
        if (Math.Abs(current.X - dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(current.Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }
        int dragging = dragIndex;
        dragIndex = -1;
        DragDrop.DoDragDrop(StepsListBox, new DataObject("SequenceRunner.StepIndex", dragging), DragDropEffects.Move);
    }

    private void StepsListBox_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent("SequenceRunner.StepIndex") ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void StepsListBox_Drop(object sender, DragEventArgs e)
    {
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is null || !e.Data.GetDataPresent("SequenceRunner.StepIndex"))
        {
            return;
        }
        if (e.Data.GetData("SequenceRunner.StepIndex") is not int from)
        {
            return;
        }
        int to = IndexUnder(e.OriginalSource as DependencyObject);
        if (to < 0)
        {
            to = sequence.Steps.Count - 1;
        }
        if (from == to || from < 0 || from >= sequence.Steps.Count)
        {
            return;
        }
        SequenceStep moved = sequence.Steps[from];
        sequence.Steps.RemoveAt(from);
        sequence.Steps.Insert(to, moved);
        SaveSequences();
        RefreshSteps();
        StepsListBox.SelectedIndex = to;
        ReportStatus("Step moved to position " + (to + 1) + ".");
    }

    private int IndexUnder(DependencyObject? source)
    {
        DependencyObject? current = source;
        while (current is not null && current is not ListBoxItem)
        {
            current = VisualTreeHelper.GetParent(current);
        }
        if (current is ListBoxItem item && item.DataContext is StepRow row)
        {
            return row.Index;
        }
        return -1;
    }

    // ── Running ─────────────────────────────────────────────────────────────

    private void RunButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleRun();
    }

    /// <summary>Start or stop; the tray menu and the optional global shortcut call the same method.</summary>
    public void ToggleRun()
    {
        if (runCancellation is not null)
        {
            runCancellation.Cancel();
            ReportStatus("Stopping after the current step…");
            return;
        }
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is null)
        {
            ReportStatus("Choose a sequence first.");
            return;
        }
        if (sequence.Steps.Count == 0)
        {
            ReportStatus("That sequence has no steps yet.");
            return;
        }

        runCancellation = new CancellationTokenSource();
        RunButton.Content = "Stop";
        RunButton.Background = (Brush)FindResource("OffBrush");
        RunButton.BorderBrush = (Brush)FindResource("LineBrush");
        StartAsync(sequence, runCancellation);
    }

    private async void StartAsync(SequenceDefinition sequence, CancellationTokenSource cancellation)
    {
        SequenceEngine engine = new SequenceEngine(App.Executor);
        engine.Reported += (_, report) => ReportStatus(report.Text);
        App.Executor.BalloonRequested += OnBalloonRequested;
        try
        {
            // Off the UI thread: the first metric sample builds performance counters, which is slow.
            await Task.Run(() => engine.RunAsync(sequence, cancellation.Token), cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            ReportStatus("Stopped.");
        }
        catch (Exception exception)
        {
            ReportStatus("The run stopped: " + exception.Message);
        }
        finally
        {
            App.Executor.BalloonRequested -= OnBalloonRequested;
            cancellation.Dispose();
            runCancellation = null;
            RunButton.Content = "Run";
            RunButton.Background = (Brush)FindResource("OnBrush");
            RunButton.BorderBrush = (Brush)FindResource("OnBorderBrush");
            UpdateButtons();
        }
    }

    private void OnBalloonRequested(object? sender, (string Title, string Message) request)
    {
        App.Instance.ShowBalloon(request.Title, request.Message);
    }

    private static SequenceStep Clone(SequenceStep step)
    {
        SequenceStep copy = new SequenceStep { Kind = step.Kind };
        if (step.Trigger is not null)
        {
            copy.Trigger = new TriggerDefinition
            {
                Kind = step.Trigger.Kind,
                DelaySeconds = step.Trigger.DelaySeconds,
                ProcessName = step.Trigger.ProcessName,
                WindowTitleContains = step.Trigger.WindowTitleContains,
                Metric = step.Trigger.Metric,
                Direction = step.Trigger.Direction,
                Threshold = step.Trigger.Threshold,
                SustainedSeconds = step.Trigger.SustainedSeconds,
                ChangePercent = step.Trigger.ChangePercent,
                PollMilliseconds = step.Trigger.PollMilliseconds,
                PixelTolerance = step.Trigger.PixelTolerance,
                Region = new ScreenRegion
                {
                    X = step.Trigger.Region.X,
                    Y = step.Trigger.Region.Y,
                    Width = step.Trigger.Region.Width,
                    Height = step.Trigger.Region.Height,
                },
            };
        }
        if (step.Action is not null)
        {
            copy.Action = new ActionDefinition
            {
                Kind = step.Action.Kind,
                X = step.Action.X,
                Y = step.Action.Y,
                Button = step.Action.Button,
                ClickCount = step.Action.ClickCount,
                Keys = step.Action.Keys,
                KeyRepeat = step.Action.KeyRepeat,
                Text = step.Action.Text,
                DelaySeconds = step.Action.DelaySeconds,
                Message = step.Action.Message,
                Title = step.Action.Title,
                UseSettingsChat = step.Action.UseSettingsChat,
                TelegramChatId = step.Action.TelegramChatId,
            };
        }
        return copy;
    }

    private ImageSource? LoadHeaderIcon()
    {
        try
        {
            using System.Drawing.Icon icon = AppIcon.Create(64);
            ImageSource source = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
