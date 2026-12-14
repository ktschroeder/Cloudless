using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class WindowPositioningTests
{
    [Fact]
    public void PositioningMethods_HandleWindowsWithoutNativeHandles()
    {
        RunOnStaThread(() =>
        {
            var window = new Window();
            var reference = new Window();
            Assert.Equal(IntPtr.Zero, new WindowInteropHelper(window).Handle);

            Assert.False(WindowPositioning.TryGetBounds(window, out Rect bounds));
            Assert.True(bounds.IsEmpty);
            Assert.False(WindowPositioning.AlignToWindow(window, reference));

            WindowPositioning.BringToTopWithoutActivation(window);
            WindowPositioning.SetPhysicalBounds(window, 10, 20, 300, 200);
            WindowPositioning.PositionNearCursor(window);

            Assert.True(double.IsNaN(window.Width));
            Assert.True(double.IsNaN(window.Height));
        });
    }

    [Fact]
    public void AlignToWindow_MatchesTheReferencePhysicalBounds()
    {
        RunOnStaThread(() =>
        {
            var reference = new Window
            {
                Width = 320,
                Height = 240,
                Left = 40,
                Top = 50,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            var target = new Window
            {
                Width = 100,
                Height = 100,
                Left = 400,
                Top = 400,
                WindowStartupLocation = WindowStartupLocation.Manual
            };

            try
            {
                reference.Show();
                target.Show();
                reference.UpdateLayout();
                target.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));

                Assert.True(WindowPositioning.TryGetBounds(reference, out Rect referenceBounds));
                Assert.True(WindowPositioning.AlignToWindow(target, reference));
                Assert.True(WindowPositioning.TryGetBounds(target, out Rect targetBounds));

                Assert.Equal(referenceBounds, targetBounds);
            }
            finally
            {
                target.Close();
                reference.Close();
            }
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
            throw new Xunit.Sdk.XunitException($"Window positioning test failed: {failure}");
    }
}
