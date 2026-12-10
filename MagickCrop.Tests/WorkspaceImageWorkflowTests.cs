using ImageMagick;
using ImageMagick.Drawing;
using MagickCrop.Controls;
using MagickCrop.Helpers;
using MagickCrop.Models;
using MagickCrop.Models.MeasurementControls;
using MagickCrop.Services;
using MagickCrop.ViewModels;
using MagickCrop.Workspace;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static MagickCrop.Tests.TestRaster;
using InfoBarSeverity = Wpf.Ui.Controls.InfoBarSeverity;
using Ellipse = System.Windows.Shapes.Ellipse;
using Polygon = System.Windows.Shapes.Polygon;

namespace MagickCrop.Tests;

[TestClass]
public sealed class WorkspaceImageWorkflowTests
{
    [TestMethod]
    public void CropCancelApplyUndoAndRedoKeepTheExpectedPixels()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("Crop");
            SetImageRegion(editor, editor.CroppingRectangle, 22, 18, 83, 66, 128);
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot);
            Click(editor.CancelCropButton);
            Assert.IsFalse(editor.HasWorkspaceTransform());
            Assert.IsFalse(tab.Session.IsDirty);

            await shell.Run.ExecuteAsync("Crop");
            SetImageRegion(editor, editor.CroppingRectangle, 22, 18, 83, 66, 128);
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot, "Reopening crop must not create a history entry.");
            Click(editor.ApplyCropButton);
            await WaitForEditAsync(tab, original);

            var cropped = tab.Session.Snapshot;
            using (var raster = new MagickImage(cropped.ImagePath))
            {
                Assert.AreEqual(83d, raster.Width, 2);
                Assert.AreEqual(66d, raster.Height, 2);
                AssertPixel(raster, 19, 18, MagickColors.Red);
                AssertPixel(raster, 65, 58, MagickColors.Black);
            }

            await shell.Run.ExecuteAsync("Undo");
            var undone = tab.Session.Snapshot;
            Assert.AreSame(original, undone, $"Expected a single crop edit. Original basis: {original.Basis}; " +
                $"cropped basis: {cropped.Basis}; undone basis: {undone.Basis}. " +
                $"Undo restored the original raster: {undone.ImagePath == original.ImagePath}.");
            Assert.IsFalse(tab.Session.IsDirty);
            await shell.Run.ExecuteAsync("Redo");
            Assert.AreSame(cropped, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    public void PerspectiveFromDetectedDocumentAppliesSavedRatioAndCalibration()
    {
        using var scratch = new TestDirectory();
        var ratio = AspectRatioItem.CreateCustom("Calibration card", 120, 120, "mm");
        WithEditor(scratch, CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("Perspective");
            Assert.IsTrue(editor.ApplyTransformButton.IsEnabled);
            SelectFirstPerspectiveCandidate(editor);
            editor.AlsoCropAndScaleCheckBox.IsChecked = true;
            Click(editor.ApplyTransformButton);
            await WaitForEditAsync(tab, original);

            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual(raster.Width, raster.Height, "The selected ratio was square.");
            Assert.AreEqual(104d, raster.Width, 6);
            Assert.AreEqual(new Size(raster.Width, raster.Height), editor.ViewModel.ActualImageSize,
                "The status bar must report the corrected size.");
            AssertPixel(raster, (int)raster.Width / 2, (int)raster.Height / 2, MagickColors.Red);
            var measurements = tab.Session.Snapshot.CreatePackage().Measurements;
            Assert.AreEqual("mm", measurements.GlobalUnits);
            Assert.AreEqual(120, editor.MainImage.ActualWidth * measurements.GlobalScaleFactor, 0.01);
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        }, ratio);
    }

    /// <summary>
    /// The primary scenario: a photographed page becomes a straightened, cropped page with one command
    /// and one key. No candidate list, checkbox or extra dialog stands in the way once a ratio is set.
    /// </summary>
    [TestMethod]
    public void PhotoToCorrectedDocumentNeedsOnlyPerspectiveAndApply()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            Assert.IsFalse(shell.Run.CanExecute("ApplyTool"), "Enter has nothing to apply before a tool opens.");

            await shell.Run.ExecuteAsync("Perspective");
            await SettleAsync(editor);

            double scale = editor.MainImage.ActualWidth / 160;
            Point[] sheet = [new(26, 19), new(130, 19), new(130, 102), new(26, 102)];
            Ellipse[] handles = [editor.TopLeft, editor.TopRight, editor.BottomRight, editor.BottomLeft];
            for (int i = 0; i < handles.Length; i++)
            {
                Point center = GeometryMathHelper.GetEllipseCenter(handles[i]);
                Assert.AreEqual(sheet[i].X * scale, center.X, 3 * scale, $"Corner {i} should be on the detected sheet (X).");
                Assert.AreEqual(sheet[i].Y * scale, center.Y, 3 * scale, $"Corner {i} should be on the detected sheet (Y).");
            }
            Assert.AreEqual(Visibility.Visible, editor.QuadrilateralSelectorControl.Visibility,
                "Other candidates must stay available after the best one is placed.");
            Assert.IsTrue(editor.AlsoCropAndScaleCheckBox.IsChecked == true, "A new profile crops to the corrected page.");
            Assert.AreSame(original, tab.Session.Snapshot, "Outlining the page is not a document edit.");

            Assert.IsTrue(shell.Run.CanExecute("ApplyTool"));
            await shell.Run.ExecuteAsync("ApplyTool");
            await WaitForEditAsync(tab, original);

            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual(raster.Width, raster.Height, "The square ratio sets the output height.");
            Assert.AreEqual(104d, raster.Width, 6, "The output is the page, not the whole photo.");
            AssertPixel(raster, (int)raster.Width / 2, (int)raster.Height / 2, MagickColors.Red);
            AssertPixel(raster, 4, 4, MagickColors.White);
            Assert.AreEqual(new Size(raster.Width, raster.Height), editor.ViewModel.ActualImageSize);
            Assert.IsFalse(editor.HasWorkspaceTransform());
            Assert.IsFalse(shell.Run.CanExecute("ApplyTool"));

            await SettleAsync(editor);
            Rect page = editor.MainImage.TransformToAncestor(editor.MainGrid)
                .TransformBounds(new Rect(editor.MainImage.RenderSize));
            Rect view = new(editor.MainGrid.RenderSize);
            view.Inflate(0.5, 0.5);
            Assert.IsTrue(view.Contains(page), $"The corrected page {page} should be fitted into the view {view}.");
        }, AspectRatioItem.CreateCustom("Square", 1, 1));
    }

    [TestMethod]
    public void ReopeningPerspectiveKeepsAdjustedCornersUntilDetectionOrANewImage()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            await shell.Run.ExecuteAsync("Perspective");
            Point detected = GeometryMathHelper.GetEllipseCenter(editor.TopLeft);
            Canvas.SetLeft(editor.TopLeft, Canvas.GetLeft(editor.TopLeft) + 9);
            Canvas.SetTop(editor.TopLeft, Canvas.GetTop(editor.TopLeft) + 7);
            Point adjusted = GeometryMathHelper.GetEllipseCenter(editor.TopLeft);

            await shell.Run.ExecuteAsync("Pan");
            Assert.IsFalse(editor.HasWorkspaceTransform());
            await shell.Run.ExecuteAsync("Perspective");
            AssertPoint(adjusted, GeometryMathHelper.GetEllipseCenter(editor.TopLeft));

            Click(editor.DetectShapeButton);
            await WaitForUiAsync(() => !editor.ViewModel.IsBusy, "detection");
            AssertPoint(detected, GeometryMathHelper.GetEllipseCenter(editor.TopLeft));

            Canvas.SetLeft(editor.TopLeft, Canvas.GetLeft(editor.TopLeft) + 9);
            await shell.Run.ExecuteAsync("RotateClockwise");
            await SettleAsync(editor);
            await shell.Run.ExecuteAsync("Perspective");
            Point rotated = GeometryMathHelper.GetEllipseCenter(editor.TopLeft);
            Assert.IsTrue(rotated.X >= 0 && rotated.X <= editor.MainImage.ActualWidth &&
                rotated.Y >= 0 && rotated.Y <= editor.MainImage.ActualHeight,
                $"A new image revision is outlined afresh, on the image; top-left was {rotated}.");
        }, AspectRatioItem.CreateCustom("Square", 1, 1));
    }

    [TestMethod]
    public void WithNothingDetectedTheCornersStartInsideAWideImage()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("blank.png");
        WriteRaster(path, 240, 100, new Drawables(), new MagickColor("#808080"));
        WithEditor(scratch, path, async (shell, tab) =>
        {
            var editor = tab.Surface;
            await shell.Run.ExecuteAsync("Perspective");

            Assert.AreEqual(Visibility.Visible, editor.TransformDetectInfoText.Visibility);
            Rect image = new(0, 0, editor.MainImage.ActualWidth, editor.MainImage.ActualHeight);
            foreach (var handle in new[] { editor.TopLeft, editor.TopRight, editor.BottomRight, editor.BottomLeft })
            {
                Point center = GeometryMathHelper.GetEllipseCenter(handle);
                Assert.IsTrue(image.Contains(center), $"{handle.Name} at {center} is outside the {image.Size} image.");
            }
        }, AspectRatioItem.CreateCustom("Square", 1, 1));
    }

    [TestMethod]
    public void EnterDoesNotApplyTheToolBehindAnOpenDialog()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("Perspective");
            await SettleAsync(tab.Surface);
            Assert.IsTrue(shell.Run.CanExecute("ApplyTool"));

            // Changing the ratio mid-correction opens the picker over the still-armed tool.
            var choosing = shell.Run.ExecuteAsync("AspectRatio");
            await SettleAsync(tab.Surface);
            var dialog = shell.ShellDialogHost.Content as Wpf.Ui.Controls.ContentDialog;
            Assert.IsNotNull(dialog, "The ratio picker should be open in the shell's dialog host.");
            Assert.IsFalse(shell.Run.CanExecute("ApplyTool"), "Enter belongs to the dialog while it is open.");

            await RecoveryChoiceDialogTests.PressAsync(RecoveryChoiceDialogTests.TemplateButton(dialog, "CloseButton"));
            await choosing.WaitAsync(TimeSpan.FromSeconds(5));
            await SettleAsync(tab.Surface);
            Assert.IsNull(shell.ShellDialogHost.Content);
            Assert.IsTrue(tab.Surface.HasWorkspaceTransform(), "Canceling the picker keeps the tool open.");
            Assert.IsTrue(shell.Run.CanExecute("ApplyTool"));
            Assert.AreSame(original, tab.Session.Snapshot, "Nothing was applied while the dialog was open.");
        }, AspectRatioItem.CreateCustom("Square", 1, 1));
    }

    [TestMethod]
    public void CropAfterPerspectiveIsRememberedForTheNextDocument()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            await shell.Run.ExecuteAsync("Perspective");
            Assert.IsTrue(tab.Surface.AlsoCropAndScaleCheckBox.IsChecked == true);
            tab.Surface.AlsoCropAndScaleCheckBox.IsChecked = false;
            Assert.IsFalse(new AppSettingsService(scratch.Root).CropAfterPerspective);

            Assert.IsTrue(await shell.OpenAsync(CreateLandmarks(scratch)));
            var second = shell.DockHost.Active!;
            Assert.AreNotSame(tab, second);
            await SettleAsync(second.Surface);
            await shell.Run.ExecuteAsync("Perspective");
            Assert.IsFalse(second.Surface.AlsoCropAndScaleCheckBox.IsChecked == true);
        }, AspectRatioItem.CreateCustom("Square", 1, 1));
    }

    [TestMethod]
    public void CrossingPerspectiveCornersWarnWithoutChangingTheDocument()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("Perspective");
            SelectFirstPerspectiveCandidate(editor);
            var outline = editor.ShapeCanvas.Children.OfType<Polygon>().Single();
            outline.Points = [new(10, 10), new(200, 160), new(200, 30), new(10, 110)];
            var notices = new List<(string Message, InfoBarSeverity Severity)>();
            editor.WorkspaceNoticeRaised += (_, notice) => notices.Add(notice);

            Click(editor.ApplyTransformButton);
            Assert.IsFalse(editor.ViewModel.IsBusy);
            editor.FlushDocumentEdits();

            Assert.AreSame(original, tab.Session.Snapshot);
            Assert.IsFalse(tab.Session.IsDirty);
            Assert.IsTrue(editor.HasWorkspaceTransform(), "Invalid points should be editable without reopening the tool.");
            Assert.AreEqual(InfoBarSeverity.Warning, notices.Single().Severity);
            Assert.Contains("valid region", notices.Single().Message);
        }, AspectRatioItem.CreateCustom("Square", 1, 1));
    }

    [TestMethod]
    public void TriFoldApplyUsesTheOrderedFoldHandlesAndUndoRestoresTheWholeImage()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("folds.png");
        WriteRaster(path, 160, 128, new Drawables()
            .FillColor(MagickColors.Red).Rectangle(20, 20, 140, 49)
            .FillColor(MagickColors.Lime).Rectangle(20, 50, 140, 79)
            .FillColor(MagickColors.Blue).Rectangle(20, 80, 140, 110));
        WithEditor(scratch, path, async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("TriFold");
            Click(editor.CancelTriFoldButton);
            Assert.IsFalse(editor.HasWorkspaceTransform());
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot);

            await shell.Run.ExecuteAsync("TriFold");
            var scale = editor.MainImage.ActualWidth / 160;
            PlaceHandle(editor.TopLeft, 25, 20, scale);
            PlaceHandle(editor.TopRight, 135, 20, scale);
            PlaceHandle(editor.UpperFoldLeft, 25, 50, scale);
            PlaceHandle(editor.UpperFoldRight, 135, 50, scale);
            PlaceHandle(editor.LowerFoldLeft, 25, 80, scale);
            PlaceHandle(editor.LowerFoldRight, 135, 80, scale);
            PlaceHandle(editor.BottomLeft, 25, 110, scale);
            PlaceHandle(editor.BottomRight, 135, 110, scale);
            Click(editor.ApplyTriFoldButton);
            await WaitForEditAsync(tab, original);

            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual(110d, raster.Width, 2);
            Assert.AreEqual(90d, raster.Height, 2);
            AssertPixel(raster, 55, 15, MagickColors.Red);
            AssertPixel(raster, 55, 45, MagickColors.Lime);
            AssertPixel(raster, 55, 75, MagickColors.Blue);
            Assert.IsFalse(editor.HasWorkspaceTransform());
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void UnWarpAppliesTheChosenPatchOrCropAndRecordsExactlyOneEdit(bool local)
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("curved-border.png");
        WriteRaster(path, 160, 128, new Drawables()
            .FillColor(MagickColors.Blue).Rectangle(4, 4, 14, 14)
            .FillColor(MagickColors.Red).Rectangle(72, 42, 88, 52));
        WithEditor(scratch, path, async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("UnWarp");
            editor.LocalUnWarpCheckBox.IsChecked = local;
            double scale = editor.MainImage.ActualWidth / 160;
            PlaceHandle(editor.TopLeft, 20, 20, scale);
            PlaceHandle(editor.TopRight, 140, 20, scale);
            PlaceHandle(editor.BottomLeft, 20, 100, scale);
            PlaceHandle(editor.BottomRight, 140, 100, scale);
            PlaceHandle(editor.UnWarpMidTop, 80, 40, scale);
            PlaceHandle(editor.UnWarpMidRight, 140, 60, scale);
            PlaceHandle(editor.UnWarpMidBottom, 80, 100, scale);
            PlaceHandle(editor.UnWarpMidLeft, 20, 60, scale);
            Click(editor.ApplyUnWarpButton);
            await WaitForEditAsync(tab, original);
            var edited = tab.Session.Snapshot;

            using var raster = new MagickImage(edited.ImagePath);
            Assert.AreEqual(local ? 160d : 120d, raster.Width, 1);
            Assert.AreEqual(local ? 128d : 80d, raster.Height, 1);
            AssertPixel(raster, local ? 80 : 60, local ? 28 : 8, MagickColors.Red);
            if (local)
                AssertPixel(raster, 9, 9, MagickColors.Blue);
            Assert.IsFalse(editor.HasWorkspaceTransform());
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
            await shell.Run.ExecuteAsync("Redo");
            Assert.AreSame(edited, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    public void AFlushBeforeLayoutSettlesStillRecordsExactlyOneEdit()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("wide.png");
        WriteRaster(path, 160, 128, new Drawables()
            .FillColor(MagickColors.Red).Rectangle(72, 42, 88, 52));
        WithEditor(scratch, path, async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("UnWarp");
            editor.LocalUnWarpCheckBox.IsChecked = false;
            double scale = editor.MainImage.ActualWidth / 160;
            PlaceHandle(editor.TopLeft, 20, 20, scale);
            PlaceHandle(editor.TopRight, 140, 20, scale);
            PlaceHandle(editor.BottomLeft, 20, 100, scale);
            PlaceHandle(editor.BottomRight, 140, 100, scale);
            PlaceHandle(editor.UnWarpMidTop, 80, 20, scale);
            PlaceHandle(editor.UnWarpMidRight, 140, 60, scale);
            PlaceHandle(editor.UnWarpMidBottom, 80, 100, scale);
            PlaceHandle(editor.UnWarpMidLeft, 20, 60, scale);

            // Flush as soon as the edit stops being busy, before WPF can lay out the new image.
            EditorDocumentSnapshot? early = null;
            editor.ViewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainWindowViewModel.IsBusy) && !editor.ViewModel.IsBusy && early is null)
                {
                    editor.FlushDocumentEdits();
                    early = tab.Session.Snapshot;
                }
            };
            Click(editor.ApplyUnWarpButton);
            await WaitForEditAsync(tab, original);
            await editor.Dispatcher.InvokeAsync(editor.UpdateLayout, DispatcherPriority.ApplicationIdle);
            editor.FlushDocumentEdits();

            Assert.IsNotNull(early);
            Assert.AreNotSame(original, early);
            Assert.AreSame(early, tab.Session.Snapshot, "Layout after the edit must not add a second history entry.");
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    [DataRow("EdgeCorrection", "Place at least one point")]
    [DataRow("GridStraighten", "Drag at least one interior grid point")]
    public void CorrectionWithoutGeometryShowsAWarningAndDoesNotCommit(string action, string warning)
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync(action);
            var notices = new List<(string Message, InfoBarSeverity Severity)>();
            editor.WorkspaceNoticeRaised += (_, notice) => notices.Add(notice);
            if (action == "GridStraighten")
            {
                editor.GridStraightenRowsBox.Value = 4;
                editor.GridStraightenColsBox.Value = 5;
                Click(editor.ResetGridButton);
                Click(editor.ApplyGridStraightenButton);
            }
            else
                Click(editor.ApplyEdgeCorrectionButton);

            var notice = notices.Single();
            Assert.AreEqual(InfoBarSeverity.Warning, notice.Severity);
            Assert.Contains(warning, notice.Message);
            Assert.IsTrue(editor.HasWorkspaceTransform());
            Assert.IsFalse(editor.ViewModel.IsBusy);
            Assert.IsTrue(editor.CancelWorkspaceToolOnEscape());
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot);
            Assert.IsFalse(editor.HasWorkspaceTransform());
        });
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public void NonUniformResizeCommitsOnlyTheSelectedOverlayLayers(bool scaleMeasurements, bool scaleMarkup)
    {
        using var scratch = new TestDirectory();
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");
        WithEditor(scratch, path, async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            string saveAs = scratch.File("resized.mcm");

            await shell.Run.ExecuteAsync("Resize");
            SetResizeInputs(editor, true, true);
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot, "The resize preview must not enter history.");
            Click(editor.CancelResizeButton);
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot);

            await shell.Run.ExecuteAsync("Resize");
            SetResizeInputs(editor, scaleMeasurements, scaleMarkup);
            Click(editor.ApplyResizeButton);
            await WaitForEditAsync(tab, original);
            var resized = tab.Session.Snapshot;
            using (var raster = new MagickImage(resized.ImagePath))
                Assert.AreEqual((320u, 270u), (raster.Width, raster.Height));
            AssertResizeLayers(resized.CreatePackage().Measurements, scaleMeasurements, scaleMarkup);

            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
            await shell.Run.ExecuteAsync("Redo");
            Assert.AreSame(resized, tab.Session.Snapshot);
            Assert.IsTrue(await shell.SaveAsync(tab, saveAs: true, saveAs));
            var reopened = MagickCropMeasurementPackage.ReadArchive(saveAs, scratch.File("reopened.jpg"));
            AssertResizeLayers(reopened.Measurements, scaleMeasurements, scaleMarkup);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void EdgeExtensionKeepsCalibratedOverlaysOnTheOriginalPixelsAndCommitsOneEdit(bool large)
    {
        using var scratch = new TestDirectory();
        string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");
        WithEditor(scratch, fixture, async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            var source = (BitmapSource)editor.MainImage.Source;
            double unitsX = editor.MainImage.ActualWidth / source.PixelWidth;
            double unitsY = editor.MainImage.ActualHeight / source.PixelHeight;
            Point origin = editor.MainImage.TranslatePoint(new Point(), editor.ShapeCanvas);
            var before = original.CreatePackage().Measurements;
            const int left = 24, top = 16;
            int right = large ? 3500 : 9;

            await shell.Run.ExecuteAsync("EdgeExtension");
            editor.EdgeExtensionLeftBox.Text = left.ToString();
            editor.EdgeExtensionTopBox.Text = top.ToString();
            editor.EdgeExtensionRightBox.Text = right.ToString();
            Assert.AreEqual(WorkspaceAction.EdgeExtension, editor.WorkspaceActiveTool.Action);
            Assert.IsTrue(editor.CanApplyWorkspaceTool);
            await shell.Run.ExecuteAsync("ApplyTool");
            await WaitForEditAsync(tab, original);

            var extended = tab.Session.Snapshot;
            using (var raster = new MagickImage(extended.ImagePath))
            {
                Assert.AreEqual(((uint)(source.PixelWidth + left + right), (uint)(source.PixelHeight + top)),
                    (raster.Width, raster.Height));
                using var originalRaster = new MagickImage(original.ImagePath);
                using var oldPixels = originalRaster.GetPixelsUnsafe();
                using var newPixels = raster.GetPixelsUnsafe();
                CollectionAssert.AreEqual(oldPixels.ToShortArray(PixelMapping.RGBA),
                    newPixels.ToShortArray(left, top, originalRaster.Width, originalRaster.Height, PixelMapping.RGBA));
            }

            double projection = editor.MainImage.ActualWidth / ((source.PixelWidth + left + right) * unitsX);
            if (large)
                Assert.IsLessThan(1, projection, "Very large canvases should shrink their display basis to fit.");
            else
                Assert.AreEqual(1, projection, 0.0001);
            Assert.AreEqual(projection, editor.MainImage.ActualHeight / ((source.PixelHeight + top) * unitsY), 0.0001);
            Vector offset = (Vector)editor.MainImage.TranslatePoint(
                new Point(left * unitsX * projection, top * unitsY * projection), editor.ShapeCanvas)
                - (Vector)origin * projection;
            AssertLayers(extended.CreatePackage().Measurements);
            Assert.AreEqual(WorkspaceAction.Pan, editor.WorkspaceActiveTool.Action);
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
            await shell.Run.ExecuteAsync("Redo");
            Assert.AreSame(extended, tab.Session.Snapshot);
            AssertLayers(extended.CreatePackage().Measurements);

            string destination = scratch.File("extended.mcm");
            Assert.IsTrue(await shell.SaveAsync(tab, saveAs: true, destination));
            AssertLayers(MagickCropMeasurementPackage.ReadArchive(destination, scratch.File("extended.jpg")).Measurements);

            void AssertLayers(MeasurementCollection overlays)
            {
                var distance = overlays.DistanceMeasurements.First();
                var oldDistance = before.DistanceMeasurements.First();
                AssertPoint(Project(oldDistance.StartPosition), distance.StartPosition);
                AssertPoint(Project(oldDistance.EndPosition), distance.EndPosition);
                Assert.AreEqual(oldDistance.ScaleFactor, distance.ScaleFactor * projection, 0.0001);
                Assert.AreEqual(before.GlobalScaleFactor, overlays.GlobalScaleFactor * projection, 0.0001);
                AssertPoint(Project(before.MarkupShapes.Single().Point1), overlays.MarkupShapes.Single().Point1);
                var oldText = before.MarkupTexts.Single();
                var text = overlays.MarkupTexts.Single();
                AssertPoint(Project(new Point(oldText.PositionX, oldText.PositionY)), new Point(text.PositionX, text.PositionY));
                Assert.AreEqual(oldText.FontSize * projection, text.FontSize, 0.0001);
            }

            Point Project(Point point) => (Point)((Vector)point * projection + offset);
        });
    }

    [TestMethod]
    public void LegacyEdgeExtensionUndoRestoresTheOriginalLayoutAndMeasurements()
    {
        using var scratch = new TestDirectory();
        string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");
        WpfTestDispatcher.Run(async () =>
        {
            var editor = new EditorSurface(isolated: true, new AppSettingsService(scratch.Root));
            using var host = new HwndSource(new HwndSourceParameters("Legacy image test", 1180, 820) { WindowStyle = 0 });
            var workingImages = new HashSet<string>();
            try
            {
                host.RootVisual = editor;
                await editor.OpenRecentProjectAsync(fixture);
                string? extracted = editor.ViewModel.OpenedPackage?.ImagePath;
                Assert.IsNotNull(extracted);
                workingImages.Add(extracted);
                string? original = editor.ViewModel.ImagePath;
                Assert.IsNotNull(original);
                workingImages.Add(original);
                editor.TransformTabItem.IsSelected = true;
                await SettleAsync(editor);
                var oldGrid = (editor.ImageGrid.Width, editor.ImageGrid.Height, editor.MainImage.Stretch);
                var distance = editor.ShapeCanvas.Children.OfType<DistanceMeasurementControl>().First();
                var oldDistance = distance.ToDto();

                editor.EdgeExtensionMenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.IsTrue(editor.EdgeExtensionButtonPanel.IsVisible);
                Assert.IsTrue(editor.EdgeExtensionLeftHandle.IsVisible);
                editor.EdgeExtensionLeftBox.Text = "25";
                editor.EdgeExtensionBottomBox.Text = "10";
                Click(editor.ApplyEdgeExtensionButton);
                await WaitForUiAsync(() => !editor.ViewModel.IsBusy, "legacy edge extension");
                string? extended = editor.ViewModel.ImagePath;
                Assert.IsNotNull(extended);
                workingImages.Add(extended);
                Assert.AreNotEqual(original, extended);
                var newDistance = distance.ToDto();
                Assert.IsGreaterThan(oldDistance.StartPosition.X, newDistance.StartPosition.X);
                Assert.AreEqual(oldDistance.ScaleFactor, newDistance.ScaleFactor);

                editor.ViewModel.UndoCommand.Execute(null);
                Assert.AreEqual(original, editor.ViewModel.ImagePath);
                Assert.AreEqual(oldGrid, (editor.ImageGrid.Width, editor.ImageGrid.Height, editor.MainImage.Stretch));
                AssertPoint(oldDistance.StartPosition, distance.ToDto().StartPosition);
                editor.ViewModel.RedoCommand.Execute(null);
                Assert.AreEqual(extended, editor.ViewModel.ImagePath);
                AssertPoint(newDistance.StartPosition, distance.ToDto().StartPosition);
            }
            finally
            {
                host.RootVisual = null;
                editor.StopEditor();
                foreach (string path in workingImages)
                    DeleteWhenReleased(path);
            }
        });
    }

    // WPF may keep a decoded bitmap's file handle until the finalizer runs, so retry briefly.
    private static void DeleteWhenReleased(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (IOException) when (attempt < 5)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(50);
            }
            catch (IOException)
            {
                return; // Scratch files in %TEMP% are swept later; cleanup must not fail the test.
            }
        }
    }

    [TestMethod]
    public void EdgeExtensionWarnsAboutInvalidSizesAndCancelsWithoutChangingTheDocument()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("EdgeExtension");
            var notices = new List<(string Message, InfoBarSeverity Severity)>();
            editor.WorkspaceNoticeRaised += (_, notice) => notices.Add(notice);

            foreach (var (value, message) in new[] { ("0", "at least one edge"), ("-1", "non-negative"),
                         ("1.5", "whole numbers"), ("2147483647", "cannot exceed") })
            {
                editor.EdgeExtensionLeftBox.Text = value;
                Click(editor.ApplyEdgeExtensionButton);
                Assert.IsFalse(editor.ViewModel.IsBusy);
                Assert.AreEqual(InfoBarSeverity.Warning, notices[^1].Severity);
                Assert.Contains(message, notices[^1].Message);
                Assert.IsTrue(editor.HasWorkspaceTransform());
            }

            editor.EdgeExtensionLeftBox.Text = "18";
            Click(editor.CancelEdgeExtensionButton);
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot);
            Assert.IsFalse(editor.HasWorkspaceTransform());
        });
    }

    [TestMethod]
    public void LocalInvertChangesOnlyTheRegionAndWholeImageInvertStillWorks()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("LocalArea");
            Assert.AreEqual(Visibility.Visible, editor.LocalAdjustmentRectangle.Visibility);
            SetImageRegion(editor, editor.LocalAdjustmentRectangle, 20, 20, 48, 40, 128);
            await shell.Run.ExecuteAsync("Invert");
            editor.FlushDocumentEdits();

            using (var local = new MagickImage(tab.Session.Snapshot.ImagePath))
            {
                AssertPixel(local, 40, 36, MagickColors.Cyan);
                AssertPixel(local, 106, 92, MagickColors.Blue);
                AssertPixel(local, 100, 25, MagickColors.Black);
            }
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
            await shell.Run.ExecuteAsync("LocalArea");
            Assert.AreEqual(Visibility.Collapsed, editor.LocalAdjustmentRectangle.Visibility);
            await shell.Run.ExecuteAsync("Invert");
            editor.FlushDocumentEdits();
            using var full = new MagickImage(tab.Session.Snapshot.ImagePath);
            AssertPixel(full, 40, 36, MagickColors.Cyan);
            AssertPixel(full, 106, 92, MagickColors.Yellow);
            AssertPixel(full, 100, 25, MagickColors.White);
        });
    }

    [TestMethod]
    [DataRow("BlackThreshold", "#000000", "#606060", "#EFEFEF")]
    [DataRow("WhiteThreshold", "#181818", "#606060", "#FFFFFF")]
    [DataRow("AutoLevels", "#000000", "#555555", "#FFFFFF")]
    [DataRow("AutoContrast", "#020202", "#393939", "#FEFEFE")]
    public void TonalCommandsChangeTheExpectedBandsAndAreUndoable(
        string action, string shadows, string midtones, string highlights)
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("tonal-range.png");
        WriteRaster(path, 150, 100, new Drawables()
            .FillColor(new MagickColor("#606060")).Rectangle(50, 0, 99, 99)
            .FillColor(new MagickColor("#EFEFEF")).Rectangle(100, 0, 149, 99),
            new MagickColor("#181818"));
        WithEditor(scratch, path, async (shell, tab) =>
        {
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync(action);
            await WaitForEditAsync(tab, original);
            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            AssertPixel(raster, 25, 50, new MagickColor(shadows), 0.02);
            AssertPixel(raster, 75, 50, new MagickColor(midtones), 0.02);
            AssertPixel(raster, 125, 50, new MagickColor(highlights), 0.02);
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    [DataRow("Blur")]
    [DataRow("Despeckle")]
    [DataRow("FindEdges")]
    public void DetailCommandsTreatASpeckAndARealBoundaryDifferently(string action)
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("detail.png");
        WriteRaster(path, 160, 128, new Drawables().FillColor(MagickColors.White)
            .Rectangle(20, 20, 75, 100).Rectangle(130, 64, 130, 64));
        WithEditor(scratch, path, async (shell, tab) =>
        {
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync(action);
            await WaitForEditAsync(tab, original);
            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            AssertPixel(raster, 150, 12, MagickColors.Black);
            if (action == "Blur")
            {
                AssertPixel(raster, 130, 64, MagickColors.Black);
                AssertPixel(raster, 48, 64, MagickColors.White);
                using var pixels = raster.GetPixels();
                var transition = pixels.GetPixel(20, 64).ToColor()!;
                Assert.IsTrue(transition.R is > 20000 and < 45000, "Blur should soften, not remove, the major edge.");
            }
            else if (action == "Despeckle")
            {
                using var pixels = raster.GetPixels();
                Assert.IsLessThan(ushort.MaxValue * 0.96, pixels.GetPixel(130, 64).ToColor()!.R,
                    "The filter should attenuate the isolated speck.");
                AssertPixel(raster, 48, 64, MagickColors.White);
                AssertPixel(raster, 24, 64, MagickColors.White);
            }
            else
            {
                AssertPixel(raster, 48, 64, MagickColors.Black);
                using var pixels = raster.GetPixels();
                Assert.IsTrue(Enumerable.Range(17, 7).Any(x => pixels.GetPixel(x, 64).ToColor()!.R > 50000),
                    "Canny should keep the large vertical boundary without filling its interior.");
            }
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    public void GrayscaleRemovesChromaButPreservesTheOrderOfColoredLandmarks()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("Grayscale");
            await WaitForEditAsync(tab, original);
            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            using var pixels = raster.GetPixels();
            var red = pixels.GetPixel(40, 36).ToColor()!;
            var blue = pixels.GetPixel(106, 92).ToColor()!;
            Assert.AreEqual(red.R, red.G);
            Assert.AreEqual(red.R, red.B);
            Assert.AreEqual(blue.R, blue.G);
            Assert.AreEqual(blue.R, blue.B);
            Assert.IsTrue(red.R > blue.R && blue.R > 0);
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    public void AutoGammaBrightensABiasedMidtoneWithoutClippingTheEnds()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("low-light.png");
        WriteRaster(path, 160, 128, new Drawables()
            .FillColor(MagickColors.Black).Rectangle(5, 5, 20, 20)
            .FillColor(MagickColors.White).Rectangle(139, 107, 154, 122),
            new MagickColor("#303030"));
        WithEditor(scratch, path, async (shell, tab) =>
        {
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("AutoGamma");
            await WaitForEditAsync(tab, original);
            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            AssertPixel(raster, 12, 12, MagickColors.Black);
            AssertPixel(raster, 145, 114, MagickColors.White);
            AssertPixel(raster, 80, 64, new MagickColor("#808080"), 0.04);
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    public void WhiteBalanceReducesTheCastInWarmGrays()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("warm.png");
        WriteRaster(path, 150, 100, new Drawables()
            .FillColor(new MagickColor("#A08060")).Rectangle(50, 0, 99, 99)
            .FillColor(new MagickColor("#E0C0A0")).Rectangle(100, 0, 149, 99),
            new MagickColor("#604020"));
        WithEditor(scratch, path, async (shell, tab) =>
        {
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("WhiteBalance");
            await WaitForEditAsync(tab, original);
            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            using var pixels = raster.GetPixels();
            var shadow = pixels.GetPixel(25, 50).ToColor()!;
            var midtone = pixels.GetPixel(75, 50).ToColor()!;
            var highlight = pixels.GetPixel(125, 50).ToColor()!;
            Assert.IsLessThan(ushort.MaxValue * 0.18, Math.Abs(midtone.R - midtone.B),
                "The source medians differ by 64/255; a neutral target should have a weaker cast.");
            Assert.IsTrue(shadow.G < midtone.G && midtone.G < highlight.G);
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    public void ThresholdChangesPixelsAndHistogramOnlyWhenApplied()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("tonal-bands.png");
        WriteRaster(path, 160, 128, new Drawables().FillColor(new MagickColor("#C0C0C0"))
            .Rectangle(80, 0, 159, 127), new MagickColor("#404040"));
        WithEditor(scratch, path, async (shell, tab) =>
        {
            var original = tab.Session.Snapshot;
            var editor = tab.Surface;
            var histogram = editor.EditHistogram;
            await shell.Run.ExecuteAsync("Threshold");
            editor.ThresholdSlider.Value = 160;
            await WaitForUiAsync(() => histogram.ThresholdIndicator.IsVisible, "threshold indicator");
            Assert.AreEqual(histogram.HistogramCanvas.ActualWidth * 160 / 255,
                histogram.ThresholdIndicator.Margin.Left, 0.01);
            var before = histogram.HistogramCanvas.Children.OfType<Polygon>().First();
            Assert.IsLessThan(before.Points[1].Y, before.Points[65].Y, "Histogram must show the original dark band, not black.");
            Click(editor.CancelThresholdButton);
            Assert.AreEqual(Visibility.Collapsed, histogram.ThresholdIndicator.Visibility);
            Assert.AreSame(original, tab.Session.Snapshot);

            await shell.Run.ExecuteAsync("Threshold");
            Click(editor.ApplyThresholdButton);
            await WaitForEditAsync(tab, original);
            using (var raster = new MagickImage(tab.Session.Snapshot.ImagePath))
            {
                AssertPixel(raster, 40, 64, MagickColors.Black);
                AssertPixel(raster, 120, 64, MagickColors.White);
            }
            await WaitForUiAsync(() => histogram.HistogramCanvas.Children.OfType<Polygon>().FirstOrDefault() is { } updated
                && updated.Points[1].Y < updated.Points[65].Y, "thresholded histogram");
            Assert.AreEqual(Visibility.Collapsed, histogram.ThresholdIndicator.Visibility);
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    public void PreciseRotationPreviewResetsAndCancelsBeforeCommittingTransparentCorners()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;

            await shell.Run.ExecuteAsync("PreciseRotate");
            editor.RotateAngleSlider.Value = 30;
            Assert.AreEqual(30d, PreviewAngle());
            Click(editor.ResetRotationButton);
            Assert.AreEqual(0d, PreviewAngle());
            editor.RotateAngleSlider.Value = -25;
            Click(editor.CancelRotationButton);
            Assert.IsFalse(editor.HasWorkspaceTransform());
            Assert.IsTrue(editor.MainImage.RenderTransform.Value.IsIdentity);
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot);

            await shell.Run.ExecuteAsync("PreciseRotate");
            editor.RotateAngleSlider.Value = 30;
            Click(editor.ApplyRotationButton);
            await WaitForEditAsync(tab, original);
            var rotated = tab.Session.Snapshot;
            using (var raster = new MagickImage(rotated.ImagePath))
            using (var pixels = raster.GetPixels())
            {
                Assert.IsTrue(raster.Width > 160 && raster.Height > 128);
                Assert.IsTrue(raster.HasAlpha);
                Assert.AreEqual((ushort)0, pixels.GetPixel(0, 0).ToColor()!.A);
                AssertPixel(raster, (int)raster.Width / 2, (int)raster.Height / 2, MagickColors.Black);
            }
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
            await shell.Run.ExecuteAsync("Redo");
            Assert.AreSame(rotated, tab.Session.Snapshot);

            double PreviewAngle() => ((TransformGroup)editor.MainImage.RenderTransform).Children
                .OfType<RotateTransform>().Single().Angle;
        });
    }

    [TestMethod]
    [DataRow("PreciseRotate", "RotateAngleNumberBox", "-179.9")]
    [DataRow("GridStraighten", "GridStraightenRowsBox", "12")]
    [DataRow("GridStraighten", "GridStraightenColsBox", "12")]
    public void CompactNumberBoxesLeaveRoomForTheirValues(string action, string box, string widestValue)
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            await shell.Run.ExecuteAsync(action);
            var input = (Wpf.Ui.Controls.NumberBox)editor.FindName(box);
            input.Value = double.Parse(widestValue, System.Globalization.CultureInfo.InvariantCulture);
            await input.Dispatcher.InvokeAsync(input.UpdateLayout, DispatcherPriority.ApplicationIdle);
            Assert.IsTrue(input.IsVisible, $"{box} is shown in the options strip.");
            Assert.AreEqual(widestValue, input.Text);

            // A centred box sizes its text area to the text, up to whatever the box leaves free.
            var textHost = (FrameworkElement)input.Template.FindName("PART_ContentHost", input);
            var text = new FormattedText(input.Text, System.Globalization.CultureInfo.CurrentCulture,
                input.FlowDirection, new Typeface(input.FontFamily, input.FontStyle, input.FontWeight, input.FontStretch),
                input.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(input).PixelsPerDip);
            Assert.IsGreaterThanOrEqualTo(text.WidthIncludingTrailingWhitespace, textHost.ActualWidth,
                $"{box} shows {textHost.ActualWidth:F1} of the {text.WidthIncludingTrailingWhitespace:F1} DIP its value needs.");
        });
    }

    [TestMethod]
    public void OpeningExifOrientedImagePreservesLandmarksAndLeavesSourceUnchanged()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("exif.jpg");
        using (var tagged = new MagickImage(CreateLandmarks(scratch)))
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)ImageMagick.Orientation.RightTop);
            exif.SetValue(ExifTag.Make, "Example Camera");
            exif.SetValue(ExifTag.LensModel, "Example Lens");
            exif.SetValue(ExifTag.FocalLength, new Rational(35, 1));
            exif.SetValue(ExifTag.FNumber, new Rational(28, 10));
            tagged.SetProfile(exif);
            tagged.Orientation = ImageMagick.Orientation.RightTop;
            tagged.Quality = 100;
            tagged.Write(path, MagickFormat.Jpeg);
        }
        var metadata = LensMetadataHelper.Read(path);
        Assert.IsNotNull(metadata);
        Assert.AreEqual("Example Camera", metadata.CameraMake);
        Assert.AreEqual("Example Lens", metadata.LensModel);
        Assert.AreEqual(35d, metadata.FocalLength);
        Assert.AreEqual(2.8d, metadata.FNumber);
        Assert.AreEqual((int)ImageMagick.Orientation.RightTop, metadata.Orientation);
        byte[] source = File.ReadAllBytes(path);
        WithEditor(scratch, path, (_, tab) =>
        {
            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual((128u, 160u), (raster.Width, raster.Height));
            AssertPixel(raster, 91, 40, MagickColors.Red);
            AssertPixel(raster, 35, 106, MagickColors.Blue);
            Assert.IsFalse(tab.Session.IsDirty);
            CollectionAssert.AreEqual(source, File.ReadAllBytes(path));
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    [DataRow(".bmp", MagickFormat.Bmp)]
    [DataRow(".tiff", MagickFormat.Tiff)]
    [DataRow(".webp", MagickFormat.WebP)]
    public void AlternateImageFormatsOpenAsEditableLosslessRasters(string extension, MagickFormat format)
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("photo" + extension);
        using (var encoded = new MagickImage(CreateLandmarks(scratch)))
        {
            encoded.Quality = 100;
            encoded.Write(path, format);
        }
        byte[] source = File.ReadAllBytes(path);
        WithEditor(scratch, path, async (shell, tab) =>
        {
            var original = tab.Session.Snapshot;
            Assert.AreEqual(MagickFormat.Png, new MagickImageInfo(original.ImagePath).Format);
            Assert.IsFalse(tab.Session.IsDirty);
            await shell.Run.ExecuteAsync("Invert");
            await WaitForEditAsync(tab, original);
            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual((160u, 128u), (raster.Width, raster.Height));
            AssertPixel(raster, 40, 36, MagickColors.Cyan);
            AssertPixel(raster, 106, 92, MagickColors.Yellow);
            CollectionAssert.AreEqual(source, File.ReadAllBytes(path));
        });
    }

    [TestMethod]
    public void LensProfileAppliesAtFullResolutionAndCanBeUndone()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("LocalArea");
            SetImageRegion(editor, editor.LocalAdjustmentRectangle, 65, 50, 30, 30, 128);
            editor.ViewModel.SelectedLensProfile = new LensProfileEntry { Key = "Wide lens", B = -0.5 };

            await editor.ViewModel.ApplyLensCorrectionCommand.ExecuteAsync(null);
            await WaitForEditAsync(tab, original);
            using var source = new MagickImage(original.ImagePath);
            using var corrected = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual((source.Width, source.Height), (corrected.Width, corrected.Height));
            using var sourcePixels = source.GetPixels();
            using var correctedPixels = corrected.GetPixels();
            var before = sourcePixels.GetPixel(32, 36).ToColor()!;
            var after = correctedPixels.GetPixel(32, 36).ToColor()!;
            Assert.AreNotEqual(before, after, "Lens correction must change a landmark outside the local area.");
            AssertPixel(corrected, 80, 64, MagickColors.Black);
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    public void ConvertedWhiteboardInkPersistsAsMarkupAndUndoesAsOneEdit()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("whiteboard.png");
        WriteRaster(path, 240, 160, new Drawables().FillColor(new MagickColor("#2040A0"))
            .Rectangle(30, 65, 209, 75), MagickColors.White);
        WithEditor(scratch, path, async (shell, tab) =>
        {
            WhiteboardConversionDialog.PromptOverride = async (_, image, width, height) =>
                new(
                    await WhiteboardInkConverter.ConvertToStrokesAsync(image, width, height),
                    new(),
                    false);
            var original = tab.Session.Snapshot;
            try
            {
                await shell.Run.ExecuteAsync("ConvertToInk");
                await WaitForEditAsync(tab, original);
                var converted = tab.Session.Snapshot;
                var markup = converted.CreatePackage().Measurements;
                Assert.IsNotEmpty(markup.MarkupStrokes);
                Assert.IsEmpty(markup.InkStrokes, "Whiteboard conversion must not create freehand measurements.");
                Assert.AreEqual(original.ImagePath, converted.ImagePath, "Conversion should leave the source raster available under the ink.");
                string saveAs = scratch.File("whiteboard.mcm");
                Assert.IsTrue(await shell.SaveAsync(tab, saveAs: true, saveAs));
                var reopened = MagickCropMeasurementPackage.ReadArchive(saveAs, scratch.File("whiteboard-reopened.jpg"));
                Assert.HasCount(markup.MarkupStrokes.Count, reopened.Measurements.MarkupStrokes);
                await shell.Run.ExecuteAsync("Undo");
                Assert.AreSame(original, tab.Session.Snapshot);
                await shell.Run.ExecuteAsync("Redo");
                Assert.AreSame(converted, tab.Session.Snapshot);
            }
            finally
            {
                WhiteboardConversionDialog.PromptOverride = null;
            }
        });
    }

    [TestMethod]
    public void WhiteboardSourceInkRemovalAndConversionUndoTogether()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("whiteboard-replace.png");
        WriteRaster(path, 240, 160, new Drawables()
            .StrokeColor(MagickColors.Blue).StrokeWidth(10)
            .Line(30, 80, 210, 80), MagickColors.White);
        WithEditor(scratch, path, async (shell, tab) =>
        {
            WhiteboardConversionDialog.PromptOverride = async (_, image, width, height) =>
                new(
                    await WhiteboardInkConverter.ConvertToStrokesAsync(image, width, height),
                    new(),
                    true);
            var original = tab.Session.Snapshot;
            try
            {
                await shell.Run.ExecuteAsync("ConvertToInk");
                await WaitForEditAsync(tab, original);
                var converted = tab.Session.Snapshot;
                Assert.AreNotEqual(original.ImagePath, converted.ImagePath);
                Assert.IsNotEmpty(converted.CreatePackage().Measurements.MarkupStrokes);
                await shell.Run.ExecuteAsync("Undo");
                Assert.AreSame(original, tab.Session.Snapshot);
                await shell.Run.ExecuteAsync("Redo");
                Assert.AreSame(converted, tab.Session.Snapshot);
            }
            finally
            {
                WhiteboardConversionDialog.PromptOverride = null;
            }
        });
    }

    [TestMethod]
    [DataRow("FlipHorizontal", 119, 36, 53, 92, 160, 128)]
    [DataRow("FlipVertical", 40, 91, 106, 35, 160, 128)]
    [DataRow("RotateCounterclockwise", 36, 119, 92, 53, 128, 160)]
    [DataRow("RotateClockwise", 91, 40, 35, 106, 128, 160)]
    public void DiscreteTransformsSendAsymmetricLandmarksToTheRightCorners(
        string action, int redX, int redY, int blueX, int blueY, int width, int height)
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync(action);
            await WaitForEditAsync(tab, original);
            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual(((uint)width, (uint)height), (raster.Width, raster.Height));
            AssertPixel(raster, redX, redY, MagickColors.Red);
            AssertPixel(raster, blueX, blueY, MagickColors.Blue);
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    internal static string CreateLandmarks(TestDirectory scratch)
    {
        string path = scratch.File("landmarks.png");
        WriteRaster(path, 160, 128, new Drawables()
            .FillColor(MagickColors.Red).Rectangle(32, 29, 48, 43)
            .FillColor(MagickColors.Blue).Rectangle(98, 84, 114, 100));
        return path;
    }

    internal static string CreateDocumentPhoto(TestDirectory scratch)
    {
        string path = scratch.File("document.png");
        WriteRaster(path, 160, 128, new Drawables()
            .FillColor(MagickColors.White).Rectangle(26, 19, 130, 102)
            .FillColor(MagickColors.Red).Rectangle(66, 44, 90, 77), new MagickColor("#102018"));
        return path;
    }

    internal static void SelectFirstPerspectiveCandidate(EditorSurface editor)
    {
        var candidates = editor.QuadrilateralSelectorControl.QuadrilateralList;
        Assert.IsNotEmpty(candidates.Items);
        var candidate = (Button)candidates.ItemTemplate.LoadContent();
        candidate.DataContext = candidates.Items[0];
        Click(candidate);
    }

    private static void SetImageRegion(EditorSurface editor, ResizableRectangle rectangle,
        double x, double y, double width, double height, double pixelHeight)
    {
        double scale = editor.MainImage.ActualHeight / pixelHeight;
        Canvas.SetLeft(rectangle, x * scale - rectangle.Padding.Left);
        Canvas.SetTop(rectangle, y * scale - rectangle.Padding.Top);
        rectangle.Width = width * scale + rectangle.Padding.Left + rectangle.Padding.Right;
        rectangle.Height = height * scale + rectangle.Padding.Top + rectangle.Padding.Bottom;
        editor.UpdateLayout();
    }

    private static void PlaceHandle(FrameworkElement handle, double x, double y, double scale)
    {
        Canvas.SetLeft(handle, x * scale - handle.Width / 2);
        Canvas.SetTop(handle, y * scale - handle.Height / 2);
    }

    private static void SetResizeInputs(EditorSurface editor, bool scaleMeasurements, bool scaleMarkup)
    {
        editor.ResizeScaleMeasurementsCheckBox.IsChecked = scaleMeasurements;
        editor.ResizeScaleMarkupsCheckBox.IsChecked = scaleMarkup;
        editor.AspectRatioLockToggle.IsChecked = false;
        editor.WidthTextBox.Text = "320";
        editor.HeightTextBox.Text = "270";
        editor.UpdateLayout();
    }

    private static void AssertResizeLayers(MeasurementCollection overlays, bool scaleMeasurements, bool scaleMarkup)
    {
        var distance = overlays.DistanceMeasurements.First();
        AssertPoint(scaleMeasurements ? new(30, 30) : new(60, 40), distance.StartPosition);
        AssertPoint(scaleMeasurements ? new(90, 30) : new(180, 40), distance.EndPosition);
        Assert.AreEqual(scaleMeasurements ? 0.25 / Math.Sqrt(0.5 * 0.75) : 0.25, distance.ScaleFactor, 0.0001);
        var rectangle = overlays.RectangleMeasurements.Single();
        AssertPoint(scaleMeasurements ? new(75, 90) : new(150, 120), rectangle.BottomRight);
        var shape = overlays.MarkupShapes.Single();
        AssertPoint(scaleMarkup ? new(165, 111) : new(330, 148), shape.Point1);
        var annotation = overlays.MarkupTexts.Single();
        AssertPoint(scaleMarkup ? new(165, 94.5) : new(330, 126), new(annotation.PositionX, annotation.PositionY));
        Assert.AreEqual("Markup V1", annotation.Text);
    }

    private static void AssertPoint(Point expected, Point actual)
    {
        Assert.AreEqual(expected.X, actual.X, 0.05, "Overlay X");
        Assert.AreEqual(expected.Y, actual.Y, 0.05, "Overlay Y");
    }

    internal static void Click(ButtonBase button)
    {
        Assert.IsTrue(button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static Task SettleAsync(FrameworkElement element) =>
        element.Dispatcher.InvokeAsync(element.UpdateLayout, DispatcherPriority.ApplicationIdle).Task;

    private static async Task WaitForUiAsync(Func<bool> ready, string pending)
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while (!ready())
        {
            Assert.IsLessThan(TimeSpan.FromSeconds(10), deadline.Elapsed, $"Timed out waiting for {pending}.");
            await Task.Delay(20);
        }
    }

    internal static async Task WaitForEditAsync(WorkspaceTab tab, EditorDocumentSnapshot original)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (tab.Surface.ViewModel.IsBusy || ReferenceEquals(tab.Session.Snapshot, original))
        {
            await Task.Delay(20, deadline.Token);
            tab.Surface.FlushDocumentEdits();
        }
    }

    internal static void WithEditor(TestDirectory scratch, string path, Func<WorkspaceShell, WorkspaceTab, Task> test,
        AspectRatioItem? ratio = null)
    {
        WpfTestDispatcher.Run(async () =>
        {
            using var storage = new WorkspaceStorage(scratch.Root);
            var settings = new AppSettingsService(scratch.Root);
            if (ratio is not null)
            {
                settings.CustomAspectRatios.Add(ratio);
                settings.DefaultAspectRatioId = ratio.Id;
            }
            var shell = new WorkspaceShell(storage, settings);
            var root = WpfTestDispatcher.DetachShellRoot(shell);
            root.Width = 1180;
            root.Height = 820;
            using var host = new HwndSource(new HwndSourceParameters("Workspace image test", 1180, 820) { WindowStyle = 0 });
            try
            {
                host.RootVisual = root;
                Assert.IsTrue(await shell.OpenAsync(path));
                var tab = shell.DockHost.Active!;
                await root.Dispatcher.InvokeAsync(root.UpdateLayout, DispatcherPriority.ApplicationIdle);
                Assert.IsTrue(tab.Surface.IsLoaded && tab.Surface.MainImage.ActualWidth > 0);
                await test(shell, tab);
            }
            finally
            {
                host.RootVisual = null;
                await shell.CloseTabsAsync(shell.DockHost.Tabs.ToArray(), _ => Task.FromResult(WorkspaceCloseChoice.Discard));
                shell.Close();
            }
        });
    }
}
