using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace m4xmudovv.Linux.Views;

/// <summary>
/// Small modal used for the two text prompts and the delete confirmation of the shell. The Windows app
/// uses <c>AppDialogWindow</c> for the same jobs; this is the Avalonia equivalent.
/// </summary>
public partial class PromptWindow : Window
{
    public PromptWindow()
    {
        InitializeComponent();
        KeyDown += OnKeyDown;
    }

    /// <summary>Asks for a single line of text. Returns <see langword="null"/> when the user cancels.</summary>
    public static async Task<string?> AskAsync(
        Window owner,
        string title,
        string message,
        string initialValue,
        string confirmText = "Save")
    {
        var dialog = new PromptWindow { Title = title };
        dialog.TitleText.Text = title;
        dialog.MessageText.Text = message;
        dialog.ValueBox.Text = initialValue;
        dialog.ConfirmButton.Content = confirmText;
        dialog.Opened += (_, _) =>
        {
            dialog.ValueBox.Focus();
            dialog.ValueBox.SelectAll();
        };

        var result = await dialog.ShowDialog<string?>(owner);
        // An empty string is a submitted value, not a cancel: callers validate it and show their own message.
        return result;
    }

    /// <summary>Asks a yes/no question. Returns <see langword="true"/> when the user confirms.</summary>
    public static async Task<bool> ConfirmAsync(
        Window owner,
        string title,
        string message,
        string confirmText = "Delete")
    {
        var dialog = new PromptWindow { Title = title };
        dialog.TitleText.Text = title;
        dialog.MessageText.Text = message;
        dialog.InputFrame.IsVisible = false;
        dialog.ConfirmButton.Content = confirmText;
        dialog.ConfirmButton.Classes.Add("danger");
        dialog.Opened += (_, _) => dialog.ConfirmButton.Focus();

        var result = await dialog.ShowDialog<string?>(owner);
        return result == "confirm";
    }

    private void Confirm_OnClick(object? sender, RoutedEventArgs e)
    {
        Close(InputFrame.IsVisible ? ValueBox.Text : "confirm");
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => Close(null);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                Close(InputFrame.IsVisible ? ValueBox.Text : "confirm");
                e.Handled = true;
                break;
            case Key.Escape:
                Close(null);
                e.Handled = true;
                break;
        }
    }
}
