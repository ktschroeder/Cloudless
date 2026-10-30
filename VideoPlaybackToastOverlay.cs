using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Cloudless;

internal sealed class VideoPlaybackToastOverlay : Window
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
    private static VideoPlaybackToastOverlay? _globalPageIndexOverlay;
    private readonly MainWindow? _owner;
    private readonly bool _isGlobalPageIndexOverlay;
    private readonly Path _icon;
    private readonly TextBlock _pageNumber;
    private readonly DispatcherTimer _fadeOutTimer;
    private int _animationVersion;

    internal VideoPlaybackToastOverlay(MainWindow owner) : this(owner, isGlobalPageIndexOverlay: false)
    {
    }

    private VideoPlaybackToastOverlay(MainWindow? owner, bool isGlobalPageIndexOverlay)
    {
        _owner = owner;
        _isGlobalPageIndexOverlay = isGlobalPageIndexOverlay;
        if (owner != null)
            Owner = owner;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Topmost = isGlobalPageIndexOverlay;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Opacity = 0;

        _icon = new Path
        {
            Width = 112,
            Height = 112,
            Stretch = Stretch.Uniform,
            Fill = new SolidColorBrush(Color.FromArgb(205, 255, 255, 255)),
            Stroke = new SolidColorBrush(Color.FromArgb(100, 0, 0, 0)),
            StrokeThickness = 2,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 18,
                ShadowDepth = 0,
                Opacity = 0.6
            },
            IsHitTestVisible = false
        };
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
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        Content = new Grid
        {
            Background = Brushes.Transparent,
            IsHitTestVisible = false,
            Children = { _icon, _pageNumber }
        };

        _fadeOutTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(HoldMs)
        };
        _fadeOutTimer.Tick += FadeOutTimer_Tick;

        if (owner != null)
        {
            owner.LocationChanged += Owner_LayoutChanged;
            owner.SizeChanged += Owner_LayoutChanged;
            owner.StateChanged += Owner_StateChanged;
            owner.IsVisibleChanged += Owner_IsVisibleChanged;
            owner.Closed += Owner_Closed;
        }
        SourceInitialized += Overlay_SourceInitialized;
        Closed += Overlay_Closed;
    }

    internal static string? GlobalPageIndexText => _globalPageIndexOverlay?._pageNumber.Text;

    internal static void ShowGlobalPageIndex(int pageIndex)
    {
        if (_globalPageIndexOverlay == null)
        {
            VideoPlaybackToastOverlay overlay = new(null, isGlobalPageIndexOverlay: true);
            _globalPageIndexOverlay = overlay;
            overlay.Closed += (_, _) =>
            {
                if (ReferenceEquals(_globalPageIndexOverlay, overlay))
                    _globalPageIndexOverlay = null;
            };
        }

        _globalPageIndexOverlay.ShowPageIndex(pageIndex);
    }

    internal void ShowPlaybackState(bool isPlaying)
    {
        _icon.Visibility = Visibility.Visible;
        _pageNumber.Visibility = Visibility.Collapsed;
        _icon.Data = isPlaying ? CreatePlayGeometry() : CreatePauseGeometry();
        ShowToast();
    }

    internal void ShowPageIndex(int pageIndex)
    {
        _icon.Visibility = Visibility.Collapsed;
        _pageNumber.Text = pageIndex.ToString();
        _pageNumber.Visibility = Visibility.Visible;
        ShowToast();
    }

    private void ShowToast()
    {
        _animationVersion++;
        _fadeOutTimer.Stop();
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;

        if (_owner != null && (!_owner.IsVisible || _owner.WindowState == WindowState.Minimized))
            return;

        AlignToOwner();
        if (!IsVisible)
            Show();
        AlignToOwner();

        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(FadeInMs)));
        _fadeOutTimer.Start();
    }

    private static Geometry CreatePlayGeometry() => Geometry.Parse("M 10,0 L 100,56 L 10,112 Z");

    private static Geometry CreatePauseGeometry()
    {
        GeometryGroup geometry = new();
        geometry.Children.Add(new RectangleGeometry(new Rect(12, 0, 30, 112)));
        geometry.Children.Add(new RectangleGeometry(new Rect(70, 0, 30, 112)));
        return geometry;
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
            if (_isGlobalPageIndexOverlay)
                Close();
            else
                Hide();
        };
        BeginAnimation(OpacityProperty, fadeOut);
    }

    private void AlignToOwner()
    {
        if (_isGlobalPageIndexOverlay)
        {
            WindowPositioning.SetPhysicalBounds(this, 0, 0,
                Math.Max(1, GetSystemMetrics(SmCxScreen)), Math.Max(1, GetSystemMetrics(SmCyScreen)));
            return;
        }

        if (_owner == null)
            return;

        if (WindowPositioning.AlignToWindow(this, _owner))
            return;

        if (_owner.WindowState == WindowState.Minimized || !_owner.IsVisible)
            return;

        Left = _owner.Left;
        Top = _owner.Top;
        Width = Math.Max(1, _owner.ActualWidth);
        Height = Math.Max(1, _owner.ActualHeight);
    }

    private void Overlay_SourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int extendedStyle = GetWindowLong(hwnd, GwlExStyle);
        extendedStyle = (extendedStyle | WsExToolWindow | WsExNoActivate | WsExTransparent) & ~WsExAppWindow;
        SetWindowLong(hwnd, GwlExStyle, extendedStyle);
        AlignToOwner();
    }

    private void Owner_LayoutChanged(object? sender, EventArgs e) => AlignToOwner();

    private void Owner_StateChanged(object? sender, EventArgs e)
    {
        if (_owner?.WindowState == WindowState.Minimized)
            Hide();
        else
            AlignToOwner();
    }

    private void Owner_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_owner?.IsVisible == false)
            Hide();
        else
            AlignToOwner();
    }

    private void Owner_Closed(object? sender, EventArgs e) => Close();

    private void Overlay_Closed(object? sender, EventArgs e)
    {
        _fadeOutTimer.Stop();
        _fadeOutTimer.Tick -= FadeOutTimer_Tick;
        if (_owner != null)
        {
            _owner.LocationChanged -= Owner_LayoutChanged;
            _owner.SizeChanged -= Owner_LayoutChanged;
            _owner.StateChanged -= Owner_StateChanged;
            _owner.IsVisibleChanged -= Owner_IsVisibleChanged;
            _owner.Closed -= Owner_Closed;
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
