using System.Windows;
using Xunit;

namespace Cloudless.Tests;

public sealed class GalleryVerticalDragGestureTests
{
    [Fact]
    public void StartsForVerticalMovementPastThresholdAndReturnsScrollOffset()
    {
        var gesture = new GalleryVerticalDragGesture(minimumVerticalDragDistance: 5);
        gesture.Begin(new Point(100, 50), startOffset: 80);

        Assert.False(gesture.TryUpdate(new Point(100, 54), leftButtonPressed: true, out _));
        Assert.False(gesture.TryUpdate(new Point(110, 53), leftButtonPressed: true, out _));

        Assert.True(gesture.TryUpdate(new Point(110, 56), leftButtonPressed: true, out double targetOffset));
        Assert.Equal(74, targetOffset);
        Assert.True(gesture.IsDragging);
        Assert.True(gesture.Complete());
        Assert.False(gesture.IsDragging);
    }

    [Fact]
    public void BelowThresholdMovementCompletesWithoutConsumingClick()
    {
        var gesture = new GalleryVerticalDragGesture(minimumVerticalDragDistance: 5);
        gesture.Begin(new Point(20, 30), startOffset: 0);

        Assert.False(gesture.TryUpdate(new Point(23, 32), leftButtonPressed: true, out _));
        Assert.False(gesture.Complete());
    }
}
