using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class FilmStripCurrentImageIndicatorTests
{
    [Fact]
    public void ThumbnailAndOptionsScrollMethodsClampOffsetsToScrollableRange()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            Window? window = null;
            try
            {
                var control = new FilmStripControl();
                window = new Window { Content = control, Width = 260, Height = 180 };
                window.Show();

                var thumbnailPanel = GetField<StackPanel>(control, "PART_Panel");
                thumbnailPanel.Children.Add(new Border { Width = 1200, Height = 90 });
                var optionsPanel = GetField<StackPanel>(control, "PART_OptionsPanel");
                optionsPanel.Children.Add(new Border { Width = 1200, Height = 24 });
                window.UpdateLayout();

                var thumbnailScroller = GetField<ScrollViewer>(control, "PART_ScrollViewer");
                var optionsScroller = GetField<ScrollViewer>(control, "PART_OptionsScrollViewer");
                Assert.True(thumbnailScroller.ScrollableWidth > 100);
                Assert.True(optionsScroller.ScrollableWidth > 100);

                control.ScrollByOffset(100);
                window.UpdateLayout();
                Assert.Equal(100, thumbnailScroller.HorizontalOffset, 1);

                control.ScrollByOffset(double.MaxValue);
                window.UpdateLayout();
                Assert.Equal(thumbnailScroller.ScrollableWidth, thumbnailScroller.HorizontalOffset, 1);

                control.ScrollByOffset(double.MinValue);
                window.UpdateLayout();
                Assert.Equal(0, thumbnailScroller.HorizontalOffset, 1);

                control.ScrollOptionsByOffset(100);
                window.UpdateLayout();
                Assert.Equal(100, optionsScroller.HorizontalOffset, 1);

                control.ScrollOptionsByOffset(double.MaxValue);
                window.UpdateLayout();
                Assert.Equal(optionsScroller.ScrollableWidth, optionsScroller.HorizontalOffset, 1);

                control.ScrollOptionsByOffset(double.MinValue);
                window.UpdateLayout();
                Assert.Equal(0, optionsScroller.HorizontalOffset, 1);
            }
            finally
            {
                window?.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void CurrentImageOutlineSurvivesSelectionAndDrawsAboveBookmarkIndicator()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            Window? window = null;
            try
            {
                var control = new FilmStripControl();
                window = new Window { Content = control, Width = 800, Height = 160 };
                window.Show();
                window.UpdateLayout();

                string firstPath = Path.Combine(AppContext.BaseDirectory, "TestAssets", "img1-landscape.jpg");
                string secondPath = Path.Combine(AppContext.BaseDirectory, "TestAssets", "img2-portrait.jpg");
                WaitForDispatcherTask(control.PopulateAsync(new[] { firstPath, secondPath }, 0, null, currentImagePath: firstPath));
                window.UpdateLayout();

                var panel = GetField<StackPanel>(control, "PART_Panel");
                var firstThumbnail = Assert.IsType<Border>(panel.Children[0]);
                var secondThumbnail = Assert.IsType<Border>(panel.Children[1]);
                var outline = GetField<Dictionary<Border, Border>>(control, "_thumbnailOutlines")[firstThumbnail];
                var secondOutline = GetField<Dictionary<Border, Border>>(control, "_thumbnailOutlines")[secondThumbnail];
                var outerGrid = Assert.IsType<Grid>(firstThumbnail.Child);
                var contentGrid = Assert.Single(outerGrid.Children.OfType<Grid>());
                var bookmarkIndicator = Assert.Single(contentGrid.Children.OfType<System.Windows.Shapes.Path>());
                var scrollViewer = GetField<ScrollViewer>(control, "PART_ScrollViewer");

                AssertOutlineIsGold(outline);
                AssertOutlineIsOpaque(secondOutline);
                Assert.True(Math.Abs(firstThumbnail.ActualWidth - outline.ActualWidth) < 1,
                    $"Thumbnail/outline widths: {firstThumbnail.ActualWidth}/{outline.ActualWidth}; grid: {outerGrid.ActualWidth}.");
                Assert.True(Math.Abs(firstThumbnail.ActualHeight - outline.ActualHeight) < 1,
                    $"Thumbnail/outline heights: {firstThumbnail.ActualHeight}/{outline.ActualHeight}; grid: {outerGrid.ActualHeight}.");
                Rect outlineBounds = outline.TransformToAncestor(firstThumbnail)
                    .TransformBounds(new Rect(outline.RenderSize));
                var thumbnailImage = Assert.Single(contentGrid.Children.OfType<Image>());
                Rect imageBounds = thumbnailImage.TransformToAncestor(firstThumbnail)
                    .TransformBounds(new Rect(thumbnailImage.RenderSize));
                Assert.True(
                    Math.Abs(outlineBounds.Left - imageBounds.Left + 3) < 1 && Math.Abs(outlineBounds.Top - imageBounds.Top + 3) < 1 &&
                    Math.Abs(outlineBounds.Right - imageBounds.Right - 3) < 1 &&
                    Math.Abs(outlineBounds.Bottom - imageBounds.Bottom - 3) < 1,
                    $"Outline bounds {outlineBounds}; image bounds {imageBounds}; thumbnail size {firstThumbnail.ActualWidth}x{firstThumbnail.ActualHeight}.");
                Assert.True(outerGrid.Children.IndexOf(outline) > outerGrid.Children.IndexOf(contentGrid));
                Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(firstThumbnail.Background).Color);
                Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(outline.Background).Color);
                Assert.True(firstThumbnail.ActualHeight + firstThumbnail.Margin.Top + firstThumbnail.Margin.Bottom <= scrollViewer.ActualHeight + 1);

                var selectFile = typeof(FilmStripControl).GetMethod("SelectFile", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.NotNull(selectFile);
                selectFile!.Invoke(control, new object[] { secondPath, System.Windows.Input.ModifierKeys.None });

                AssertOutlineIsGold(outline);
                AssertOutlineIsOpaque(secondOutline);

                double initialOutlineHeight = outline.ActualHeight;
                window.Height = 260;
                window.UpdateLayout();
                control.AdjustThumbnailSizes();
                window.UpdateLayout();

                Assert.True(outline.ActualHeight > initialOutlineHeight);
                Assert.Equal(firstThumbnail.ActualWidth, outline.ActualWidth, 1);
                Assert.Equal(firstThumbnail.ActualHeight, outline.ActualHeight, 1);
                AssertOutlineIsGold(outline);
            }
            finally
            {
                window?.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static void AssertOutlineIsGold(Border outline)
    {
        var brush = Assert.IsType<SolidColorBrush>(outline.BorderBrush);
        Assert.Equal(Color.FromRgb(255, 196, 0), brush.Color);
    }

    private static void AssertOutlineIsOpaque(Border outline)
    {
        var brush = Assert.IsType<SolidColorBrush>(outline.BorderBrush);
        Assert.Equal(byte.MaxValue, brush.Color.A);
    }

    private static T GetField<T>(object instance, string name)
    {
        System.Reflection.FieldInfo field = instance.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
            ?? throw new InvalidOperationException($"Field '{name}' was not found.");
        return (T)field.GetValue(instance)!;
    }

    private static void WaitForDispatcherTask(Task task)
    {
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        if (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            var timeout = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(30) };
            timeout.Tick += (_, _) => frame.Continue = false;
            task.ContinueWith(_ => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)), TaskScheduler.Default);
            timeout.Start();
            Dispatcher.PushFrame(frame);
            timeout.Stop();
        }

        if (!task.IsCompleted)
            throw new TimeoutException("Timed out waiting to populate the filmstrip.");
        task.GetAwaiter().GetResult();
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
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
            throw new Xunit.Sdk.XunitException($"Filmstrip current-image indicator test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
