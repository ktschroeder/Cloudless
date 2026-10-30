using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Cloudless;

internal sealed class PageIndexToastOverlay : Window
{
    private const int FadeInMs = 10;
    private const int HoldMs = 230;
    private const int FadeOutMs = 80;
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExAppWindow = 0x00040000;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExTransparent = 0x00000020;
    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;
    private static PageIndexToastOverlay? _instance;

    private readonly TextBlock _pageNumber;
    private readonly DispatcherTimer _fadeOutTimer;
    private int _animationVersion;

    private PageIndexToastOverlay()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Opacity = 0;

        _pageNumber = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI Black"),
            FontSize = 576,
            FontWeight = FontWeights.ExtraBold,
            Foreground = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 20,
                ShadowDepth = 0,
                Opacity = 0.7
            },
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            IsHitTestVisible = false
        };
        Content = new Grid
        {
            Background = Brushes.Transparent,
            IsHitTestVisible = false,
            Children = { _pageNumber }
        };

        _fadeOutTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(HoldMs)
        };
        _fadeOutTimer.Tick += FadeOutTimer_Tick;
        SourceInitialized += Overlay_SourceInitialized;
        Closed += Overlay_Closed;
    }

    internal static string? GlobalPageIndexText => _instance?._pageNumber.Text;

    internal static void Show(int pageIndex)
    {
        if (_instance == null)
        {
            PageIndexToastOverlay overlay = new();
            _instance = overlay;
            overlay.Closed += (_, _) =>
            {
                if (ReferenceEquals(_instance, overlay))
                    _instance = null;
            };
        }

        _instance.ShowPageIndex(pageIndex);
    }

    private void ShowPageIndex(int pageIndex)
    {
        _animationVersion++;
        _fadeOutTimer.Stop();
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        _pageNumber.Text = pageIndex.ToString();

        AlignToPrimaryDisplay();
        if (!IsVisible)
            Show();
        AlignToPrimaryDisplay();

        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(FadeInMs)));
        _fadeOutTimer.Start();
    }

    private void FadeOutTimer_Tick(object? sender, EventArgs e)
    {
        _fadeOutTimer.Stop();
        int animationVersion = _animationVersion;
        DoubleAnimation fadeOut = new(Opacity, 0, TimeSpan.FromMilliseconds(FadeOutMs));
        fadeOut.Completed += (_, _) =>
        {
            if (animationVersion != _animationVersion)
                return;

            BeginAnimation(OpacityProperty, null);
            Opacity = 0;
            Close();
        };
        BeginAnimation(OpacityProperty, fadeOut);
    }

    private void AlignToPrimaryDisplay() => WindowPositioning.SetPhysicalBounds(this, 0, 0,
        Math.Max(1, GetSystemMetrics(SmCxScreen)), Math.Max(1, GetSystemMetrics(SmCyScreen)));

    private void Overlay_SourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int extendedStyle = GetWindowLong(hwnd, GwlExStyle);
        extendedStyle = (extendedStyle | WsExToolWindow | WsExNoActivate | WsExTransparent) & ~WsExAppWindow;
        SetWindowLong(hwnd, GwlExStyle, extendedStyle);
        AlignToPrimaryDisplay();
    }

    private void Overlay_Closed(object? sender, EventArgs e)
    {
        _fadeOutTimer.Stop();
        _fadeOutTimer.Tick -= FadeOutTimer_Tick;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
