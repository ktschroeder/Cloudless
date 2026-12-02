using System.Windows.Input;
using Xunit;

namespace Cloudless.Tests;

public sealed class ArrangementModeTests
{
    [Theory]
    [InlineData(true, false, "Arrangement", true, true)]
    [InlineData(false, false, "Arrangement", true, false)]
    [InlineData(true, true, "Exploration", false, true)]
    [InlineData(true, false, "Exploration", true, false)]
    [InlineData(true, false, "Arrangement", false, false)]
    public void TemporaryCollisionDragRequiresAnActiveDragAndCtrlOrArrangementRightHold(
        bool isDragging,
        bool controlDown,
        string modeName,
        bool rightButtonDown,
        bool expected)
    {
        var mode = Enum.Parse<CloudlessMouseMode>(modeName);
        Assert.Equal(expected, MainWindow.ShouldUseTemporaryCollisionDrag(isDragging, controlDown, mode, rightButtonDown));
    }

    [Theory]
    [InlineData(true, "Arrangement", false, false, true)]
    [InlineData(false, "Arrangement", true, true, true)]
    [InlineData(false, "Arrangement", false, false, false)]
    public void RightClickContextMenuIsSuppressedAfterCollisionChordEvenIfLeftDragAlreadyEnded(
        bool collisionGestureUsed,
        string modeName,
        bool isDragging,
        bool leftButtonDown,
        bool expected)
    {
        var mode = Enum.Parse<CloudlessMouseMode>(modeName);
        Assert.Equal(
            expected,
            MainWindow.ShouldSuppressArrangementRightClickContextMenu(collisionGestureUsed, mode, isDragging, leftButtonDown));
    }

    [Theory]
    [InlineData(ModifierKeys.None, 1.05)]
    [InlineData(ModifierKeys.Alt, 1.01)]
    [InlineData(ModifierKeys.Shift, 1.20)]
    [InlineData(ModifierKeys.Alt | ModifierKeys.Shift, 1.05)]
    [InlineData(ModifierKeys.Control | ModifierKeys.Alt, 1.01)]
    public void ScalePerNotchUsesFineAndCoarseModifiers(ModifierKeys modifiers, double expected)
    {
        Assert.Equal(expected, MainWindow.GetArrangementScalePerNotch(modifiers));
    }
}
