using System.Collections.Specialized;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class FilmstripDirectoryCommandUiTests
{
    [Fact]
    public void DirectoryCommandUsesMediaParentFiltersFilesAndLeavesContentsUnchangedOnInvalidPath()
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
            string[] originalHistory = settings.CommandHistory?.Cast<string>().ToArray() ?? Array.Empty<string>();
            MainWindow? window = null;
            try
            {
                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();
                var previousContext = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
                try
                {
                    window.ExecuteCommand("fs d -td").GetAwaiter().GetResult();
                    Assert.Contains("media must be loaded", window.LastMessage);
                    Assert.Null(GetField<FilmStripWindow?>(window, "_filmStripWindow"));

                    string mediaPath = Path.Combine(AppContext.BaseDirectory, "TestAssets", "img1-landscape.jpg");
                    window.ExecuteCommand($"fs d \"{mediaPath}\"").GetAwaiter().GetResult();

                    var expectedFiles = Directory.GetFiles(Path.GetDirectoryName(mediaPath)!)
                        .Where(path => FileTypeManager.GetFileTypes().Any(type =>
                            string.Equals(Path.GetExtension(path).TrimStart('.'), type.Extension, StringComparison.OrdinalIgnoreCase)))
                        .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    var filmstripFiles = GetField<string[]>(window, "_filmStripImages");
                    Assert.Equal(expectedFiles, filmstripFiles.OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
                    Assert.True(window.NonstandardFilmstrip);
                    Assert.True(window.ShouldNavigateFilmstripContents);
                    Assert.True(GetField<FilmStripWindow>(window, "_filmStripWindow").IsVisible);

                    window.ExecuteCommand("fs d \"Z:\\cloudless-missing-filmstrip-directory\"").GetAwaiter().GetResult();

                    Assert.Contains("Filmstrip path not found", window.LastMessage);
                    Assert.Equal(expectedFiles, GetField<string[]>(window, "_filmStripImages").OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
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
                var restoredHistory = new StringCollection();
                restoredHistory.AddRange(originalHistory);
                settings.CommandHistory = restoredHistory;
                settings.Save();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static T GetField<T>(object instance, string name)
    {
        FieldInfo field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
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
            throw new Xunit.Sdk.XunitException($"Filmstrip directory command UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
