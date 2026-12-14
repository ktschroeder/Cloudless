using System.IO;
using System.Windows.Threading;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
public sealed class PreloadManagerTests
{
    [Fact]
    public void PreloadWindow_CachesFrozenBitmapForSupportedImage()
    {
        var settings = Cloudless.Properties.Settings.Default;
        bool originalPreloadSetting = settings.PreloadImages;
        settings.PreloadImages = true;
        string imagePath = Path.Combine(AppContext.BaseDirectory, "TestAssets", "img1-landscape.jpg");

        try
        {
            Assert.True(File.Exists(imagePath));
            using var manager = new PreloadManager(Dispatcher.CurrentDispatcher);

            manager.PreloadWindow(0, new[] { imagePath });

            Assert.True(SpinWait.SpinUntil(() => manager.TryGet(imagePath, out _), TimeSpan.FromSeconds(10)),
                "The image was not added to the preload cache in time.");
            Assert.True(manager.TryGet(imagePath, out var image));
            Assert.NotNull(image);
            Assert.True(image!.IsFrozen);
            Assert.True(image.PixelWidth > 0);
            Assert.Contains("img1-landscape.jpg", manager.GetPreloadCacheKeys());
        }
        finally
        {
            settings.PreloadImages = originalPreloadSetting;
        }
    }

    [Fact]
    public void PreloadWindow_DoesNotScheduleOrCacheImagesWhenPreloadingIsDisabled()
    {
        var settings = Cloudless.Properties.Settings.Default;
        bool originalPreloadSetting = settings.PreloadImages;
        settings.PreloadImages = false;

        try
        {
            string imagePath = Path.Combine(AppContext.BaseDirectory, "TestAssets", "img1-landscape.jpg");
            using var manager = new PreloadManager(Dispatcher.CurrentDispatcher);

            manager.PreloadWindow(0, new[] { imagePath });

            Assert.False(manager.TryGet(imagePath, out var image));
            Assert.Null(image);
            Assert.Empty(manager.GetPreloadCacheKeys());
        }
        finally
        {
            settings.PreloadImages = originalPreloadSetting;
        }
    }
}
