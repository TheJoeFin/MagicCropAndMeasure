using MagickCrop.Helpers;
using System.Windows.Controls;

namespace MagickCrop.Tests;

[TestClass]
public sealed class EditorSurfaceTests
{
    [STATestMethod]
    public void OverlayUsesItsCurrentEditorsDialogHost()
    {
        var firstEditor = new Grid();
        var secondEditor = new Grid();
        var firstHost = new ContentPresenter();
        var secondHost = new ContentPresenter();
        var overlay = new Border();
        EditorDialogs.SetHost(firstEditor, firstHost);
        EditorDialogs.SetHost(secondEditor, secondHost);

        firstEditor.Children.Add(overlay);
        Assert.AreSame(firstHost, EditorDialogs.GetHost(overlay));

        firstEditor.Children.Remove(overlay);
        Assert.IsNull(EditorDialogs.GetHost(overlay));

        secondEditor.Children.Add(overlay);
        Assert.AreSame(secondHost, EditorDialogs.GetHost(overlay));
    }
}
