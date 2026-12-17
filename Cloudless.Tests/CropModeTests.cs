using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class CropModeTests
{
    [Fact]
    public void ZoomAndCropModesPreserveExpectedSmartGuidance()
    {
        RunOnStaThread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            ThemeManager.ApplyThemeGlobalResources("Dark");
            bool originalDisableSmartZoom = Cloudless.Properties.Settings.Default.DisableSmartZoom;
            string originalDisplayMode = Cloudless.Properties.Settings.Default.DisplayMode;
            MainWindow? window = null;
            MainWindow? secondWindow = null;
            MainWindow? zoomWindow = null;
            MainWindow? cropResizeWindow = null;

            try
            {
                Cloudless.Properties.Settings.Default.DisableSmartZoom = true;
                window = CreateExplorationWindow();
                window.imageScaleTransform!.ScaleX = 1.75;
                window.imageScaleTransform.ScaleY = 1.75;
                window.imageTranslateTransform!.X = 37;
                window.imageTranslateTransform.Y = -24;

                InvokeZoom(window, new Point(window.ActualWidth / 2 + 80, window.ActualHeight / 2 + 45), 1.2);
                InvokePan(window, new Vector(12, -9));
                double expectedScaleX = window.imageScaleTransform.ScaleX;
                double expectedScaleY = window.imageScaleTransform.ScaleY;
                double expectedPanX = window.imageTranslateTransform.X;
                double expectedPanY = window.imageTranslateTransform.Y;

                InvokeCropMode(window, true);

                Assert.Equal(expectedScaleX, window.imageScaleTransform.ScaleX);
                Assert.Equal(expectedScaleY, window.imageScaleTransform.ScaleY);
                Assert.Equal(expectedPanX, window.imageTranslateTransform.X);
                Assert.Equal(expectedPanY, window.imageTranslateTransform.Y);

                window.Close();
                window = null;

                secondWindow = CreateExplorationWindow();
                secondWindow.imageScaleTransform!.ScaleX = 1.5;
                secondWindow.imageScaleTransform.ScaleY = 1.5;
                InvokeCropMode(secondWindow, true);

                InvokeZoom(secondWindow, new Point(secondWindow.ActualWidth / 2 + 70, secondWindow.ActualHeight / 2 - 35), 1.3);
                InvokePan(secondWindow, new Vector(-18, 11));

                expectedScaleX = secondWindow.imageScaleTransform.ScaleX;
                expectedScaleY = secondWindow.imageScaleTransform.ScaleY;
                expectedPanX = secondWindow.imageTranslateTransform!.X;
                expectedPanY = secondWindow.imageTranslateTransform.Y;
                Assert.NotEqual(1.5, expectedScaleX);
                Assert.NotEqual(0, expectedPanX);
                Assert.NotEqual(0, expectedPanY);

                InvokeCropMode(secondWindow, false);

                Assert.Equal(expectedScaleX, secondWindow.imageScaleTransform.ScaleX);
                Assert.Equal(expectedScaleY, secondWindow.imageScaleTransform.ScaleY);
                Assert.Equal(expectedPanX, secondWindow.imageTranslateTransform.X);
                Assert.Equal(expectedPanY, secondWindow.imageTranslateTransform.Y);

                Cloudless.Properties.Settings.Default.DisplayMode = "BestFit";
                Cloudless.Properties.Settings.Default.DisableSmartZoom = false;
                zoomWindow = CreateExplorationWindow();
                var zoomImage = GetImageDisplay(zoomWindow);
                zoomImage.Source = new WriteableBitmap(200, 100, 96, 96, PixelFormats.Bgra32, null);
                typeof(MainWindow).GetField("isExplorationMode", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(zoomWindow, false);
                zoomWindow.UpdateLayout();
                Vector expectedEntryScale = Cloudless.Models.ViewportGeometry.GetExplorationEntryScale(
                    new Size(200, 100),
                    new Size(zoomWindow.ActualWidth, zoomWindow.ActualHeight),
                    "BestFit");

                InvokeZoom(zoomWindow, new Point(zoomWindow.ActualWidth / 2, zoomWindow.ActualHeight / 2), 1.1);

                Assert.Equal(expectedEntryScale.X * 1.1, zoomWindow.imageScaleTransform!.ScaleX, 5);
                Assert.Equal(expectedEntryScale.Y * 1.1, zoomWindow.imageScaleTransform.ScaleY, 5);
                zoomWindow.Close();
                zoomWindow = null;

                Cloudless.Properties.Settings.Default.DisplayMode = originalDisplayMode;
                zoomWindow = CreateExplorationWindow();
                SetBitmapDimensions(zoomWindow, 800, 600);
                InvokeZoom(zoomWindow, new Point(0, 0), 20);

                var smartZoomImage = GetImageDisplay(zoomWindow);
                double maxTranslateX = Math.Max(0, (smartZoomImage.ActualWidth * 10 - zoomWindow.ActualWidth) / 2);
                double maxTranslateY = Math.Max(0, (smartZoomImage.ActualHeight * 10 - zoomWindow.ActualHeight) / 2);
                Assert.Equal(10, zoomWindow.imageScaleTransform!.ScaleX);
                Assert.Equal(10, zoomWindow.imageScaleTransform.ScaleY);
                Assert.InRange(zoomWindow.imageTranslateTransform!.X, -maxTranslateX, maxTranslateX);
                Assert.InRange(zoomWindow.imageTranslateTransform.Y, -maxTranslateY, maxTranslateY);
                zoomWindow.Close();

                Cloudless.Properties.Settings.Default.DisableSmartZoom = true;
                zoomWindow = CreateExplorationWindow();
                SetBitmapDimensions(zoomWindow, 800, 600);
                zoomWindow.imageTranslateTransform!.X = 1000;
                zoomWindow.imageTranslateTransform.Y = -1000;
                InvokeZoom(zoomWindow, new Point(zoomWindow.ActualWidth / 2, zoomWindow.ActualHeight / 2), 20);

                var unrestrictedZoomImage = GetImageDisplay(zoomWindow);
                maxTranslateX = (unrestrictedZoomImage.ActualWidth * 20 - zoomWindow.ActualWidth) / 2;
                maxTranslateY = (unrestrictedZoomImage.ActualHeight * 20 - zoomWindow.ActualHeight) / 2;
                Assert.Equal(20, zoomWindow.imageScaleTransform!.ScaleX);
                Assert.Equal(20, zoomWindow.imageScaleTransform.ScaleY);
                Assert.True(Math.Abs(zoomWindow.imageTranslateTransform.X) > maxTranslateX);
                Assert.True(Math.Abs(zoomWindow.imageTranslateTransform.Y) > maxTranslateY);
                zoomWindow.Close();
                zoomWindow = null;

                cropResizeWindow = CreateExplorationWindow();
                var cropImage = GetImageDisplay(cropResizeWindow);
                cropImage.Source = new WriteableBitmap(800, 600, 96, 96, PixelFormats.Bgra32, null);
                cropImage.Visibility = Visibility.Visible;
                cropImage.Width = double.NaN;
                cropImage.Height = double.NaN;
                cropResizeWindow.imageScaleTransform!.ScaleX = 1.75;
                cropResizeWindow.imageScaleTransform.ScaleY = 1.75;
                cropResizeWindow.UpdateLayout();

                InvokeCropMode(cropResizeWindow, true);
                double cropImageWidth = cropImage.ActualWidth;
                double cropImageHeight = cropImage.ActualHeight;
                double cropScaleX = cropResizeWindow.imageScaleTransform.ScaleX;
                double cropScaleY = cropResizeWindow.imageScaleTransform.ScaleY;

                cropResizeWindow.Width += 160;
                cropResizeWindow.Height += 100;
                cropResizeWindow.UpdateLayout();

                Assert.Equal(cropImageWidth, cropImage.ActualWidth, 5);
                Assert.Equal(cropImageHeight, cropImage.ActualHeight, 5);
                Assert.Equal(cropScaleX, cropResizeWindow.imageScaleTransform.ScaleX, 5);
                Assert.Equal(cropScaleY, cropResizeWindow.imageScaleTransform.ScaleY, 5);
            }
            finally
            {
                window?.Close();
                secondWindow?.Close();
                zoomWindow?.Close();
                cropResizeWindow?.Close();
                Cloudless.Properties.Settings.Default.DisableSmartZoom = originalDisableSmartZoom;
                Cloudless.Properties.Settings.Default.DisplayMode = originalDisplayMode;
                ThemeManager.ApplyThemeGlobalResources(string.Empty);
                app.Shutdown();
            }
        });
    }

    private static MainWindow CreateExplorationWindow()
    {
        var window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
        window.Show();
        window.UpdateLayout();
        typeof(MainWindow).GetField("isExplorationMode", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
        return window;
    }

    private static void SetBitmapDimensions(MainWindow window, int width, int height)
    {
        var image = GetImageDisplay(window);
        image.Source = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        image.Width = width;
        image.Height = height;
        window.UpdateLayout();
    }

    private static System.Windows.Controls.Image GetImageDisplay(MainWindow window) =>
        (System.Windows.Controls.Image)typeof(MainWindow)
            .GetField("ImageDisplay", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(window)!;

    private static void InvokeCropMode(MainWindow window, bool enabled)
    {
        var method = typeof(MainWindow).GetMethod("ToggleCropMode", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object? result = method.Invoke(window, new object?[] { (bool?)enabled, true });
        if (result is Task task)
            task.GetAwaiter().GetResult();
    }

    private static void InvokeZoom(MainWindow window, Point origin, double delta)
    {
        var method = typeof(MainWindow).GetMethod("Zoom", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object? result = method.Invoke(window, new object?[] { origin, (double?)delta, null });
        if (result is Task task)
            task.GetAwaiter().GetResult();
    }

    private static void InvokePan(MainWindow window, Vector delta)
    {
        var method = typeof(MainWindow).GetMethod("ClampTransformToIntuitiveBounds", BindingFlags.Instance | BindingFlags.NonPublic)!;
        method.Invoke(window, new object?[] { (Vector?)delta });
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
            throw new Xunit.Sdk.XunitException($"STA crop-mode test failed: {failure}");
    }
}
