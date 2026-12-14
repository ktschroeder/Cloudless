using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class LoadingWindowProgressTests
{
    [Fact]
    public void ProgressSegmentsRemainHiddenUntilAStageIsReported()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                var window = new LoadingWindow();
                var segments = Assert.IsType<UniformGrid>(window.FindName("ProgressSegments"));

                Assert.Equal(Visibility.Collapsed, segments.Visibility);

                window.SetMessage("Loading", "Please wait");

                Assert.Equal(Visibility.Collapsed, segments.Visibility);
                Assert.Equal("Loading", Assert.IsType<TextBlock>(window.FindName("TitleTextBlock")).Text);
                Assert.Equal("Please wait", Assert.IsType<TextBlock>(window.FindName("DetailMessage")).Text);
                window.Close();
            }
            finally
            {
                app.Shutdown();
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void ProgressSegmentsReflectTheLatestForwardStageAndNeverRegress()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                var window = new LoadingWindow();
                var segments = Assert.IsType<UniformGrid>(window.FindName("ProgressSegments"));

                window.SetMessage(stage: LoadingStage.RestoringWindows);

                Assert.Equal(Visibility.Visible, segments.Visibility);
                Assert.Equal(7, segments.Children.Count);
                AssertProgressColors(segments, completedCount: (int)LoadingStage.RestoringWindows);

                window.SetMessage(stage: LoadingStage.PreparingWindows);

                AssertProgressColors(segments, completedCount: (int)LoadingStage.RestoringWindows);

                window.Close();
            }
            finally
            {
                app.Shutdown();
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static void AssertProgressColors(UniformGrid segments, int completedCount)
    {
        for (var index = 0; index < segments.Children.Count; index++)
        {
            var segment = Assert.IsType<Border>(segments.Children[index]);
            var brush = Assert.IsType<SolidColorBrush>(segment.Background);
            var expectedColor = index < completedCount
                ? Color.FromRgb(0, 122, 204)
                : Color.FromRgb(65, 65, 65);

            Assert.Equal(expectedColor, brush.Color);
        }
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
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
            throw new Xunit.Sdk.XunitException($"Loading window progress UI test failed: {failure}");
    }
}
