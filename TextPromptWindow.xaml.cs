using System.Windows;

namespace SequenceRunner;

/// <summary>The one-line text prompt: sequence names and similar small edits.</summary>
public partial class TextPromptWindow : Window
{
    public TextPromptWindow(string title, string prompt, string value)
    {
        InitializeComponent();

        Title = title;
        PromptTextBlock.Text = prompt;
        ValueTextBox.Text = value;
        Loaded += (_, _) =>
        {
            ValueTextBox.Focus();
            ValueTextBox.SelectAll();
        };
    }

    /// <summary>The text the user accepted, or null when the dialog was cancelled.</summary>
    public string? Value { get; private set; }

    /// <summary>Asks for one line of text; returns null when the user cancels or leaves it empty.</summary>
    public static string? Ask(Window owner, string title, string prompt, string value)
    {
        TextPromptWindow window = new TextPromptWindow(title, prompt, value) { Owner = owner };
        if (window.ShowDialog() == true)
        {
            return window.Value;
        }
        return null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        string text = (ValueTextBox.Text ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            MessageTextBlock.Text = "Type a name first.";
            return;
        }
        Value = text;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
