using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class GlobalFocusVisualTests
{
    [Fact]
    public void KeyboardFocusedControlsHaveNoFocusVisualStyle()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            Window? window = null;
            try
            {
                var button = new Button
                {
                    Content = "Button",
                    FocusVisualStyle = new Style(typeof(Control))
                };
                var textBox = new TextBox
                {
                    FocusVisualStyle = new Style(typeof(Control))
                };
                var scrollViewer = new ScrollViewer
                {
                    Content = new TextBlock { Text = "Scrollable content" },
                    Focusable = true,
                    FocusVisualStyle = new Style(typeof(Control))
                };
                window = new Window
                {
                    Content = new StackPanel
                    {
                        Children = { button, textBox, scrollViewer }
                    }
                };
                window.Show();
                window.UpdateLayout();

                Keyboard.Focus(button);
                Assert.Null(button.FocusVisualStyle);
                Keyboard.Focus(textBox);
                Assert.Null(textBox.FocusVisualStyle);
                Keyboard.Focus(scrollViewer);
                Assert.Null(scrollViewer.FocusVisualStyle);
            }
            finally
            {
                window?.Close();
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
            throw new Xunit.Sdk.XunitException($"Global focus visual test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
