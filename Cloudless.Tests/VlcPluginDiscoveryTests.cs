using Cloudless.PluginBase;
using System.IO;
using System.Windows.Threading;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
public sealed class VlcPluginDiscoveryTests : IClassFixture<VlcPluginFixture>
{
    private readonly VlcPluginFixture _fixture;

    public VlcPluginDiscoveryTests(VlcPluginFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "PluginIntegration")]
    public void PluginManagerDiscoversVlcPluginForItsSupportedFileTypes()
    {
        var vlcPlugin = _fixture.Plugin;

        Assert.Contains("mp4", vlcPlugin.SupportsFileTypes, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("mkv", vlcPlugin.SupportsFileTypes, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("webm", vlcPlugin.SupportsFileTypes, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(_fixture.Plugins, plugin => plugin.SupportsFileTypes.Contains("jpg", StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("Category", "PluginIntegration")]
    public void PluginManagerDiscoversAnimatedWebpPluginForWebpFiles()
    {
        var webpPlugin = Assert.Single(_fixture.Plugins, plugin => plugin.Name == "Animated WEBP Plugin");

        Assert.Contains("webp", webpPlugin.SupportsFileTypes, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("jpg", webpPlugin.SupportsFileTypes, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Category", "PluginIntegration")]
    public async Task PluginManagerLoadedVlcPluginCreatesAnIVideoPlayerView()
    {
        await RunOnStaThreadAsync(async () =>
        {
            bool isLocalDevelopment = MainWindow.LOCAL_DEV;
            var view = await _fixture.Plugin.CreateView();
            var videoPlayer = Assert.IsAssignableFrom<Cloudless.PluginBase.IVideoPlayer>(view);
            var hostWindow = new System.Windows.Window
            {
                Width = 320,
                Height = 240,
                Content = view
            };
            try
            {
                if (isLocalDevelopment)
                    hostWindow.Show();

                Assert.Equal(TimeSpan.Zero, videoPlayer.GetDuration());
                videoPlayer.SetVolume(37);
                Assert.Equal(37, videoPlayer.GetVolume());

                if (isLocalDevelopment)
                {
                    var mediaPlayerField = view!.GetType().GetField(
                        "_mediaPlayer",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    Assert.NotNull(mediaPlayerField);
                    for (int attempt = 0; attempt < 100 && mediaPlayerField!.GetValue(view) == null; attempt++)
                        await Task.Delay(50);
                    Assert.NotNull(mediaPlayerField!.GetValue(view));

                    videoPlayer.SetVolume(150);
                    Assert.Equal(150, videoPlayer.GetVolume());
                    videoPlayer.SetVolume(250);
                    Assert.Equal(200, videoPlayer.GetVolume());
                }

                videoPlayer.Mute();
                Assert.True(videoPlayer.IsMuted());
                videoPlayer.Unmute();
                Assert.False(videoPlayer.IsMuted());
            }
            finally
            {
                if (hostWindow.IsVisible)
                    hostWindow.Close();
                videoPlayer.Dispose();
            }
        });
    }

    private static Task RunOnStaThreadAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));

            try
            {
                var task = action();
                task.ContinueWith(
                    _ => dispatcher.BeginInvokeShutdown(DispatcherPriority.Background),
                    TaskScheduler.Default);
                Dispatcher.Run();
                task.GetAwaiter().GetResult();
                completion.SetResult();
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}

public sealed class VlcPluginFixture
{
    public List<IPlugin> Plugins { get; }
    public IPlugin Plugin { get; }

    public VlcPluginFixture()
    {
        Plugins = new[]
            {
                LoadBuiltPlugin("Cloudless.AnimatedWebpPlugin"),
                LoadBuiltPlugin("Cloudless.VlcPlugin")
            }
            .SelectMany(assembly => PluginManager.CreateCommands(assembly))
            .ToList();
        Plugin = Plugins.Single(plugin => plugin.Name == "VLC Plugin");
    }

    private static System.Reflection.Assembly LoadBuiltPlugin(string projectName)
    {
        var outputDirectory = new DirectoryInfo(AppContext.BaseDirectory);
        string configuration = outputDirectory.Parent?.Name ?? "Debug";

        for (var directory = outputDirectory; directory != null; directory = directory.Parent)
        {
            string assemblyPath = Path.Combine(
                directory.FullName,
                projectName,
                "bin",
                configuration,
                "net8.0-windows",
                $"{projectName}.dll");

            if (File.Exists(assemblyPath))
                return PluginManager.LoadPlugin(assemblyPath);
        }

        throw new FileNotFoundException($"Could not find the built plugin assembly for {projectName}.");
    }
}
