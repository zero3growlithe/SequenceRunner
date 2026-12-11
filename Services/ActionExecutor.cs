using System;
using System.Collections.Generic;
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
                if (!Win32Input.SendKeyCombination(action.Keys, Math.Max(1, action.KeyRepeat)))
                {
                    throw new InvalidOperationException("\"" + action.Keys + "\" is not a key combination Windows knows.");
                }
                return "Pressed " + action.Keys;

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

            case ActionKind.Notification:
                string title = string.IsNullOrWhiteSpace(action.Title) ? AppInfo.ProductName : action.Title;
                BalloonRequested?.Invoke(this, (title, action.Message));
                return "Notified: " + title;

            default:
                throw new InvalidOperationException("Unknown action kind: " + action.Kind);
        }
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
