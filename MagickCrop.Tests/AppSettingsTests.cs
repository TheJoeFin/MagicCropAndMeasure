using MagickCrop.Models;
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
            AllowHandlesOutsideImage = false,
            CustomAspectRatios = [card, card with { Text = "Duplicate" }, card with { Id = "bad", RatioValue = 0 }]
        };
        settings.Save();

        var reopened = new AppSettingsService(scratch.Root);
        Assert.IsFalse(reopened.ShowMiniMap);
        Assert.IsFalse(reopened.AllowHandlesOutsideImage);
        Assert.AreEqual(card.Id, reopened.DefaultAspectRatioId);
        Assert.AreEqual(card, reopened.CustomAspectRatios.Single());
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
