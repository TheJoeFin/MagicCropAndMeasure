using MagickCrop.Models;
using MagickCrop.Controls;
using System.Windows;
using System.Windows.Automation.Peers;

namespace MagickCrop.Tests;

[TestClass]
public class AspectRatioItemTests
{
    [TestMethod]
    [DoNotParallelize]
    public void AspectRatioPickerLoadsItsVisualTree()
    {
        WpfTestDispatcher.Run(() =>
        {
            AspectRatioPicker picker = new(
                AspectRatioItem.GetStandardAspectRatios(),
                [],
                selectedRatio: null,
                defaultRatioId: null,
                originalRatio: null);
            Window window = new()
            {
                Content = picker,
                Width = 800,
                Height = 650,
                ShowInTaskbar = false,
            };

            window.Show();
            window.UpdateLayout();
            window.Close();
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    [DoNotParallelize]
    public void RatioListItemsAreAnnouncedByNameNotAsARecordDump()
    {
        WpfTestDispatcher.Run(() =>
        {
            AspectRatioPicker picker = new(AspectRatioItem.GetStandardAspectRatios(regionUsesLetter: true), [],
                selectedRatio: null, defaultRatioId: null, originalRatio: null, regionUsesLetter: true);
            Window window = new() { Content = picker, Width = 800, Height = 650, ShowInTaskbar = false };
            window.Show();
            try
            {
                window.UpdateLayout();
                var rows = UIElementAutomationPeer.CreatePeerForElement(picker.RatioList).GetChildren()!;
                Assert.AreEqual("Documents, expanded, 6 sizes", rows[0].GetName());
                Assert.AreEqual("US Letter, 8.5 × 11 in", rows[1].GetName());
            }
            finally
            {
                window.Close();
            }
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void StandardRatiosHaveUniqueIdsAndUsableValues(bool regionUsesLetter)
    {
        List<AspectRatioItem> ratios = AspectRatioItem.GetStandardAspectRatios(regionUsesLetter);

        Assert.HasCount(ratios.Count, ratios.Select(ratio => ratio.Id).Distinct());
        Assert.IsTrue(ratios.All(ratio => !string.IsNullOrWhiteSpace(ratio.Id)));
        Assert.IsTrue(ratios.All(ratio => double.IsFinite(ratio.RatioValue) && ratio.RatioValue > 0));
        Assert.IsFalse(ratios.Any(ratio => ratio.AspectRatioEnum == AspectRatio.Custom));
        Assert.IsTrue(ratios.Where(ratio => ratio.RealWorldUnits is not null).All(ratio =>
            Math.Abs(ratio.RealWorldHeight!.Value / ratio.RealWorldWidth!.Value - ratio.RatioValue) < 1e-9),
            "A size's ratio must match the dimensions it calibrates with.");
    }

    [TestMethod]
    public void SizesMadeInBothSystemsUseTheRegionsVersion()
    {
        AspectRatioItem letterBoard = AspectRatioItem.GetStandardAspectRatios(true).Single(item => item.Id == "board-4x6-landscape");
        AspectRatioItem metricBoard = AspectRatioItem.GetStandardAspectRatios(false).Single(item => item.Id == "board-4x6-landscape");

        Assert.AreEqual((6.0, 4.0, "ft"), (letterBoard.RealWorldWidth!.Value, letterBoard.RealWorldHeight!.Value, letterBoard.RealWorldUnits));
        Assert.AreEqual((180.0, 120.0, "cm"), (metricBoard.RealWorldWidth!.Value, metricBoard.RealWorldHeight!.Value, metricBoard.RealWorldUnits));
        Assert.AreEqual("120 × 180 cm board, landscape", metricBoard.Text);
        Assert.AreEqual("3.37 × 2.125 in", AspectRatioCatalog.Dimensions(
            AspectRatioItem.GetStandardAspectRatios(true).Single(item => item.Id == "id-card-landscape")));
        Assert.AreEqual("A7 index card", AspectRatioCatalog.FamilyOf("index-3x5-portrait")!.TitleFor(regionUsesLetter: false));

        Assert.IsTrue(AspectRatioItem.GetStandardAspectRatios(true).Any(item => item.Id == "index-5x8-portrait"));
        Assert.IsFalse(AspectRatioItem.GetStandardAspectRatios(false).Any(item => item.Id == "index-5x8-portrait"),
            "Metric regions get A-series index cards; A5 is already listed as paper.");
    }

    [TestMethod]
    public void CustomRatioUsesHeightOverWidthConvention()
    {
        AspectRatioItem ratio = AspectRatioItem.CreateCustom("Test card", 4, 3);

        Assert.AreEqual(0.75, ratio.RatioValue, 0.000001);
        Assert.AreEqual(AspectRatio.Custom, ratio.AspectRatioEnum);
        Assert.AreEqual("Test card", ratio.Text);
        Assert.IsTrue(AspectRatioItem.IsValidCustom(ratio));
        Assert.IsNull(ratio.RealWorldWidth);
        Assert.IsNull(ratio.RealWorldHeight);
        Assert.IsNull(ratio.RealWorldUnits);
    }

    [TestMethod]
    public void CustomRatioWithUnitsPreservesMeasurementScale()
    {
        AspectRatioItem ratio = AspectRatioItem.CreateCustom("Specimen", 25, 10, " mm ");

        Assert.AreEqual(25, ratio.RealWorldWidth);
        Assert.AreEqual(10, ratio.RealWorldHeight);
        Assert.AreEqual("mm", ratio.RealWorldUnits);
    }

    [TestMethod]
    public void CustomRatioRejectsNonPositiveDimensions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => AspectRatioItem.CreateCustom("Invalid", 0, 10));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => AspectRatioItem.CreateCustom("Invalid", 10, -1));
    }
}
