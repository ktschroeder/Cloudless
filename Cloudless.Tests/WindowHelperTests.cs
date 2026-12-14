using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class WindowHelperTests
{
    [Fact]
    public void HandleKeyDown_NavigatesTabsWithArrowKeysAndWasdAliases()
    {
        RunWithWindow((window, tabs) =>
        {
            var right = CreateKeyEvent(window, Key.Right);
            WindowHelper.HandleKeyDown(window, right);
            Assert.Equal(1, tabs.SelectedIndex);
            Assert.True(right.Handled);

            var moveLeftWithA = CreateKeyEvent(window, Key.A);
            WindowHelper.HandleKeyDown(window, moveLeftWithA);
            Assert.Equal(0, tabs.SelectedIndex);
            Assert.True(moveLeftWithA.Handled);

            WindowHelper.HandleKeyDown(window, CreateKeyEvent(window, Key.Left));
            Assert.Equal(2, tabs.SelectedIndex);
        });
    }

    [Fact]
    public void HandleMouseWheel_NavigatesTabsAndWrapsAtBothEnds()
    {
        RunWithWindow((window, tabs) =>
        {
            var wheelUp = CreateMouseWheelEvent(120);
            WindowHelper.HandleMouseWheel(window, wheelUp);
            Assert.Equal(2, tabs.SelectedIndex);
            Assert.True(wheelUp.Handled);

            var wheelDown = CreateMouseWheelEvent(-120);
            WindowHelper.HandleMouseWheel(window, wheelDown);
            Assert.Equal(0, tabs.SelectedIndex);
            Assert.True(wheelDown.Handled);
        });
    }

    [Fact]
    public void HandleKeyDown_LeavesNavigationUnhandledWithoutTabsAndClosesOnEscape()
    {
        RunWithWindow((window, tabs) =>
        {
            tabs.Items.Clear();
            var navigationKey = CreateKeyEvent(window, Key.Right);

            WindowHelper.HandleKeyDown(window, navigationKey);

            Assert.False(navigationKey.Handled);

            bool closed = false;
            window.Closed += (_, _) => closed = true;
            var escapeKey = CreateKeyEvent(window, Key.Escape);
            WindowHelper.HandleKeyDown(window, escapeKey);

            Assert.True(escapeKey.Handled);
            Assert.True(closed);
        });
    }

    private static void RunWithWindow(Action<Window, TabControl> action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Window? window = null;
            try
            {
                var tabs = new TabControl
                {
                    Items =
                    {
                        new TabItem { Header = "First" },
                        new TabItem { Header = "Second" },
                        new TabItem { Header = "Third" }
                    }
                };
                window = new Window { Content = tabs, Width = 300, Height = 200 };
                window.Show();
                window.UpdateLayout();
                action(window, tabs);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                window?.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            throw new Xunit.Sdk.XunitException($"Window helper UI test failed: {failure}");
    }

    private static KeyEventArgs CreateKeyEvent(Window window, Key key) => new(
        Keyboard.PrimaryDevice,
        PresentationSource.FromVisual(window)!,
        Environment.TickCount,
        key)
    {
        RoutedEvent = Keyboard.KeyDownEvent
    };

    private static MouseWheelEventArgs CreateMouseWheelEvent(int delta) => new(
        Mouse.PrimaryDevice,
        Environment.TickCount,
        delta)
    {
        RoutedEvent = Mouse.MouseWheelEvent
    };

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
