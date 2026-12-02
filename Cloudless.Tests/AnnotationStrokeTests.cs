using System.Windows;
using System.Windows.Input;
using Xunit;

namespace Cloudless.Tests;

public sealed class AnnotationStrokeTests
{
    [Fact]
    public void LeavesFreehandSamplesUnchangedWithoutControl()
    {
        Point[] samples = { new(1, 2), new(4, 6), new(10, 12) };

        Assert.Equal(samples, AnnotationOverlayWindow.GetAnnotationStrokePoints(samples, ModifierKeys.None));
    }

    [Fact]
    public void ControlReducesStrokeToOneLineSegment()
    {
        Point[] samples = { new(1, 2), new(4, 6), new(10, 12) };

        Assert.Equal(
            new[] { new Point(1, 2), new Point(10, 12) },
            AnnotationOverlayWindow.GetAnnotationStrokePoints(samples, ModifierKeys.Control));
    }

    [Theory]
    [InlineData(10, 6, 10, 2)]
    [InlineData(4, 11, 1, 11)]
    public void ControlShiftConstrainsToNearestAxis(double cursorX, double cursorY, double expectedX, double expectedY)
    {
        Point[] samples = { new(1, 2), new(cursorX, cursorY) };

        Assert.Equal(
            new[] { new Point(1, 2), new Point(expectedX, expectedY) },
            AnnotationOverlayWindow.GetAnnotationStrokePoints(samples, ModifierKeys.Control | ModifierKeys.Shift));
    }
}
