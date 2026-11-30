using MagickCrop.Controls;
using MagickCrop.Models;
using MagickCrop.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MagickCrop.Tests;

[TestClass]
public sealed class AspectRatioPickerTests
{
    private static PerspectiveOutline LetterPage(bool portrait = true) => new(
        portrait
            ? AspectRatioEstimatorTests.Photograph(8.5, 11, 25, 15, 5, 3000)
            : AspectRatioEstimatorTests.Photograph(11, 8.5, 25, 15, 5, 3000),
        AspectRatioEstimatorTests.Frame,
        0.5,
        null);

    [TestMethod]
    [DoNotParallelize]
    public void TheOutlinesPaperIsSuggestedAndSelectedInItsOrientation()
    {
        WithPicker(picker =>
        {
            AspectRatioRow suggested = picker.Rows.First(row => !row.IsHeader);
            Assert.AreEqual((AspectRatioRowKind.Suggested, "US Letter"), (suggested.Kind, suggested.Title));
            Assert.AreSame(suggested, picker.RatioList.SelectedItem, "The likely size is ready to accept.");
            Assert.AreEqual("letter-portrait", picker.SelectedRatio?.Id);
            Assert.AreEqual("US Letter · Portrait", picker.SelectedRatioTitle.Text);
            StringAssert.Contains(picker.SelectedRatioDescription.Text, "8.5 × 11 in · about ");
            StringAssert.Contains(picker.MeasuredNote.Text, "1 : 1.29");
            Assert.AreEqual(Visibility.Collapsed, picker.CustomPanel.Visibility,
                "The custom fields stay out of the way of a listed size.");
            Assert.AreEqual(Visibility.Collapsed, picker.OrientationWarning.Visibility);
        }, outline: LetterPage());

        WithPicker(picker =>
        {
            Assert.AreEqual("letter-landscape", picker.SelectedRatio?.Id, "A clear Letter page is Letter in any region.");
            Assert.IsTrue(picker.LandscapeOption.IsChecked);
            Assert.AreEqual("A4", picker.Rows.First(row => row.Kind == AspectRatioRowKind.Standard).Title,
                "The region's paper leads the documents.");
            Assert.AreEqual("11 × 8.5 in", picker.Rows.First(row => row.Title == "US Letter" && row.Kind == AspectRatioRowKind.Standard).Detail,
                "Rows show their dimensions in the outline's orientation.");
        }, outline: LetterPage(portrait: false), regionUsesLetter: false);
    }

    [TestMethod]
    [DoNotParallelize]
    public void CustomFieldsAppearOnlyForACustomSizeAndStartInTheOutlinesOrientation()
    {
        WithPicker(picker =>
        {
            Select(picker, AspectRatioRowKind.Custom);
            Assert.AreEqual(Visibility.Visible, picker.CustomPanel.Visibility);
            Assert.AreEqual(4.0 / 3, picker.SelectedRatio!.RatioValue, 1e-9, "The 4 × 3 starting size turns to the portrait outline.");

            Select(picker, AspectRatioRowKind.Standard);
            Assert.AreEqual(Visibility.Collapsed, picker.CustomPanel.Visibility);
        }, outline: LetterPage());
    }

    [TestMethod]
    [DoNotParallelize]
    public void TurningASizeAgainstTheOutlineWarnsAndCanBeUndone()
    {
        WithPicker(picker =>
        {
            picker.RatioList.SelectedItem = picker.Rows.First(row => row.Title == "A4");
            Assert.AreEqual("a4-portrait", picker.SelectedRatio?.Id);

            picker.LandscapeOption.IsChecked = true;
            Assert.AreEqual("a4-landscape", picker.SelectedRatio?.Id);
            Assert.AreEqual("297 × 210 mm", picker.Rows.First(row => row.Title == "A4").Detail);
            Assert.AreEqual(Visibility.Visible, picker.OrientationWarning.Visibility);
            StringAssert.Contains(picker.OrientationWarningText.Text, "taller than it is wide");

            picker.SwitchOrientationButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.AreEqual("a4-portrait", picker.SelectedRatio?.Id);
            Assert.AreEqual(Visibility.Collapsed, picker.OrientationWarning.Visibility);
        }, outline: LetterPage());
    }

    [TestMethod]
    [DoNotParallelize]
    public void TheOriginalFrameWarnsWhenThePageTurnsTheOtherWay()
    {
        WithPicker(picker =>
        {
            picker.SelectRow(picker.Rows.First(row => row.Item?.Id == "original"));

            Assert.AreEqual(Visibility.Visible, picker.OrientationWarning.Visibility,
                "A landscape photo's frame would squash the portrait page.");
            Assert.AreEqual(Visibility.Collapsed, picker.SwitchOrientationButton.Visibility);
            Assert.IsFalse(picker.OrientationPanel.IsEnabled);
        }, outline: LetterPage(), originalRatio: 0.75);
    }

    [TestMethod]
    [DoNotParallelize]
    public void OneCheckboxKeepsChangesOrClearsTheDefault()
    {
        WithPicker(picker =>
        {
            Assert.AreEqual("letter-landscape", picker.SelectedRatio?.Id, "The default turns to the landscape outline.");
            Assert.IsTrue(picker.DefaultCheckBox.IsChecked, "Either orientation of the default is the default.");
            StringAssert.Contains(picker.CurrentDefaultText.Text, "US Letter");
            Assert.AreEqual(AspectRatioDefaultChoice.UseSelected, picker.DefaultChoice);

            picker.DefaultCheckBox.IsChecked = false;
            Assert.AreEqual(AspectRatioDefaultChoice.AskEveryTime, picker.DefaultChoice);

            picker.RatioList.SelectedItem = picker.Rows.First(row => row.Title == "A4");
            Assert.IsFalse(picker.DefaultCheckBox.IsChecked);
            Assert.AreEqual(AspectRatioDefaultChoice.KeepCurrent, picker.DefaultChoice);
            picker.DefaultCheckBox.IsChecked = true;
            Assert.AreEqual(AspectRatioDefaultChoice.UseSelected, picker.DefaultChoice);

            Select(picker, AspectRatioRowKind.Measured);
            Assert.IsFalse(picker.DefaultCheckBox.IsEnabled, "A measured shape belongs to one photo.");
            Assert.AreEqual(AspectRatioDefaultChoice.KeepCurrent, picker.DefaultChoice);
        }, outline: LetterPage(portrait: false), defaultId: "letter-portrait");

        WithPicker(picker => StringAssert.Contains(picker.CurrentDefaultText.Text, "No default"));
    }

    [TestMethod]
    [DoNotParallelize]
    public void ACustomSizeIsSavedOnlyOnceNamed()
    {
        WithPicker(picker =>
        {
            Select(picker, AspectRatioRowKind.Custom);
            picker.SaveCustomRatioCheckBox.IsChecked = true;
            Assert.IsNull(picker.SelectedRatio);
            Assert.AreEqual(Visibility.Visible, picker.ValidationMessage.Visibility);

            picker.CustomNameInput.Text = "Artifact card";
            AspectRatioItem chosen = picker.SelectedRatio!;
            Assert.AreEqual("Artifact card", chosen.Text);
            Assert.AreEqual(chosen.Id, picker.SavedRatios.Single().Id, "The saved size and the applied one are the same.");
            Assert.IsTrue(picker.DefaultCheckBox.IsEnabled);

            picker.SaveCustomRatioCheckBox.IsChecked = false;
            Assert.IsEmpty(picker.SavedRatios);
            Assert.IsFalse(picker.DefaultCheckBox.IsEnabled);
        });
    }

    [TestMethod]
    [DoNotParallelize]
    public void SavedSizesDeleteFromTheirRowAndEnterAccepts()
    {
        AspectRatioItem card = AspectRatioItem.CreateCustom("Card", 86, 54, "mm");
        WithPicker(picker =>
        {
            StringAssert.Contains(picker.CurrentDefaultText.Text, "Card");
            AspectRatioRow saved = picker.Rows.Single(row => row.Kind == AspectRatioRowKind.Saved);
            Assert.IsTrue(saved.CanDelete);
            picker.RatioList.SelectedItem = saved;

            Press(picker.RatioList, Key.Delete);
            Assert.IsEmpty(picker.SavedRatios);
            Assert.IsFalse(picker.Rows.Any(row => row.Item?.Id == card.Id));
            StringAssert.Contains(picker.CurrentDefaultText.Text, "No default");

            int accepted = 0;
            picker.AcceptRequested += (_, _) => accepted++;
            picker.SelectRow(picker.Rows.First(row => row.Title == "Square"));
            Press(picker.RatioList, Key.Enter);
            Assert.AreEqual(1, accepted);
        }, saved: [card], defaultId: card.Id);
    }

    [TestMethod]
    [DoNotParallelize]
    public void ReopeningKeepsTheChosenOrientation()
    {
        AspectRatioItem landscape = AspectRatioItem.GetStandardAspectRatios().Single(item => item.Id == "letter-landscape");
        WithPicker(picker =>
        {
            Assert.AreEqual("letter-landscape", picker.SelectedRatio?.Id);
            Assert.AreEqual(Visibility.Visible, picker.OrientationWarning.Visibility);
        }, selected: landscape, outline: LetterPage());
    }

    [TestMethod]
    [DoNotParallelize]
    public void TheSelectedRowKeepsItsOwnTextColour()
    {
        WithPicker(picker =>
        {
            var row = picker.Rows.First(row => row.Title == "A4");
            picker.RatioList.SelectedItem = row;
            picker.UpdateLayout();
            var container = (ListBoxItem)picker.RatioList.ItemContainerGenerator.ContainerFromItem(row);

            Assert.AreSame(Application.Current.Resources["TextFillColorPrimaryBrush"], container.Foreground,
                "Selection must not swap the row onto an accent fill with unchanged text.");
            var fill = (Border)container.Template.FindName("Fill", container);
            Assert.IsLessThan((byte)0x40, ((SolidColorBrush)fill.Background).Color.A, "The selected fill is subtle.");
            Assert.AreEqual(Visibility.Visible, ((Border)container.Template.FindName("Indicator", container)).Visibility);
        });
    }

    [TestMethod]
    public void TheEditorTurnsASavedDefaultToMatchThePage()
    {
        using var scratch = new TestDirectory();
        // The test document is a landscape page; the default is a portrait card.
        WorkspaceImageWorkflowTests.WithEditor(scratch, WorkspaceImageWorkflowTests.CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            Assert.AreEqual("3 wide by 4 high", tab.Surface.AspectRatioSelectionDetail.Text);

            await shell.Run.ExecuteAsync("Perspective");
            await SettleAsync(tab.Surface);

            Assert.IsNull(shell.ShellDialogHost.Content, "A default means no question.");
            Assert.AreEqual("4 wide by 3 high", tab.Surface.AspectRatioSelectionDetail.Text);
        }, AspectRatioItem.CreateCustom("Card", 3, 4));
    }

    [TestMethod]
    public void EnterInThePickerAppliesTheChoiceAndRemembersIt()
    {
        using var scratch = new TestDirectory();
        WorkspaceImageWorkflowTests.WithEditor(scratch, WorkspaceImageWorkflowTests.CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            await shell.Run.ExecuteAsync("Perspective");
            await SettleAsync(tab.Surface);

            var choosing = shell.Run.ExecuteAsync("AspectRatio");
            await SettleAsync(tab.Surface);
            var dialog = (Wpf.Ui.Controls.ContentDialog)shell.ShellDialogHost.Content;
            var picker = (AspectRatioPicker)dialog.Content;
            Assert.IsNotNull(picker.Rows.FirstOrDefault(row => row.Kind == AspectRatioRowKind.Measured),
                "The picker measures the outline it was opened over.");

            picker.RatioList.SelectedItem = picker.Rows.First(row => row.Title == "A4");
            Press(picker.RatioList, Key.Enter);
            await choosing.WaitAsync(TimeSpan.FromSeconds(5));
            await SettleAsync(tab.Surface);

            Assert.IsNull(shell.ShellDialogHost.Content);
            Assert.AreEqual("A4 Landscape 297:210", tab.Surface.AspectRatioSelectionName.Text);
            Assert.AreEqual("a4-landscape", new AppSettingsService(scratch.Root).RecentAspectRatioIds.FirstOrDefault());
        }, AspectRatioItem.CreateCustom("Square", 1, 1));
    }

    [TestMethod]
    public void TheFirstPerspectiveAsksWithTheLikelySizeReadyForEnter()
    {
        using var scratch = new TestDirectory();
        // No default ratio: opening Perspective asks.
        WorkspaceImageWorkflowTests.WithEditor(scratch, WorkspaceImageWorkflowTests.CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            var opening = shell.Run.ExecuteAsync("Perspective");
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            while (shell.ShellDialogHost.Content is not Wpf.Ui.Controls.ContentDialog)
            {
                Assert.IsLessThan(TimeSpan.FromSeconds(10), deadline.Elapsed, "The ratio picker did not open.");
                await Task.Delay(20);
            }
            await SettleAsync(tab.Surface);
            var dialog = (Wpf.Ui.Controls.ContentDialog)shell.ShellDialogHost.Content;
            var picker = (AspectRatioPicker)dialog.Content;

            var selected = (AspectRatioRow)picker.RatioList.SelectedItem;
            Assert.AreEqual(AspectRatioRowKind.Suggested, selected?.Kind, "The landscape page's likely size is preselected.");
            Assert.IsTrue(dialog.IsPrimaryButtonEnabled);
            var container = (ListBoxItem)picker.RatioList.ItemContainerGenerator.ContainerFromItem(selected);
            var focused = FocusManager.GetFocusedElement(FocusManager.GetFocusScope(container));
            Assert.AreSame(container, focused, $"Enter should reach the selected size, not {focused}.");

            Press(container, Key.Enter);
            await opening.WaitAsync(TimeSpan.FromSeconds(5));
            await SettleAsync(tab.Surface);

            Assert.IsNull(shell.ShellDialogHost.Content);
            Assert.AreEqual(picker.SelectedRatio!.Text, tab.Surface.AspectRatioSelectionName.Text);
            Assert.IsLessThan(1.0, picker.SelectedRatio.RatioValue, "The page is landscape.");
            Assert.IsTrue(tab.Surface.ApplyTransformButton.IsEnabled);
        });
    }

    [TestMethod]
    [DoNotParallelize]
    public void KindsOfSizeYouDoNotUseStartClosedAndHeadingsOpenThem()
    {
        WithPicker(picker =>
        {
            AspectRatioRow documents = Header(picker, "Documents");
            AspectRatioRow prints = Header(picker, "Photo prints");
            AspectRatioRow print = picker.Rows.First(row => row.Title == "4 × 6 print");
            Assert.IsTrue(documents.IsExpanded);
            Assert.IsFalse(prints.IsExpanded);
            Assert.AreEqual("9", prints.Detail, "A closed group says how many sizes it holds.");
            Assert.AreEqual("Photo prints, collapsed, 9 sizes", prints.ToString());
            Assert.AreEqual(Visibility.Collapsed, Container(picker, print).Visibility);

            AspectRatioRow a4 = picker.Rows.First(row => row.Title == "A4");
            picker.RatioList.SelectedItem = a4;
            picker.RatioList.SelectedItem = prints;
            Assert.AreSame(a4, picker.RatioList.SelectedItem, "Arrowing onto a heading keeps the chosen size.");

            Press(Container(picker, prints), Key.Enter);
            picker.UpdateLayout();
            Assert.IsTrue(prints.IsExpanded);
            Assert.AreEqual(Visibility.Visible, Container(picker, print).Visibility);
            Assert.AreEqual("a4-portrait", picker.SelectedRatio?.Id);

            Press(Container(picker, prints), Key.Left);
            Assert.IsFalse(prints.IsExpanded);
            // Real input tunnels PreviewMouseDown; each element on the route raises its own left-button event.
            Container(picker, prints).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = Mouse.PreviewMouseDownEvent,
            });
            Assert.IsTrue(prints.IsExpanded, "Clicking a heading opens its group.");
            Assert.AreSame(a4, picker.RatioList.SelectedItem);
        });

        WithPicker(picker =>
        {
            Assert.IsTrue(Header(picker, "Whiteboards").IsExpanded, "A kind of size you used recently starts open.");
            Assert.IsFalse(Header(picker, "Cards").IsExpanded);
            Assert.AreEqual("120 × 180 cm board", picker.Rows.First(row => row.Item?.Id == "board-4x6-portrait").Title);
        }, recent: ["board-4x6-landscape"], regionUsesLetter: false);
    }

    [TestMethod]
    [DoNotParallelize]
    public void TheDetailsSayWhetherAChoiceSetsTheScale()
    {
        WithPicker(picker =>
        {
            picker.SelectRow(picker.Rows.First(row => row.Title == "Credit or ID card"));
            Assert.AreEqual("Also sets the measurement scale, in inches.", picker.ScaleNote.Text);
            Assert.AreEqual("2.125 × 3.37 in", picker.Rows.First(row => row.Title == "Credit or ID card").Detail,
                "Without an outline the list starts in portrait.");

            picker.SelectRow(picker.Rows.First(row => row.Title == "Widescreen"));
            Assert.AreEqual("Shape only: the measurement scale stays as it is.", picker.ScaleNote.Text);
        });

        WithPicker(picker =>
        {
            picker.SelectRow(picker.Rows.First(row => row.Title == "A4"));
            Assert.AreEqual("Turn on Crop & set scale to also measure in millimeters.", picker.ScaleNote.Text);
        }, cropAndScale: false);
    }

    private static AspectRatioRow Header(AspectRatioPicker picker, string group) =>
        picker.Rows.Single(row => row.IsHeader && row.Group == group);

    private static ListBoxItem Container(AspectRatioPicker picker, AspectRatioRow row) =>
        (ListBoxItem)picker.RatioList.ItemContainerGenerator.ContainerFromItem(row);

    private static void Select(AspectRatioPicker picker, AspectRatioRowKind kind) =>
        picker.SelectRow(picker.Rows.First(row => row.Kind == kind));

    private static void Press(UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target)!;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    private static Task SettleAsync(FrameworkElement element) =>
        element.Dispatcher.InvokeAsync(element.UpdateLayout, DispatcherPriority.ApplicationIdle).Task;

    private static void WithPicker(
        Action<AspectRatioPicker> test,
        AspectRatioItem? selected = null,
        string? defaultId = null,
        IEnumerable<AspectRatioItem>? saved = null,
        PerspectiveOutline? outline = null,
        double? originalRatio = null,
        bool regionUsesLetter = true,
        IReadOnlyCollection<string>? recent = null,
        bool cropAndScale = true)
    {
        WpfTestDispatcher.Run(() =>
        {
            AspectRatioPicker picker = new(AspectRatioItem.GetStandardAspectRatios(regionUsesLetter), saved ?? [], selected,
                defaultId, originalRatio, outline, recent ?? [], regionUsesLetter, cropAndScale);
            Window window = new() { Content = picker, Width = 820, Height = 620, ShowInTaskbar = false, ShowActivated = false };
            window.Show();
            try
            {
                window.UpdateLayout();
                test(picker);
            }
            finally
            {
                window.Close();
            }
            return Task.CompletedTask;
        });
    }
}
