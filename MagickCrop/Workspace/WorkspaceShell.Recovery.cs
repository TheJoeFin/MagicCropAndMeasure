using MagickCrop.Services;
using System.Windows;
using System.Windows.Controls;
using ContentDialog = Wpf.Ui.Controls.ContentDialog;
using ContentDialogResult = Wpf.Ui.Controls.ContentDialogResult;
using InfoBarSeverity = Wpf.Ui.Controls.InfoBarSeverity;

namespace MagickCrop.Workspace;

public partial class WorkspaceShell
{
    private async Task OfferRecoveryAsync()
    {
        try
        {
            var entries = await Task.Run(storage.GetOrphanedRecoveries);
            if (entries.Count == 0 || finishingClose || checkingClose)
                return;

            var discard = new Button { Content = "Discard...", HorizontalAlignment = HorizontalAlignment.Left };
            var content = new StackPanel();
            content.Children.Add(new TextBlock
            {
                Text = "These documents were recovered after Magick Crop & Measure closed unexpectedly.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new(0, 0, 0, 12)
            });
            content.Children.Add(discard);
#pragma warning disable CS0618 // The shell hosts dialogs in a ContentPresenter; see ShellDialogHost.
            var dialog = new ContentDialog(ShellDialogHost)
#pragma warning restore CS0618
            {
                Title = entries.Count == 1 ? "Restore 1 unsaved document?" : $"Restore {entries.Count} unsaved documents?",
                Content = content,
                PrimaryButtonText = "Restore all",
                SecondaryButtonText = "Choose",
                CloseButtonText = "Not now"
            };
            bool discardRequested = false;
            discard.Click += (_, _) =>
            {
                discardRequested = true;
                dialog.Hide();
            };
            var result = await dialog.ShowAsync();
            if (discardRequested)
            {
#pragma warning disable CS0618 // The shell hosts dialogs in a ContentPresenter; see ShellDialogHost.
                var confirm = new ContentDialog(ShellDialogHost)
#pragma warning restore CS0618
                {
                    Title = "Discard recovered documents?",
                    Content = "This deletes only the recovery copies. Your original files will not change.",
                    PrimaryButtonText = "Discard",
                    CloseButtonText = "Keep"
                };
                if (await confirm.ShowAsync() == ContentDialogResult.Primary)
                {
                    int removed = await Task.Run(() => entries.Count(entry => storage.DiscardRecovery(entry.Path)));
                    if (removed == entries.Count)
                        Report("Discarded the recovered documents.");
                    else
                        Report("Some recovery copies could not be removed. They were left on disk.", InfoBarSeverity.Warning);
                }
                return;
            }

            var selected = result switch
            {
                ContentDialogResult.Primary => entries,
                ContentDialogResult.Secondary => await RecoveryChoiceDialog.ChooseAsync(ShellDialogHost, entries),
                _ => []
            };
            foreach (var entry in selected)
                await OpenAsync(entry.Path, WorkspaceOpenKind.Recovery);
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            Report($"Could not check for recovered documents: {ex.Message}", InfoBarSeverity.Warning);
        }
    }
}
