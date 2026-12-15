using System.Collections.Specialized;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class OverlayMessageQueueUiTests
{
    [Fact]
    public void MainWindowMessagesRemainAboveTheirAlwaysOnBottomOwner()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            var settings = Cloudless.Properties.Settings.Default;
            string[] originalHistory = settings.SystemMessageHistory?.Cast<string>().ToArray() ?? Array.Empty<string>();
            bool originalLayoutLocked = MainWindow.LayoutLocked;
            MainWindow? window = null;
            try
            {
                MainWindow.LayoutLocked = false;
                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();
                WaitForDispatcherCondition(
                    () => typeof(MainWindow).GetField("overlayWindow", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(window) is OverlayMessageWindow,
                    window.Dispatcher,
                    "the system-message overlay to initialize");

                window.Bottommost = true;
                window.SendWindowToBack();
                window.Message("visible above bottommost owner", TimeSpan.FromSeconds(5));

                var overlay = GetField<OverlayMessageWindow>(window, "overlayWindow");
                Assert.True(overlay.IsVisible);
                Assert.True(GetWindowZOrder(overlay) < GetWindowZOrder(window));
            }
            finally
            {
                window?.Close();
                MainWindow.LayoutLocked = originalLayoutLocked;
                var restoredHistory = new StringCollection();
                restoredHistory.AddRange(originalHistory);
                settings.SystemMessageHistory = restoredHistory;
                settings.Save();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    [Fact]
    public void VisibleMessagesAreDisplayedOneAtATimeAndAdvanceAfterTheirDuration()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");

            var settings = Cloudless.Properties.Settings.Default;
            string[] originalHistory = settings.SystemMessageHistory?.Cast<string>().ToArray() ?? Array.Empty<string>();
            var stack = new StackPanel();
            var window = new Window { Width = 400, Height = 300, Content = stack };
            OverlayMessageManager? manager = null;

            try
            {
                window.Show();
                manager = new OverlayMessageManager(stack);
                manager.ShowOverlayMessage("first queued message", TimeSpan.FromMilliseconds(40), mute: false);
                manager.ShowOverlayMessage("second queued message", TimeSpan.FromMilliseconds(40), mute: false);

                Assert.Equal("first queued message", Assert.IsType<TextBlock>(Assert.Single(stack.Children)).Text);
                WaitForDispatcherCondition(
                    () => stack.Children.OfType<TextBlock>().Any(message => message.Text == "second queued message"),
                    window.Dispatcher,
                    "the second queued message to appear");
                Assert.Equal("second queued message", Assert.IsType<TextBlock>(Assert.Single(stack.Children)).Text);

                WaitForDispatcherCondition(() => stack.Children.Count == 0, window.Dispatcher, "the queued message to expire");
                Assert.Equal(2, manager.GetMessageHistory().Count);
                Assert.EndsWith(" - first queued message", manager.GetMessageHistory()[0]);
                Assert.EndsWith(" - second queued message", manager.GetMessageHistory()[1]);
            }
            finally
            {
                manager?.Dispose();
                window.Close();
                var restoredHistory = new StringCollection();
                restoredHistory.AddRange(originalHistory);
                settings.SystemMessageHistory = restoredHistory;
                settings.Save();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static void WaitForDispatcherCondition(Func<bool> condition, Dispatcher dispatcher, string operation)
    {
        if (condition())
            return;

        var frame = new DispatcherFrame();
        bool completed = false;
        var check = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(10) };
        var timeout = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(5) };
        check.Tick += (_, _) =>
        {
            if (condition())
            {
                completed = true;
                frame.Continue = false;
            }
        };
        timeout.Tick += (_, _) => frame.Continue = false;
        check.Start();
        timeout.Start();
        Dispatcher.PushFrame(frame);
        check.Stop();
        timeout.Stop();
        Assert.True(completed, $"Timed out waiting for {operation}.");
    }

    private static T GetField<T>(object instance, string name) =>
        (T)(instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(instance)
            ?? throw new InvalidOperationException($"Field '{name}' was not found."));

    private static int GetWindowZOrder(Window window)
    {
        var method = typeof(MainWindow).GetMethod("GetZOrderForCurrentProcessWindows", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The window Z-order method was not found.");
        var zOrder = (Dictionary<IntPtr, int>)method.Invoke(null, null)!;
        return zOrder[new System.Windows.Interop.WindowInteropHelper(window).Handle];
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
            throw new Xunit.Sdk.XunitException($"Overlay message queue UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
