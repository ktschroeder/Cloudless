using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class AnnotationControlWindowTests
{
    [Fact]
    public void SwitchingOutOfAnnotationModeHidesOverlayAndClosesItsControls()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            MainWindow? owner = null;
            AnnotationControlWindow? controls = null;
            try
            {
                GlobalMouseModeManager.Reset();
                owner = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                owner.Show();
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Annotation);

                var overlay = (AnnotationOverlayWindow)typeof(MainWindow)
                    .GetField("_annotationOverlayWindow", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(owner)!;
                Assert.True(overlay.IsVisible);

                controls = new AnnotationControlWindow(owner, overlay);
                typeof(MainWindow).GetField("_annotationControlWindow", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(owner, controls);
                controls.Show();

                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Exploration);

                Assert.False(overlay.IsVisible);
                Assert.False(controls.IsVisible);
                Assert.Null(typeof(MainWindow).GetField("_annotationControlWindow", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(owner));
            }
            finally
            {
                GlobalMouseModeManager.Reset();
                foreach (Window window in app.Windows.OfType<Window>().ToArray())
                    window.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void ColorAndSizeControlsKeepTheLivePreviewInSyncWithAnnotationSettings()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            MainWindow? owner = null;
            AnnotationOverlayWindow? overlay = null;
            AnnotationControlWindow? controls = null;
            try
            {
                owner = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                owner.Show();
                overlay = new AnnotationOverlayWindow(owner);
                overlay.SetColor(Colors.Green);
                overlay.SetStrokeSize(12);
                controls = new AnnotationControlWindow(owner, overlay);
                controls.Show();
                controls.UpdateLayout();

                var colorButtons = (Dictionary<Color, Button>)typeof(AnnotationControlWindow)
                    .GetField("_colorButtons", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(controls)!;
                var preview = (Ellipse)typeof(AnnotationControlWindow)
                    .GetField("_sizePreview", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(controls)!;
                var initialIndicator = Assert.IsType<TextBlock>(colorButtons[Colors.Green].Content);
                Assert.Contains(Colors.Orange, colorButtons.Keys);
                Assert.Contains(Colors.Purple, colorButtons.Keys);
                Assert.Contains(Colors.HotPink, colorButtons.Keys);
                Assert.Contains(Colors.SaddleBrown, colorButtons.Keys);
                Assert.Equal(Visibility.Visible, initialIndicator.Visibility);
                Assert.Equal(12, preview.Width);
                Assert.Equal(Colors.Green, Assert.IsType<SolidColorBrush>(preview.Fill).Color);

                colorButtons[Colors.HotPink].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, colorButtons[Colors.HotPink]));

                Assert.Equal(Colors.HotPink, overlay.StrokeColor);
                Assert.Equal(Colors.HotPink, Assert.IsType<SolidColorBrush>(preview.Fill).Color);
                Assert.Equal(Visibility.Collapsed, initialIndicator.Visibility);
                Assert.Equal(Visibility.Visible, Assert.IsType<TextBlock>(colorButtons[Colors.HotPink].Content).Visibility);

                var sizeSlider = FindVisualChildren<Slider>(controls).Single();
                sizeSlider.Value = 24;

                Assert.Equal(24, overlay.StrokeSize);
                Assert.Equal(24, preview.Width);
                Assert.Equal(24, preview.Height);
            }
            finally
            {
                controls?.Close();
                overlay?.Close();
                owner?.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void UndoRedoButtonsTrackHistoryAndApplyTheirActions()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            MainWindow? owner = null;
            AnnotationOverlayWindow? overlay = null;
            AnnotationControlWindow? controls = null;
            try
            {
                owner = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                owner.Show();
                overlay = new AnnotationOverlayWindow(owner);
                overlay.SetAnnotationMode(true);
                controls = new AnnotationControlWindow(owner, overlay);
                controls.Show();
                controls.UpdateLayout();

                var undoButton = FindVisualChildren<Button>(controls).Single(button => button.Content?.ToString() == "Undo");
                var redoButton = FindVisualChildren<Button>(controls).Single(button => button.Content?.ToString() == "Redo");
                var clearButton = FindVisualChildren<Button>(controls).Single(button => button.Content?.ToString() == "Clear");
                var closeButton = FindVisualChildren<Button>(controls).Single(button => button.Content?.ToString() == "Close");
                var editActions = Assert.IsType<StackPanel>(VisualTreeHelper.GetParent(undoButton));
                Assert.Same(editActions, VisualTreeHelper.GetParent(redoButton));
                Assert.Same(editActions, VisualTreeHelper.GetParent(clearButton));
                Assert.Equal(HorizontalAlignment.Left, editActions.HorizontalAlignment);
                Assert.Equal(1, Grid.GetColumn(closeButton));
                Assert.Equal(HorizontalAlignment.Right, closeButton.HorizontalAlignment);
                var strokes = (System.Collections.ICollection)typeof(AnnotationOverlayWindow)
                    .GetField("_strokes", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(overlay)!;
                Assert.False(undoButton.IsEnabled);
                Assert.False(redoButton.IsEnabled);

                overlay.BeginAnnotationInput(new Point(10, 10));
                overlay.ContinueAnnotationInput(new Point(20, 20));
                overlay.EndAnnotationInput();

                Assert.Single((System.Collections.IEnumerable)strokes);
                Assert.True(undoButton.IsEnabled);
                Assert.False(redoButton.IsEnabled);

                undoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, undoButton));

                Assert.Empty((System.Collections.IEnumerable)strokes);
                Assert.False(undoButton.IsEnabled);
                Assert.True(redoButton.IsEnabled);

                redoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, redoButton));

                Assert.Single((System.Collections.IEnumerable)strokes);
                Assert.True(undoButton.IsEnabled);
                Assert.False(redoButton.IsEnabled);
            }
            finally
            {
                controls?.Close();
                overlay?.Close();
                owner?.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
                yield return match;

            foreach (T descendant in FindVisualChildren<T>(child))
                yield return descendant;
        }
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
            throw new Xunit.Sdk.XunitException($"Annotation controls UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
