using MagickCrop.Controls;
using MagickCrop.Models;
using MagickCrop.Models.MeasurementControls;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MagickCrop.Tests;

[TestClass]
public sealed class MeasurementOverlayTests
{
    [TestMethod]
    public void AngleUsesAnOrientedReadoutAndRestoresTheReflexArc()
    {
        WpfTestDispatcher.Run(() =>
        {
            var angle = new AngleMeasurementControl();
            angle.MovePoint(0, new(90, 50));
            angle.MovePoint(1, new(50, 50));
            angle.MovePoint(2, new(50, 90));
            Assert.AreEqual($"{90:F1}\u00B0", angle.AngleTextBlock.Text);

            angle.MovePoint(2, new(50, 10));
            var restored = new AngleMeasurementControl();
            restored.FromDto(angle.ToDto());
            Assert.AreEqual($"{270:F1}\u00B0", restored.AngleTextBlock.Text);
            Assert.AreEqual(new Point(50, 10), restored.ToDto().Point3Position);
            var path = (PathGeometry)restored.AngleArc.Data;
            Assert.IsTrue(path.Figures.Single().Segments.OfType<ArcSegment>().Single().IsLargeArc);
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    public void ConstructionReadoutIsCentredAboveItsFirstPoint()
    {
        // The readout takes clicks (it has a tooltip and context menu), so where it lands decides
        // which canvas clicks it swallows. It must sit above the point, not below and to its right.
        WpfTestDispatcher.Run(() =>
        {
            var overlay = new ConstructionOverlayControl();
            Point point = new(400, 300);
            overlay.AddPoint(point);
            overlay.Measure(new Size(1000, 800));
            overlay.Arrange(new Rect(0, 0, 1000, 800));
            overlay.UpdateLayout();

            var label = overlay.MeasurementText;
            Assert.AreEqual(Visibility.Visible, label.Visibility);
            Assert.IsGreaterThan(0d, label.ActualWidth);
            AssertAbove(label, point, scale: 1);

            // Zoomed out, the label is counter-scaled about its centre and so grows on the canvas.
            overlay.UpdateVisualScale(2.5);
            overlay.UpdateLayout();
            AssertAbove(label, point, scale: 2.5);
            return Task.CompletedTask;
        });

        static void AssertAbove(FrameworkElement label, Point point, double scale)
        {
            double left = Canvas.GetLeft(label), top = Canvas.GetTop(label);
            double centreY = top + (label.ActualHeight / 2);
            Assert.AreEqual(point.X, left + (label.ActualWidth / 2), 1, $"Readout is centred on the point at {scale}x.");
            Assert.AreEqual(point.Y - (10 * scale), centreY + (label.ActualHeight * scale / 2), 1,
                $"Readout's visible bottom sits a fixed gap above the point at {scale}x.");
        }
    }

    [TestMethod]
    public void CircleRecalculatesRadiusCircumferenceAndAreaForTheNewScale()
    {
        WpfTestDispatcher.Run(() =>
        {
            var circle = new CircleMeasurementControl();
            circle.FromDto(new CircleMeasurementControlDto
            {
                Center = new(25, 30),
                EdgePoint = new(31, 38),
                ScaleFactor = 0.5,
                Units = "mm",
                StrokeColor = "#AA0077"
            });
            Assert.AreEqual(20d, circle.MeasurementCircle.Width);
            Assert.AreEqual($"r: {5:N2} mm, C: {10 * Math.PI:N2} mm, A: {25 * Math.PI:N2} mm\u00B2",
                circle.CircleTextBlock.Text);
            circle.ScaleFactor = 0.25;
            circle.Units = "in";
            Assert.AreEqual($"r: {2.5:N2} in, C: {5 * Math.PI:N2} in, A: {6.25 * Math.PI:N2} in\u00B2",
                circle.CircleTextBlock.Text);
            Assert.AreEqual(20d, circle.MeasurementCircle.Width, "Calibration must not move the outline.");
            Assert.AreEqual("#FFAA0077", circle.ToDto().StrokeColor);
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    public void RectangleRemainsValidWhenAHandleCrossesBothAxes()
    {
        WpfTestDispatcher.Run(() =>
        {
            var rectangle = new RectangleMeasurementControl { ScaleFactor = 0.5, Units = "mm" };
            rectangle.MovePoint(0, new(70, 50));
            rectangle.MovePoint(1, new(30, 30));

            Assert.AreEqual(30d, Canvas.GetLeft(rectangle.MeasurementRectangle));
            Assert.AreEqual(30d, Canvas.GetTop(rectangle.MeasurementRectangle));
            Assert.AreEqual($"{20:N2} \u00D7 {10:N2} mm (A: {200:N2} mm\u00B2)", rectangle.RectangleTextBlock.Text);
            var restored = new RectangleMeasurementControl();
            restored.FromDto(rectangle.ToDto());
            Assert.AreEqual(rectangle.RectangleTextBlock.Text, restored.RectangleTextBlock.Text);
            Assert.AreEqual(new Point(70, 50), restored.ToDto().TopLeft, "The original handle remains editable.");
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    public void PolygonClosesWithoutDuplicatingTheFirstVertexAndPersistsTheCalibratedReadout()
    {
        WpfTestDispatcher.Run(() =>
        {
            var polygon = new PolygonMeasurementControl { ScaleFactor = 0.5, Units = "mm" };
            polygon.AddVertex(new(40, 40));
            polygon.AddVertex(new(80, 40));
            polygon.UpdatePreviewLine(new(40, 70));
            polygon.ClosePolygon();
            Assert.IsFalse(polygon.IsClosed);
            Assert.AreEqual(Visibility.Visible, polygon.PreviewLine.Visibility);

            polygon.AddVertex(new(40, 70));
            polygon.AddVertex(new(40, 40));
            Assert.IsTrue(polygon.IsClosed);
            Assert.AreEqual(Visibility.Collapsed, polygon.PreviewLine.Visibility);
            Assert.Contains($"{60:N2} mm", polygon.PolygonTextBlock.Text);
            Assert.Contains($"{150:N2} mm\u00B2", polygon.PolygonTextBlock.Text);
            var restored = new PolygonMeasurementControl();
            restored.FromDto(polygon.ToDto());
            Assert.HasCount(3, restored.ToDto().Vertices);
            Assert.AreEqual(polygon.PolygonTextBlock.Text, restored.PolygonTextBlock.Text);
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    public void GuidesKeepTheirAnchorsAndStylingWhenTheImageResizes()
    {
        WpfTestDispatcher.Run(() =>
        {
            var horizontal = new HorizontalLineControl();
            horizontal.Initialize(400, 200, 36);
            horizontal.FromDto(new HorizontalLineControlDto { Position = 48, StrokeColor = "#FF00AA", StrokeThickness = 4 });
            horizontal.Resize(800);
            Assert.AreEqual((0d, 48d, 800d, 48d), (horizontal.HorizontalLine.X1, horizontal.HorizontalLine.Y1,
                horizontal.HorizontalLine.X2, horizontal.HorizontalLine.Y2));
            Assert.AreEqual(4d, horizontal.ToDto().StrokeThickness);
            Assert.AreEqual("#FFFF00AA", horizontal.ToDto().StrokeColor);

            var vertical = new VerticalLineControl();
            vertical.Initialize(400, 200, 36);
            vertical.FromDto(new VerticalLineControlDto { Position = 64, StrokeColor = "#448800", StrokeThickness = 5 });
            vertical.Resize(500);
            Assert.AreEqual((64d, 0d, 64d, 500d), (vertical.VerticalLine.X1, vertical.VerticalLine.Y1,
                vertical.VerticalLine.X2, vertical.VerticalLine.Y2));
            Assert.AreEqual(5d, vertical.ToDto().StrokeThickness);
            Assert.AreEqual("#FF448800", vertical.ToDto().StrokeColor);
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    public void MarkupShapeUsesTheCorrectGeometryAfterChangingTypeAndReloading()
    {
        WpfTestDispatcher.Run(() =>
        {
            var shape = new MarkupShapeControl
            {
                ShapeType = MarkupShapeType.Arrow,
                StrokeColor = Colors.Purple,
                StrokeThickness = 4
            };
            shape.MovePoint(0, new(70, 40));
            shape.MovePoint(1, new(20, 10));
            var restored = new MarkupShapeControl();
            restored.FromDto(shape.ToDto());
            Assert.AreEqual(Visibility.Visible, restored.ArrowHead.Visibility);
            Assert.AreEqual(new Point(20, 10), restored.ArrowHead.Points[0]);
            Assert.AreEqual(4d, restored.ShapeLine.StrokeThickness);

            restored.ShapeType = MarkupShapeType.Ellipse;
            Assert.AreEqual(Visibility.Collapsed, restored.ArrowHead.Visibility);
            Assert.AreEqual(Visibility.Visible, restored.ShapeEllipse.Visibility);
            Assert.AreEqual((20d, 10d, 50d, 30d), (Canvas.GetLeft(restored.ShapeEllipse), Canvas.GetTop(restored.ShapeEllipse),
                restored.ShapeEllipse.Width, restored.ShapeEllipse.Height));
            Assert.AreEqual(Colors.Purple, ((SolidColorBrush)restored.ShapeEllipse.Stroke).Color);
            return Task.CompletedTask;
        });
    }
}
