using MagickCrop.Services;
using MagickCrop.Workspace;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace MagickCrop.Tests;

[TestClass]
public sealed class RecoveryChoiceDialogTests
{
    private static readonly WorkspaceRecovery[] Entries =
    [
        new(@"C:\recovery\first.mcm", "first.png", DateTime.UtcNow),
        new(@"C:\recovery\second.mcm", "second.png", DateTime.UtcNow),
    ];

    [TestMethod]
    public void RestoreSelectedIsAlwaysShownAndWaitsForASelection()
    {
        WithDialog(async (dialog, choice) =>
        {
            var restore = TemplateButton(dialog, "PrimaryButton");
            Assert.AreEqual(Visibility.Visible, restore.Visibility, "Restore must not be hidden before a selection.");
            Assert.IsTrue(restore.IsEnabled);
            Assert.AreEqual("Restore selected", restore.Content);
            Assert.AreEqual(RecoveryChoiceDialog.Prompt, dialog.PromptText);

            await PressAsync(restore);
            Assert.IsFalse(choice.IsCompleted, "Restoring nothing keeps the dialog open.");
            Assert.AreEqual(RecoveryChoiceDialog.EmptySelectionPrompt, dialog.PromptText);

            dialog.Choices.SelectedItems.Add(Entries[1]);
            Assert.AreEqual(RecoveryChoiceDialog.Prompt, dialog.PromptText, "Selecting clears the reminder.");
            await PressAsync(restore);
            var chosen = await choice.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreSame(Entries[1], chosen.Single());
        });
    }

    [TestMethod]
    public void CancelRestoresNothingEvenWithASelection()
    {
        WithDialog(async (dialog, choice) =>
        {
            dialog.Choices.SelectedItems.Add(Entries[0]);
            await PressAsync(TemplateButton(dialog, "CloseButton"));
            Assert.IsEmpty(await choice.WaitAsync(TimeSpan.FromSeconds(5)));
        });
    }

    private static void WithDialog(Func<RecoveryChoiceDialog, Task<IReadOnlyList<WorkspaceRecovery>>, Task> test) =>
        WpfTestDispatcher.Run(async () =>
        {
            var host = new ContentPresenter();
            var root = new Grid { Width = 800, Height = 600, Children = { host } };
            using var source = new HwndSource(new HwndSourceParameters("Recovery choice test", 800, 600) { WindowStyle = 0 });
            try
            {
                source.RootVisual = root;
                RecoveryChoiceDialog? shown = null;
                var choice = RecoveryChoiceDialog.ChooseAsync(host, Entries, dialog => shown = dialog);
                await root.Dispatcher.InvokeAsync(root.UpdateLayout, DispatcherPriority.ApplicationIdle);
                Assert.IsNotNull(shown);
                await test(shown, choice);
            }
            finally { source.RootVisual = null; }
        });

    /// <summary>
    /// Finds a dialog button by its template name, which is also its automation ID. WPF-UI renders
    /// the footer outside the dialog's own subtree, so search the whole window.
    /// </summary>
    internal static System.Windows.Controls.Button TemplateButton(Visual dialog, string name)
    {
        var root = PresentationSource.FromVisual(dialog)?.RootVisual ?? dialog;
        var pending = new Queue<DependencyObject>([root]);
        var seen = new List<string>();
        while (pending.TryDequeue(out var current))
        {
            if (current is System.Windows.Controls.Button button &&
                (button.Name == name || AutomationProperties.GetAutomationId(button) == name))
                return button;
            if (current is FrameworkElement element && (element.Name.Length > 0 || AutomationProperties.GetAutomationId(element).Length > 0))
                seen.Add($"{element.GetType().Name} {element.Name}/{AutomationProperties.GetAutomationId(element)}");
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(current); i++)
                pending.Enqueue(VisualTreeHelper.GetChild(current, i));
        }
        throw new AssertFailedException($"The dialog has no {name}. Named elements: {string.Join(", ", seen)}");
    }

    /// <summary>Presses the button the way UI Automation does, which runs its command.</summary>
    internal static async Task PressAsync(System.Windows.Controls.Button button)
    {
        var invoke = (IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke);
        invoke.Invoke();
        await button.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }
}
