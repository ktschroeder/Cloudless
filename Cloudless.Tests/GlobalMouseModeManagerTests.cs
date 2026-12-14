using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
public sealed class GlobalMouseModeManagerTests
{
    [Fact]
    public void SwapToPreviousMode_TogglesBetweenTheTwoMostRecentModes()
    {
        GlobalMouseModeManager.Reset();
        try
        {
            Assert.False(GlobalMouseModeManager.SwapToPreviousMode());

            GlobalMouseModeManager.SetMode(CloudlessMouseMode.Exploration);
            GlobalMouseModeManager.SetMode(CloudlessMouseMode.Paging);

            Assert.True(GlobalMouseModeManager.SwapToPreviousMode());
            Assert.Equal(CloudlessMouseMode.Exploration, GlobalMouseModeManager.CurrentMode);

            Assert.True(GlobalMouseModeManager.SwapToPreviousMode());
            Assert.Equal(CloudlessMouseMode.Paging, GlobalMouseModeManager.CurrentMode);
        }
        finally
        {
            GlobalMouseModeManager.Reset();
        }
    }
}
