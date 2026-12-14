using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class InputDisplayOverlayWindowTests
{
    [Fact]
    public void InputUpdatesRefreshHeldKeysMouseButtonsAndRecentActivity()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            InputDisplayOverlayWindow? overlay = null;
            try
            {
                overlay = new InputDisplayOverlayWindow();
                overlay.Show();
                overlay.UpdateLayout();
                overlay.UpdateInput("Ctrl + Shift + A", true, false, true, new[] { "Ctrl + Shift + A" });

                Assert.Equal("Keys held: Ctrl + Shift + A", GetField<TextBlock>(overlay, "_heldKeysText").Text);
                Assert.Equal(Color.FromArgb(255, 255, 190, 72), GetBackground(overlay, "_leftButton"));
                Assert.Equal(Color.FromArgb(35, 255, 255, 255), GetBackground(overlay, "_centerButton"));
                Assert.Equal(Color.FromArgb(255, 255, 190, 72), GetBackground(overlay, "_rightButton"));
                Assert.Equal("Ctrl + Shift + A", GetField<List<TextBlock>>(overlay, "_activityLines")[0].Text);

                overlay.UpdateInput(string.Empty, false, false, false, Array.Empty<string>());

                Assert.Equal("Keys held: —", GetField<TextBlock>(overlay, "_heldKeysText").Text);
                Assert.Equal(Color.FromArgb(35, 255, 255, 255), GetBackground(overlay, "_leftButton"));
                Assert.Equal(Color.FromArgb(35, 255, 255, 255), GetBackground(overlay, "_rightButton"));
                Assert.Equal(string.Empty, GetField<List<TextBlock>>(overlay, "_activityLines")[0].Text);
                Assert.Equal(0, GetField<List<TextBlock>>(overlay, "_activityLines")[0].Opacity);
            }
            finally
            {
                overlay?.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static Color GetBackground(InputDisplayOverlayWindow overlay, string fieldName)
    {
        var border = GetField<Border>(overlay, fieldName);
        return Assert.IsType<SolidColorBrush>(border.Background).Color;
    }

    private static T GetField<T>(object instance, string name)
    {
        FieldInfo field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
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
            throw new Xunit.Sdk.XunitException($"Input display overlay UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
