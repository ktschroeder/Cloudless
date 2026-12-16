using System.Windows;
using System.Windows.Input;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Shapes;
using Xunit;

namespace Cloudless.Tests;

public sealed class MouseModeRadialWindowTests
{
    [Theory]
    [InlineData(0, -80, "Normal")]
    [InlineData(80, -80, "Exploration")]
    [InlineData(80, 40, "Selection")]
    [InlineData(0, 80, "Arrangement")]
    [InlineData(-80, 80, "Paging")]
    [InlineData(-80, -80, "Annotation")]
    [InlineData(80, 0, "Spotlight")]
    [InlineData(-80, 0, "Magnifier")]
    public void DragDirectionSelectsTheCorrespondingMouseMode(double offsetX, double offsetY, string expected)
    {
        Point anchor = new(200, 200);
        Point releasePosition = new(anchor.X + offsetX, anchor.Y + offsetY);

        CloudlessMouseMode? selected = MouseModeRadialWindow.GetModeAtScreenPosition(anchor, releasePosition);

        Assert.Equal(Enum.Parse<CloudlessMouseMode>(expected), selected);
    }

    [Theory]
    [InlineData(ModifierKeys.None)]
    [InlineData(ModifierKeys.Control)]
    public void ArrangementModeDoesNotPanImageOnLeftClick(ModifierKeys modifiers)
    {
        Assert.False(MainWindow.ShouldPanImageOnLeftMouseDown(CloudlessMouseMode.Arrangement, modifiers));
    }

    [Theory]
    [InlineData(ModifierKeys.None)]
    [InlineData(ModifierKeys.Control)]
    public void MagnifierModeDoesNotPanImageOnLeftClick(ModifierKeys modifiers)
    {
        Assert.False(MainWindow.ShouldPanImageOnLeftMouseDown(CloudlessMouseMode.Magnifier, modifiers));
    }

    [Theory]
    [InlineData(true, "Normal", true)]
    [InlineData(true, "Exploration", true)]
    [InlineData(true, "Selection", false)]
    [InlineData(true, "Paging", false)]
    [InlineData(true, "Arrangement", false)]
    [InlineData(true, "Annotation", false)]
    [InlineData(true, "Spotlight", false)]
    [InlineData(true, "Magnifier", false)]
    [InlineData(false, "Normal", false)]
    public void VideoClickPlaybackIsLimitedToConfiguredMouseModes(bool settingEnabled, string modeName, bool expected)
    {
        CloudlessMouseMode mode = Enum.Parse<CloudlessMouseMode>(modeName);

        Assert.Equal(expected, MainWindow.ShouldToggleVideoPlaybackOnClick(settingEnabled, mode));
    }

    [Theory]
    [InlineData("Normal", ModifierKeys.None, false)]
    [InlineData("Normal", ModifierKeys.Control, true)]
    [InlineData("Selection", ModifierKeys.None, false)]
    [InlineData("Selection", ModifierKeys.Control, true)]
    [InlineData("Paging", ModifierKeys.None, false)]
    [InlineData("Paging", ModifierKeys.Control, true)]
    [InlineData("Annotation", ModifierKeys.None, false)]
    [InlineData("Annotation", ModifierKeys.Control, true)]
    [InlineData("Spotlight", ModifierKeys.Control | ModifierKeys.Shift, false)]
    public void ControlPanBehaviorMatchesEachMouseMode(string modeName, ModifierKeys modifiers, bool expected)
    {
        CloudlessMouseMode mode = Enum.Parse<CloudlessMouseMode>(modeName);

        Assert.Equal(expected, MainWindow.ShouldPanImageOnLeftMouseDown(mode, modifiers));
    }

    [Theory]
    [InlineData(0, 0, 3, 3, 4, 4, false)]
    [InlineData(0, 0, 4, 0, 4, 4, true)]
    [InlineData(0, 0, 0, -4, 4, 4, true)]
    public void VideoClickDragThresholdDistinguishesClicksFromDrags(
        double startX,
        double startY,
        double currentX,
        double currentY,
        double horizontalThreshold,
        double verticalThreshold,
        bool expected)
    {
        Assert.Equal(expected, MainWindow.HasExceededVideoClickDragThreshold(
            new Point(startX, startY),
            new Point(currentX, currentY),
            horizontalThreshold,
            verticalThreshold));
    }

    [Theory]
    [InlineData(ModifierKeys.None, false)]
    [InlineData(ModifierKeys.Control, true)]
    public void SpotlightModePansOnlyWhenControlIsHeld(ModifierKeys modifiers, bool expected)
    {
        Assert.Equal(expected, MainWindow.ShouldPanImageOnLeftMouseDown(CloudlessMouseMode.Spotlight, modifiers));
    }

    [Fact]
    public void ReleasingInsideTheRadialDeadZoneCancelsSelection()
    {
        Point anchor = new(200, 200);

        CloudlessMouseMode? selected = MouseModeRadialWindow.GetModeAtScreenPosition(anchor, new Point(210, 210));

        Assert.Null(selected);
    }

    [Theory]
    [InlineData(Key.Left, -1, 0)]
    [InlineData(Key.A, -1, 0)]
    [InlineData(Key.Right, 1, 0)]
    [InlineData(Key.D, 1, 0)]
    [InlineData(Key.Up, 0, -1)]
    [InlineData(Key.W, 0, -1)]
    [InlineData(Key.Down, 0, 1)]
    [InlineData(Key.S, 0, 1)]
    public void PositionFromKeysMapsWASDAndArrowKeys(Key key, int expectedX, int expectedY)
    {
        Vector? delta = MainWindow.GetPositionFromKeysDelta(key);

        Assert.True(delta.HasValue);
        Assert.Equal(new Vector(expectedX, expectedY), delta.Value);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 20)]
    public void KeyboardNudgeMultiplierIncreasesWhileHeld(bool isRepeat, int expected)
    {
        Assert.Equal(expected, MainWindow.GetKeyboardNudgeMultiplier(isRepeat));
    }

    [Fact]
    public void AdjacentRadialSectorBordersAreParallelAcrossEachGap()
    {
        RunOnStaThread(() =>
        {
            MethodInfo createSectorPath = typeof(MouseModeRadialWindow).GetMethod(
                "CreateSectorPath",
                BindingFlags.NonPublic | BindingFlags.Static)!;
            var firstSector = (Path)createSectorPath.Invoke(null, new object[] { 0d, 0d, 0d })!;
            var adjacentSector = (Path)createSectorPath.Invoke(null, new object[] { 0d, 0d, 45d })!;
            var firstFigure = Assert.Single(((PathGeometry)firstSector.Data).Figures);
            var adjacentFigure = Assert.Single(((PathGeometry)adjacentSector.Data).Figures);

            Point firstOuter = ((ArcSegment)firstFigure.Segments[0]).Point;
            Point firstInner = ((LineSegment)firstFigure.Segments[1]).Point;
            Point adjacentOuter = adjacentFigure.StartPoint;
            Point adjacentInner = ((ArcSegment)adjacentFigure.Segments[2]).Point;
            Vector firstBorder = firstOuter - firstInner;
            Vector adjacentBorder = adjacentOuter - adjacentInner;

            Assert.InRange(Math.Abs(firstBorder.X * adjacentBorder.Y - firstBorder.Y * adjacentBorder.X), 0, 1e-8);
        });
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            throw new Xunit.Sdk.XunitException($"Radial sector geometry test failed: {failure}");
    }
}
