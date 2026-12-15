using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class ContextMenuUiTests
{
    [Fact]
    public void RightClickOnContextMenuDoesNotSelectAndQuickDoubleRightClickSwapsMode()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            MainWindow? window = null;
            try
            {
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Normal);
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Exploration);
                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();
                var contextMenu = GetContextMenu(window);
                contextMenu.PlacementTarget = window;
                contextMenu.IsOpen = true;
                typeof(MainWindow).GetField("_lastRightClickUpTimestamp", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, -1L);

                RaiseRightMouseEvent(contextMenu, UIElement.PreviewMouseDownEvent);
                RaiseRightMouseEvent(contextMenu, UIElement.PreviewMouseUpEvent);
                Assert.True(contextMenu.IsOpen);
                Assert.Equal(CloudlessMouseMode.Exploration, GlobalMouseModeManager.CurrentMode);

                RaiseRightMouseEvent(contextMenu, UIElement.PreviewMouseDownEvent);
                RaiseRightMouseEvent(contextMenu, UIElement.PreviewMouseUpEvent);
                Assert.False(contextMenu.IsOpen);
                Assert.Equal(CloudlessMouseMode.Normal, GlobalMouseModeManager.CurrentMode);
            }
            finally
            {
                window?.Close();
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Normal);
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void QuickRightClickInAnnotationModeOpensImageContextMenu()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            MainWindow? window = null;
            AnnotationOverlayWindow? annotationOverlay = null;
            try
            {
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Normal);
                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();
                WaitForDispatcherCondition(() => window.IsLoaded, window.Dispatcher, "the annotation test window to load");
                annotationOverlay = new AnnotationOverlayWindow(window);
                typeof(MainWindow).GetField("_annotationOverlayWindow", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, annotationOverlay);
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Annotation);
                annotationOverlay.SetAnnotationMode(true);
                ContextMenu contextMenu = GetContextMenu(window);

                InvokeWindowMouseHandler(window, "Window_PreviewMouseDown", UIElement.PreviewMouseDownEvent);
                InvokeWindowMouseHandler(window, "Window_MouseRightButtonUp", UIElement.MouseRightButtonUpEvent);

                WaitForDispatcherCondition(() => contextMenu.IsOpen, window.Dispatcher, "the annotation-mode context menu to open");
                Assert.Equal(CloudlessMouseMode.Annotation, GlobalMouseModeManager.CurrentMode);
            }
            finally
            {
                annotationOverlay?.Close();
                window?.Close();
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Normal);
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void RightAndLeftChordOpensAnnotationControlsAndSuppressesContextMenuAndDoubleClick()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            MainWindow? window = null;
            AnnotationOverlayWindow? annotationOverlay = null;
            try
            {
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Normal);
                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();
                WaitForDispatcherCondition(() => window.IsLoaded, window.Dispatcher, "the annotation test window to load");
                annotationOverlay = new AnnotationOverlayWindow(window);
                typeof(MainWindow).GetField("_annotationOverlayWindow", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, annotationOverlay);
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Annotation);
                annotationOverlay.SetAnnotationMode(true);
                typeof(MainWindow).GetField("_lastRightClickUpTimestamp", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, Environment.TickCount64 - 50);

                InvokeWindowMouseHandler(window, "Window_PreviewMouseDown", UIElement.PreviewMouseDownEvent, MouseButton.Right);
                InvokeWindowMouseHandler(window, "Window_PreviewMouseDown", UIElement.PreviewMouseDownEvent, MouseButton.Left);

                var controls = GetPrivateField<AnnotationControlWindow>(window, "_annotationControlWindow");
                Assert.True(controls.IsVisible);

                InvokeWindowMouseHandler(window, "Window_MouseUp", UIElement.MouseUpEvent, MouseButton.Left);
                InvokeWindowMouseHandler(window, "Window_MouseRightButtonUp", UIElement.MouseRightButtonUpEvent, MouseButton.Right);

                Assert.False(GetContextMenu(window).IsOpen);
                Assert.Equal(-1L, GetPrivateField<long>(window, "_lastRightClickUpTimestamp"));
                Assert.Equal(CloudlessMouseMode.Annotation, GlobalMouseModeManager.CurrentMode);
            }
            finally
            {
                annotationOverlay?.Close();
                window?.Close();
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Normal);
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void ZoomContextMenu_IsPopulatedButDisabledWithoutMedia_AndWorksAfterLoadingAnImage()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            var originalDisplayMode = settings.DisplayMode;
            var originalMoreMenuAtTop = settings.MoreMenuAtTopOfContextMenu;
            var recentFilesPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cloudless", "recent_files.json");
            var originalRecentFiles = File.Exists(recentFilesPath) ? File.ReadAllBytes(recentFilesPath) : null;
            MainWindow? emptyWindow = null;
            MainWindow? imageWindow = null;

            try
            {
                settings.CurrentPage = 1;
                settings.DisplayMode = "BestFit";
                settings.MoreMenuAtTopOfContextMenu = true;

                emptyWindow = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                emptyWindow.Show();
                ThemeManager.ApplyThemeToWindow(emptyWindow);
                var emptyContextMenu = GetContextMenu(emptyWindow);
                var emptyImageInfoItem = Assert.Single(emptyContextMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Image Info");
                Assert.False(emptyImageInfoItem.IsEnabled);
                emptyWindow.SimulateKeyEvent(System.Windows.Input.Key.X, false, false, false).GetAwaiter().GetResult();
                WaitForDispatcherCondition(() => emptyContextMenu.IsOpen, emptyWindow.Dispatcher, "the empty-window context menu to open");
                var emptyZoomMenu = GetZoomMenu(emptyContextMenu);
                Assert.Equal(9, emptyZoomMenu.Items.Count);
                Assert.False(emptyZoomMenu.IsEnabled);
                var emptyMoreMenu = Assert.Single(emptyContextMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "More...");
                Assert.Equal(2, emptyContextMenu.Items.IndexOf(emptyMoreMenu));
                Assert.Equal("Close", Assert.IsType<MenuItem>(emptyContextMenu.Items[4]).Header?.ToString());
                Assert.Null(Assert.IsType<MenuItem>(emptyContextMenu.Items[3]).Header);
                var emptyZenItem = Assert.Single(emptyContextMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Zen");
                Assert.Equal(emptyContextMenu.Items.Count - 1, emptyContextMenu.Items.IndexOf(emptyZenItem));
                var emptyRevealItem = Assert.Single(emptyMoreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Reveal Current Media in File Explorer");
                Assert.False(emptyRevealItem.IsEnabled);
                Assert.False(Assert.Single(emptyMoreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Set Desktop Wallpaper").IsEnabled);
                Assert.False(Assert.Single(emptyMoreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Rotate Image").IsEnabled);
                var emptyBookmarksMenu = Assert.Single(emptyContextMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Bookmarks");
                Assert.Equal("Loading bookmarks...", Assert.Single(emptyBookmarksMenu.Items.OfType<MenuItem>()).Header);
                emptyContextMenu.IsOpen = false;
                emptyWindow.Close();
                emptyWindow = null;

                settings.MoreMenuAtTopOfContextMenu = false;

                var imagePath = Path.Combine(AppContext.BaseDirectory, "TestAssets", "img1-landscape.jpg");
                imageWindow = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                imageWindow.Show();
                var previousContext = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(imageWindow.Dispatcher));
                try
                {
                    WaitForDispatcherTask(imageWindow.ExecuteCommand("o " + imagePath), imageWindow.Dispatcher, "open the test image");
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(previousContext);
                }

                var imageDisplay = GetPrivateField<Image>(imageWindow, "ImageDisplay");
                WaitForDispatcherCondition(() => imageDisplay.Source != null, imageWindow.Dispatcher, "the test image to be rendered");
                ThemeManager.ApplyThemeToWindow(imageWindow);
                var contextMenu = GetContextMenu(imageWindow);
                var imageInfoItem = Assert.Single(contextMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Image Info");
                Assert.True(imageInfoItem.IsEnabled);
                imageWindow.SimulateKeyEvent(System.Windows.Input.Key.X, false, false, false).GetAwaiter().GetResult();
                WaitForDispatcherCondition(() => contextMenu.IsOpen, imageWindow.Dispatcher, "the image context menu to open");
                var zoomMenu = GetZoomMenu(contextMenu);
                Assert.Equal(9, zoomMenu.Items.Count);
                Assert.True(zoomMenu.IsEnabled);
                var duplicateWindowItem = Assert.Single(contextMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Duplicate Window");
                var newWindowItem = Assert.Single(contextMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "New Window");
                Assert.Equal(contextMenu.Items.IndexOf(duplicateWindowItem) + 1, contextMenu.Items.IndexOf(newWindowItem));

                var moreMenu = Assert.Single(contextMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "More...");
                Assert.Equal(contextMenu.Items.Count - 1, contextMenu.Items.IndexOf(moreMenu));
                Assert.Null(Assert.IsType<MenuItem>(contextMenu.Items[contextMenu.Items.IndexOf(moreMenu) - 1]).Header);
                var moreItemHeaders = moreMenu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString()).ToArray();
                var comicModeItem = Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Comic Mode");
                var alwaysOnTopItem = Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Always on Top");
                var alwaysOnBottomItem = Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Always on Bottom");
                var revealItem = Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Reveal Current Media in File Explorer");
                var audioTrackMenu = Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Audio Track");
                var subtitleTrackMenu = Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Subtitle Track");
                var commonWorkspaceCommandsMenu = Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Common workspace commands");
                Assert.Contains("Comic Mode", moreItemHeaders);
                Assert.True(comicModeItem.IsCheckable);
                Assert.Equal(GetPrivateField<bool>(imageWindow, "isComicMode"), comicModeItem.IsChecked);
                Assert.True(alwaysOnTopItem.IsCheckable);
                Assert.Equal(imageWindow.Topmost, alwaysOnTopItem.IsChecked);
                Assert.True(alwaysOnBottomItem.IsCheckable);
                Assert.Equal(imageWindow.Bottommost, alwaysOnBottomItem.IsChecked);
                bool originalTopmostChecked = alwaysOnTopItem.IsChecked;
                alwaysOnTopItem.IsChecked = true;
                alwaysOnTopItem.ApplyTemplate();
                var checkmark = Assert.IsType<System.Windows.Shapes.Path>(
                    alwaysOnTopItem.Template.FindName("CheckMark", alwaysOnTopItem));
                Assert.Equal(System.Windows.Visibility.Visible, checkmark.Visibility);
                alwaysOnTopItem.IsChecked = originalTopmostChecked;
                Assert.Contains("Reveal Current Media in File Explorer", moreItemHeaders);
                Assert.True(revealItem.IsEnabled);
                Assert.Equal(
                    new[] { "quicksave", "quickload", "ws origin load", "ws origin save", "ws undoload", "reset" },
                    commonWorkspaceCommandsMenu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString()));
                Assert.Contains("Set Dimensions", moreItemHeaders);
                Assert.Contains("Audio Track", moreItemHeaders);
                Assert.Contains("Subtitle Track", moreItemHeaders);
                Assert.Contains("System Message History", moreItemHeaders);
                Assert.Contains("Hotkey Reference", moreItemHeaders);
                Assert.Contains("Command Palette Reference", moreItemHeaders);
                Assert.Contains("Close All Cloudless Windows", moreItemHeaders);
                Assert.Contains("Shutdown Cloudless", moreItemHeaders);
                Assert.True(Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Set Desktop Wallpaper").IsEnabled);
                Assert.True(Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Rotate Image").IsEnabled);
                Assert.False(audioTrackMenu.IsEnabled);
                Assert.Equal("No video loaded", Assert.Single(audioTrackMenu.Items.OfType<MenuItem>()).Header?.ToString());
                Assert.False(subtitleTrackMenu.IsEnabled);
                Assert.Equal("No video loaded", Assert.Single(subtitleTrackMenu.Items.OfType<MenuItem>()).Header?.ToString());
                Assert.DoesNotContain(contextMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Set Dimensions");

                var zoomPreset = Assert.Single(zoomMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "150%");
                zoomPreset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, zoomPreset));
                WaitForDispatcherCondition(
                    () => imageWindow.imageScaleTransform!.ScaleX > 1,
                    imageWindow.Dispatcher,
                    "the 150% zoom preset to apply");
                contextMenu.IsOpen = false;

                var existingWindows = Application.Current.Windows.OfType<MainWindow>().ToHashSet();
                newWindowItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, newWindowItem));
                WaitForDispatcherCondition(
                    () => Application.Current.Windows.OfType<MainWindow>().Any(window => !existingWindows.Contains(window) && window.IsVisible),
                    imageWindow.Dispatcher,
                    "the New Window context-menu command to open a window");
                Assert.Single(Application.Current.Windows.OfType<MainWindow>().Where(window => !existingWindows.Contains(window) && window.IsVisible));
            }
            finally
            {
                foreach (var window in Application.Current.Windows.OfType<MainWindow>().ToArray())
                    window.Close();
                settings.CurrentPage = originalCurrentPage;
                settings.DisplayMode = originalDisplayMode;
                settings.MoreMenuAtTopOfContextMenu = originalMoreMenuAtTop;
                settings.Save();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
                RestoreFile(recentFilesPath, originalRecentFiles);
            }
        });
    }

    [Fact]
    public void RecentCommandsSubmenuShowsUniqueRecentCommandsExecutesAndClearsHistory()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            var originalHistory = settings.CommandHistory?.Cast<string>().ToArray() ?? Array.Empty<string>();
            MainWindow? window = null;
            try
            {
                settings.CurrentPage = 1;
                settings.CommandHistory = ToStringCollection(
                    Enumerable.Range(0, 22).Select(index => $"echo c{index}").Append("echo c5").ToArray());
                settings.Save();

                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();

                var moreMenu = Assert.Single(GetContextMenu(window).Items.OfType<MenuItem>(), item => item.Header?.ToString() == "More...");
                var recentCommandsMenu = Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Recent commands");
                recentCommandsMenu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, recentCommandsMenu));

                var commandHeaders = recentCommandsMenu.Items.OfType<MenuItem>()
                    .Select(item => item.Header?.ToString())
                    .Where(header => header != null && header != "Clear History")
                    .ToArray();
                var expectedCommands = new[] { "echo c5" }
                    .Concat(Enumerable.Range(6, 16).Reverse().Select(index => $"echo c{index}"))
                    .Concat(new[] { "echo c4", "echo c3", "echo c2" })
                    .ToArray();
                Assert.Equal(expectedCommands, commandHeaders);
                Assert.Single(recentCommandsMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Clear History");
                Assert.Single(recentCommandsMenu.Items.OfType<MenuItem>(), item => item.Tag?.ToString() == "FULL_WIDTH_SEPARATOR");

                var commandItem = Assert.Single(recentCommandsMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "echo c21");
                commandItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, commandItem));
                WaitForDispatcherCondition(
                    () => window.LastMessage == "echo: c21",
                    window.Dispatcher,
                    "the selected recent command to execute");
                Assert.Equal("echo c21", settings.CommandHistory!.Cast<string>().Last());

                var clearHistoryItem = Assert.Single(recentCommandsMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Clear History");
                clearHistoryItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, clearHistoryItem));
                Assert.Empty(settings.CommandHistory!.Cast<string>());
                Assert.Empty(window.CommandHistory);
                Assert.Equal(
                    new[] { "No Recent Commands" },
                    recentCommandsMenu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString()).ToArray());
            }
            finally
            {
                foreach (var windowToClose in Application.Current.Windows.OfType<Window>().ToArray())
                    windowToClose.Close();
                settings.CurrentPage = originalCurrentPage;
                settings.CommandHistory = ToStringCollection(originalHistory);
                settings.Save();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void AudioAndSubtitleTrackContextSubmenusListAndApplyAllTrackChoices()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            MainWindow? window = null;
            try
            {
                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();
                var player = new FakeVideoPlayer();
                GetPrivateField<ContentControl>(window, "VideoHost").Content = player;
                var updateTrackMenus = typeof(MainWindow).GetMethod("UpdateVideoTrackMenus", BindingFlags.Instance | BindingFlags.NonPublic)!;
                updateTrackMenus.Invoke(window, null);

                var moreMenu = Assert.Single(GetContextMenu(window).Items.OfType<MenuItem>(), item => item.Header?.ToString() == "More...");
                var audioMenu = Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Audio Track");
                var subtitleMenu = Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Subtitle Track");

                Assert.False(audioMenu.IsEnabled);
                Assert.Equal("No audio tracks", Assert.Single(audioMenu.Items.OfType<MenuItem>()).Header?.ToString());
                Assert.True(subtitleMenu.IsEnabled);
                Assert.Equal(-1, (int)Assert.Single(subtitleMenu.Items.OfType<MenuItem>()).Tag);

                player.AudioTracks = new[]
                {
                    new Cloudless.PluginBase.MediaTrackInfo(1, "English audio"),
                    new Cloudless.PluginBase.MediaTrackInfo(2, "French audio")
                };
                player.SubtitleTracks = new[]
                {
                    new Cloudless.PluginBase.MediaTrackInfo(10, "English subtitles"),
                    new Cloudless.PluginBase.MediaTrackInfo(11, "French subtitles")
                };
                Assert.True(player.SetAudioTrack(1));
                Assert.True(player.SetSubtitleTrack(10));
                updateTrackMenus.Invoke(window, null);

                Assert.True(audioMenu.IsEnabled);
                Assert.True(subtitleMenu.IsEnabled);
                Assert.Equal(new[] { -1, 1, 2 }, audioMenu.Items.OfType<MenuItem>().Select(item => (int)item.Tag).ToArray());
                Assert.Equal(new[] { -1, 10, 11 }, subtitleMenu.Items.OfType<MenuItem>().Select(item => (int)item.Tag).ToArray());
                Assert.True(Assert.Single(audioMenu.Items.OfType<MenuItem>(), item => (int)item.Tag == 1).IsChecked);
                Assert.True(Assert.Single(subtitleMenu.Items.OfType<MenuItem>(), item => (int)item.Tag == 10).IsChecked);

                var frenchAudio = Assert.Single(audioMenu.Items.OfType<MenuItem>(), item => (int)item.Tag == 2);
                frenchAudio.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, frenchAudio));
                Assert.Equal(2, player.CurrentAudioTrackId);
                Assert.True(Assert.Single(audioMenu.Items.OfType<MenuItem>(), item => (int)item.Tag == 2).IsChecked);

                var frenchSubtitles = Assert.Single(subtitleMenu.Items.OfType<MenuItem>(), item => (int)item.Tag == 11);
                frenchSubtitles.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, frenchSubtitles));
                Assert.Equal(11, player.CurrentSubtitleTrackId);
                Assert.True(Assert.Single(subtitleMenu.Items.OfType<MenuItem>(), item => (int)item.Tag == 11).IsChecked);

                var offSubtitle = Assert.Single(subtitleMenu.Items.OfType<MenuItem>(), item => (int)item.Tag == -1);
                offSubtitle.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, offSubtitle));
                Assert.Equal(-1, player.CurrentSubtitleTrackId);
                Assert.True(Assert.Single(subtitleMenu.Items.OfType<MenuItem>(), item => (int)item.Tag == -1).IsChecked);
            }
            finally
            {
                foreach (var windowToClose in Application.Current.Windows.OfType<Window>().ToArray())
                    windowToClose.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static ContextMenu GetContextMenu(MainWindow window) => GetPrivateField<ContextMenu>(window, "ImageContextMenu");

    private static System.Collections.Specialized.StringCollection ToStringCollection(string[] values)
    {
        var collection = new System.Collections.Specialized.StringCollection();
        collection.AddRange(values);
        return collection;
    }

    private static void RaiseRightMouseEvent(UIElement target, RoutedEvent routedEvent)
    {
        var mouseEvent = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
        {
            RoutedEvent = routedEvent
        };
        target.RaiseEvent(mouseEvent);
        Assert.True(mouseEvent.Handled);
    }

    private static void InvokeWindowMouseHandler(
        MainWindow window,
        string handlerName,
        RoutedEvent routedEvent,
        MouseButton button = MouseButton.Right)
    {
        var mouseEvent = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, button)
        {
            RoutedEvent = routedEvent
        };
        MethodInfo handler = typeof(MainWindow).GetMethod(handlerName, BindingFlags.Instance | BindingFlags.NonPublic)!;
        handler.Invoke(window, new object[] { window, mouseEvent });
        Assert.True(mouseEvent.Handled, $"{handlerName} did not handle {mouseEvent.ChangedButton} in {GlobalMouseModeManager.CurrentMode} mode.");
    }

    private static MenuItem GetZoomMenu(ContextMenu contextMenu) => Assert.Single(
        contextMenu.Items.OfType<MenuItem>(),
        item => item.Header?.ToString()?.StartsWith("Zoom", StringComparison.Ordinal) == true);

    private static T GetPrivateField<T>(MainWindow window, string fieldName)
    {
        var field = typeof(MainWindow).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.NotNull(field);
        return Assert.IsAssignableFrom<T>(field!.GetValue(window));
    }

    private static void WaitForDispatcherTask(Task task, Dispatcher dispatcher, string operation)
    {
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
            throw new TimeoutException($"Timed out waiting for {operation}.");
        task.GetAwaiter().GetResult();
    }

    private static void WaitForDispatcherCondition(Func<bool> condition, Dispatcher dispatcher, string operation)
    {
        if (condition())
            return;

        var frame = new DispatcherFrame();
        var completed = false;
        var check = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
        var timeout = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(30) };
        check.Tick += (_, _) =>
        {
            if (condition())
            {
                completed = true;
                frame.Continue = false;
            }
        };
        timeout.Tick += (_, _) => frame.Continue = false;
        check.Start();
        timeout.Start();
        Dispatcher.PushFrame(frame);
        check.Stop();
        timeout.Stop();
        Assert.True(completed, $"Timed out waiting for {operation}.");
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            throw new Xunit.Sdk.XunitException($"STA context-menu UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }

    private static void RestoreFile(string path, byte[]? contents)
    {
        if (contents == null)
        {
            if (File.Exists(path))
                File.Delete(path);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, contents);
    }
}
