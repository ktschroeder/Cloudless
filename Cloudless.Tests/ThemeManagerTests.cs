using System.Reflection;
using System.Windows;
using System.Windows.Media;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class ThemeManagerTests
{
    [Fact]
    public void ApplyThemeGlobalResources_UsesLightFallbackAndUpdatesDarkResources()
    {
        RunWithApplication(() =>
        {
            ThemeManager.ApplyThemeGlobalResources($"theme-test-{Guid.NewGuid():N}");
            ThemeManager.ApplyThemeGlobalResources(string.Empty);

            Assert.Equal(Color.FromArgb(0xFF, 0xF9, 0xF9, 0xF9),
                Assert.IsType<Color>(Application.Current.Resources["WindowBackgroundColor"]));
            Assert.Equal(Color.FromArgb(0xFF, 0x22, 0x22, 0x22),
                Assert.IsType<Color>(Application.Current.Resources["PrimaryForegroundColor"]));

            ThemeManager.ApplyThemeGlobalResources("Dark");

            Assert.Equal(Color.FromArgb(0xFF, 0x1E, 0x1E, 0x1E),
                Assert.IsType<Color>(Application.Current.Resources["WindowBackgroundColor"]));
            Assert.Equal(Color.FromArgb(0xFF, 0xF0, 0xF0, 0xF0),
                Assert.IsType<Color>(Application.Current.Resources["PrimaryForegroundColor"]));
            Assert.Equal(Color.FromArgb(0xCC, 0x1E, 0x1E, 0x1E),
                Assert.IsType<SolidColorBrush>(Application.Current.Resources["CommandPaletteBackground"]).Color);
        });
    }

    private static void RunWithApplication(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            throw new Xunit.Sdk.XunitException($"Theme manager UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
