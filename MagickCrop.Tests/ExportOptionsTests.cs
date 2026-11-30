using ImageMagick;
using MagickCrop.Controls;
using MagickCrop.Models;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MagickCrop.Tests;

[TestClass]
public sealed class ExportOptionsTests
{
    [TestMethod]
    public void ExportOptionsStartFromTheRememberedChoicesAndReportNewOnes()
    {
        WpfTestDispatcher.Run(async () =>
        {
            var remembered = new MagickCrop.Services.ExportPreferences
            {
                Format = "Jpg", Quality = 64, IncludeMarkup = true, IncludeMeasurements = false
            };
            var estimated = new TaskCompletionSource<SaveOptions>(TaskCreationOptions.RunContinuationsAsynchronously);
            var dialog = new SaveOptionsDialog(400, 200, (options, _) =>
            {
                estimated.TrySetResult(options);
                return Task.FromResult(1024L);
            }, remembered);
            using var host = new HwndSource(new HwndSourceParameters("Remembered export options", 600, 440) { WindowStyle = 0 });
            host.RootVisual = dialog;
            await dialog.Dispatcher.InvokeAsync(dialog.UpdateLayout, DispatcherPriority.ApplicationIdle);
            try
            {
                Assert.AreEqual(MagickFormat.Jpg, ((FormatItem)dialog.FormatComboBox.SelectedItem).Format);
                Assert.AreEqual(Visibility.Visible, dialog.QualityGrid.Visibility);
                Assert.AreEqual("64%", dialog.QualityValueText.Text);
                Assert.IsTrue(dialog.IncludeMarkupCheckBox.IsChecked == true);
                Assert.IsFalse(dialog.IncludeMeasurementsCheckBox.IsChecked == true);
                Assert.IsTrue(dialog.SaveButton.IsDefault, "Enter should confirm the export options.");

                var options = await estimated.Task.WaitAsync(TimeSpan.FromSeconds(15));
                Assert.AreEqual((MagickFormat.Jpg, ".jpg", 64), (options.Format, options.Extension, options.Quality));
                Assert.IsTrue(options.IncludeMarkup && !options.IncludeMeasurements && !options.Resize);

                dialog.FormatComboBox.SelectedItem = dialog.FormatComboBox.Items.OfType<FormatItem>()
                    .Single(format => format.Format == MagickFormat.WebP);
                dialog.IncludeMeasurementsCheckBox.IsChecked = true;
                var choices = dialog.RememberedChoices;
                Assert.AreEqual(("WebP", 64, true, true),
                    (choices.Format, choices.Quality, choices.IncludeMarkup, choices.IncludeMeasurements));
            }
            finally
            {
                await dialog.SettleSizeEstimateAsync();
                host.RootVisual = null;
            }
        });
    }

    [TestMethod]
    public void ExportOptionsLinkDimensionsOnlyWhenLockedAndSendTheSelectedLayersAndFormat()
    {
        WpfTestDispatcher.Run(async () =>
        {
            var estimated = new TaskCompletionSource<SaveOptions>(TaskCreationOptions.RunContinuationsAsynchronously);
            var dialog = new SaveOptionsDialog(400, 200, (options, _) =>
            {
                if (options.Format == MagickFormat.WebP)
                    estimated.TrySetResult(options);
                return Task.FromResult(2048L);
            });
            using var host = new HwndSource(new HwndSourceParameters("Export options test", 600, 440) { WindowStyle = 0 });
            host.RootVisual = dialog;
            await dialog.Dispatcher.InvokeAsync(dialog.UpdateLayout, DispatcherPriority.ApplicationIdle);
            Assert.IsTrue(dialog.IsLoaded);
            try
            {
                dialog.ResizeCheckBox.IsChecked = true;
                dialog.WidthBox.Text = "240";
                Assert.AreEqual(120, dialog.Options.Height);
                dialog.MaintainAspectRatioCheckBox.IsChecked = false;
                dialog.HeightBox.Text = "90";
                Assert.AreEqual(240, dialog.Options.Width);
                Assert.AreEqual(90, dialog.Options.Height);
                dialog.MaintainAspectRatioCheckBox.IsChecked = true;
                Assert.AreEqual(120, dialog.Options.Height);

                dialog.FormatComboBox.SelectedItem = dialog.FormatComboBox.Items.OfType<FormatItem>()
                    .Single(format => format.Format == MagickFormat.WebP);
                dialog.QualitySlider.Value = 72;
                dialog.IncludeMarkupCheckBox.IsChecked = true;
                dialog.IncludeMeasurementsCheckBox.IsChecked = true;
                var options = await estimated.Task.WaitAsync(TimeSpan.FromSeconds(15));

                Assert.AreEqual((MagickFormat.WebP, ".webp", 72), (options.Format, options.Extension, options.Quality));
                Assert.AreEqual((240, 120), (options.Width, options.Height));
                Assert.IsTrue(options.Resize && options.IncludeMarkup && options.IncludeMeasurements);
                Assert.AreEqual(Visibility.Visible, dialog.QualityGrid.Visibility);
                Assert.Contains("KB", dialog.EstimatedSizeText.Text);
            }
            finally
            {
                await dialog.SettleSizeEstimateAsync();
                host.RootVisual = null;
            }
        });
    }

    [TestMethod]
    public void ExportEstimateCancelsAStaleRequestAndOnlyDisplaysTheCurrentOptions()
    {
        WpfTestDispatcher.Run(async () =>
        {
            var firstStarted = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstResult = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            var current = new TaskCompletionSource<SaveOptions>(TaskCreationOptions.RunContinuationsAsynchronously);
            var dialog = new SaveOptionsDialog(640, 480, (options, cancellation) =>
            {
                if (firstStarted.TrySetResult(cancellation))
                    return firstResult.Task;
                current.TrySetResult(options);
                return Task.FromResult(750L);
            });
            using var host = new HwndSource(new HwndSourceParameters("Pending estimate test", 600, 440) { WindowStyle = 0 });
            host.RootVisual = dialog;
            try
            {
                await dialog.Dispatcher.InvokeAsync(dialog.UpdateLayout, DispatcherPriority.ApplicationIdle);
                Assert.IsTrue(dialog.IsLoaded);
                CancellationToken original = await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                dialog.IncludeMeasurementsCheckBox.IsChecked = true;
                Assert.IsTrue(original.IsCancellationRequested);
                firstResult.SetResult(400);
                Assert.IsTrue((await current.Task.WaitAsync(TimeSpan.FromSeconds(15))).IncludeMeasurements);
                Assert.Contains("750 B", dialog.EstimatedSizeText.Text);
            }
            finally
            {
                firstResult.TrySetResult(400);
                await dialog.SettleSizeEstimateAsync();
                host.RootVisual = null;
            }
        });
    }
}
