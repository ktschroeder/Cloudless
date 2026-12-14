using Xunit;

namespace Cloudless.Tests;

public sealed class PluginInitializationStateTests
{
    [Fact]
    public void IsVlcInitialized_CanBeUpdatedAndReset()
    {
        PluginInitializationState.IsVlcInitialized = false;
        try
        {
            Assert.False(PluginInitializationState.IsVlcInitialized);

            PluginInitializationState.IsVlcInitialized = true;
            Assert.True(PluginInitializationState.IsVlcInitialized);

            PluginInitializationState.IsVlcInitialized = false;
            Assert.False(PluginInitializationState.IsVlcInitialized);
        }
        finally
        {
            PluginInitializationState.IsVlcInitialized = false;
        }
    }
}
