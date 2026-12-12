using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Cloudless.PluginBase;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class VideoCoordinationUiTests
{
    [Fact]
    public void ContinueAlongFindsNextVideoInSortedOrderSkippingNonVideoFilesAndWrapping()
    {
        var sortedFiles = new[]
        {
            "first.mp4",
            "image.jpg",
            "second.mkv",
            "thumbnail.png"
        };

        Assert.Equal(2, MainWindow.FindNextVideoIndex(sortedFiles, 0));
        Assert.Equal(0, MainWindow.FindNextVideoIndex(sortedFiles, 2));
    }

    [Fact]
    public void AutomaticSubtitleSelectionWaitsForTracksAndSelectsMatchingTrackCaseInsensitively()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var windows = new List<MainWindow>();
            var settings = Cloudless.Properties.Settings.Default;
            bool originalAutoSelect = settings.AutoSelectSubtitleTrack;
            string originalTrackNameContains = settings.SubtitleTrackNameContains;
            try
            {
                settings.AutoSelectSubtitleTrack = true;
                settings.SubtitleTrackNameContains = "english";
                var window = CreateVideoWindow(windows, pageIndex: 1);
                var player = Assert.IsType<FakeVideoPlayer>(GetVideoHost(window).Content);
                player.SubtitleTracks = new[] { new MediaTrackInfo(-1, "English (disabled)") };

                window.RefreshAutomaticSubtitleTrackSelection();

                Assert.Equal(-1, player.CurrentSubtitleTrackId);
                player.SubtitleTracks = new[] { new MediaTrackInfo(4, "English CC") };
                player.RaiseTimeChanged(100);

                Assert.Equal(4, player.CurrentSubtitleTrackId);
            }
            finally
            {
                foreach (var window in windows)
                    window.Close();
                settings.AutoSelectSubtitleTrack = originalAutoSelect;
                settings.SubtitleTrackNameContains = originalTrackNameContains;
                app.Shutdown();
            }
        });
    }

    [Fact]
    public void SynchronizedVideosRestartTogetherOnlyAfterEverySyncedVideoReachesItsEnd()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var windows = new List<MainWindow>();
            try
            {
                var first = CreateVideoWindow(windows, pageIndex: 1);
                var second = CreateVideoWindow(windows, pageIndex: 1);
                var firstPlayer = Assert.IsType<FakeVideoPlayer>(GetVideoHost(first).Content);
                var secondPlayer = Assert.IsType<FakeVideoPlayer>(GetVideoHost(second).Content);
                var nearEnd = (long)firstPlayer.Duration.TotalMilliseconds - 400;
                firstPlayer.TogglePause(false);
                secondPlayer.TogglePause(false);
                first.ExecuteCommand("sync").GetAwaiter().GetResult();
                second.ExecuteCommand("sync").GetAwaiter().GetResult();
                Assert.True(first.VideoIsSynced);
                Assert.True(second.VideoIsSynced);

                firstPlayer.RaiseTimeChanged(nearEnd);

                Assert.True(first.VideoSyncWaiting);
                Assert.True(firstPlayer.IsPaused());
                Assert.False(secondPlayer.IsPaused());

                secondPlayer.RaiseTimeChanged(nearEnd);

                WaitForDispatcherCondition(
                    () => !first.VideoSyncWaiting && !second.VideoSyncWaiting && !firstPlayer.IsPaused() && !secondPlayer.IsPaused(),
                    first.Dispatcher,
                    "the synchronized videos to restart together");

                Assert.Equal(TimeSpan.Zero, firstPlayer.Position);
                Assert.Equal(TimeSpan.Zero, secondPlayer.Position);
            }
            finally
            {
                foreach (var window in windows)
                {
                    if (window.VideoIsSynced)
                        window.ExecuteCommand("unsync").GetAwaiter().GetResult();
                    window.Close();
                }
                SlideshowManager.Stop();
                SlideshowManager.ClearTriggers();
                app.Shutdown();
            }
        });
    }

    [Fact]
    public void VideoOutsideSyncGroupDoesNotDelayOrJoinSynchronizedRestart()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var windows = new List<MainWindow>();
            try
            {
                var synced = CreateVideoWindow(windows, pageIndex: 1);
                var independent = CreateVideoWindow(windows, pageIndex: 1);
                var syncedPlayer = Assert.IsType<FakeVideoPlayer>(GetVideoHost(synced).Content);
                var independentPlayer = Assert.IsType<FakeVideoPlayer>(GetVideoHost(independent).Content);
                var nearEnd = (long)syncedPlayer.Duration.TotalMilliseconds - 400;
                syncedPlayer.TogglePause(false);
                independentPlayer.TogglePause(false);
                synced.ExecuteCommand("sync").GetAwaiter().GetResult();

                syncedPlayer.RaiseTimeChanged(nearEnd);

                WaitForDispatcherCondition(
                    () => !synced.VideoSyncWaiting && !syncedPlayer.IsPaused(),
                    synced.Dispatcher,
                    "the single synchronized video to restart");

                Assert.False(independentPlayer.IsPaused());
                Assert.False(independent.VideoSyncWaiting);
            }
            finally
            {
                foreach (var window in windows)
                {
                    if (window.VideoIsSynced)
                        window.ExecuteCommand("unsync").GetAwaiter().GetResult();
                    window.Close();
                }
                SlideshowManager.Stop();
                SlideshowManager.ClearTriggers();
                app.Shutdown();
            }
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ContinueAlongModeKeepsSingleAndMultiHitTriggersActive(int triggerCount)
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var windows = new List<MainWindow>();
            VideoControlsWindow? controls = null;
            var triggerDebounceField = typeof(SlideshowManager).GetField("_lastTriggerTimeMs", BindingFlags.Static | BindingFlags.NonPublic)!;
            long originalTriggerDebounceTime = (long)triggerDebounceField.GetValue(null)!;
            try
            {
                triggerDebounceField.SetValue(null, long.MinValue);
                var triggerWindow = CreateVideoWindow(windows, pageIndex: 1);
                var player = Assert.IsType<FakeVideoPlayer>(GetVideoHost(triggerWindow).Content);
                triggerWindow.ExecuteCommand($"set trigger {triggerCount}").GetAwaiter().GetResult();
                controls = new VideoControlsWindow();
                controls.AttachToOwner(triggerWindow);
                Assert.IsType<ComboBox>(controls.FindName("LoopModeComboBox")).SelectedIndex = 2;
                Assert.False(player.StopAtEndEnabled);
                SlideshowManager.Initialize(0, new List<int> { 1, 2 }, 0, triggerWindow.Dispatcher, () => { }, useTriggers: true);

                player.RaiseTimeChanged((long)player.Duration.TotalMilliseconds);

                if (triggerCount == 1)
                {
                    WaitForDispatcherCondition(
                        () => SlideshowManager.SelectedPage == 2,
                        triggerWindow.Dispatcher,
                        "the single-hit trigger to advance the slideshow");
                    Assert.Equal(0, triggerWindow.GetSlideshowTriggerHitCount());
                }
                else
                {
                    Assert.Equal(1, triggerWindow.GetSlideshowTriggerHitCount());
                    Assert.Equal(1, SlideshowManager.SelectedPage);

                    Thread.Sleep(350);
                    player.RaiseTimeChanged((long)player.Duration.TotalMilliseconds);

                    WaitForDispatcherCondition(
                        () => SlideshowManager.SelectedPage == 2,
                        triggerWindow.Dispatcher,
                        "the multi-hit trigger to advance the slideshow after the required hits");
                    Assert.Equal(0, triggerWindow.GetSlideshowTriggerHitCount());
                }
            }
            finally
            {
                controls?.Close();
                foreach (var window in windows)
                {
                    if (window.GetSlideshowTriggerCount() > 0)
                        window.ExecuteCommand("clear trigger").GetAwaiter().GetResult();
                    window.Close();
                }
                SlideshowManager.Stop();
                SlideshowManager.ClearTriggers();
                triggerDebounceField.SetValue(null, originalTriggerDebounceTime);
                app.Shutdown();
            }
        });
    }

    [Fact]
    public void LoopModeDropdownPreservesCustomRangeAndReconfiguresForTriggersAndSync()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var windows = new List<MainWindow>();
            VideoControlsWindow? controls = null;
            try
            {
                var window = CreateVideoWindow(windows, pageIndex: 1);
                var player = Assert.IsType<FakeVideoPlayer>(GetVideoHost(window).Content);
                TimeSpan customStart = TimeSpan.FromSeconds(15);
                TimeSpan customEnd = TimeSpan.FromSeconds(90);
                player.Position = customStart;
                window.ExecuteCommand("set start").GetAwaiter().GetResult();
                player.Position = customEnd;
                window.ExecuteCommand("set end").GetAwaiter().GetResult();

                controls = new VideoControlsWindow();
                controls.AttachToOwner(window);
                var loopModeSelector = Assert.IsType<ComboBox>(controls.FindName("LoopModeComboBox"));

                void AssertLoopRange(bool stopAtEnd)
                {
                    Assert.Equal(stopAtEnd, player.StopAtEndEnabled);
                    Assert.Equal(customStart, player.StopAtEndStart);
                    Assert.Equal(customEnd, player.StopAtEndEnd);
                }

                loopModeSelector.SelectedIndex = 1;
                AssertLoopRange(stopAtEnd: true);
                loopModeSelector.SelectedIndex = 0;
                AssertLoopRange(stopAtEnd: false);
                loopModeSelector.SelectedIndex = 2;
                Assert.Equal(VideoLoopMode.ContinueAlong, window.SelectedVideoLoopMode);
                AssertLoopRange(stopAtEnd: true);

                window.ExecuteCommand("set trigger 1").GetAwaiter().GetResult();
                AssertLoopRange(stopAtEnd: false);
                window.ExecuteCommand("set trigger 2").GetAwaiter().GetResult();
                Assert.Equal(2, window.GetSlideshowTriggerCount());
                AssertLoopRange(stopAtEnd: false);
                window.ExecuteCommand("clear trigger").GetAwaiter().GetResult();
                AssertLoopRange(stopAtEnd: true);

                window.ExecuteCommand("sync").GetAwaiter().GetResult();
                AssertLoopRange(stopAtEnd: false);
                window.ExecuteCommand("unsync").GetAwaiter().GetResult();
                AssertLoopRange(stopAtEnd: true);

                window.ExecuteCommand("set trigger 2").GetAwaiter().GetResult();
                window.ExecuteCommand("sync").GetAwaiter().GetResult();
                AssertLoopRange(stopAtEnd: false);
                loopModeSelector.SelectedIndex = 1;
                AssertLoopRange(stopAtEnd: true);
                loopModeSelector.SelectedIndex = 0;
                AssertLoopRange(stopAtEnd: false);
                loopModeSelector.SelectedIndex = 2;
                AssertLoopRange(stopAtEnd: false);
                window.ExecuteCommand("unsync").GetAwaiter().GetResult();
                AssertLoopRange(stopAtEnd: false);
                window.ExecuteCommand("clear trigger").GetAwaiter().GetResult();
                AssertLoopRange(stopAtEnd: true);
            }
            finally
            {
                controls?.Close();
                foreach (var window in windows)
                {
                    if (window.VideoIsSynced)
                        window.ExecuteCommand("unsync").GetAwaiter().GetResult();
                    if (window.GetSlideshowTriggerCount() > 0)
                        window.ExecuteCommand("clear trigger").GetAwaiter().GetResult();
                    window.Close();
                }
                SlideshowManager.Stop();
                SlideshowManager.ClearTriggers();
                app.Shutdown();
            }
        });
    }

    [Fact]
    public void WorkspaceLoopMarkersAreRestoredWhenPlaybackStartsAfterDeferredRestore()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var windows = new List<MainWindow>();
            try
            {
                var window = CreateVideoWindow(windows, pageIndex: 1);
                var player = Assert.IsType<FakeVideoPlayer>(GetVideoHost(window).Content);
                var playGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                player.PlayGate = playGate;
                player.ResetLoopRangeOnPlay = true;

                TimeSpan loopStart = TimeSpan.FromSeconds(12);
                TimeSpan loopEnd = TimeSpan.FromSeconds(42);
                var state = new CloudlessWindowState
                {
                    PageIndex = 1,
                    LoopStartMs = loopStart.TotalMilliseconds,
                    LoopEndMs = loopEnd.TotalMilliseconds
                };

                MethodInfo playMethod = typeof(MainWindow).GetMethod(
                    "PlayVideoWithOptionalResumeAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                var previousSynchronizationContext = SynchronizationContext.Current;
                Task playTask;
                try
                {
                    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
                    playTask = Assert.IsAssignableFrom<Task>(playMethod.Invoke(
                        window,
                        new object?[] { player, new Uri("file:///workspace-video.mp4"), null, null }));
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(previousSynchronizationContext);
                }

                _ = window.PostProcessLoadedWindowDeferred(state);
                WaitForDispatcherCondition(
                    () => player.LoopStart == loopStart && player.LoopEnd == loopEnd,
                    window.Dispatcher,
                    "the workspace loop markers to be applied before playback starts");

                playGate.SetResult();
                WaitForDispatcherCondition(() => playTask.IsCompleted, window.Dispatcher, "video playback initialization");
                playTask.GetAwaiter().GetResult();

                Assert.Equal(loopStart, player.LoopStart);
                Assert.Equal(loopEnd, player.LoopEnd);
            }
            finally
            {
                foreach (var window in windows)
                    window.Close();
                app.Shutdown();
            }
        });
    }

    [Fact]
    public void ReleasingControlRefreshesStandardCursorAcrossCloudlessWindows()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var windows = new List<MainWindow>();
            GlobalMouseModeManager.Reset();
            try
            {
                var first = CreateVideoWindow(windows, pageIndex: 1);
                var second = CreateVideoWindow(windows, pageIndex: 1);
                first.Cursor = Cursors.Hand;
                second.Cursor = Cursors.Hand;

                var keyEvent = new KeyEventArgs(
                    Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(first)!,
                    0,
                    Key.LeftCtrl);
                MethodInfo keyUpHandler = typeof(MainWindow).GetMethod(
                    "Window_KeyUp",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                keyUpHandler.Invoke(first, new object[] { first, keyEvent });

                Assert.Equal(Cursors.Arrow, first.Cursor);
                Assert.Equal(Cursors.Arrow, second.Cursor);
            }
            finally
            {
                foreach (var window in windows)
                    window.Close();
                GlobalMouseModeManager.Reset();
                app.Shutdown();
            }
        });
    }

    private static App CreateApplication()
    {
        ResetWpfApplicationSingletonForTestIsolation();
        App.SuppressStartupForUiTests = true;
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        ThemeManager.ApplyThemeGlobalResources("Dark");
        return app;
    }

    private static MainWindow CreateVideoWindow(List<MainWindow> windows, int pageIndex)
    {
        var window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
        SetField(window, "windowPageIndex", pageIndex);
        SetField(window, "currentlyDisplayedImagePath", $@"C:\video-{Guid.NewGuid():N}.mp4");
        GetVideoHost(window).Content = new FakeVideoPlayer();
        window.Show();
        windows.Add(window);
        return window;
    }

    private static ContentControl GetVideoHost(MainWindow window)
    {
        return (ContentControl)(typeof(MainWindow).GetField("VideoHost", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(window)
            ?? throw new InvalidOperationException("VideoHost was not found."));
    }

    private static void SetField<T>(object instance, string fieldName, T value)
    {
        var field = instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException($"Field '{fieldName}' was not found.");
        field.SetValue(instance, value);
    }

    private static void WaitForDispatcherCondition(Func<bool> condition, Dispatcher dispatcher, string operation)
    {
        if (condition())
            return;

        var frame = new DispatcherFrame();
        var completed = false;
        var checkTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(25) };
        var timeoutTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(5) };
        checkTimer.Tick += (_, _) =>
        {
            if (condition())
            {
                completed = true;
                frame.Continue = false;
            }
        };
        timeoutTimer.Tick += (_, _) => frame.Continue = false;
        checkTimer.Start();
        timeoutTimer.Start();
        Dispatcher.PushFrame(frame);
        checkTimer.Stop();
        timeoutTimer.Stop();
        Assert.True(completed, $"Timed out waiting for {operation}.");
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
            throw new Xunit.Sdk.XunitException($"Video coordination UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
