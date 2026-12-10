using ImageMagick;
using MagickCrop.Controls;
using MagickCrop.Helpers;
using MagickCrop.Models;
using MagickCrop.Models.MeasurementControls;
using MagickCrop.Services;
using MagickCrop.ViewModels;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using InfoBarSeverity = Wpf.Ui.Controls.InfoBarSeverity;

namespace MagickCrop;

public partial class EditorSurface
{
    private EditorDocumentSession? documentSession;
    private PackageMetadata? documentMetadata;
    private EditorDocumentSnapshot? projectedSnapshot;
    private bool commitQueued;
    private bool applyingSnapshot;
    private bool fitOnNextLoad;
    private bool workspaceClosePending;
    private Func<string>? WorkingImageAllocator => documentSession is { } session ? session.AllocateWorkingImage : null;
    internal event EventHandler<(string Message, InfoBarSeverity Severity)>? WorkspaceNoticeRaised;

    internal static BitmapSource RenderDocumentSnapshot(EditorDocumentSnapshot snapshot, int width, int height,
        bool markup, bool measurements)
    {
        var projection = new EditorSurface(isolated: true);
        try
        {
            using var raster = new MagickImage(snapshot.ImagePath);
            projection.ProjectDocument(snapshot.CreatePackage(), raster.ToBitmapSource(), renderOnly: true);
            var size = new Size(800, 600);
            projection.Measure(size);
            projection.Arrange(new Rect(size));
            projection.UpdateLayout();
            return projection.RenderImageWithSelectedOverlays(width, height, markup, measurements);
        }
        finally
        {
            projection.StopEditor();
        }
    }

    internal async Task LoadDocumentAsync(EditorDocumentSession session, string inputPath, bool project, WorkspaceOpenKind kind)
    {
        string imagePath = session.AllocateWorkingImage(project ? MagickFormat.Jpeg : MagickFormat.Png);
        var (package, image) = await Task.Run(async () =>
        {
            MagickCropMeasurementPackage package;
            if (project)
                package = MagickCropMeasurementPackage.ReadArchive(inputPath, imagePath);
            else
            {
                using var input = new MagickImage(inputPath);
                input.AutoOrient();
                await input.WriteAsync(imagePath, MagickFormat.Png);
                package = new()
                {
                    ImagePath = imagePath,
                    Metadata = new() { OriginalImageSize = new Size(input.Width, input.Height) }
                };
            }

            using var raster = new MagickImage(imagePath);
            var source = raster.ToBitmapSource();
            source.Freeze();
            return (package, source);
        });

        package.Metadata.OriginalFilename ??= session.DisplayName;
        package.Metadata.ProjectId ??= Guid.NewGuid().ToString();
        documentSession = session;
        documentMetadata = package.Metadata;
        ViewModel.OriginalFilePath = project ? imagePath : inputPath;
        ViewModel.OpenedFileName = package.Metadata.OriginalFilename;
        ViewModel.CurrentProjectId = package.Metadata.ProjectId;
        ViewModel.WorkspaceAllocateImage = session.AllocateWorkingImage;
        ViewModel.WorkspaceNotice = ShowEditorNotice;
        ViewModel.WorkspaceCanMoveHistory = forward => forward ? session.CanRedo : session.CanUndo;
        ViewModel.WorkspaceMoveHistory = RestoreDocumentHistory;

        // The serialized measurement basis must not round to the monitor's device pixels.
        ImageGrid.UseLayoutRounding = false;
        ProjectDocument(package, image);
        var projected = BuildWorkspacePackage();
        // A sparse V1 package has no basis; use the same default grid as the V1 editor.
        if (!project || package.Metadata.CurrentImageSize.Width <= 0 || package.Metadata.CurrentImageSize.Height <= 0)
            package.Metadata.CurrentImageSize = projected.Metadata.CurrentImageSize;
        var initialState = kind switch
        {
            WorkspaceOpenKind.File when project => EditorDocumentSession.InitialState.SavedProject,
            WorkspaceOpenKind.File => EditorDocumentSession.InitialState.CleanImage,
            _ => EditorDocumentSession.InitialState.Unsaved
        };
        bool cleanImage = initialState == EditorDocumentSession.InitialState.CleanImage;
        // Start clean imports with the same basis and defaults that later edits are compared against.
        session.Initialize(cleanImage ? projected : package, initialState);
        projectedSnapshot = cleanImage ? session.Snapshot : new(projected);
        RetainWorkspaceImages();
        UndoRedo.RecordVisualHistory = false;
        UndoRedo.EditRecorded += OnWorkspaceEditRecorded;
        ViewModel.PropertyChanged += OnWorkspaceViewChanged;
        session.PropertyChanged += OnWorkspaceSessionChanged;
        AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(OnWorkspaceMouseUp), handledEventsToo: true);
        AddHandler(Keyboard.PreviewKeyUpEvent, new KeyEventHandler(OnWorkspaceKeyUp), handledEventsToo: true);
        AddHandler(EditorDialogs.OverlayEditedEvent, new RoutedEventHandler(OnWorkspaceOverlayEdited));

        fitOnNextLoad = true;
        if (IsLoaded)
            FitWorkspaceOnLoad();
    }

    internal async Task ResetWorkspaceImageAsync(string originalPath)
    {
        var session = documentSession ?? throw new InvalidOperationException("The document has not loaded.");
        CancelWorkspaceGesture();
        CancelWorkspaceTransforms();
        CommitPendingMarkupTextEdit();
        FlushDocumentEdits();
        ViewModel.BusyMessage = "Resetting image...";
        ViewModel.IsBusy = true;
        try
        {
            string path = session.AllocateWorkingImage();
            var image = await Task.Run(async () =>
            {
                using var raster = new MagickImage(originalPath);
                raster.AutoOrient();
                await raster.WriteAsync(path, MagickFormat.Png);
                var bitmap = raster.ToBitmapSource();
                bitmap.Freeze();
                return bitmap;
            });
            ResetTransientState();
            var package = session.Snapshot.CreatePackage();
            package.ImagePath = path;
            package.Measurements = new();
            package.Metadata.CurrentImageSize = default;
            package.Metadata.ImageStretch = System.Windows.Media.Stretch.Uniform;
            ProjectDocument(package, image);
            CenterAndZoomToFit();
        }
        finally
        {
            ViewModel.IsBusy = false;
        }
        FlushDocumentEdits();
    }

    private void FitWorkspaceOnLoad()
    {
        if (!IsLoaded || !fitOnNextLoad || MainGrid.ActualWidth <= 0 || MainGrid.ActualHeight <= 0)
            return;
        fitOnNextLoad = false;
        CenterAndZoomToFit();
    }

    private void ProjectDocument(MagickCropMeasurementPackage package, BitmapSource image, bool renderOnly = false)
    {
        applyingSnapshot = true;
        try
        {
            WelcomeMessageModal.Visibility = Visibility.Collapsed;
            if (!renderOnly)
                ViewModel.ImagePath = package.ImagePath;
            ViewModel.OriginalImageSize = package.Metadata.OriginalImageSize.Width <= 0
                ? new Size(image.PixelWidth, image.PixelHeight) : package.Metadata.OriginalImageSize;
            ViewModel.ActualImageSize = new Size(image.PixelWidth, image.PixelHeight);
            MainImage.Source = image;
            ImageGrid.Width = ImageWidthConst;
            ImageGrid.Height = double.NaN;
            ApplyPackageOverlays(package);
            Save.IsEnabled = true;
            UpdateMiniMap();
        }
        finally
        {
            applyingSnapshot = false;
        }
    }

    private MagickCropMeasurementPackage BuildWorkspacePackage()
    {
        // A new image only dirties its own measure until layout runs, so the grid would report the old size.
        ImageGrid.InvalidateMeasure();
        ImageGrid.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var metadata = documentMetadata ?? throw new InvalidOperationException("The document metadata has not loaded.");
        return BuildCurrentPackage(new PackageMetadata
        {
            FormatVersion = metadata.FormatVersion,
            ProjectId = metadata.ProjectId,
            OriginalFilename = metadata.OriginalFilename,
            Notes = metadata.Notes,
            CreationDate = metadata.CreationDate,
            LastModified = metadata.LastModified,
            OriginalImageSize = ViewModel.OriginalImageSize,
            CurrentImageSize = ImageGrid.DesiredSize,
            ImageStretch = MainImage.Stretch
        });
    }

    private void OnWorkspaceMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton is MouseButton.Left or MouseButton.Right &&
            (sender == WorkspaceOptions || draggingMode is not (DraggingMode.None or DraggingMode.Panning) ||
                activeCanvasTool != CanvasTool.None || isMarkupShapeDragCreation ||
                FindAncestor<HorizontalLineControl>(e.OriginalSource as DependencyObject) is not null ||
                FindAncestor<VerticalLineControl>(e.OriginalSource as DependencyObject) is not null))
            QueueDocumentCommit();
    }

    private void OnWorkspaceKeyUp(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin)
            return;
        if (key is Key.Tab or Key.PageUp or Key.PageDown or Key.Home or Key.End &&
            e.OriginalSource is not System.Windows.Controls.Primitives.TextBoxBase)
            return;
        QueueDocumentCommit();
    }
    private void OnWorkspaceOverlayEdited(object sender, RoutedEventArgs e) => QueueDocumentCommit();
    private void OnWorkspaceEditRecorded(object? sender, EventArgs e) => QueueDocumentCommit();

    private void OnWorkspaceSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        ViewModel.UndoCommand.NotifyCanExecuteChanged();
        ViewModel.RedoCommand.NotifyCanExecuteChanged();
        RefreshWorkspaceMeasurementDetails();
    }

    private void OnWorkspaceViewChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (applyingSnapshot || documentSession is null)
            return;

        if (e.PropertyName == nameof(MainWindowViewModel.ImagePath) && ViewModel.ImagePath is { Length: > 0 } path)
        {
            documentSession.TrackWorkingImage(path);
            RetainWorkspaceImages();
            QueueDocumentCommit();
        }
        if (e.PropertyName == nameof(MainWindowViewModel.OriginalFilePath))
            RetainWorkspaceImages();
        if (e.PropertyName == nameof(MainWindowViewModel.IsBusy))
        {
            UpdateWorkspaceInput();
            if (!ViewModel.IsBusy)
                QueueDocumentCommit();
        }
    }

    internal void SetWorkspaceClosePending(bool pending)
    {
        workspaceClosePending = pending;
        UpdateWorkspaceInput();
    }

    private void UpdateWorkspaceInput()
    {
        bool acceptsInput = !ViewModel.IsBusy && !workspaceClosePending;
        MainGrid.IsHitTestVisible = acceptsInput;
        BottomPane.IsEnabled = acceptsInput;
        if (WorkspaceOptions is { } options)
            options.IsEnabled = acceptsInput;
        if (WorkspaceMeasurements is { } measurements)
            measurements.IsEnabled = acceptsInput;
    }

    private void QueueDocumentCommit()
    {
        if (documentSession is null || projectedSnapshot is null || applyingSnapshot || commitQueued)
            return;

        commitQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            commitQueued = false;
            try
            {
                FlushDocumentEdits();
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException)
            {
                Trace.TraceError("Could not capture an editor change: {0}", ex.Message);
                WorkspaceNoticeRaised?.Invoke(this, ($"Could not capture document change: {ex.Message}", InfoBarSeverity.Error));
            }
        }, DispatcherPriority.Background);
    }

    internal void FlushDocumentEdits()
    {
        if (documentSession is null || projectedSnapshot is null || applyingSnapshot || ViewModel.IsBusy ||
            distanceDraft is not null || isMarkupShapeDragCreation || geometryTool == CanvasTool.Resize)
            return;

        var package = BuildWorkspacePackage();
        var projection = new EditorDocumentSnapshot(package);
        RefreshWorkspaceMeasurementDetails();
        ReportWorkspaceViewport();
        if (projectedSnapshot.HasSameContents(projection))
            return;

        documentSession.Commit(projection);
        projectedSnapshot = projection;
        RetainWorkspaceImages();
    }

    private void RestoreDocumentHistory(bool forward)
    {
        if (ViewModel.IsBusy || documentSession is null)
            return;

        CancelWorkspaceGesture();
        CancelWorkspaceTransforms();
        CommitPendingMarkupTextEdit();
        FlushDocumentEdits();
        if (documentSession.MoveHistory(forward) is not { } next)
            return;

        var package = next.CreatePackage();
        BitmapSource bitmap;
        if (next.ImagePath == ViewModel.ImagePath && MainImage.Source is BitmapSource existing)
            bitmap = existing;
        else
        {
            using var image = new MagickImage(next.ImagePath);
            bitmap = image.ToBitmapSource();
        }
        ClearMarkupGroupSelection();
        ProjectDocument(package, bitmap);
        SetMeasurementsVisibility(HideMeasurementsToggle.IsChecked == true ? Visibility.Collapsed : Visibility.Visible);
        SetMarkupVisibility(HideMarkupToggle.IsChecked != true);
        projectedSnapshot = new(BuildWorkspacePackage());
        RetainWorkspaceImages();
    }

    private void RetainWorkspaceImages() => documentSession?.RetainEditorImages(
        projectedSnapshot?.ImagePath, ViewModel.ImagePath, ViewModel.OriginalFilePath);

    private void ShowEditorNotice(string message, string title, MessageBoxImage icon)
    {
        if (documentSession is null)
            System.Windows.MessageBox.Show(message, title, MessageBoxButton.OK, icon);
        else
            WorkspaceNoticeRaised?.Invoke(this, ($"{title}: {message}", icon == MessageBoxImage.Error
                ? InfoBarSeverity.Error : InfoBarSeverity.Warning));
    }

    internal void CancelWorkspaceGesture()
    {
        EndEdgeExtensionDrag();
        if (isEdgeCorrectionSpacePanning || isGridStraightenSpacePanning)
        {
            isEdgeCorrectionSpacePanning = false;
            isGridStraightenSpacePanning = false;
            if (!ViewModel.IsBusy)
                Cursor = null;
        }
        if (draggingMode == DraggingMode.MarkupGroupMove)
            FinishMarkupGroupMove();
        if (draggingMode == DraggingMode.MarkupGroupSelect)
        {
            markupMarqueeStartPoint = null;
            MarkupMarqueeRectangle.Visibility = Visibility.Collapsed;
        }
        if (draggingMode is DraggingMode.WhiteboardMoveSelect or DraggingMode.WhiteboardMoveDrag)
        {
            HideWhiteboardMoveControls();
            return;
        }
        EndTransformHandleDrag();
        CancelMeasurementPlacement();
        CancelConstructionGesture();
        if (isMarkupShapeDragCreation && activeMarkupShapeControl is { } draft)
        {
            draft.MeasurementPointMouseDown -= MarkupShapePoint_MouseDown;
            draft.RemoveControlRequested -= MarkupShapeControl_RemoveControlRequested;
            RemoveControlFromCanvas(draft, markupShapeControls);
            activeMarkupShapeControl = null;
            isMarkupShapeDragCreation = false;
        }
        draggingMode = DraggingMode.None;
        if (ShapeCanvas.IsMouseCaptured)
            ShapeCanvas.ReleaseMouseCapture();
        if (IsMouseCaptured)
            ReleaseMouseCapture();
    }

    internal void DetachDocument()
    {
        if (documentSession is { } session)
            session.PropertyChanged -= OnWorkspaceSessionChanged;
        documentSession = null;
        projectedSnapshot = null;
        ViewModel.WorkspaceAllocateImage = null;
        ViewModel.WorkspaceNotice = null;
        ViewModel.PropertyChanged -= OnWorkspaceViewChanged;
        UndoRedo.EditRecorded -= OnWorkspaceEditRecorded;
        EditHistogram.CancelLoad();
        StopEditor();
    }
}
