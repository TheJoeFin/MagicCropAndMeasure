using MagickCrop.Controls;
using MagickCrop.Windows;
using System.Windows;
using System.Windows.Controls;
using ContentDialog = Wpf.Ui.Controls.ContentDialog;
using HyperlinkButton = Wpf.Ui.Controls.HyperlinkButton;

namespace MagickCrop.Workspace;

public partial class WorkspaceShell
{
    internal const string V2WelcomeTitle = "Welcome to version 2";
    internal const string V2WelcomeMessage =
        "Everything is still here, just easier to use, with a more modern structure to build upon.";

    internal const string V2WelcomeGuidesLink = "Read the how-to guides";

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

        var morph = new WorkspaceMorph();
        var replay = new HyperlinkButton { Content = "Replay" };
        replay.Click += (_, _) => morph.Play();
        morph.Loaded += (_, _) => morph.Play();
        var guides = new HyperlinkButton { Content = V2WelcomeGuidesLink };

        var links = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        links.Children.Add(guides);
        links.Children.Add(replay);
        var content = new StackPanel { MaxWidth = 400 };
        content.Children.Add(new TextBlock { Text = V2WelcomeMessage, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new Viewbox { Child = morph, Margin = new(0, 12, 0, 4) });
        content.Children.Add(links);

#pragma warning disable CS0618 // The shell hosts dialogs in a ContentPresenter; see ShellDialogHost.
        var dialog = new ContentDialog(ShellDialogHost)
#pragma warning restore CS0618
        {
            Title = V2WelcomeTitle,
            Content = content,
            CloseButtonText = "Get started"
        };
        bool readGuides = false;
        guides.Click += (_, _) =>
        {
            readGuides = true;
            dialog.Hide();
        };
        await dialog.ShowAsync();
        if (readGuides)
            ShowHelp();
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
