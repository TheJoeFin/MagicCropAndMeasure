using MagickCrop.Services;
using MagickCrop.Windows;
using MagickCrop.Workspace;
using System.Windows.Controls;
using System.Windows.Input;

namespace MagickCrop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class HelpTests
{
    [TestMethod]
    public void F1OpensTheGuidesOnceAndEveryTopicRenders()
    {
        WpfTestDispatcher.Run(async () =>
        {
            Assert.AreEqual(WorkspaceAction.HowToGuides,
                WorkspaceShortcuts.Find(Key.F1, ModifierKeys.None, editingText: false, menuOpen: false));
            using var scratch = new TestDirectory();
            using var storage = new WorkspaceStorage(scratch.File("Workspace"));
            var shell = new WorkspaceShell(storage, new AppSettingsService(scratch.Root));
            try
            {
                shell.Show();
                await shell.Run.ExecuteAsync(nameof(WorkspaceAction.HowToGuides));
                HelpWindow help = shell.Help!;
                await shell.Run.ExecuteAsync(nameof(WorkspaceAction.HowToGuides));
                Assert.AreSame(help, shell.Help, "A second request reuses the open window.");

                foreach (var topic in HelpTopic.All)
                {
                    help.Topics.SelectedItem = topic;
                    Assert.AreEqual(topic.Title, ((TextBlock)help.TopicContent.Children[0]).Text);
                }

                help.Close();
                Assert.IsNull(shell.Help);
            }
            finally
            {
                shell.Close();
            }
        });
    }
}
