using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

    /// <summary>One cancellation source per sequence: several sequences may walk at the same time.</summary>
    private readonly Dictionary<string, CancellationTokenSource> runs = new Dictionary<string, CancellationTokenSource>();

    private readonly Stack<UndoEntry> undoStack = new Stack<UndoEntry>();

    private readonly Stack<UndoEntry> redoStack = new Stack<UndoEntry>();

    private bool allowClose;

    private Point dragStart;

    private int dragIndex = -1;

    public MainWindow()
    {
        InitializeComponent();

        AppNameTextBlock.Text = AppInfo.ProductName;
        VersionTextBlock.Text = AppInfo.DisplayVersion;
        ImageSource? icon = LoadHeaderIcon();
        HeaderIconImage.Source = icon;
        // Without this the taskbar and the title bar show the generic WPF icon.
        Icon = icon;
        Title = AppInfo.ProductName + " " + AppInfo.DisplayVersion;

        SequencesListBox.ItemsSource = sequences;
        StepsListBox.ItemsSource = rows;
        HintTextBlock.Text = App.Settings.CapturePositionHotkey.Describe()
            + " adds a click at the cursor · Delete removes · Ctrl+D duplicates · Ctrl+Z / Ctrl+Y undo and redo"
            + " · both shortcuts live in Settings";

        ApplyWindowOptions();
        ReloadSequences();

        // The Sequences panel width is remembered once the window has a size to clamp it against.
        Loaded += (_, _) => RestoreSequencesWidth();
    }

    /// <summary>Applies the panel width dragged last time, kept inside what this window can spare.</summary>
    private void RestoreSequencesWidth()
    {
        double saved = App.Settings.SequencesPanelWidth;
        double room = ActualWidth - 560;
        if (saved <= 0 || room < 190)
        {
            return;
        }
        SequencesColumn.Width = new GridLength(Math.Min(Math.Max(190, saved), room));
    }

    /// <summary>Remembers the width of the Sequences panel when a drag ends, so the next start opens it the same.</summary>
    private void SequencesSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (!SequencesColumn.Width.IsAbsolute)
        {
            return;
        }
        double width = Math.Round(SequencesColumn.Width.Value);
        if (width <= 0 || width == App.Settings.SequencesPanelWidth)
        {
            return;
        }
        App.Settings.SequencesPanelWidth = width;
        StorageService.SaveSettings(App.Settings);
    }

    /// <summary>Opens or folds away the live status of one sequence under its row.</summary>
    private void SequenceStatusToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SequenceDefinition sequence)
        {
            return;
        }
        sequence.IsStatusOpen = !sequence.IsStatusOpen;
    }

    // ── Loading and saving ──────────────────────────────────────────────────

    /// <summary>Re-reads the file from disk: used at start-up and after the settings change its location.</summary>
    public void ReloadSequences()
    {
        string path = App.SequencesPath;
        string keepId = SelectedSequence?.Id ?? App.Settings.LastSequenceId;

        // A reload replaces the objects, so the live status of the runs that are still walking is carried over.
        Dictionary<string, (string Status, bool Open)> liveStatus = new Dictionary<string, (string Status, bool Open)>();
        foreach (SequenceDefinition sequence in sequences)
        {
            if (runs.ContainsKey(sequence.Id))
            {
                liveStatus[sequence.Id] = (sequence.Status, sequence.IsStatusOpen);
            }
        }

        collection = StorageService.LoadSequences(path);
        sequences.Clear();
        foreach (SequenceDefinition sequence in collection.Sequences)
        {
            // A reload replaces the objects; the runs of this session keep going under the same ids.
            sequence.IsRunning = runs.ContainsKey(sequence.Id);
            if (liveStatus.TryGetValue(sequence.Id, out (string Status, bool Open) carried))
            {
                sequence.Status = carried.Status;
                sequence.IsStatusOpen = carried.Open;
            }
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

    /// <summary>The sequences in the list, so the tray menu can offer each of them by name.</summary>
    public IReadOnlyList<SequenceDefinition> Sequences => sequences;

    /// <summary>
    /// Runs one sequence by id from the tray menu. A sequence that is already walking is left alone, so a click
    /// can never start a second copy of the same sequence; the list selection follows the click so the window
    /// shows what is running.
    /// </summary>
    public void RunFromTray(string sequenceId)
    {
        foreach (SequenceDefinition sequence in sequences)
        {
            if (!string.Equals(sequence.Id, sequenceId, StringComparison.Ordinal))
            {
                continue;
            }
            if (runs.ContainsKey(sequence.Id) || sequence.IsRunning)
            {
                ReportStatus(sequence.Name + " is already running.");
                return;
            }
            if (sequence.Steps.Count == 0)
            {
                ReportStatus(sequence.Name + " has no steps yet.");
                return;
            }
            SequencesListBox.SelectedItem = sequence;
            StartSequence(sequence);
            return;
        }
        ReportStatus("That sequence is no longer in the list.");
    }

    /// <summary>Names of the sequences with whether each one is walking, for the tray menu.</summary>
    public List<(string Id, string Name, bool Running)> TrayEntries()
    {
        List<(string Id, string Name, bool Running)> entries = new List<(string Id, string Name, bool Running)>();
        foreach (SequenceDefinition sequence in sequences)
        {
            entries.Add((sequence.Id, sequence.Name, sequence.IsRunning || runs.ContainsKey(sequence.Id)));
        }
        return entries;
    }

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
        sequence?.NotifyDetailsChanged();
        StepsHeaderTextBlock.Text = sequence is null ? "Steps" : sequence.Name + " — " + sequence.Steps.Count + " step(s)";
        LoopCheckBox.IsChecked = sequence?.Loop ?? false;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        SequenceDefinition? sequence = SelectedSequence;
        AddClickButton.IsEnabled = sequence is not null;
        LoopCheckBox.IsEnabled = sequence is not null;
        bool running = sequence is not null && runs.ContainsKey(sequence.Id);
        RunButton.IsEnabled = sequence is not null && (running || sequence.Steps.Count > 0);
        RunButton.Content = running ? "Stop" : "Run";
        RunButton.Background = (Brush)FindResource(running ? "OffBrush" : "OnBrush");
        RunButton.BorderBrush = (Brush)FindResource(running ? "LineBrush" : "OnBorderBrush");
        UndoButton.IsEnabled = undoStack.Count > 0;
        RedoButton.IsEnabled = redoStack.Count > 0;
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

    /// <summary>
    /// Thread-safe status line; safe to call before the window is shown. It carries the last thing that happened
    /// (a sequence started, stopped or ended, or an edit), not the step a run is on.
    /// </summary>
    public void ReportStatus(string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => ReportStatus(text)));
            return;
        }
        StatusTextBlock.Text = text;
    }

    /// <summary>Puts the live step of a run into that sequence's own fold-out; called from a worker thread.</summary>
    private void ShowSequenceStatus(SequenceDefinition sequence, string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => ShowSequenceStatus(sequence, text)));
            return;
        }
        sequence.Status = text;
    }

    // ── Window lifetime ─────────────────────────────────────────────────────

    protected override void OnClosing(CancelEventArgs e)
    {
        // ShutdownMode is OnMainWindowClose: with "close to tray" switched off, closing really ends the app.
        if (!allowClose && App.Settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            App.Instance.HideToTray();
            return;
        }
        foreach (CancellationTokenSource cancellation in runs.Values)
        {
            cancellation.Cancel();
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
            PushUndo("edit step " + (row.Index + 1));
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
        PushUndo("remove step " + (row.Index + 1));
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
        PushUndo("move step " + (row.Index + 1));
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
        PushUndo("add " + (step.Kind == StepKind.Trigger ? "a wait" : "an action"));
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

    // ── Undo and redo ───────────────────────────────────────────────────────

    /// <summary>One remembered state of one sequence, taken before a change was applied.</summary>
    private sealed class UndoEntry
    {
        public UndoEntry(string sequenceId, string description, List<SequenceStep> steps)
        {
            SequenceId = sequenceId;
            Description = description;
            Steps = steps;
        }

        public string SequenceId { get; }

        public string Description { get; }

        public List<SequenceStep> Steps { get; }
    }

    /// <summary>Remembers the steps of the selected sequence before they are changed.</summary>
    private void PushUndo(string description)
    {
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is null)
        {
            return;
        }
        undoStack.Push(new UndoEntry(sequence.Id, description, CloneSteps(sequence.Steps)));
        redoStack.Clear();
        UpdateButtons();
    }

    private static List<SequenceStep> CloneSteps(List<SequenceStep> steps)
    {
        List<SequenceStep> copy = new List<SequenceStep>();
        foreach (SequenceStep step in steps)
        {
            copy.Add(Clone(step));
        }
        return copy;
    }

    private SequenceDefinition? FindSequence(string id)
    {
        foreach (SequenceDefinition sequence in sequences)
        {
            if (sequence.Id == id)
            {
                return sequence;
            }
        }
        return null;
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        Undo();
    }

    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        Redo();
    }

    private void Undo()
    {
        if (undoStack.Count == 0)
        {
            ReportStatus("There is nothing to undo.");
            return;
        }
        UndoEntry entry = undoStack.Pop();
        SequenceDefinition? sequence = FindSequence(entry.SequenceId);
        if (sequence is null)
        {
            ReportStatus("The sequence that change belonged to is gone.");
            UpdateButtons();
            return;
        }
        redoStack.Push(new UndoEntry(sequence.Id, entry.Description, CloneSteps(sequence.Steps)));
        sequence.Steps = CloneSteps(entry.Steps);
        SequencesListBox.SelectedItem = sequence;
        SaveSequences();
        RefreshSteps();
        ReportStatus("Undone: " + entry.Description + ".");
    }

    private void Redo()
    {
        if (redoStack.Count == 0)
        {
            ReportStatus("There is nothing to redo.");
            return;
        }
        UndoEntry entry = redoStack.Pop();
        SequenceDefinition? sequence = FindSequence(entry.SequenceId);
        if (sequence is null)
        {
            ReportStatus("The sequence that change belonged to is gone.");
            UpdateButtons();
            return;
        }
        undoStack.Push(new UndoEntry(sequence.Id, entry.Description, CloneSteps(sequence.Steps)));
        sequence.Steps = CloneSteps(entry.Steps);
        SequencesListBox.SelectedItem = sequence;
        SaveSequences();
        RefreshSteps();
        ReportStatus("Redone: " + entry.Description + ".");
    }

    // ── Keyboard: Delete, Ctrl+Z, Ctrl+Y ────────────────────────────────────

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        // Inside a text box the keys belong to the text box: it has its own undo and its own Delete.
        if (Keyboard.FocusedElement is TextBoxBase)
        {
            return;
        }
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            return;
        }
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (e.Key == Key.Z && !shift)
        {
            e.Handled = true;
            Undo();
        }
        else if (e.Key == Key.Y || (e.Key == Key.Z && shift))
        {
            e.Handled = true;
            Redo();
        }
        else if (e.Key == Key.D && !shift)
        {
            e.Handled = true;
            DuplicateStep();
        }
    }

    /// <summary>
    /// Puts a copy of the selected step right behind it — the wait or the action — and selects the copy, so a
    /// step that differs in one field can be made by pressing Ctrl+D and editing the copy. The undo snapshot is
    /// taken before the insert, like every other change to the step list.
    /// </summary>
    private void DuplicateStep()
    {
        StepRow? row = SelectedRow;
        SequenceDefinition? sequence = SelectedSequence;
        if (row is null || sequence is null)
        {
            return;
        }
        PushUndo("duplicate step " + (row.Index + 1));
        SequenceStep copy = Clone(row.Step);
        sequence.Steps.Insert(row.Index + 1, copy);
        SaveSequences();
        RefreshSteps();
        StepsListBox.SelectedIndex = Math.Min(row.Index + 1, rows.Count - 1);
        ReportStatus("Step " + (row.Index + 2) + " added, a copy of step " + (row.Index + 1) + ": " + copy.Describe());
    }

    private void StepsListBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete)
        {
            return;
        }
        e.Handled = true;
        DeleteStep_Click(sender, e);
    }

    private void SequencesListBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete)
        {
            return;
        }
        e.Handled = true;
        DeleteSequence_Click(sender, e);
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
        PushUndo("drag step " + (from + 1) + " to " + (to + 1));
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

    /// <summary>Start or stop the selected sequence; the tray menu and the global shortcut call the same method.</summary>
    public void ToggleRun()
    {
        SequenceDefinition? sequence = SelectedSequence;
        if (sequence is null)
        {
            ReportStatus("Choose a sequence first.");
            return;
        }
        if (runs.ContainsKey(sequence.Id))
        {
            StopSequence(sequence);
            return;
        }
        StartSequence(sequence);
    }

    private void RowRun_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SequenceDefinition sequence)
        {
            return;
        }
        if (runs.ContainsKey(sequence.Id))
        {
            StopSequence(sequence);
            return;
        }
        StartSequence(sequence);
    }

    private void StartSequence(SequenceDefinition sequence)
    {
        if (sequence.Steps.Count == 0)
        {
            ReportStatus(sequence.Name + " has no steps yet.");
            return;
        }
        CancellationTokenSource cancellation = new CancellationTokenSource();
        runs[sequence.Id] = cancellation;
        sequence.Status = "Starting…";
        sequence.IsRunning = true;
        ReportStatus("Started " + sequence.Name + ".");
        UpdateButtons();
        RunAsync(sequence, cancellation);
    }

    private void StopSequence(SequenceDefinition sequence)
    {
        if (!runs.TryGetValue(sequence.Id, out CancellationTokenSource? cancellation))
        {
            return;
        }
        cancellation.Cancel();
        ReportStatus("Stopping " + sequence.Name + " after the current step…");
    }

    /// <summary>Stops every running sequence; used by the tray menu and the stop shortcut.</summary>
    /// <returns>How many runs were asked to stop.</returns>
    public int StopAll()
    {
        int stopped = 0;
        foreach (SequenceDefinition sequence in new List<SequenceDefinition>(sequences))
        {
            if (runs.ContainsKey(sequence.Id))
            {
                StopSequence(sequence);
                stopped++;
            }
        }
        return stopped;
    }

    private async void RunAsync(SequenceDefinition sequence, CancellationTokenSource cancellation)
    {
        SequenceEngine engine = new SequenceEngine(App.Executor);
        // The step a run is on belongs to that sequence's own fold-out; the bottom line only says which sequence
        // was started, stopped or ended last.
        engine.Reported += (_, report) => ShowSequenceStatus(sequence, report.Text);
        App.Executor.BalloonRequested += OnBalloonRequested;
        try
        {
            // Off the UI thread: the first metric sample builds performance counters, which is slow.
            await Task.Run(() => engine.RunAsync(sequence, cancellation.Token), cancellation.Token);
            ReportStatus(sequence.Name + " ended.");
        }
        catch (OperationCanceledException)
        {
            ReportStatus(sequence.Name + " stopped.");
        }
        catch (Exception exception)
        {
            ReportStatus(sequence.Name + " stopped: " + exception.Message);
        }
        finally
        {
            App.Executor.BalloonRequested -= OnBalloonRequested;
            // Only the run that owns the entry may clear it: a restart during shutdown would otherwise
            // untrack the new run and leave it running with a "Run" button.
            if (runs.TryGetValue(sequence.Id, out CancellationTokenSource? current) && ReferenceEquals(current, cancellation))
            {
                runs.Remove(sequence.Id);
                sequence.IsRunning = false;
            }
            cancellation.Dispose();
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
                ClockTime = step.Trigger.ClockTime,
                SkipIfPassedToday = step.Trigger.SkipIfPassedToday,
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
                KeyRepeatDelayMs = step.Action.KeyRepeatDelayMs,
                Text = step.Action.Text,
                DelaySeconds = step.Action.DelaySeconds,
                Message = step.Action.Message,
                Title = step.Action.Title,
                UseSettingsChat = step.Action.UseSettingsChat,
                TelegramChatId = step.Action.TelegramChatId,
                TargetProcess = step.Action.TargetProcess,
                TargetTitle = step.Action.TargetTitle,
                Path = step.Action.Path,
                Arguments = step.Action.Arguments,
                CommandLine = step.Action.CommandLine,
                WorkingDirectory = step.Action.WorkingDirectory,
                HideWindow = step.Action.HideWindow,
                WaitForExit = step.Action.WaitForExit,
                TemplateImage = step.Action.TemplateImage,
                MatchThreshold = step.Action.MatchThreshold,
                SearchSeconds = step.Action.SearchSeconds,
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
