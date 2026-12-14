using System.Reflection;
using System.Windows;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class InputDisplayManagerLifecycleTests
{
    [Fact]
    public void ToggleAndShutdownCreateAndDisposeTheGlobalInputSession()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                InputDisplayManager.Shutdown();
                Assert.False(InputDisplayManager.IsEnabled);

                InputDisplayManager.SetEnabled(true);
                Assert.True(InputDisplayManager.IsEnabled);

                InputDisplayManager.SetEnabled(true);
                Assert.True(InputDisplayManager.IsEnabled);

                InputDisplayManager.Toggle();
                Assert.False(InputDisplayManager.IsEnabled);

                InputDisplayManager.Toggle();
                Assert.True(InputDisplayManager.IsEnabled);
                InputDisplayManager.Shutdown();
                Assert.False(InputDisplayManager.IsEnabled);
                InputDisplayManager.Shutdown();
                Assert.False(InputDisplayManager.IsEnabled);
            }
            finally
            {
                InputDisplayManager.Shutdown();
                foreach (Window window in app.Windows.OfType<Window>().ToArray())
                    window.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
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
            throw new Xunit.Sdk.XunitException($"Input display manager UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
