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
public sealed class ZenModeUiTests
{
    [Fact]
    public void DisabledZenModeTogglesAndRestoresLoadedImageAndConfiguredBackground()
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
            bool originalDisableZenMode = settings.DisableZenMode;
            string originalBackground = settings.Background;
            int originalCurrentPage = settings.CurrentPage;
            string[] originalHistory = settings.CommandHistory?.Cast<string>().ToArray() ?? Array.Empty<string>();
            string recentFilesPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cloudless", "recent_files.json");
            byte[]? originalRecentFiles = File.Exists(recentFilesPath) ? File.ReadAllBytes(recentFilesPath) : null;
            MainWindow? window = null;

            try
            {
                settings.DisableZenMode = true;
                settings.Background = "white";
                settings.CurrentPage = 1;
                settings.Save();

                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();
                string imagePath = Path.Combine(AppContext.BaseDirectory, "TestAssets", "img1-landscape.jpg");
                var previousContext = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
                try
                {
                    WaitForDispatcherTask(window.ExecuteCommand("o " + imagePath), window.Dispatcher, "open an image before entering Zen mode");
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(previousContext);
                }

                var image = GetPrivateField<Image>(window, "ImageDisplay");
                var videoHost = GetPrivateField<ContentControl>(window, "VideoHost");
                Assert.NotNull(image.Source);
                Assert.Equal(Visibility.Visible, image.Visibility);

                window.SimulateKeyEvent(System.Windows.Input.Key.Z, shift: false, control: false, alt: false).GetAwaiter().GetResult();

                Assert.True(GetPrivateField<bool>(window, "isZen"));
                Assert.Equal(Visibility.Collapsed, image.Visibility);
                Assert.Equal(0, videoHost.Width);
                Assert.Equal(0, videoHost.Height);
                Assert.Equal(Colors.Black, Assert.IsType<SolidColorBrush>(window.Background).Color);

                window.SimulateKeyEvent(System.Windows.Input.Key.Z, shift: false, control: false, alt: false).GetAwaiter().GetResult();

                Assert.False(GetPrivateField<bool>(window, "isZen"));
                Assert.Equal(Visibility.Visible, image.Visibility);
                Assert.True(double.IsNaN(videoHost.Width));
                Assert.True(double.IsNaN(videoHost.Height));
                Assert.Equal(Colors.White, Assert.IsType<SolidColorBrush>(window.Background).Color);
            }
            finally
            {
                foreach (Window openWindow in app.Windows.OfType<Window>().ToArray())
                    openWindow.Close();
                settings.DisableZenMode = originalDisableZenMode;
                settings.Background = originalBackground;
                settings.CurrentPage = originalCurrentPage;
                settings.CommandHistory = ToStringCollection(originalHistory);
                settings.Save();
                RestoreFile(recentFilesPath, originalRecentFiles);
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static T GetPrivateField<T>(object instance, string name)
    {
        FieldInfo field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException($"Field '{name}' was not found.");
        return (T)field.GetValue(instance)!;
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
            throw new TimeoutException($"Timed out waiting to {operation}.");
        task.GetAwaiter().GetResult();
    }

    private static System.Collections.Specialized.StringCollection ToStringCollection(string[] values)
    {
        var collection = new System.Collections.Specialized.StringCollection();
        collection.AddRange(values);
        return collection;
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
            throw new Xunit.Sdk.XunitException($"Zen mode UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
