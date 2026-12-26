using MagickCrop.Models;
using MagickCrop.Models.MeasurementControls;
using MagickCrop.Services;
using System.IO;

namespace MagickCrop.Tests;

[TestClass]
public sealed class AppSettingsTests
{
    [TestMethod]
    public void NamedPhysicalRatioAndViewPreferencesSurviveASettingsRoundTrip()
    {
        using var scratch = new TestDirectory();
        AspectRatioItem card = AspectRatioItem.CreateCustom("Reference card", 86, 54, "mm");
        var settings = new AppSettingsService(scratch.Root)
        {
            DefaultAspectRatioId = card.Id,
            ShowMiniMap = false,
            ShowToolLabels = false,
            AllowHandlesOutsideImage = false,
            CustomAspectRatios = [card, card with { Text = "Duplicate" }, card with { Id = "bad", RatioValue = 0 }]
        };
        settings.Save();

        var reopened = new AppSettingsService(scratch.Root);
        Assert.IsFalse(reopened.ShowMiniMap);
        Assert.IsFalse(reopened.ShowToolLabels);
        Assert.IsFalse(reopened.AllowHandlesOutsideImage);
        Assert.AreEqual(card.Id, reopened.DefaultAspectRatioId);
        Assert.AreEqual(card, reopened.CustomAspectRatios.Single());
    }

    [TestMethod]
    public void PerspectiveCropAndExportChoicesDefaultSensiblyAndAreRemembered()
    {
        using var scratch = new TestDirectory();
        // A settings file written before these preferences existed.
        File.WriteAllText(scratch.File("settings.json"), "{ \"ShowMiniMap\": false }");
        var earlier = new AppSettingsService(scratch.Root);
        Assert.IsFalse(earlier.ShowMiniMap);
        Assert.IsTrue(earlier.ShowToolLabels, "Older profiles should also start with named tools.");
        Assert.IsTrue(earlier.CropAfterPerspective, "Older profiles should also crop to the corrected page.");
        Assert.AreEqual(ImageMagick.MagickFormat.Png, earlier.Export.MagickFormat);
        Assert.AreEqual(90, earlier.Export.Quality);
        Assert.IsFalse(earlier.Export.IncludeMarkup || earlier.Export.IncludeMeasurements);

        earlier.CropAfterPerspective = false;
        earlier.Export = new() { Format = "Jpg", Quality = 72, IncludeMarkup = true };
        earlier.Save();
        var reopened = new AppSettingsService(scratch.Root);
        Assert.IsFalse(reopened.CropAfterPerspective);
        Assert.AreEqual((ImageMagick.MagickFormat.Jpg, 72, true, false), (reopened.Export.MagickFormat,
            reopened.Export.Quality, reopened.Export.IncludeMarkup, reopened.Export.IncludeMeasurements));

        File.WriteAllText(scratch.File("settings.json"), "{ \"Export\": { \"Format\": \"NotAFormat\", \"Quality\": 400 } }");
        var edited = new AppSettingsService(scratch.Root);
        Assert.AreEqual(ImageMagick.MagickFormat.Png, edited.Export.MagickFormat);
        Assert.AreEqual(100, edited.Export.Quality);
    }

    [TestMethod]
    public void RememberedLayersApplyOnlyToDocumentsThatHaveThem()
    {
        var remembered = new ExportPreferences { Format = "Jpg", Quality = 80, IncludeMarkup = true, IncludeMeasurements = true };

        var plain = remembered.ForDocument(hasMarkup: false, hasMeasurements: false);
        Assert.IsFalse(plain.IncludeMarkup || plain.IncludeMeasurements, "A plain photo should export its raster, not a re-render.");
        Assert.AreEqual(("Jpg", 80), (plain.Format, plain.Quality));
        var annotated = remembered.ForDocument(hasMarkup: true, hasMeasurements: false);
        Assert.AreEqual((true, false), (annotated.IncludeMarkup, annotated.IncludeMeasurements));

        var afterPlain = remembered.After(new() { Format = "Png", Quality = 80 }, hasMarkup: false, hasMeasurements: false);
        Assert.AreEqual(("Png", true, true), (afterPlain.Format, afterPlain.IncludeMarkup, afterPlain.IncludeMeasurements),
            "Exporting a plain photo must not forget the layer choices.");
        var afterMarkup = remembered.After(new() { Format = "Png", Quality = 80 }, hasMarkup: true, hasMeasurements: false);
        Assert.AreEqual((false, true), (afterMarkup.IncludeMarkup, afterMarkup.IncludeMeasurements));

        Assert.AreEqual((false, false), EditorSurface.OverlayContent(new MeasurementCollection()));
        Assert.AreEqual((true, false), EditorSurface.OverlayContent(new MeasurementCollection { MarkupTexts = [new()] }));
        Assert.AreEqual((false, true), EditorSurface.OverlayContent(new MeasurementCollection { HorizontalLines = [new()] }));
    }

    [TestMethod]
    public void RecentRatiosKeepTheNewestFewWithoutRepeats()
    {
        using var scratch = new TestDirectory();
        var settings = new AppSettingsService(scratch.Root);
        foreach (string id in new[] { "a", "b", "c", "d", "e", "f", "g", "b" })
            settings.RememberAspectRatio(id);
        settings.RememberAspectRatio(" ");
        settings.Save();

        CollectionAssert.AreEqual(new[] { "b", "g", "f", "e", "d", "c" }, new AppSettingsService(scratch.Root).RecentAspectRatioIds);

        File.WriteAllText(scratch.File("settings.json"), "{ \"RecentAspectRatioIds\": [\"x\", \"\", \"x\", null] }");
        CollectionAssert.AreEqual(new[] { "x" }, new AppSettingsService(scratch.Root).RecentAspectRatioIds);
    }

    [TestMethod]
    public void MalformedSettingsDoNotPreventEditingAndCanBeReplaced()
    {
        using var scratch = new TestDirectory();
        File.WriteAllText(scratch.File("settings.json"), "{ \"ShowMiniMap\": false,");

        var recovered = new AppSettingsService(scratch.Root);
        Assert.IsTrue(recovered.ShowMiniMap);
        Assert.IsTrue(recovered.AllowHandlesOutsideImage);
        Assert.IsNull(recovered.DefaultAspectRatioId);
        Assert.IsEmpty(recovered.CustomAspectRatios);

        recovered.ShowMiniMap = false;
        recovered.Save();
        Assert.IsFalse(new AppSettingsService(scratch.Root).ShowMiniMap);
    }
}
