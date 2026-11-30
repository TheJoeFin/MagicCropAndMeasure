using MagickCrop.Services;
using System.Windows;
using System.Windows.Controls;
using ContentDialog = Wpf.Ui.Controls.ContentDialog;
using ContentDialogButton = Wpf.Ui.Controls.ContentDialogButton;
using ContentDialogResult = Wpf.Ui.Controls.ContentDialogResult;

namespace MagickCrop.Workspace;

/// <summary>
/// Lets the user pick which recovered documents to reopen. "Restore selected" is always shown:
/// WPF-UI hides a disabled primary button, which left only Cancel in the dialog. Pressing it
/// with nothing selected keeps the dialog open and says what to do instead.
/// </summary>
internal sealed class RecoveryChoiceDialog : ContentDialog
{
    internal const string Prompt = "Select the documents to restore.";
    internal const string EmptySelectionPrompt = "Select at least one document to restore, or choose Cancel.";

    private readonly ListBox choices;
    private readonly TextBlock prompt;

#pragma warning disable CS0618 // The shell hosts dialogs in a ContentPresenter; see WorkspaceShell.ShellDialogHost.
    private RecoveryChoiceDialog(ContentPresenter host, IReadOnlyList<WorkspaceRecovery> entries) : base(host)
#pragma warning restore CS0618
    {
        // Implicit styles are keyed by exact type, so a subclass would otherwise render without
        // the dialog chrome: no title and no buttons.
        SetResourceReference(StyleProperty, typeof(ContentDialog));

        prompt = new TextBlock
        {
            Text = Prompt,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        choices = new ListBox
        {
            ItemsSource = entries,
            DisplayMemberPath = nameof(WorkspaceRecovery.Name),
            SelectionMode = SelectionMode.Multiple,
            MinWidth = 250,
            MaxHeight = 320
        };
        choices.SelectionChanged += (_, _) =>
        {
            if (choices.SelectedItems.Count != 0)
                prompt.Text = Prompt;
        };

        Title = "Choose documents to restore";
        Content = new StackPanel { Children = { prompt, choices } };
        PrimaryButtonText = "Restore selected";
        CloseButtonText = "Cancel";
    }

    internal ListBox Choices => choices;

    internal string PromptText => prompt.Text;

    /// <summary>Shows the dialog and returns the chosen recoveries, or none when canceled.</summary>
    internal static async Task<IReadOnlyList<WorkspaceRecovery>> ChooseAsync(ContentPresenter host,
        IReadOnlyList<WorkspaceRecovery> entries, Action<RecoveryChoiceDialog>? shown = null)
    {
        var dialog = new RecoveryChoiceDialog(host, entries);
        Task<ContentDialogResult> result = dialog.ShowAsync();
        shown?.Invoke(dialog);
        return await result == ContentDialogResult.Primary
            ? dialog.choices.SelectedItems.Cast<WorkspaceRecovery>().ToArray() : [];
    }

    protected override void OnButtonClick(ContentDialogButton button)
    {
        if (button == ContentDialogButton.Primary && choices.SelectedItems.Count == 0)
        {
            prompt.Text = EmptySelectionPrompt;
            choices.Focus();
            return;
        }

        base.OnButtonClick(button);
    }
}
