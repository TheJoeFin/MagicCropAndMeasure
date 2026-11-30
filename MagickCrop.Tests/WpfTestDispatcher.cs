using MagickCrop.Workspace;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MagickCrop.Tests;

internal static class WpfTestDispatcher
{
    private static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                application.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary
                {
                    Theme = Wpf.Ui.Appearance.ApplicationTheme.Dark
                });
                application.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
            }
            catch (Exception ex)
            {
                ready.SetException(ex);
                return;
            }
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "WPF test dispatcher" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    });

    internal static void Run(Func<Task> test) =>
        Ui.Value.InvokeAsync(test).Task.Unwrap().GetAwaiter().GetResult();

    internal static Grid DetachShellRoot(WorkspaceShell shell)
    {
        var root = shell.ShellRoot;
        shell.Content = null;
        var shellPanel = (DockPanel)root.Children[0];
        shellPanel.Children.Remove(shellPanel.Children.OfType<Wpf.Ui.Controls.TitleBar>().Single());
        root.DataContext = shell;
        return root;
    }
}
