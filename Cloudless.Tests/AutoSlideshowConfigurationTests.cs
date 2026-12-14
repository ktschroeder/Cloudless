using Xunit;

namespace Cloudless.Tests;

public sealed class AutoSlideshowConfigurationTests
{
    [Fact]
    public void TrySetAcceptsValidCommandsAndRejectsInvalidCommandsWithoutReplacingCurrentValue()
    {
        AutoSlideshowConfiguration.Clear();
        try
        {
            Assert.True(AutoSlideshowConfiguration.TrySet("ss shuffle 180"));
            Assert.Equal("ss shuffle 180", AutoSlideshowConfiguration.Command);

            Assert.False(AutoSlideshowConfiguration.TrySet("ss status"));
            Assert.Equal("ss shuffle 180", AutoSlideshowConfiguration.Command);
        }
        finally
        {
            AutoSlideshowConfiguration.Clear();
        }
    }

    [Fact]
    public void LoadOverwritesOrClearsTheGlobalCommandAndRejectsInvalidValues()
    {
        AutoSlideshowConfiguration.Clear();
        try
        {
            Assert.True(AutoSlideshowConfiguration.Load("slideshow triggers shuffle"));
            Assert.Equal("slideshow triggers shuffle", AutoSlideshowConfiguration.Command);

            Assert.True(AutoSlideshowConfiguration.Load(null));
            Assert.Null(AutoSlideshowConfiguration.Command);

            Assert.True(AutoSlideshowConfiguration.TrySet("ss 20"));
            Assert.False(AutoSlideshowConfiguration.Load("ss pause"));
            Assert.Null(AutoSlideshowConfiguration.Command);
        }
        finally
        {
            AutoSlideshowConfiguration.Clear();
        }
    }

    [Fact]
    public void TryGetParsedCommand_ReturnsParsedValueOnlyWhenAValidCommandIsConfigured()
    {
        AutoSlideshowConfiguration.Clear();
        try
        {
            Assert.False(AutoSlideshowConfiguration.TryGetParsedCommand(out CommandParseResult? noCommand));
            Assert.Null(noCommand);

            Assert.True(AutoSlideshowConfiguration.TrySet("ss shuffle 180"));
            Assert.True(AutoSlideshowConfiguration.TryGetParsedCommand(out CommandParseResult? parsed));
            Assert.NotNull(parsed);
            Assert.True(parsed!.IsComplete);

            Assert.True(AutoSlideshowConfiguration.Load(null));
            Assert.False(AutoSlideshowConfiguration.TryGetParsedCommand(out CommandParseResult? cleared));
            Assert.Null(cleared);
        }
        finally
        {
            AutoSlideshowConfiguration.Clear();
        }
    }
}
