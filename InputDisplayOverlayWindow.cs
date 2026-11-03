using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Cloudless;

internal sealed class InputDisplayOverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExAppWindow = 0x00040000;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExTransparent = 0x00000020;
    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;
    private const double OverlayWidth = 645;
    private const double InitialOverlayHeight = 600;
    private const double ScreenMargin = 36;
    private const double ContentMargin = 27;
    private const double ActivityLineHeight = 34.5;
    private const double ActivityLineSpacing = 4.5;
    private const double HeaderHeight = 160;

    private readonly TextBlock _heldKeysText;
    private readonly Border _leftButton;
    private readonly Border _centerButton;
    private readonly Border _rightButton;
    private readonly StackPanel _activityPanel;
    private readonly List<TextBlock> _activityLines = new();

    internal InputDisplayOverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = OverlayWidth;
        Height = InitialOverlayHeight;

        _heldKeysText = new TextBlock
        {
            Text = "Keys held: —",
            FontFamily = new FontFamily("Segoe UI Semibold"),
            FontSize = 25.5,
            Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _leftButton = CreateMouseButtonChip("L", "Left button");
        _centerButton = CreateMouseButtonChip("C", "Center button");
        _rightButton = CreateMouseButtonChip("R", "Right button");

        StackPanel buttonPanel = new()
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                CreateLabel("Mouse", 22.5, FontWeights.SemiBold),
                CreateHorizontalSpacer(21),
                _leftButton,
                CreateHorizontalSpacer(12),
                _centerButton,
                CreateHorizontalSpacer(12),
                _rightButton
            }
        };

        _activityPanel = new StackPanel();
        ScrollViewer activityViewer = new()
        {
            Content = _activityPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            CanContentScroll = false,
            Focusable = false,
            IsHitTestVisible = false
        };

        StackPanel header = new()
        {
            Children =
            {
                CreateLabel("INPUT", 19.5, FontWeights.Bold, Color.FromRgb(255, 202, 92)),
                CreateVerticalSpacer(15),
                _heldKeysText,
                CreateVerticalSpacer(18),
                buttonPanel,
                CreateVerticalSpacer(18)
            }
        };

        Grid content = new()
        {
            Margin = new Thickness(ContentMargin)
        };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(header);
        Grid.SetRow(activityViewer, 1);
        content.Children.Add(activityViewer);

        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(232, 24, 27, 35)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(180, 110, 117, 132)),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(18),
            Child = content
        };

        SourceInitialized += Overlay_SourceInitialized;
    }

    internal void UpdateInput(
        string heldKeys,
        bool leftButtonActive,
        bool centerButtonActive,
        bool rightButtonActive,
        IReadOnlyList<string> recentActivities)
    {
        _heldKeysText.Text = string.IsNullOrEmpty(heldKeys) ? "Keys held: —" : $"Keys held: {heldKeys}";
        SetMouseButtonActive(_leftButton, leftButtonActive);
        SetMouseButtonActive(_centerButton, centerButtonActive);
        SetMouseButtonActive(_rightButton, rightButtonActive);

        for (int index = 0; index < _activityLines.Count; index++)
        {
            bool hasActivity = index < recentActivities.Count;
            _activityLines[index].Text = hasActivity ? recentActivities[index] : string.Empty;
            _activityLines[index].Opacity = hasActivity ? 1 : 0;
        }
    }

    private void ConfigureHistoryLines(int count)
    {
        if (_activityLines.Count == count)
            return;

        _activityLines.Clear();
        _activityPanel.Children.Clear();
        for (int index = 0; index < count; index++)
        {
            TextBlock line = new()
            {
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 22.5,
                Foreground = new SolidColorBrush(Color.FromArgb(230, 245, 246, 250)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Height = ActivityLineHeight,
                Margin = new Thickness(0, 0, 0, ActivityLineSpacing),
                VerticalAlignment = VerticalAlignment.Center
            };
            _activityLines.Add(line);
            _activityPanel.Children.Add(line);
        }
    }

    private static Border CreateMouseButtonChip(string label, string description) => new()
    {
        Width = 63,
        Height = 51,
        CornerRadius = new CornerRadius(9),
        BorderThickness = new Thickness(1.5),
        BorderBrush = new SolidColorBrush(Color.FromRgb(130, 138, 153)),
        Background = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
        ToolTip = description,
        Child = new TextBlock
        {
            Text = label,
            FontFamily = new FontFamily("Segoe UI Semibold"),
            FontSize = 24,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center
        }
    };

    private static void SetMouseButtonActive(Border button, bool active)
    {
        button.Background = new SolidColorBrush(active
            ? Color.FromArgb(255, 255, 190, 72)
            : Color.FromArgb(35, 255, 255, 255));
        if (button.Child is TextBlock label)
            label.Foreground = active ? new SolidColorBrush(Color.FromRgb(34, 30, 22)) : Brushes.White;
    }

    private static TextBlock CreateLabel(string text, double fontSize, FontWeight weight, Color? color = null) => new()
    {
        Text = text,
        FontFamily = new FontFamily("Segoe UI"),
        FontSize = fontSize,
        FontWeight = weight,
        Foreground = color.HasValue ? new SolidColorBrush(color.Value) : Brushes.White,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static FrameworkElement CreateVerticalSpacer(double height) => new Border { Height = height };
    private static FrameworkElement CreateHorizontalSpacer(double width) => new Border { Width = width };

    private void Overlay_SourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int extendedStyle = GetWindowLong(hwnd, GwlExStyle);
        extendedStyle = (extendedStyle | WsExToolWindow | WsExNoActivate | WsExTransparent) & ~WsExAppWindow;
        SetWindowLong(hwnd, GwlExStyle, extendedStyle);
        AlignToPrimaryDisplay();
    }

    private void AlignToPrimaryDisplay()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        double scale = WindowPositioning.GetDpiScale(hwnd);
        int margin = (int)Math.Round(ScreenMargin * scale);
        int screenWidth = Math.Max(1, GetSystemMetrics(SmCxScreen));
        int screenHeight = Math.Max(1, GetSystemMetrics(SmCyScreen));
        int width = Math.Min((int)Math.Round(OverlayWidth * scale), Math.Max(1, screenWidth - 2 * margin));
        int height = Math.Max(1, screenHeight - 2 * margin);
        int left = Math.Max(margin, screenWidth - width - margin);
        WindowPositioning.SetPhysicalBounds(this, left, margin, width, height);

        double availableHistoryHeight = height / scale - 2 * ContentMargin - HeaderHeight;
        int historyLineCount = Math.Max(1, (int)Math.Floor(availableHistoryHeight / (ActivityLineHeight + ActivityLineSpacing)));
        ConfigureHistoryLines(historyLineCount);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
