using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SequenceRunner.Models;
using SequenceRunner.Native;

namespace SequenceRunner.Services;

/// <summary>Runs one action and returns a line for the status bar.</summary>
public sealed class ActionExecutor : IDisposable
{
    private readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

    private readonly Func<AppSettings> settings;

    public ActionExecutor(Func<AppSettings> settingsAccessor)
    {
        settings = settingsAccessor;
    }

    /// <summary>Raised for the balloon action; the app turns it into a notification-area balloon.</summary>
    public event EventHandler<(string Title, string Message)>? BalloonRequested;

    public async Task<string> ExecuteAsync(ActionDefinition action, CancellationToken token)
    {
        switch (action.Kind)
        {
            case ActionKind.MouseClick:
                Win32Input.Click(action.X, action.Y, action.Button == MouseButton.Right, action.Button == MouseButton.Middle, action.ClickCount);
                return ActionDefinition.ClickText(action.Button, action.ClickCount) + " at " + Win32Input.DescribePosition(action.X, action.Y);

            case ActionKind.KeyPress:
                int presses = Math.Max(1, action.KeyRepeat);
                int gap = Math.Clamp(action.KeyRepeatDelayMs, 0, 60000);
                for (int press = 0; press < presses; press++)
                {
                    // The wait sits here rather than inside the send, so a long chain of presses still ends the
                    // moment the run is stopped.
                    if (press > 0 && gap > 0)
                    {
                        await Task.Delay(gap, token).ConfigureAwait(false);
                    }
                    if (!Win32Input.SendKeyCombination(action.Keys))
                    {
                        throw new InvalidOperationException("\"" + action.Keys + "\" is not a key combination Windows knows.");
                    }
                }
                return presses > 1
                    ? "Pressed " + action.Keys + " ×" + presses.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : "Pressed " + action.Keys;

            case ActionKind.TypeText:
                Win32Input.TypeText(action.Text);
                return "Typed " + action.Text.Length + " character(s)";

            case ActionKind.Delay:
                double seconds = Math.Max(0, action.DelaySeconds);
                if (seconds > 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(seconds), token).ConfigureAwait(false);
                }
                return "Paused " + seconds.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " s";

            case ActionKind.Telegram:
                await SendTelegramAsync(action, token).ConfigureAwait(false);
                return "Telegram message sent";

            case ActionKind.ActivateWindow:
                return ActivateWindow(action);

            case ActionKind.OpenTarget:
                return OpenTarget(action);

            case ActionKind.RunCommand:
                return await RunCommandAsync(action, token).ConfigureAwait(false);

            case ActionKind.ClickImage:
                return await ClickImageAsync(action, token).ConfigureAwait(false);

            case ActionKind.Notification:
                string title = string.IsNullOrWhiteSpace(action.Title) ? AppInfo.ProductName : action.Title;
                BalloonRequested?.Invoke(this, (title, action.Message));
                return "Notified: " + title;

            default:
                throw new InvalidOperationException("Unknown action kind: " + action.Kind);
        }
    }

    /// <summary>
    /// Brings a window of the chosen program to the front, so the click and key actions that follow land in it.
    /// The first window whose process — and title fragment, when given — matches is used.
    /// </summary>
    private static string ActivateWindow(ActionDefinition action)
    {
        string process = TriggerDefinition.ShortProcessName(action.TargetProcess);
        if (process.Length == 0)
        {
            throw new InvalidOperationException("The step has no window to switch to.");
        }
        string title = (action.TargetTitle ?? string.Empty).Trim();
        foreach (WindowEntry entry in Win32Input.ListWindows())
        {
            if (!string.Equals(entry.ProcessName, process, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (title.Length > 0 && entry.Title.IndexOf(title, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }
            Win32Input.ActivateWindow(entry.Handle);
            // The next action usually clicks or types straight away, so give Windows a moment to move the focus.
            Thread.Sleep(150);
            return "Switched to " + process + " — " + entry.Title;
        }
        throw new InvalidOperationException(process + " has no open window right now.");
    }

    /// <summary>
    /// Looks for the captured picture of a button and clicks its middle. The search repeats until the picture
    /// shows up or the step's patience runs out, so an action can wait for a dialog to appear on its own.
    /// </summary>
    private static async Task<string> ClickImageAsync(ActionDefinition action, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(action.TemplateImage))
        {
            throw new InvalidOperationException("The step has no picture of the button yet.");
        }
        TemplateMatch? match = await ImageTemplate
            .LocateAsync(action.TemplateImage, action.MatchThreshold, action.SearchSeconds, token)
            .ConfigureAwait(false);
        if (match is null)
        {
            throw new InvalidOperationException(
                "The button was not found on screen within "
                + action.SearchSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                + " s at " + (action.MatchThreshold * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "% alike.");
        }
        Win32Input.Click(
            match.CenterX,
            match.CenterY,
            action.Button == MouseButton.Right,
            action.Button == MouseButton.Middle,
            action.ClickCount);
        return "Clicked the picture at " + match.Describe();
    }

    /// <summary>Opens a program, document, folder or shortcut the way a double click in Explorer would.</summary>
    private static string OpenTarget(ActionDefinition action)
    {
        string target = Environment.ExpandEnvironmentVariables((action.Path ?? string.Empty).Trim().Trim('"'));
        if (target.Length == 0)
        {
            throw new InvalidOperationException("The step has nothing to open.");
        }
        string name = Path.GetFileName(target.TrimEnd('\\', '/'));
        if (name.Length == 0)
        {
            name = target;
        }
        if (target.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
        {
            // A script file is not executable by itself: hand it to PowerShell with the execution policy opened.
            using Process? script = Process.Start(new ProcessStartInfo(
                "powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -File \"" + target + "\"")
            {
                UseShellExecute = true,
            });
            return "Started the script " + name;
        }
        ProcessStartInfo info = new ProcessStartInfo(target) { UseShellExecute = true };
        if (!string.IsNullOrWhiteSpace(action.Arguments))
        {
            info.Arguments = action.Arguments;
        }
        using Process? started = Process.Start(info);
        return "Opened " + name;
    }

    /// <summary>Runs a command through cmd.exe, optionally waiting for it and optionally without a console.</summary>
    private async Task<string> RunCommandAsync(ActionDefinition action, CancellationToken token)
    {
        string command = (action.CommandLine ?? string.Empty).Trim();
        if (command.Length == 0)
        {
            throw new InvalidOperationException("The step has no command to run.");
        }
        string folder = Environment.ExpandEnvironmentVariables((action.WorkingDirectory ?? string.Empty).Trim());
        if (folder.Length == 0)
        {
            folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
        ProcessStartInfo info = new ProcessStartInfo("cmd.exe", "/c " + command)
        {
            WorkingDirectory = folder,
        };
        if (action.HideWindow)
        {
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.WindowStyle = ProcessWindowStyle.Hidden;
        }
        else
        {
            info.UseShellExecute = true;
        }
        using Process process = Process.Start(info)
            ?? throw new InvalidOperationException("cmd.exe could not be started.");
        if (!action.WaitForExit)
        {
            return "Started: " + Shorten(command);
        }
        await process.WaitForExitAsync(token).ConfigureAwait(false);
        return "Command finished with exit code " + process.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + ": " + Shorten(command);
    }

    private static string Shorten(string text)
    {
        string oneLine = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return oneLine.Length > 60 ? oneLine.Substring(0, 60) + "…" : oneLine;
    }

    /// <summary>Sends a message through the bot configured in the settings, or the chat override of the step.</summary>
    public async Task SendTelegramAsync(ActionDefinition action, CancellationToken token)
    {
        AppSettings current = settings();
        string botToken = (current.TelegramBotToken ?? string.Empty).Trim();
        if (botToken.Length == 0)
        {
            throw new InvalidOperationException("No Telegram bot token is configured. Add one in the Settings window.");
        }
        string chatId = action.UseSettingsChat || string.IsNullOrWhiteSpace(action.TelegramChatId)
            ? (current.TelegramChatId ?? string.Empty).Trim()
            : action.TelegramChatId.Trim();
        if (chatId.Length == 0)
        {
            throw new InvalidOperationException("No Telegram chat id is configured for this step.");
        }
        string message = string.IsNullOrWhiteSpace(action.Message) ? AppInfo.ProductName + ": sequence finished" : action.Message;

        using FormUrlEncodedContent body = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new KeyValuePair<string, string>("chat_id", chatId),
            new KeyValuePair<string, string>("text", message),
            new KeyValuePair<string, string>("disable_web_page_preview", "true"),
        });
        using HttpResponseMessage response = await http
            .PostAsync("https://api.telegram.org/bot" + botToken + "/sendMessage", body, token)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string detail = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            if (detail.Length > 200)
            {
                detail = detail.Substring(0, 200);
            }
            throw new InvalidOperationException("Telegram refused the message ("
                + (int)response.StatusCode + "): " + detail);
        }
    }

    /// <summary>Sends a test message from the Settings window, using values that are not saved yet.</summary>
    public async Task TestTelegramAsync(string botToken, string chatId)
    {
        using FormUrlEncodedContent body = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new KeyValuePair<string, string>("chat_id", chatId.Trim()),
            new KeyValuePair<string, string>("text", AppInfo.ProductName + " test message"),
        });
        using HttpResponseMessage response = await http
            .PostAsync("https://api.telegram.org/bot" + botToken.Trim() + "/sendMessage", body, CancellationToken.None)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string detail = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (detail.Length > 200)
            {
                detail = detail.Substring(0, 200);
            }
            throw new InvalidOperationException("Telegram refused the message ("
                + (int)response.StatusCode + "): " + detail);
        }
    }

    public void Dispose()
    {
        http.Dispose();
    }
}
