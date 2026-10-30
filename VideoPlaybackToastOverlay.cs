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
    private readonly MainWindow _owner;
    private readonly Path _icon;
    private readonly DispatcherTimer _fadeOutTimer;
    private int _animationVersion;

    internal VideoPlaybackToastOverlay(MainWindow owner)
    {
        _owner = owner;
        Owner = owner;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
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
        Content = new Grid
        {
            Background = Brushes.Transparent,
            IsHitTestVisible = false,
            Children = { _icon }
        };

        _fadeOutTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(HoldMs)
        };
        _fadeOutTimer.Tick += FadeOutTimer_Tick;

        owner.LocationChanged += Owner_LayoutChanged;
        owner.SizeChanged += Owner_LayoutChanged;
        owner.StateChanged += Owner_StateChanged;
        owner.IsVisibleChanged += Owner_IsVisibleChanged;
        owner.Closed += Owner_Closed;
        SourceInitialized += Overlay_SourceInitialized;
        Closed += Overlay_Closed;
    }

    internal void ShowPlaybackState(bool isPlaying)
    {
        _icon.Data = isPlaying ? CreatePlayGeometry() : CreatePauseGeometry();
        ShowToast();
    }

    private void ShowToast()
    {
        _animationVersion++;
        _fadeOutTimer.Stop();
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;

        if (!_owner.IsVisible || _owner.WindowState == WindowState.Minimized)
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
            Hide();
        };
        BeginAnimation(OpacityProperty, fadeOut);
    }

    private void AlignToOwner()
    {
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
        if (_owner.WindowState == WindowState.Minimized)
            Hide();
        else
            AlignToOwner();
    }

    private void Owner_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!_owner.IsVisible)
            Hide();
        else
            AlignToOwner();
    }

    private void Owner_Closed(object? sender, EventArgs e) => Close();

    private void Overlay_Closed(object? sender, EventArgs e)
    {
        _fadeOutTimer.Stop();
        _fadeOutTimer.Tick -= FadeOutTimer_Tick;
        _owner.LocationChanged -= Owner_LayoutChanged;
        _owner.SizeChanged -= Owner_LayoutChanged;
        _owner.StateChanged -= Owner_StateChanged;
        _owner.IsVisibleChanged -= Owner_IsVisibleChanged;
        _owner.Closed -= Owner_Closed;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
