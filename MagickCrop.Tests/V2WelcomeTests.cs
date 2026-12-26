using MagickCrop.Services;
using MagickCrop.Workspace;
using System.IO;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MagickCrop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class V2WelcomeTests
{
    [TestMethod]
    [DataRow("project_index.json", true)]
    [DataRow("Projects/", true)]
    [DataRow("Thumbnails/", true)]
    [DataRow("", false)]
    [DataRow("Projects/;Workspace/", false)]
    public void OnlyAVersion1ProfileIsGreeted(string profile, bool greeted)
    {
        using var scratch = new TestDirectory();
        foreach (string entry in profile.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (entry.EndsWith('/'))
                Directory.CreateDirectory(scratch.File(entry));
            else
                File.WriteAllText(scratch.File(entry), "[]");
        }

        new AppSettingsService(scratch.Root).DetectV1Upgrade();

        Assert.AreEqual(greeted, new AppSettingsService(scratch.Root).ShowV2Welcome);
    }

    [TestMethod]
    public void ANewProfileStaysUngreetedAfterTheEditorCreatesVersion1Folders()
    {
        using var scratch = new TestDirectory();
        new AppSettingsService(scratch.Root).DetectV1Upgrade();
        Directory.CreateDirectory(scratch.File("Projects"));

        var reopened = new AppSettingsService(scratch.Root);
        reopened.DetectV1Upgrade();

        Assert.IsFalse(reopened.ShowV2Welcome);
    }

    [TestMethod]
    public void TheGuidesLinkClosesTheWelcomeAndOpensTheGuides()
    {
        WpfTestDispatcher.Run(async () =>
        {
            using var scratch = new TestDirectory();
            var settings = new AppSettingsService(scratch.Root) { ShowV2Welcome = true };
            using var storage = new WorkspaceStorage(scratch.File("Workspace"));
            var shell = new WorkspaceShell(storage, settings);
            try
            {
                shell.Show();
                for (int attempt = 0; shell.ShellDialogHost.Content is null && attempt < 100; attempt++)
                    await Task.Delay(50);
                var dialog = (Wpf.Ui.Controls.ContentDialog)shell.ShellDialogHost.Content!;
                var link = ((StackPanel)dialog.Content).Children.OfType<WrapPanel>().Single().Children
                    .OfType<Wpf.Ui.Controls.HyperlinkButton>()
                    .Single(button => Equals(button.Content, WorkspaceShell.V2WelcomeGuidesLink));
                await shell.Dispatcher.InvokeAsync(shell.UpdateLayout, DispatcherPriority.ApplicationIdle);

                link.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                for (int attempt = 0; shell.Help is null && attempt < 100; attempt++)
                    await Task.Delay(50);

                Assert.IsNotNull(shell.Help);
                Assert.IsFalse(settings.ShowV2Welcome, "Following the link counts as having seen the welcome.");
            }
            finally
            {
                shell.Close();
            }
        });
    }

    [TestMethod]
    public void DismissingTheWelcomeIsRemembered()
    {
        WpfTestDispatcher.Run(async () =>
        {
            using var scratch = new TestDirectory();
            var settings = new AppSettingsService(scratch.Root) { ShowV2Welcome = true };
            using var storage = new WorkspaceStorage(scratch.File("Workspace"));
            var shell = new WorkspaceShell(storage, settings);
            try
            {
                shell.Show();
                for (int attempt = 0; shell.ShellDialogHost.Content is null && attempt < 100; attempt++)
                    await Task.Delay(50);
                var dialog = (Wpf.Ui.Controls.ContentDialog)shell.ShellDialogHost.Content!;
                Assert.AreEqual(WorkspaceShell.V2WelcomeTitle, dialog.Title);
                Assert.IsTrue(new AppSettingsService(scratch.Root).ShowV2Welcome is null, "Nothing is recorded while it is open.");

                await shell.Dispatcher.InvokeAsync(shell.UpdateLayout, DispatcherPriority.ApplicationIdle);
                dialog.Hide();
                for (int attempt = 0; settings.ShowV2Welcome == true && attempt < 100; attempt++)
                    await Task.Delay(50);

                Assert.IsFalse(new AppSettingsService(scratch.Root).ShowV2Welcome);
            }
            finally
            {
                shell.Close();
            }
        });
    }
}
