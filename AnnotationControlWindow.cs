using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;

namespace Cloudless;

internal sealed class AnnotationControlWindow : Window
{
    private readonly MainWindow _owner;
    private readonly AnnotationOverlayWindow _overlay;
    private readonly Button _eraserButton;
    private readonly Button _undoButton;
    private readonly Button _redoButton;
    private readonly Dictionary<Color, Button> _colorButtons = new();
    private readonly Ellipse _sizePreview;
    private Color _selectedColor;

    internal AnnotationControlWindow(MainWindow owner, AnnotationOverlayWindow overlay)
    {
        _owner = owner;
        Owner = owner;
        _overlay = overlay;
        Title = "Annotations";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = owner.Left + 20;
        Top = owner.Top + 20;
        SecondaryWindowOpacity.Apply(this);

        StackPanel windowContent = new();
        TextBlock title = new()
        {
            Text = "Annotations",
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryForeground");
        Border titleBar = new()
        {
            Padding = new Thickness(8),
            CornerRadius = new CornerRadius(6, 6, 0, 0),
            Child = title
        };
        titleBar.SetResourceReference(Border.BackgroundProperty, "SecondaryBackground");
        titleBar.MouseDown += (_, e) => WindowHelper.HandleMouseDown(this, e);
        windowContent.Children.Add(titleBar);

        StackPanel panel = new() { Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = "Color", Margin = new Thickness(0, 0, 0, 6) });

        _selectedColor = _overlay.StrokeColor;
        WrapPanel colors = new() { Margin = new Thickness(0, 0, 0, 10) };
        AddColorButton(colors, Colors.Red);
        AddColorButton(colors, Colors.Orange);
        AddColorButton(colors, Colors.Yellow);
        AddColorButton(colors, Colors.Green);
        AddColorButton(colors, Colors.Blue);
        AddColorButton(colors, Colors.Purple);
        AddColorButton(colors, Colors.HotPink);
        AddColorButton(colors, Colors.SaddleBrown);
        AddColorButton(colors, Colors.White);
        AddColorButton(colors, Colors.Black);
        UpdateColorButtonSelection();
        panel.Children.Add(colors);

        _eraserButton = new Button { Content = "Erase", Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(6) };
        _eraserButton.SetResourceReference(FrameworkElement.StyleProperty, "CloudlessButton");
        _eraserButton.Click += (_, _) =>
        {
            _overlay.SetEraseMode(!_overlay.IsEraseMode);
            UpdateEraserButton();
        };
        panel.Children.Add(_eraserButton);

        TextBlock sizeValue = new() { Text = $"Size: {_overlay.StrokeSize:0} px", VerticalAlignment = VerticalAlignment.Center };
        _sizePreview = new Ellipse
        {
            Width = _overlay.StrokeSize,
            Height = _overlay.StrokeSize,
            Fill = new SolidColorBrush(_selectedColor),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Border previewBox = new()
        {
            Width = 42,
            Height = 42,
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = _sizePreview
        };
        previewBox.SetResourceReference(Border.BackgroundProperty, "WindowBackground");
        Grid sizeHeader = new()
        {
            Margin = new Thickness(0, 0, 0, 4)
        };
        sizeHeader.ColumnDefinitions.Add(new ColumnDefinition());
        sizeHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sizeHeader.Children.Add(sizeValue);
        Grid.SetColumn(previewBox, 1);
        sizeHeader.Children.Add(previewBox);
        Slider size = new()
        {
            Minimum = 1,
            Maximum = 30,
            Value = _overlay.StrokeSize,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true,
            SmallChange = 1,
            LargeChange = 1,
            Margin = new Thickness(0, 0, 0, 10)
        };
        size.ValueChanged += (_, e) =>
        {
            _overlay.SetStrokeSize(e.NewValue);
            sizeValue.Text = $"Size: {e.NewValue:0} px";
            _sizePreview.Width = e.NewValue;
            _sizePreview.Height = e.NewValue;
        };
        bool isDraggingSliderTrack = false;
        size.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (IsWithinSliderThumb(e.OriginalSource as DependencyObject, size))
                return;

            isDraggingSliderTrack = size.CaptureMouse();
            if (isDraggingSliderTrack)
            {
                SetSliderValueFromPointer(size, e.GetPosition(size));
                e.Handled = true;
            }
        }), handledEventsToo: true);
        size.AddHandler(UIElement.PreviewMouseMoveEvent, new MouseEventHandler((_, e) =>
        {
            if (!isDraggingSliderTrack || e.LeftButton != MouseButtonState.Pressed)
                return;

            SetSliderValueFromPointer(size, e.GetPosition(size));
            e.Handled = true;
        }), handledEventsToo: true);
        size.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (!isDraggingSliderTrack)
                return;

            isDraggingSliderTrack = false;
            if (Mouse.Captured == size)
                size.ReleaseMouseCapture();
            e.Handled = true;
        }), handledEventsToo: true);
        size.LostMouseCapture += (_, _) => isDraggingSliderTrack = false;
        panel.Children.Add(sizeHeader);
        panel.Children.Add(size);

        Grid actions = new();
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StackPanel editActions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        _undoButton = new() { Content = "Undo", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 0), Width = 60 };
        _undoButton.SetResourceReference(FrameworkElement.StyleProperty, "CloudlessButton");
        _undoButton.Click += (_, _) => UndoAnnotation();
        _redoButton = new() { Content = "Redo", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 0), Width = 60 };
        _redoButton.SetResourceReference(FrameworkElement.StyleProperty, "CloudlessButton");
        _redoButton.Click += (_, _) => RedoAnnotation();
        Button clearButton = new() { Content = "Clear", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 0), Width = 60 };
        clearButton.SetResourceReference(FrameworkElement.StyleProperty, "CloudlessButton");
        clearButton.Click += (_, _) => _overlay.ClearAnnotations();
        Button closeButton = new() { Content = "Close", Padding = new Thickness(10, 5, 10, 5), Width = 50 };
        closeButton.SetResourceReference(FrameworkElement.StyleProperty, "CloudlessPrimaryButton");
        closeButton.Click += (_, _) => Close();
        editActions.Children.Add(_undoButton);
        editActions.Children.Add(_redoButton);
        editActions.Children.Add(clearButton);
        actions.Children.Add(editActions);
        Grid.SetColumn(closeButton, 1);
        closeButton.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Children.Add(closeButton);
        panel.Children.Add(actions);
        windowContent.Children.Add(panel);

        Border windowBorder = new()
        {
            CornerRadius = new CornerRadius(6),
            Child = windowContent,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 20,
                ShadowDepth = 0,
                Opacity = 0.55
            }
        };
        windowBorder.SetResourceReference(Border.BackgroundProperty, "WindowBackground");
        Grid contentRoot = new() { Margin = new Thickness(16) };
        contentRoot.Children.Add(windowBorder);
        Content = contentRoot;
        KeyDown += AnnotationControlWindow_KeyDown;
        _overlay.HistoryAvailabilityChanged += Overlay_HistoryAvailabilityChanged;
        Closed += (_, _) => _overlay.HistoryAvailabilityChanged -= Overlay_HistoryAvailabilityChanged;
        RefreshHistoryButtons();
    }

    private void AnnotationControlWindow_KeyDown(object sender, KeyEventArgs e)
    {
        ModifierKeys modifiers = Keyboard.Modifiers;
        if (e.Key == Key.Z && (modifiers & ModifierKeys.Control) != 0 && (modifiers & ModifierKeys.Alt) == 0)
        {
            if ((modifiers & ModifierKeys.Shift) != 0)
                RedoAnnotation();
            else
                UndoAnnotation();

            e.Handled = true;
            return;
        }

        WindowHelper.HandleKeyDown(this, e);
    }

    private void UndoAnnotation()
    {
        if (!_overlay.Undo())
            _owner.Message("Nothing to undo in annotation history.");
    }

    private void RedoAnnotation()
    {
        if (!_overlay.Redo())
            _owner.Message("Nothing to redo in annotation history.");
    }

    private void Overlay_HistoryAvailabilityChanged(object? sender, EventArgs e) => RefreshHistoryButtons();

    private void RefreshHistoryButtons()
    {
        _undoButton.IsEnabled = _overlay.CanUndo;
        _redoButton.IsEnabled = _overlay.CanRedo;
    }

    private static bool IsWithinSliderThumb(DependencyObject? source, Slider slider)
    {
        while (source != null && !ReferenceEquals(source, slider))
        {
            if (source is Thumb)
                return true;

            source = source is Visual or Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }

    private static void SetSliderValueFromPointer(Slider slider, Point pointer)
    {
        slider.ApplyTemplate();
        double trackStart = 0;
        double trackLength = slider.ActualWidth;
        if (slider.Template.FindName("PART_Track", slider) is Track track && track.ActualWidth > 0)
        {
            Point trackOrigin = track.TranslatePoint(new Point(0, 0), slider);
            double thumbWidth = track.Thumb?.ActualWidth ?? 0;
            trackStart = trackOrigin.X + thumbWidth / 2;
            trackLength = track.ActualWidth - thumbWidth;
        }

        if (trackLength <= 0)
            return;

        double progress = Math.Clamp((pointer.X - trackStart) / trackLength, 0, 1);
        slider.Value = slider.Minimum + progress * (slider.Maximum - slider.Minimum);
    }

    private void AddColorButton(Panel panel, Color color)
    {
        TextBlock selectionIndicator = new()
        {
            Text = "✓",
            FontSize = 17,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        Button button = new()
        {
            Width = 28,
            Height = 28,
            Margin = new Thickness(2),
            Padding = new Thickness(0),
            Background = new SolidColorBrush(color),
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            ToolTip = color.ToString(),
            Content = selectionIndicator
        };
        _colorButtons[color] = button;
        button.Click += (_, _) =>
        {
            _overlay.SetColor(color);
            _selectedColor = color;
            UpdateColorButtonSelection();
            _sizePreview.Fill = new SolidColorBrush(color);
            UpdateEraserButton();
        };
        panel.Children.Add(button);
    }

    private void UpdateColorButtonSelection()
    {
        foreach ((Color color, Button button) in _colorButtons)
        {
            bool isSelected = color == _selectedColor;
            Brush contrast = GetContrastBrush(color);
            button.BorderBrush = isSelected ? contrast : Brushes.Gray;
            button.BorderThickness = new Thickness(isSelected ? 3 : 1);
            if (button.Content is TextBlock indicator)
            {
                indicator.Foreground = contrast;
                indicator.Visibility = isSelected ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    private static Brush GetContrastBrush(Color color) => color == Colors.Black ? Brushes.White : Brushes.Black;

    private void UpdateEraserButton()
    {
        _eraserButton.Content = _overlay.IsEraseMode ? "Draw" : "Erase";
    }

    internal void PositionNearCursor() => WindowPositioning.PositionNearCursor(this);

}
