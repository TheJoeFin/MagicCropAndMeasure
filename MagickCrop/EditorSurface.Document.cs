using ImageMagick;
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

    internal async Task LoadDocumentAsync(EditorDocumentSession session, string inputPath, bool project, bool recovery)
    {
        string imagePath = session.AllocateWorkingImage();
        var (package, image) = await Task.Run(async () =>
        {
            MagickCropMeasurementPackage package;
            if (project)
                package = MagickCropMeasurementPackage.ReadArchive(inputPath, imagePath);
            else
            {
                using var input = new MagickImage(inputPath);
                input.AutoOrient();
                await input.WriteAsync(imagePath, MagickFormat.Jpeg);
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
        ViewModel.WorkspaceCanMoveHistory = forward => forward ? session.CanRedo : session.CanUndo;
        ViewModel.WorkspaceMoveHistory = RestoreDocumentHistory;

        ProjectDocument(package, image);
        var projected = BuildWorkspacePackage();
        // A sparse V1 package has no basis; use the same default grid as the V1 editor.
        if (!project || package.Metadata.CurrentImageSize.Width <= 0 || package.Metadata.CurrentImageSize.Height <= 0)
            package.Metadata.CurrentImageSize = projected.Metadata.CurrentImageSize;
        session.Initialize(package, isSaved: project && !recovery);
        projectedSnapshot = new(projected);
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
                await raster.WriteAsync(path, MagickFormat.Jpeg);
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

    private void OnWorkspaceMouseUp(object sender, MouseButtonEventArgs e) => QueueDocumentCommit();
    private void OnWorkspaceKeyUp(object sender, KeyEventArgs e) => QueueDocumentCommit();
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
            QueueDocumentCommit();
        }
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
                System.Windows.MessageBox.Show(ex.Message, "Could not capture document change", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }, DispatcherPriority.Background);
    }

    internal void FlushDocumentEdits()
    {
        if (documentSession is null || projectedSnapshot is null || applyingSnapshot || ViewModel.IsBusy ||
            distanceDraft is not null || isMarkupShapeDragCreation || ResizeButtonsPanel.Visibility == Visibility.Visible)
            return;

        var package = BuildWorkspacePackage();
        var projection = new EditorDocumentSnapshot(package);
        RefreshWorkspaceMeasurementDetails();
        ReportWorkspaceViewport();
        if (projectedSnapshot.HasSameContents(projection))
            return;

        documentSession.Commit(package);
        projectedSnapshot = projection;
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
        using var image = new MagickImage(next.ImagePath);
        ClearMarkupGroupSelection();
        ProjectDocument(package, image.ToBitmapSource());
        SetMeasurementsVisibility(HideMeasurementsToggle.IsChecked == true ? Visibility.Collapsed : Visibility.Visible);
        SetMarkupVisibility(HideMarkupToggle.IsChecked != true);
        projectedSnapshot = new(BuildWorkspacePackage());
    }

    internal void CancelWorkspaceGesture()
    {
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
        ViewModel.PropertyChanged -= OnWorkspaceViewChanged;
        UndoRedo.EditRecorded -= OnWorkspaceEditRecorded;
        EditHistogram.CancelLoad();
        StopEditor();
    }
}
