using MagickCrop.Controls;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;

namespace MagickCrop.Tests;

[TestClass]
public class UndoRedoTests
{
    private sealed class FakeUndoRedoItem : UndoRedoItem
    {
        public int UndoCalls { get; private set; }
        public int RedoCalls { get; private set; }
        public string UndoResult { get; set; } = string.Empty;
        public string RedoResult { get; set; } = string.Empty;

        public override string Undo()
        {
            UndoCalls++;
            return UndoResult;
        }

        public override string Redo()
        {
            RedoCalls++;
            return RedoResult;
        }
    }

    [TestMethod]
    public void NewUndoRedo_HasNothingToUndoOrRedo()
    {
        UndoRedo undoRedo = new();

        Assert.IsFalse(undoRedo.CanUndo);
        Assert.IsFalse(undoRedo.CanRedo);
    }

    [TestMethod]
    public void AddUndo_MakesCanUndoTrueAndCanRedoFalse()
    {
        UndoRedo undoRedo = new();

        undoRedo.AddUndo(new FakeUndoRedoItem());

        Assert.IsTrue(undoRedo.CanUndo);
        Assert.IsFalse(undoRedo.CanRedo);
    }

    [TestMethod]
    public void Undo_InvokesItemUndoAndMovesItToRedoStack()
    {
        UndoRedo undoRedo = new();
        FakeUndoRedoItem item = new() { UndoResult = "previous.png" };
        undoRedo.AddUndo(item);

        string result = undoRedo.Undo();

        Assert.AreEqual("previous.png", result);
        Assert.AreEqual(1, item.UndoCalls);
        Assert.IsFalse(undoRedo.CanUndo);
        Assert.IsTrue(undoRedo.CanRedo);
    }

    [TestMethod]
    public void Redo_AfterUndo_InvokesItemRedoAndMovesItBackToUndoStack()
    {
        UndoRedo undoRedo = new();
        FakeUndoRedoItem item = new() { RedoResult = "next.png" };
        undoRedo.AddUndo(item);
        undoRedo.Undo();

        string result = undoRedo.Redo();

        Assert.AreEqual("next.png", result);
        Assert.AreEqual(1, item.RedoCalls);
        Assert.IsTrue(undoRedo.CanUndo);
        Assert.IsFalse(undoRedo.CanRedo);
    }

    [TestMethod]
    public void Undo_WithEmptyStack_ReturnsEmptyStringAndDoesNotThrow()
    {
        UndoRedo undoRedo = new();

        string result = undoRedo.Undo();

        Assert.AreEqual(string.Empty, result);
    }

    [TestMethod]
    public void Redo_WithEmptyStack_ReturnsEmptyStringAndDoesNotThrow()
    {
        UndoRedo undoRedo = new();

        string result = undoRedo.Redo();

        Assert.AreEqual(string.Empty, result);
    }

    [TestMethod]
    public void AddUndo_AfterAnUndo_ClearsTheRedoStack()
    {
        UndoRedo undoRedo = new();
        undoRedo.AddUndo(new FakeUndoRedoItem());
        undoRedo.Undo();
        Assert.IsTrue(undoRedo.CanRedo);

        undoRedo.AddUndo(new FakeUndoRedoItem());

        Assert.IsFalse(undoRedo.CanRedo);
    }

    [TestMethod]
    public void LegacyGroupMoveRestoresEverySelectedLayerTogether()
    {
        WpfTestDispatcher.Run(() =>
        {
            var history = new UndoRedo();
            Stroke selected = MakeStroke(50, 30);
            Stroke unselected = MakeStroke(10, 10);
            var shape = new MarkupShapeControl();
            shape.MovePoint(0, new(50, 60));
            shape.MovePoint(1, new(80, 95));
            var caption = new MarkupTextControl { MarkupText = "Check here" };
            Canvas.SetLeft(caption, 90);
            Canvas.SetTop(caption, 70);
            history.AddUndo(new MarkupGroupMovedItem([selected], [shape], [caption], 20, -10));

            Assert.AreEqual(string.Empty, history.Undo(), "A markup edit must not change the image path.");
            Assert.AreEqual(new Point(30, 40), selected.StylusPoints[0].ToPoint());
            Assert.AreEqual((new Point(30, 70), new Point(60, 105)), shape.GetPoints());
            Assert.AreEqual((70d, 80d), (Canvas.GetLeft(caption), Canvas.GetTop(caption)));
            Assert.AreEqual(new Point(10, 10), unselected.StylusPoints[0].ToPoint());

            history.Redo();
            Assert.AreEqual(new Point(50, 30), selected.StylusPoints[0].ToPoint());
            Assert.AreEqual((new Point(50, 60), new Point(80, 95)), shape.GetPoints());
            Assert.AreEqual((90d, 70d), (Canvas.GetLeft(caption), Canvas.GetTop(caption)));
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    public void LegacyClearRestoresInkAndEditableMarkupWithoutRemovingMeasurements()
    {
        WpfTestDispatcher.Run(() =>
        {
            var history = new UndoRedo();
            var canvas = new Canvas();
            var ink = new InkCanvas();
            var measurement = new DistanceMeasurementControl();
            canvas.Children.Add(measurement);
            var arrow = new MarkupShapeControl();
            var caption = new MarkupTextControl { MarkupText = "Keep this note" };
            var stroke = MakeStroke(45, 50);
            ObservableCollection<MarkupShapeControl> shapes = [];
            ObservableCollection<MarkupTextControl> texts = [];
            int attached = 0;
            history.AddUndo(new MarkupClearedItem([arrow], [caption], [stroke],
                shapes, texts, canvas, ink, () => attached++, () => attached--));

            history.Undo();
            Assert.AreSame(arrow, shapes.Single());
            Assert.AreSame(caption, texts.Single());
            Assert.AreEqual("Keep this note", texts.Single().MarkupText);
            Assert.HasCount(3, canvas.Children);
            Assert.AreSame(stroke, ink.Strokes.Single());
            Assert.AreEqual(1, attached);

            history.Redo();
            Assert.IsEmpty(shapes);
            Assert.IsEmpty(texts);
            Assert.IsEmpty(ink.Strokes);
            Assert.AreSame(measurement, canvas.Children[0]);
            Assert.HasCount(1, canvas.Children);
            Assert.AreEqual(0, attached);
            return Task.CompletedTask;
        });
    }

    private static Stroke MakeStroke(double x, double y) =>
        new(new StylusPointCollection([new StylusPoint(x, y), new StylusPoint(x + 10, y + 15)]));
}
