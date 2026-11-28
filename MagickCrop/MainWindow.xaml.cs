using ImageMagick;
using MagickCrop.ViewModels;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using FluentWindow = Wpf.Ui.Controls.FluentWindow;

namespace MagickCrop;

public partial class MainWindow : FluentWindow, IMainWindowView
{
    public MainWindow()
    {
        InitializeComponent();
        Editor.HostingWindow = this;
        DataContext = ViewModel;
    }

    public MainWindowViewModel ViewModel => Editor.ViewModel;
    public UndoRedo UndoRedo => Editor.UndoRedo;
    internal ContentPresenter Presenter => Editor.Presenter;
    private IMainWindowView EditorView => Editor;

    BitmapSource? IMainWindowView.ImageSource { get => EditorView.ImageSource; set => EditorView.ImageSource = value; }
    Image IMainWindowView.MainImageControl => EditorView.MainImageControl;
    double IMainWindowView.ImageActualWidth => EditorView.ImageActualWidth;
    double IMainWindowView.ImageActualHeight => EditorView.ImageActualHeight;
    bool IMainWindowView.IsLocalAdjustment => EditorView.IsLocalAdjustment;
    bool IMainWindowView.HasMeasurements => EditorView.HasMeasurements;
    MagickGeometry IMainWindowView.GetLocalAdjustmentRegion() => EditorView.GetLocalAdjustmentRegion();
    void IMainWindowView.SetBusy(bool busy) => EditorView.SetBusy(busy);
    Window IMainWindowView.OwnerWindow => this;

    public Task<bool> LoadMeasurementsPackageFromFile() => Editor.LoadMeasurementsPackageFromFile();
    public async void LoadMeasurementsPackageFromFile(string filePath) => await Editor.OpenRecentProjectAsync(filePath);
    public Task OpenSharedImageAsync(string filePath) => Editor.OpenSharedImageAsync(filePath);

    protected override void OnClosing(CancelEventArgs e)
    {
        Editor.SaveRecoveryOnClose();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        Editor.StopEditor();
        base.OnClosed(e);
    }
}
