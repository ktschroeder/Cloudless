using System.Collections.Specialized;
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
public sealed class HomeWorkspaceUiTests
{
    [Fact]
    public void SaveHomeCommandWritesHomeWorkspaceWithoutAddingItToRecentWorkspaces()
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
            int originalCurrentPage = settings.CurrentPage;
            string[] originalRecentWorkspaces = settings.RecentWorkspaces?.Cast<string>().ToArray() ?? Array.Empty<string>();
            string homePath = Path.Combine(MainWindow.workspaceFilesPath, "home.cloudless");
            byte[]? originalHomeWorkspace = File.Exists(homePath) ? File.ReadAllBytes(homePath) : null;
            MainWindow? window = null;
            try
            {
                Directory.CreateDirectory(MainWindow.workspaceFilesPath);
                settings.CurrentPage = 1;
                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();

                window.ExecuteCommand("ws save HOME").GetAwaiter().GetResult();

                Assert.Contains("Saved home workspace", window.LastMessage);
                var savedWorkspace = Assert.IsType<CloudlessWorkspace>(WorkspacePersistence.Load(homePath));
                Assert.Equal("home", savedWorkspace.WorkspaceName, ignoreCase: true);
                Assert.Single(savedWorkspace.CloudlessWindows);
                Assert.Equal(originalRecentWorkspaces, settings.RecentWorkspaces?.Cast<string>() ?? Array.Empty<string>());
            }
            finally
            {
                foreach (Window openWindow in app.Windows.OfType<Window>().ToArray())
                    openWindow.Close();
                settings.CurrentPage = originalCurrentPage;
                var recentWorkspaces = new StringCollection();
                recentWorkspaces.AddRange(originalRecentWorkspaces);
                settings.RecentWorkspaces = recentWorkspaces;
                settings.Save();
                RestoreFile(homePath, originalHomeWorkspace);
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void HomeHotkeyAndContextMenuLoadHomeWithoutAddingACommandToHistory()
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
            int originalCurrentPage = settings.CurrentPage;
            string[] originalHistory = settings.CommandHistory?.Cast<string>().ToArray() ?? Array.Empty<string>();
            string[] originalRecentWorkspaces = settings.RecentWorkspaces?.Cast<string>().ToArray() ?? Array.Empty<string>();
            string homePath = Path.Combine(MainWindow.workspaceFilesPath, "home.cloudless");
            string undoLoadPath = Path.Combine(MainWindow.workspaceFilesPath, "_system_undoload.cloudless");
            string undoLoadSlotPath = Path.Combine(MainWindow.workspaceFilesPath, "_system_undoload_slot.cloudless");
            string recentFilesPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cloudless", "recent_files.json");
            byte[]? originalHomeWorkspace = File.Exists(homePath) ? File.ReadAllBytes(homePath) : null;
            byte[]? originalUndoLoadWorkspace = File.Exists(undoLoadPath) ? File.ReadAllBytes(undoLoadPath) : null;
            byte[]? originalUndoLoadSlotWorkspace = File.Exists(undoLoadSlotPath) ? File.ReadAllBytes(undoLoadSlotPath) : null;
            byte[]? originalRecentFiles = File.Exists(recentFilesPath) ? File.ReadAllBytes(recentFilesPath) : null;
            string? originalAutoSlideshowCommand = AutoSlideshowConfiguration.Command;
            var closedWindowsHistoryField = typeof(ClosedWindowsHistory).GetField("_closedWindows", BindingFlags.Static | BindingFlags.NonPublic)!;
            var originalClosedWindowsHistory = ((List<CloudlessWindowState>)closedWindowsHistoryField.GetValue(null)!).ToList();
            MainWindow? window = null;

            try
            {
                settings.CurrentPage = 1;
                settings.Save();
                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();
                window.ExecuteCommand("ws save home").GetAwaiter().GetResult();

                string[] expectedHistory = { "echo prior command" };
                settings.CommandHistory = ToStringCollection(expectedHistory);
                settings.Save();

                settings.CurrentPage = 2;
                settings.Save();
                var previousSynchronizationContext = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
                try
                {
                    WaitForDispatcherTask(
                        window.SimulateKeyEvent(Key.H, shift: true, control: true, alt: true),
                        window.Dispatcher,
                        "the home hotkey to load the home workspace");
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(previousSynchronizationContext);
                }

                Assert.Equal(1, settings.CurrentPage);
                Assert.Equal(expectedHistory, settings.CommandHistory!.Cast<string>());

                settings.CurrentPage = 2;
                settings.Save();
                var contextMenu = (ContextMenu)typeof(MainWindow)
                    .GetField("ImageContextMenu", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
                    .GetValue(window)!;
                var moreMenu = Assert.Single(contextMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "More...");
                var goHomeItem = Assert.Single(moreMenu.Items.OfType<MenuItem>(), item => item.Header?.ToString() == "Go to Home workspace");
                previousSynchronizationContext = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
                try
                {
                    goHomeItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, goHomeItem));
                    WaitForDispatcherCondition(
                        () => settings.CurrentPage == 1,
                        window.Dispatcher,
                        "the context-menu item to load the home workspace");
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(previousSynchronizationContext);
                }

                Assert.Equal(expectedHistory, settings.CommandHistory!.Cast<string>());
            }
            finally
            {
                foreach (Window openWindow in app.Windows.OfType<Window>().ToArray())
                    openWindow.Close();
                settings.CurrentPage = originalCurrentPage;
                settings.CommandHistory = ToStringCollection(originalHistory);
                settings.RecentWorkspaces = ToStringCollection(originalRecentWorkspaces);
                settings.Save();
                RestoreFile(homePath, originalHomeWorkspace);
                RestoreFile(undoLoadPath, originalUndoLoadWorkspace);
                RestoreFile(undoLoadSlotPath, originalUndoLoadSlotWorkspace);
                RestoreFile(recentFilesPath, originalRecentFiles);
                AutoSlideshowConfiguration.Load(originalAutoSlideshowCommand);
                closedWindowsHistoryField.SetValue(null, originalClosedWindowsHistory);
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void ResetCanBeUndoneToRestoreThePreviousMediaWorkspace()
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
            int originalCurrentPage = settings.CurrentPage;
            string[] originalHistory = settings.CommandHistory?.Cast<string>().ToArray() ?? Array.Empty<string>();
            string[] originalRecentWorkspaces = settings.RecentWorkspaces?.Cast<string>().ToArray() ?? Array.Empty<string>();
            string undoCloseAllPath = Path.Combine(MainWindow.workspaceFilesPath, "_system_undocloseall.cloudless");
            byte[]? originalUndoCloseAll = File.Exists(undoCloseAllPath) ? File.ReadAllBytes(undoCloseAllPath) : null;
            var closedWindowsHistoryField = typeof(ClosedWindowsHistory).GetField("_closedWindows", BindingFlags.Static | BindingFlags.NonPublic)!;
            var originalClosedWindowsHistory = ((List<CloudlessWindowState>)closedWindowsHistoryField.GetValue(null)!).ToList();

            try
            {
                settings.CurrentPage = 1;
                settings.Save();
                var window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();
                string imagePath = Path.Combine(AppContext.BaseDirectory, "TestAssets", "img1-landscape.jpg");

                var previousSynchronizationContext = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
                try
                {
                    WaitForDispatcherTask(
                        window.ExecuteCommand("o " + imagePath),
                        window.Dispatcher,
                        "open media before reset");
                    WaitForDispatcherTask(
                        window.ExecuteCommand("reset"),
                        window.Dispatcher,
                        "reset to create a fresh window");
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(previousSynchronizationContext);
                }

                var freshWindow = Assert.Single(app.Windows.OfType<MainWindow>());
                Assert.NotSame(window, freshWindow);
                Assert.Equal("Reset done. Undo with 'ws undocloseall'.", freshWindow.LastMessage);
                Assert.Empty(app.Windows.OfType<LoadingWindow>());

                previousSynchronizationContext = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(freshWindow.Dispatcher));
                try
                {
                    WaitForDispatcherTask(
                        freshWindow.ExecuteCommand("ws undocloseall"),
                        freshWindow.Dispatcher,
                        "undo reset and restore the media workspace");
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(previousSynchronizationContext);
                }

                var restoredWindow = Assert.Single(app.Windows.OfType<MainWindow>());
                Assert.Equal(Path.GetFullPath(imagePath), Path.GetFullPath((string)typeof(MainWindow)
                    .GetField("currentlyDisplayedImagePath", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(restoredWindow)!));
                Assert.Empty(app.Windows.OfType<LoadingWindow>());
            }
            finally
            {
                foreach (Window openWindow in app.Windows.OfType<Window>().ToArray())
                    openWindow.Close();
                settings.CurrentPage = originalCurrentPage;
                settings.CommandHistory = ToStringCollection(originalHistory);
                settings.RecentWorkspaces = ToStringCollection(originalRecentWorkspaces);
                settings.Save();
                RestoreFile(undoCloseAllPath, originalUndoCloseAll);
                closedWindowsHistoryField.SetValue(null, originalClosedWindowsHistory);
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void UndoCloseAllWithoutSnapshotShowsMessageAndKeepsCurrentWindow()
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
            int originalCurrentPage = settings.CurrentPage;
            string[] originalHistory = settings.CommandHistory?.Cast<string>().ToArray() ?? Array.Empty<string>();
            string undoCloseAllPath = Path.Combine(MainWindow.workspaceFilesPath, "_system_undocloseall.cloudless");
            byte[]? originalUndoCloseAll = File.Exists(undoCloseAllPath) ? File.ReadAllBytes(undoCloseAllPath) : null;

            try
            {
                if (File.Exists(undoCloseAllPath))
                    File.Delete(undoCloseAllPath);
                settings.CurrentPage = 1;

                var window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();
                window.ExecuteCommand("ws undocloseall").GetAwaiter().GetResult();

                Assert.Equal("No workspace snapshot is available to undo the last close-all or shutdown.", window.LastMessage);
                Assert.Contains(window, app.Windows.OfType<MainWindow>());
                Assert.True(window.IsVisible);
            }
            finally
            {
                foreach (Window openWindow in app.Windows.OfType<Window>().ToArray())
                    openWindow.Close();
                settings.CurrentPage = originalCurrentPage;
                settings.CommandHistory = ToStringCollection(originalHistory);
                settings.Save();
                RestoreFile(undoCloseAllPath, originalUndoCloseAll);
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static System.Collections.Specialized.StringCollection ToStringCollection(string[] values)
    {
        var collection = new System.Collections.Specialized.StringCollection();
        collection.AddRange(values);
        return collection;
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
        bool completed = false;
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

    private static void RestoreFile(string path, byte[]? originalContents)
    {
        if (originalContents == null)
        {
            if (File.Exists(path))
                File.Delete(path);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, originalContents);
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
            throw new Xunit.Sdk.XunitException($"Home workspace UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
