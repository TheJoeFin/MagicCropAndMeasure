using MagickCrop.Windows;
using ContentDialog = Wpf.Ui.Controls.ContentDialog;

namespace MagickCrop.Workspace;

public partial class WorkspaceShell
{
    internal const string V2WelcomeTitle = "Welcome to version 2";
    internal const string V2WelcomeMessage =
        "Everything is still here, just easier to use, with a more modern structure to build upon.";

    private HelpWindow? helpWindow;

    internal HelpWindow? Help => helpWindow;

    /// <summary>Greets someone upgrading from version 1, until they dismiss the message once.</summary>
    private async Task OfferV2WelcomeAsync()
    {
        if (appSettings.ShowV2Welcome != true || finishingClose || checkingClose)
            return;

        await ShowV2WelcomeAsync();
        appSettings.ShowV2Welcome = false;
        appSettings.Save();
    }

    private async Task ShowV2WelcomeAsync()
    {
        // Only one dialog can use the host at a time.
        if (ShellDialogHost.Content is not null)
            return;

#pragma warning disable CS0618 // The shell hosts dialogs in a ContentPresenter; see ShellDialogHost.
        var dialog = new ContentDialog(ShellDialogHost)
#pragma warning restore CS0618
        {
            Title = V2WelcomeTitle,
            Content = new System.Windows.Controls.TextBlock
            {
                Text = V2WelcomeMessage,
                TextWrapping = System.Windows.TextWrapping.Wrap
            },
            CloseButtonText = "Get started"
        };
        await dialog.ShowAsync();
    }

    // Not modal, so the guides can be read while working.
    private void ShowHelp()
    {
        if (helpWindow is null)
        {
            helpWindow = new HelpWindow { Owner = this };
            helpWindow.Closed += (_, _) => helpWindow = null;
            helpWindow.Show();
        }
        helpWindow.Activate();
    }
}
