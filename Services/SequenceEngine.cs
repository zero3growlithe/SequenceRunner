using System;
using System.Threading;
using System.Threading.Tasks;
using SequenceRunner.Models;

namespace SequenceRunner.Services;

/// <summary>
/// Walks a sequence: a trigger step waits, an action step does its work, and the next step follows at once.
/// With the loop flag the walk starts over after the last step until the run is stopped.
/// </summary>
public sealed class SequenceEngine
{
    private readonly TriggerWatcher watcher = new TriggerWatcher();

    private readonly ActionExecutor executor;

    public SequenceEngine(ActionExecutor executor)
    {
        this.executor = executor;
    }

    /// <summary>True while a sequence is walking; the window uses it to swap Start for Stop.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Human readable progress; called from a worker thread.</summary>
    public event EventHandler<EngineReport>? Reported;

    public async Task RunAsync(SequenceDefinition sequence, CancellationToken token)
    {
        if (sequence.Steps.Count == 0)
        {
            Report(sequence.Name + " has no steps yet.");
            return;
        }

        IsRunning = true;
        int pass = 0;
        try
        {
            bool again;
            do
            {
                pass++;
                again = false;
                if (sequence.Loop)
                {
                    Report("Pass " + pass + " of " + sequence.Name);
                }
                for (int index = 0; index < sequence.Steps.Count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    SequenceStep step = sequence.Steps[index];
                    string position = (index + 1) + "/" + sequence.Steps.Count;

                    if (step.Kind == StepKind.Trigger)
                    {
                        TriggerDefinition trigger = step.Trigger ?? new TriggerDefinition();
                        Report(position + " waiting: " + trigger.Describe());
                        await watcher.WaitAsync(trigger, text => Report(position + " " + text), token).ConfigureAwait(false);
                    }
                    else
                    {
                        ActionDefinition action = step.Action ?? new ActionDefinition();
                        Report(position + " doing: " + action.Describe());
                        try
                        {
                            string result = await executor.ExecuteAsync(action, token).ConfigureAwait(false);
                            Report(position + " " + result);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception exception)
                        {
                            // A failing action is reported and skipped: one bad step must not kill the run.
                            Report(position + " failed: " + exception.Message);
                        }
                    }
                }
                if (sequence.Loop)
                {
                    again = true;
                    await Task.Delay(200, token).ConfigureAwait(false);
                }
            }
            while (again);
            Report(sequence.Name + " finished" + (pass > 1 ? " after " + pass + " passes" : string.Empty) + ".");
        }
        finally
        {
            IsRunning = false;
        }
    }

    private void Report(string text)
    {
        Reported?.Invoke(this, new EngineReport(text, IsRunning));
    }
}

/// <summary>One progress line plus whether the engine is still walking.</summary>
public sealed class EngineReport
{
    public EngineReport(string text, bool running)
    {
        Text = text;
        Running = running;
    }

    public string Text { get; }

    public bool Running { get; }
}
