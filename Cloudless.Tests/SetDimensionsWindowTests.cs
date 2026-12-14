using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class SetDimensionsWindowTests
{
    [Fact]
    public void ConstructorDisplaysInitialDimensionsAndSaveAcceptsInclusiveBounds()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");
            SetDimensionsWindow? window = null;
            try
            {
                window = new SetDimensionsWindow(640.9, 480.7);
                Assert.Equal("640 X 480", GetField<Run>(window, "CurrentDimensionsText").Text);
                Assert.Equal("640", GetField<TextBox>(window, "WidthTextBox").Text);
                Assert.Equal("480", GetField<TextBox>(window, "HeightTextBox").Text);

                GetField<TextBox>(window, "WidthTextBox").Text = "25";
                GetField<TextBox>(window, "HeightTextBox").Text = "19999";
                window.Loaded += (_, _) => typeof(SetDimensionsWindow)
                    .GetMethod("Save_Click", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, new object[] { window, new RoutedEventArgs() });

                Assert.True(window.ShowDialog());
                Assert.Equal(25, window.NewWidth);
                Assert.Equal(19999, window.NewHeight);
            }
            finally
            {
                if (window?.IsVisible == true)
                    window.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static T GetField<T>(object instance, string name) =>
        (T)(instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(instance)
            ?? throw new InvalidOperationException($"Field '{name}' was not found."));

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
            throw new Xunit.Sdk.XunitException($"Set dimensions UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
