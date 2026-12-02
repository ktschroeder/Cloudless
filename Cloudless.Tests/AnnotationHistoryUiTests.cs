using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class AnnotationHistoryUiTests
{
    [Fact]
    public void UndoAndRedoRestoreAnnotationStrokesAndNewStrokeClearsRedoHistory()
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
            try
            {
                owner = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                owner.Show();
                overlay = new AnnotationOverlayWindow(owner, () => { });
                var canvas = (Canvas)typeof(AnnotationOverlayWindow)
                    .GetField("_canvas", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(overlay)!;
                overlay.SetAnnotationMode(true);

                AddStroke(overlay, 10, 10);
                Assert.Single(canvas.Children);
                Assert.True(overlay.Undo());
                Assert.Empty(canvas.Children);
                Assert.False(overlay.Undo());

                Assert.True(overlay.Redo());
                Assert.Single(canvas.Children);
                Assert.False(overlay.Redo());

                Assert.True(overlay.Undo());
                AddStroke(overlay, 30, 30);
                Assert.Single(canvas.Children);
                Assert.False(overlay.Redo());
            }
            finally
            {
                overlay?.Close();
                owner?.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static void AddStroke(AnnotationOverlayWindow overlay, double x, double y)
    {
        overlay.BeginAnnotationInput(new Point(x, y));
        overlay.ContinueAnnotationInput(new Point(x + 10, y + 10));
        overlay.EndAnnotationInput();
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
            throw new Xunit.Sdk.XunitException($"Annotation history UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
