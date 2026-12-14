using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class SecondaryWindowShadowHitTestingTests
{
    private const int WmNcHitTest = 0x0084;

    [Fact]
    public void ShadowAreaIsClickThroughWhileWindowContentKeepsNormalHitTesting()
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
                var host = new Grid
                {
                    Width = 260,
                    Height = 180,
                    Background = Brushes.Transparent
                };
                var shadowElement = new Border
                {
                    Width = 120,
                    Height = 100,
                    Background = Brushes.White,
                    Effect = new DropShadowEffect
                    {
                        BlurRadius = 24,
                        ShadowDepth = 0,
                        Opacity = 0.5
                    }
                };
                host.Children.Add(shadowElement);
                window = new Window
                {
                    Width = 300,
                    Height = 220,
                    Left = 200,
                    Top = 150,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Background = Brushes.Transparent,
                    ShowInTaskbar = false,
                    Content = host
                };
                SecondaryWindowShadowHitTesting.Configure(window);
                window.Show();
                window.UpdateLayout();
                host.UpdateLayout();
                shadowElement.UpdateLayout();

                IntPtr handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                Point contentPoint = shadowElement.PointToScreen(new Point(shadowElement.ActualWidth / 2, shadowElement.ActualHeight / 2));
                Point shadowPoint = host.PointToScreen(new Point(5, 5));

                Assert.NotEqual(new IntPtr(-1), SendMessage(handle, WmNcHitTest, IntPtr.Zero, PackPoint(contentPoint)));
                Assert.Equal(new IntPtr(-1), SendMessage(handle, WmNcHitTest, IntPtr.Zero, PackPoint(shadowPoint)));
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

    private static IntPtr PackPoint(Point point)
    {
        long packedPoint = (ushort)(short)point.X | ((long)(ushort)(short)point.Y << 16);
        return new IntPtr(packedPoint);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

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
            throw new Xunit.Sdk.XunitException($"Secondary window shadow hit-testing UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
