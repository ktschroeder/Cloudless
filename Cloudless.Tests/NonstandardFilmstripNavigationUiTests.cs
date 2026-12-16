using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class NonstandardFilmstripNavigationUiTests
{
    [Fact]
    public void SendingSortedGalleryToFilmstripPreservesDisplayedOrder()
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
            bool originalResizeOnOpen = settings.ResizeWindowToNewImageWhenOpeningThroughApp;
            string[] originalHistory = settings.CommandHistory?.Cast<string>().ToArray() ?? Array.Empty<string>();
            string recentFilesPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cloudless", "recent_files.json");
            byte[]? originalRecentFiles = File.Exists(recentFilesPath) ? File.ReadAllBytes(recentFilesPath) : null;
            MainWindow? window = null;
            GalleryWindow? gallery = null;

            try
            {
                settings.CurrentPage = 1;
                settings.ResizeWindowToNewImageWhenOpeningThroughApp = false;
                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();

                gallery = new GalleryWindow(new[] { "a.jpg", "c.jpg", "b.jpg" }) { Owner = window };
                var sortOrderComboBox = (ComboBox)typeof(GalleryWindow)
                    .GetField("SortOrderComboBox", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
                    .GetValue(gallery)!;
                sortOrderComboBox.SelectedItem = sortOrderComboBox.Items
                    .OfType<ComboBoxItem>()
                    .Single(item => Equals(item.Tag, MediaSortOrder.FilenameDescending.ToString()));

                typeof(GalleryWindow).GetMethod("FilmstripButton_Click", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(gallery, new object[] { new Button(), new RoutedEventArgs() });

                string[] filmstripImages = (string[])typeof(MainWindow)
                    .GetField("_filmStripImages", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(window)!;
                Assert.Equal(new[] { "c.jpg", "b.jpg", "a.jpg" }, filmstripImages);
            }
            finally
            {
                if (gallery != null)
                {
                    var sortOrderComboBox = (ComboBox)typeof(GalleryWindow)
                        .GetField("SortOrderComboBox", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
                        .GetValue(gallery)!;
                    sortOrderComboBox.SelectedItem = sortOrderComboBox.Items
                        .OfType<ComboBoxItem>()
                        .Single(item => Equals(item.Tag, MediaSortOrder.Default.ToString()));
                }

                foreach (Window openWindow in app.Windows.OfType<Window>().ToArray())
                    openWindow.Close();
                settings.CurrentPage = originalCurrentPage;
                settings.ResizeWindowToNewImageWhenOpeningThroughApp = originalResizeOnOpen;
                var restoredHistory = new System.Collections.Specialized.StringCollection();
                restoredHistory.AddRange(originalHistory);
                settings.CommandHistory = restoredHistory;
                settings.Save();
                RestoreFile(recentFilesPath, originalRecentFiles);
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void DoubleClickOnThumbnailRaisesOpenRequest()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            try
            {
                var control = new FilmStripControl();
                string? openedPath = null;
                bool openInNewWindow = false;
                control.ThumbnailClicked += (path, openNew) =>
                {
                    openedPath = path;
                    openInNewWindow = openNew;
                };

                control.HandleThumbnailClick("filmstrip-item.mp4", clickCount: 2);

                Assert.Equal("filmstrip-item.mp4", openedPath);
                Assert.Equal(control.OpenSelectedFilesInNewWindows, openInNewWindow);
            }
            finally
            {
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void ArrowNavigationLoadsAndWrapsThroughExplicitFilmstripContents()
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
            string recentFilesPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cloudless", "recent_files.json");
            byte[]? originalRecentFiles = File.Exists(recentFilesPath) ? File.ReadAllBytes(recentFilesPath) : null;
            MainWindow? window = null;

            try
            {
                settings.CurrentPage = 1;
                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();
                string[] paths =
                {
                    Path.Combine(AppContext.BaseDirectory, "TestAssets", "img1-landscape.jpg"),
                    Path.Combine(AppContext.BaseDirectory, "TestAssets", "img2-portrait.jpg")
                };
                var previousContext = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
                try
                {
                    WaitForDispatcherTask(window.ExecuteCommand("o " + paths[0]), window.Dispatcher, "open the initial filmstrip image");
                    window.OpenFilmStrip();
                    window.NonstandardPopulateFilmStrip(paths);

                    Assert.True(window.ShouldNavigateFilmstripContents);
                    Assert.True(Navigate(1));
                    Assert.Equal(paths[1], GetCurrentImagePath(window), ignoreCase: true);

                    Assert.True(Navigate(1));
                    Assert.Equal(paths[0], GetCurrentImagePath(window), ignoreCase: true);
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(previousContext);
                }
            }
            finally
            {
                foreach (Window openWindow in app.Windows.OfType<Window>().ToArray())
                    openWindow.Close();
                settings.CurrentPage = originalCurrentPage;
                var restoredHistory = new System.Collections.Specialized.StringCollection();
                restoredHistory.AddRange(originalHistory);
                settings.CommandHistory = restoredHistory;
                settings.Save();
                RestoreFile(recentFilesPath, originalRecentFiles);
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }

            bool Navigate(int direction)
            {
                var method = typeof(MainWindow).GetMethod("TryNavigateNonstandardFilmstripAsync", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(method);
                var task = Assert.IsAssignableFrom<Task<bool>>(method!.Invoke(window, new object[] { direction }));
                WaitForDispatcherTask(task, window!.Dispatcher, "navigate the explicit filmstrip contents");
                return task.GetAwaiter().GetResult();
            }
        });
    }

    private static string GetCurrentImagePath(MainWindow window) =>
        (string)typeof(MainWindow).GetField("currentlyDisplayedImagePath", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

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
            throw new TimeoutException($"Timed out waiting to {operation}.");
        task.GetAwaiter().GetResult();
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
            throw new Xunit.Sdk.XunitException($"Nonstandard filmstrip navigation UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
