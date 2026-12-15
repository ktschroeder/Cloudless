using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class QuickCommandWindowHitTestingTests
{
    [Fact]
    public void EmptyCenterCellPassesHitTestsThroughWhileButtonsRemainInteractive()
    {
        RunOnStaThread(() =>
        {
            ResetWpfApplicationSingletonForTestIsolation();
            App.SuppressStartupForUiTests = true;
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.ApplyThemeGlobalResources("Dark");
            MainWindow? owner = null;
            QuickCommandWindow? quickCommands = null;
            try
            {
                owner = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                owner.Show();
                quickCommands = new QuickCommandWindow(owner)
                {
                    Owner = owner,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = owner.Left + 40,
                    Top = owner.Top + 40
                };
                quickCommands.Show();
                quickCommands.UpdateLayout();

                TextBlock quick4 = GetField<TextBlock>(quickCommands, "Quick4");
                TextBlock quick5 = GetField<TextBlock>(quickCommands, "Quick5");
                Button leftButton = FindAncestor<Button>(quick4);
                Button rightButton = FindAncestor<Button>(quick5);
                Rect leftBounds = GetBounds(quickCommands, leftButton);
                Rect rightBounds = GetBounds(quickCommands, rightButton);
                double centerY = (leftBounds.Top + leftBounds.Bottom) / 2;
                double centerX = (leftBounds.Right + rightBounds.Left) / 2;

                Assert.False(quickCommands.IsInteractiveHitTestTarget(quickCommands.PointToScreen(new Point(leftBounds.Right + 15, centerY))));
                Assert.False(quickCommands.IsInteractiveHitTestTarget(quickCommands.PointToScreen(new Point(rightBounds.Left - 15, centerY))));
                Assert.False(quickCommands.IsInteractiveHitTestTarget(quickCommands.PointToScreen(new Point(centerX, leftBounds.Top + 15))));
                Assert.False(quickCommands.IsInteractiveHitTestTarget(quickCommands.PointToScreen(new Point(centerX, leftBounds.Bottom - 15))));

                Point buttonCenter = new((leftBounds.Left + leftBounds.Right) / 2, centerY);
                Assert.True(quickCommands.IsInteractiveHitTestTarget(quickCommands.PointToScreen(buttonCenter)));
            }
            finally
            {
                quickCommands?.Close();
                owner?.Close();
                app.Shutdown();
                App.SuppressStartupForUiTests = false;
                ResetWpfApplicationSingletonForTestIsolation();
            }
        });
    }

    private static Rect GetBounds(Window ancestor, FrameworkElement element) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private static T FindAncestor<T>(DependencyObject child) where T : DependencyObject
    {
        for (DependencyObject? current = child; current != null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is T match)
                return match;
        }

        throw new InvalidOperationException($"No ancestor of type {typeof(T).Name} was found.");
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
            throw new Xunit.Sdk.XunitException($"Quick command window hit-test UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
