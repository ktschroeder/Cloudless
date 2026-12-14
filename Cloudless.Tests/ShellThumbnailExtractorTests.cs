using System.IO;
using Xunit;

namespace Cloudless.Tests;

public sealed class ShellThumbnailExtractorTests
{
    [Fact]
    public void TrySaveShellThumbnail_ReturnsFalseForMissingSourceWithoutCreatingOutput()
    {
        string sourcePath = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.png");
        string outputPath = Path.Combine(Path.GetTempPath(), $"thumbnail-{Guid.NewGuid():N}.png");

        bool result = ShellThumbnailExtractor.TrySaveShellThumbnail(sourcePath, outputPath, 128, 128);

        Assert.False(result);
        Assert.False(File.Exists(outputPath));
    }
}
