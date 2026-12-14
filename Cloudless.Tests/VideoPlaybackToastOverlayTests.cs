using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class VideoPlaybackToastOverlayTests
{
    [Fact]
    public void ToastShowsPlayAndPauseIconsTracksOwnerVisibilityAndClosesWithOwner()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            MainWindow? owner = null;
            VideoPlaybackToastOverlay? toast = null;
            bool toastClosed = false;
            try
            {
                owner = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                owner.Show();
                toast = new VideoPlaybackToastOverlay(owner);
                toast.Closed += (_, _) => toastClosed = true;
                var icon = GetField<Path>(toast, "_icon");

                toast.ShowPlaybackState(isPlaying: true);

                Assert.True(toast.IsVisible);
                var playIcon = Assert.IsType<StreamGeometry>(icon.Data);
                Assert.Equal(new Rect(10, 0, 90, 112), playIcon.Bounds);

                toast.ShowPlaybackState(isPlaying: false);

                var pauseIcon = Assert.IsType<GeometryGroup>(icon.Data);
                Assert.Equal(2, pauseIcon.Children.Count);

                owner.Hide();
                Assert.False(toast.IsVisible);

                owner.Show();
                toast.ShowPlaybackState(isPlaying: true);
                Assert.True(toast.IsVisible);

                owner.Close();
                owner = null;
                Assert.True(toastClosed);
                Assert.False(toast.IsVisible);
            }
            finally
            {
                toast?.Close();
                owner?.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static T GetField<T>(object instance, string name)
    {
        FieldInfo field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Field '{name}' was not found.");
        return (T)field.GetValue(instance)!;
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
            throw new Xunit.Sdk.XunitException($"Video playback toast UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
