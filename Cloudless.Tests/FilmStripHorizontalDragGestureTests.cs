using System.Windows;
using Xunit;

namespace Cloudless.Tests;

public sealed class FilmStripHorizontalDragGestureTests
{
    [Fact]
    public void StartsForHorizontalMovementPastThresholdAndReturnsScrollOffset()
    {
        var gesture = new FilmStripHorizontalDragGesture(minimumHorizontalDragDistance: 5);
        gesture.Begin(new Point(100, 50), startOffset: 80);

        Assert.False(gesture.TryUpdate(new Point(104, 50), leftButtonPressed: true, out _));
        Assert.False(gesture.TryUpdate(new Point(106, 112), leftButtonPressed: true, out _));
        Assert.False(gesture.IsDragging);

        Assert.True(gesture.TryUpdate(new Point(110, 52), leftButtonPressed: true, out double targetOffset));
        Assert.Equal(70, targetOffset);
        Assert.True(gesture.IsDragging);
        Assert.True(gesture.Complete());
        Assert.False(gesture.IsDragging);
    }

    [Fact]
    public void BelowThresholdMovementCompletesWithoutConsumingClick()
    {
        var gesture = new FilmStripHorizontalDragGesture(minimumHorizontalDragDistance: 5);
        gesture.Begin(new Point(20, 30), startOffset: 0);

        Assert.False(gesture.TryUpdate(new Point(23, 30), leftButtonPressed: true, out _));
        Assert.False(gesture.Complete());
    }
}
