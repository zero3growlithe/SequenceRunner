using System;
using System.Collections.Generic;
using System.Globalization;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace SequenceRunner.Models;

/// <summary>Whether a step waits for something or does something.</summary>
public enum StepKind
{
    Trigger,

    Action,
}

/// <summary>
/// One entry of a sequence. Actions and triggers share the list on purpose: the sequencer walks it top to
/// bottom, so "click, click, wait 5 s, click" is just four steps in a row, and a trigger in the middle is a
/// checkpoint that holds the run until its condition is met.
/// </summary>
public sealed class SequenceStep
{
    public StepKind Kind { get; set; } = StepKind.Action;

    public TriggerDefinition? Trigger { get; set; }

    public ActionDefinition? Action { get; set; }

    public string Describe()
    {
        if (Kind == StepKind.Trigger)
        {
            return Trigger?.Describe() ?? "Wait";
        }
        return Action?.Describe() ?? "Action";
    }

    /// <summary>True when the step is complete enough to be executed or waited for.</summary>
    public bool IsUsable()
    {
        if (Kind == StepKind.Trigger)
        {
            if (Trigger is null)
            {
                return false;
            }
            if (Trigger.Kind is TriggerKind.ProcessClosed or TriggerKind.ProcessOpened)
            {
                return !string.IsNullOrWhiteSpace(Trigger.ProcessName);
            }
            if (Trigger.Kind == TriggerKind.ScreenRegionChange)
            {
                return Trigger.Region.Width > 0 && Trigger.Region.Height > 0;
            }
            if (Trigger.Kind == TriggerKind.ClockTime)
            {
                return TriggerDefinition.ParseClockTime(Trigger.ClockTime) >= 0;
            }
            return true;
        }
        if (Action is null)
        {
            return false;
        }
        if (Action.Kind == ActionKind.KeyPress)
        {
            return !string.IsNullOrWhiteSpace(Action.Keys);
        }
        if (Action.Kind == ActionKind.ActivateWindow)
        {
            return !string.IsNullOrWhiteSpace(Action.TargetProcess);
        }
        if (Action.Kind == ActionKind.OpenTarget)
        {
            return !string.IsNullOrWhiteSpace(Action.Path);
        }
        if (Action.Kind == ActionKind.RunCommand)
        {
            return !string.IsNullOrWhiteSpace(Action.CommandLine);
        }
        if (Action.Kind == ActionKind.ClickImage)
        {
            return !string.IsNullOrWhiteSpace(Action.TemplateImage);
        }
        return true;
    }

    public static SequenceStep CreateTrigger(TriggerKind kind)
    {
        return new SequenceStep { Kind = StepKind.Trigger, Trigger = new TriggerDefinition { Kind = kind } };
    }

    public static SequenceStep CreateAction(ActionKind kind)
    {
        return new SequenceStep { Kind = StepKind.Action, Action = new ActionDefinition { Kind = kind } };
    }
}

/// <summary>One saved automation: a name, a loop flag and the ordered steps.</summary>
public sealed class SequenceDefinition : INotifyPropertyChanged
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "New sequence";

    /// <summary>Start over from the first step when the list ends, until the run is stopped.</summary>
    public bool Loop { get; set; }

    public List<SequenceStep> Steps { get; set; } = new List<SequenceStep>();

    /// <summary>Raised when <see cref="IsRunning"/> changes, so the row button follows without a list rebuild.</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    private bool isRunning;

    private bool isStatusOpen;

    private string status = string.Empty;

    /// <summary>True while this sequence is walking; several sequences can run at the same time.</summary>
    [JsonIgnore]
    public bool IsRunning
    {
        get => isRunning;
        set
        {
            if (isRunning == value)
            {
                return;
            }
            isRunning = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRunning)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RunLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowsStatus)));
        }
    }

    /// <summary>What the current (or last) run is doing, shown in the fold-out of this row while it runs.</summary>
    [JsonIgnore]
    public string Status
    {
        get => status;
        set
        {
            string text = value ?? string.Empty;
            if (status == text)
            {
                return;
            }
            status = text;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
        }
    }

    /// <summary>Whether the fold-out with the step the run is on is open for this row.</summary>
    [JsonIgnore]
    public bool IsStatusOpen
    {
        get => isStatusOpen;
        set
        {
            if (isStatusOpen == value)
            {
                return;
            }
            isStatusOpen = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsStatusOpen)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowsStatus)));
        }
    }

    /// <summary>
    /// The arrow and the fold-out belong to a running sequence only: both appear when the sequence starts and
    /// fold away again when it stops, so no row is left with an open box that cannot be closed.
    /// </summary>
    [JsonIgnore]
    public bool ShowsStatus => isRunning && isStatusOpen;

    /// <summary>Label of the per-sequence button in the list.</summary>
    [JsonIgnore]
    public string RunLabel => IsRunning ? "Stop" : "Run";

    /// <summary>Announces a rename or a changed step list to the sequence list.</summary>
    public void NotifyDetailsChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Summary)));
    }

    public string Summary
    {
        get
        {
            int triggers = 0;
            int actions = 0;
            foreach (SequenceStep step in Steps)
            {
                if (step.Kind == StepKind.Trigger)
                {
                    triggers++;
                }
                else
                {
                    actions++;
                }
            }
            string counts = actions.ToString(CultureInfo.InvariantCulture) + " action(s), "
                + triggers.ToString(CultureInfo.InvariantCulture) + " trigger(s)";
            return Loop ? counts + " — loops" : counts;
        }
    }
}

/// <summary>What the sequences file holds.</summary>
public sealed class SequenceCollection
{
    public int Version { get; set; } = 1;

    public List<SequenceDefinition> Sequences { get; set; } = new List<SequenceDefinition>();
}

/// <summary>How one step row is shown in the list: number, badge, text.</summary>
public sealed class StepRow
{
    public StepRow(int index, SequenceStep step)
    {
        Index = index;
        Step = step;
    }

    public int Index { get; }

    public SequenceStep Step { get; }

    public string Number => (Index + 1).ToString(CultureInfo.InvariantCulture) + ".";

    public string Badge => Step.Kind == StepKind.Trigger ? "WAIT" : "DO";

    public string Title => Step.Describe();

    public bool IsTrigger => Step.Kind == StepKind.Trigger;
}
