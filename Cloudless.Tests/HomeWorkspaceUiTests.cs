using System.Collections.Specialized;
using System.IO;
using System.Reflection;
using System.Windows;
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
