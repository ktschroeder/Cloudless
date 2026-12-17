using Cloudless.Properties;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;

namespace Cloudless
{
    public partial class FilmStripControl : UserControl
    {
        public event Action<string, bool>? ThumbnailClicked;
        public event Action<IReadOnlyList<string>>? BulkTagEditRequested;
        public event Action<IReadOnlyList<string>, bool>? BulkBookmarkEditRequested;
        public event Func<IReadOnlyList<string>, Task>? OpenSelectedInNewWindowsRequested;
        public event Func<IReadOnlyList<string>, string, Task>? OpenSelectedOnPageRequested;
        public event Func<IReadOnlyList<string>, Task>? SendSelectedToFilmstripRequested;
        public event Action<string>? ImageDetailsRequested;

        private CancellationTokenSource? _populateCts;
        private ToolTip? _activeThumbnailToolTip;
        private readonly HashSet<string> _selectedFiles = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Border, Border> _selectionIndicators = new();
        private readonly Dictionary<Border, Border> _thumbnailOutlines = new();
        private readonly List<(string FilePath, System.Windows.Shapes.Path Indicator)> _bookmarkIndicators = new();
        private Func<string, bool>? _isBookmarked;
        private string? _currentImagePath;
        private string[] _defaultFilePaths = Array.Empty<string>();
        private PreloadManager? _preloadManager;
        private int _currentIndex;
        private MediaSortOrder _sortOrder = MediaSortOrder.Default;
        private int _selectionAnchorIndex = -1;
        internal IReadOnlyList<string> SelectedFilePaths => PART_Panel.Children
            .OfType<Border>()
            .Where(border => border.Tag is string path && _selectedFiles.Contains(path))
            .Select(border => (string)border.Tag!)
            .ToArray();
        internal bool OpenSelectedFilesInNewWindows => PART_OpenInNewWindow.IsChecked == true;

        // Static retain storage - global in-memory filmstrip contents retained across instances
        private static string[]? _retainedFilmstripContents;
        private static HashSet<FilmStripControl> _allInstances = new HashSet<FilmStripControl>();

        public FilmStripControl()
        {
            InitializeComponent();
            this.Loaded += FilmStripControl_Loaded;

            UpdateCheckboxesFromSettings();

            // Initialize retain checkbox to unchecked (it will be set to checked only if retain is actually active)
            PART_RetainContents.IsChecked = false;

            // Register this instance globally
            lock (_allInstances)
            {
                _allInstances.Add(this);
            }
        }

        private bool _isResizing = false;
        private static readonly Brush CurrentImageIndicatorBrush = CreateCurrentImageIndicatorBrush();
        private double _startMouseY = 0;
        private double _startWindowTop = 0;
        private double _startWindowHeight = 0;
        private ScrollViewer? _dragScrollViewer;
        private readonly FilmStripHorizontalDragGesture _horizontalDragGesture = new(
            SystemParameters.MinimumHorizontalDragDistance);

        private static Brush CreateCurrentImageIndicatorBrush()
        {
            var brush = new SolidColorBrush(Color.FromRgb(255, 196, 0));
            brush.Freeze();
            return brush;
        }

        private void UpdateCheckboxesFromSettings()
        {
            PART_CloseAfterSelect.IsChecked = Settings.Default.FilmStripCloseAfterward;
            PART_OpenInNewWindow.IsChecked = Settings.Default.FilmStripOpenImageInNewWindow;
            PART_Resize.IsChecked = Settings.Default.ResizeWindowToNewImageWhenOpeningThroughApp;
        }

        private void UpdateSettingsFromCheckboxes()
        {
            Settings.Default.FilmStripCloseAfterward = PART_CloseAfterSelect.IsChecked == true;
            Settings.Default.FilmStripOpenImageInNewWindow = PART_OpenInNewWindow.IsChecked == true;
            Settings.Default.ResizeWindowToNewImageWhenOpeningThroughApp = PART_Resize.IsChecked == true;
            Settings.Default.Save();
        }

        private void PART_CloseAfterSelect_Checked(object sender, RoutedEventArgs e) => UpdateSettingsFromCheckboxes();
        private void PART_CloseAfterSelect_Unchecked(object sender, RoutedEventArgs e) => UpdateSettingsFromCheckboxes();
        private void PART_OpenInNewWindow_Checked(object sender, RoutedEventArgs e) => UpdateSettingsFromCheckboxes();
        private void PART_OpenInNewWindow_Unchecked(object sender, RoutedEventArgs e) => UpdateSettingsFromCheckboxes();
        private void PART_Resize_Checked(object sender, RoutedEventArgs e) => UpdateSettingsFromCheckboxes();
        private void PART_Resize_Unchecked(object sender, RoutedEventArgs e) => UpdateSettingsFromCheckboxes();

        private void PART_EditSelectedTags_Click(object sender, RoutedEventArgs e) => RaiseBulkTagEditRequested();
        private void PART_BookmarkSelected_Click(object sender, RoutedEventArgs e) => RaiseBulkBookmarkEditRequested(add: true);
        private void PART_RemoveBookmarks_Click(object sender, RoutedEventArgs e) => RaiseBulkBookmarkEditRequested(add: false);
        internal void SelectAllItems()
        {
            _selectedFiles.Clear();
            foreach (var child in PART_Panel.Children)
            {
                if (child is Border { Tag: string path })
                    _selectedFiles.Add(path);
            }
            _selectionAnchorIndex = PART_Panel.Children.Count > 0 ? 0 : -1;
            UpdateSelectionUi();
        }

        private void ClearSelection()
        {
            _selectedFiles.Clear();
            _selectionAnchorIndex = -1;
            UpdateSelectionUi();
        }

        private void ViewImageDetailsForSelection()
        {
            IReadOnlyList<string> selectedFiles = SelectedFilePaths;
            if (selectedFiles.Count == 1)
                ImageDetailsRequested?.Invoke(selectedFiles[0]);
        }

        private void SelectFile(string path, ModifierKeys modifiers)
        {
            int index = -1;
            for (int i = 0; i < PART_Panel.Children.Count; i++)
            {
                if (PART_Panel.Children[i] is Border { Tag: string currentPath } &&
                    string.Equals(currentPath, path, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
                return;

            bool control = modifiers.HasFlag(ModifierKeys.Control);
            bool shift = modifiers.HasFlag(ModifierKeys.Shift);
            if (shift && _selectionAnchorIndex >= 0)
            {
                if (!control)
                    _selectedFiles.Clear();

                int start = Math.Min(_selectionAnchorIndex, index);
                int end = Math.Max(_selectionAnchorIndex, index);
                for (int i = start; i <= end; i++)
                {
                    if (PART_Panel.Children[i] is Border { Tag: string selectedPath })
                        _selectedFiles.Add(selectedPath);
                }
            }
            else if (control)
            {
                if (!_selectedFiles.Add(path))
                    _selectedFiles.Remove(path);
                _selectionAnchorIndex = index;
            }
            else
            {
                _selectedFiles.Clear();
                _selectedFiles.Add(path);
                _selectionAnchorIndex = index;
            }

            UpdateSelectionUi();
        }

        private void UpdateSelectionUi()
        {
            foreach (var (border, indicator) in _selectionIndicators)
            {
                bool selected = border.Tag is string path && _selectedFiles.Contains(path);
                UpdateThumbnailOutline(border);
                indicator.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            }

            PART_SelectionActionsPanel.Visibility = Visibility.Visible;
            PART_SelectionCount.Text = $"{_selectedFiles.Count} selected";
        }

        private void Thumbnail_ContextMenuOpening(object sender, RoutedEventArgs e)
        {
            if (sender is Border border && border.Tag is string path)
            {
                if (!_selectedFiles.Contains(path))
                {
                    _selectedFiles.Clear();
                    _selectedFiles.Add(path);
                    for (int i = 0; i < PART_Panel.Children.Count; i++)
                    {
                        if (ReferenceEquals(PART_Panel.Children[i], border))
                        {
                            _selectionAnchorIndex = i;
                            break;
                        }
                    }
                }
                UpdateSelectionUi();
            }
        }

        private void RaiseBulkTagEditRequested()
        {
            if (_selectedFiles.Count > 0)
                BulkTagEditRequested?.Invoke(_selectedFiles.ToArray());
        }

        private void RaiseBulkBookmarkEditRequested(bool add)
        {
            if (_selectedFiles.Count > 0)
                BulkBookmarkEditRequested?.Invoke(_selectedFiles.ToArray(), add);
        }

        internal void RefreshBookmarkIndicators(Func<string, bool> isBookmarked)
        {
            _isBookmarked = isBookmarked;
            foreach (var (filePath, indicator) in _bookmarkIndicators)
                indicator.Visibility = isBookmarked(filePath) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void FilmStripControl_Loaded(object? sender, RoutedEventArgs e)
        {
            var drag = this.FindName("PART_DragHandle") as FrameworkElement;
            if (drag != null)
            {
                drag.MouseLeftButtonDown += Drag_MouseLeftButtonDown;
                drag.MouseMove += Drag_MouseMove;
                drag.MouseLeftButtonUp += Drag_MouseLeftButtonUp;
            }

            var sv = this.FindName("PART_ScrollViewer") as ScrollViewer;
            if (sv != null)
            {
                sv.PreviewMouseLeftButtonDown += ScrollViewer_PreviewMouseLeftButtonDown;
                sv.PreviewMouseMove += ScrollViewer_PreviewMouseMove;
                sv.PreviewMouseLeftButtonUp += ScrollViewer_PreviewMouseLeftButtonUp;
                sv.ScrollChanged += (s, ev) =>
                {
                    UpdateOverflowIndicators();
                    if (ev.HorizontalChange != 0)
                        HideActiveThumbnailToolTip();
                };
            }

            PART_OptionsScrollViewer.PreviewMouseLeftButtonDown += ScrollViewer_PreviewMouseLeftButtonDown;
            PART_OptionsScrollViewer.PreviewMouseMove += ScrollViewer_PreviewMouseMove;
            PART_OptionsScrollViewer.PreviewMouseLeftButtonUp += ScrollViewer_PreviewMouseLeftButtonUp;

        }

        private void ScrollViewer_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ScrollViewer scrollViewer || e.ChangedButton != MouseButton.Left)
                return;

            _dragScrollViewer = scrollViewer;
            _horizontalDragGesture.Begin(e.GetPosition(scrollViewer), scrollViewer.HorizontalOffset);
        }

        private void ScrollViewer_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragScrollViewer is not { } scrollViewer || e.LeftButton != MouseButtonState.Pressed)
                return;

            bool wasDragging = _horizontalDragGesture.IsDragging;
            if (_horizontalDragGesture.TryUpdate(e.GetPosition(scrollViewer), e.LeftButton == MouseButtonState.Pressed, out double targetOffset))
            {
                if (!wasDragging)
                    Mouse.Capture(scrollViewer);
                scrollViewer.ScrollToHorizontalOffset(targetOffset);
                e.Handled = true;
            }
        }

        private void ScrollViewer_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragScrollViewer == null)
                return;

            if (_horizontalDragGesture.Complete())
            {
                e.Handled = true;
                if (Mouse.Captured == _dragScrollViewer)
                    Mouse.Capture(null);
            }

            _dragScrollViewer = null;
        }

        private void Drag_MouseLeftButtonDown(object? sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            var win = Window.GetWindow(this);
            if (win == null) return;
            _isResizing = true;
            // Use screen coordinates for smooth resizing independent of window movement
            _startMouseY = GetCursorScreenY();
            _startWindowTop = win.Top;
            _startWindowHeight = win.Height;
            if (sender is not FrameworkElement element)
                return;
            element.CaptureMouse();
        }

        private void Drag_MouseMove(object? sender, System.Windows.Input.MouseEventArgs e)
        {
            if (!_isResizing) return;
            var win = Window.GetWindow(this);
            if (win == null) return;
            double currentY = GetCursorScreenY();
            double delta = currentY - _startMouseY;
            double newHeight = _startWindowHeight - delta;
            double newTop = _startWindowTop + delta;
            if (newHeight < 80) // minimum
            {
                newHeight = 80;
                newTop = _startWindowTop + (_startWindowHeight - 80);
            }
            win.Height = newHeight;
            win.Top = newTop;
        }

        private void Drag_MouseLeftButtonUp(object? sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            _isResizing = false;
            var fe = sender as FrameworkElement;
            fe?.ReleaseMouseCapture();
        }

        private static double GetCursorScreenY()
        {
            if (GetCursorPos(out POINT p))
            {
                return p.Y;
            }
            return 0;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        public void ShowFilmStrip()
        {
            UpdateCheckboxesFromSettings();
            this.Visibility = Visibility.Visible;
        }

        public void HideFilmStrip()
        {
            this.Visibility = Visibility.Collapsed;
        }

        internal Task PopulateAsync(
            string[] files,
            int currentIndex,
            PreloadManager? preload,
            Func<string, bool>? isBookmarked = null,
            string? currentImagePath = null)
        {
            _defaultFilePaths = files?.ToArray() ?? Array.Empty<string>();
            _preloadManager = preload;
            _currentIndex = currentIndex;
            SetCurrentImagePath(currentImagePath);
            return PopulateSortedAsync(
                MediaFileSorter.Sort(_defaultFilePaths, path => path, _sortOrder),
                currentIndex,
                preload,
                isBookmarked);
        }

        internal async Task SortItemsAsync(MediaSortOrder sortOrder)
        {
            _sortOrder = sortOrder;
            _selectionAnchorIndex = -1;
            await PopulateSortedAsync(
                MediaFileSorter.Sort(_defaultFilePaths, path => path, _sortOrder),
                _currentIndex,
                _preloadManager,
                _isBookmarked,
                preserveSelection: true);
        }

        internal void SetCurrentImagePath(string? path)
        {
            _currentImagePath = path;
            foreach (Border border in PART_Panel.Children.OfType<Border>())
                UpdateThumbnailOutline(border);
        }

        private void UpdateThumbnailOutline(Border thumbnail)
        {
            if (!_thumbnailOutlines.TryGetValue(thumbnail, out Border? outline) || thumbnail.Tag is not string path)
                return;

            if (IsCurrentImage(path))
            {
                outline.BorderBrush = CurrentImageIndicatorBrush;
                return;
            }

            outline.SetResourceReference(
                Border.BorderBrushProperty,
                _selectedFiles.Contains(path) ? "PrimaryButtonBackgroundBrush" : "ControlBorderBrush");
        }

        private bool IsCurrentImage(string? path) =>
            path != null && string.Equals(path, _currentImagePath, StringComparison.OrdinalIgnoreCase);

        private async Task PopulateSortedAsync(string[] files, int currentIndex, PreloadManager? preload, Func<string, bool>? isBookmarked = null, bool preserveSelection = false)
        {
            if (isBookmarked != null)
                _isBookmarked = isBookmarked;

            // Cancel any previous population operation
            if (_populateCts != null)
            {
                _populateCts.Cancel();
                _populateCts.Dispose();
            }

            _populateCts = new CancellationTokenSource();
            var cancellationToken = _populateCts.Token;

            PART_Panel.Children.Clear();
            if (!preserveSelection)
            {
                _selectedFiles.Clear();
                _selectionAnchorIndex = -1;
            }
            _selectionIndicators.Clear();
            _thumbnailOutlines.Clear();
            _bookmarkIndicators.Clear();
            UpdateSelectionUi();
            if (files == null || files.Length == 0) return;

            // Wait a bit for layout to stabilize so we can measure available height
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);

            // Check if cancelled before continuing
            if (cancellationToken.IsCancellationRequested)
                return;

            double availableHeight = PART_ScrollViewer.ActualHeight;
            if (availableHeight < 40) availableHeight = 90; // default
            double thumbHeight = Math.Max(48, availableHeight - 18);
            double thumbWidth = Math.Round(thumbHeight * 1.6);

            for (int i = 0; i < files.Length; i++)
            {
                // Check for cancellation at each iteration
                if (cancellationToken.IsCancellationRequested)
                    return;

                string path = files[i];

                var tooltip = new ToolTip { Content = GetTooltipFileName(path) };
                tooltip.Opened += (s, e) => _activeThumbnailToolTip = tooltip;
                tooltip.Closed += (s, e) =>
                {
                    if (ReferenceEquals(_activeThumbnailToolTip, tooltip))
                        _activeThumbnailToolTip = null;
                };

                var border = new Border
                {
                    Width = thumbWidth + 6,
                    Height = thumbHeight + 6,
                    BorderThickness = new Thickness(0),
                    BorderBrush = Brushes.Transparent,
                    Margin = new Thickness(6),
                    Background = Brushes.Transparent,
                    CornerRadius = new CornerRadius(6),
                    Tag = path,
                    ToolTip = tooltip
                };
                ToolTipService.SetInitialShowDelay(border, 500);
                ToolTipService.SetBetweenShowDelay(border, 0);

                var img = new Image
                {
                    Width = thumbWidth,
                    Height = thumbHeight,
                    Stretch = Stretch.UniformToFill,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    SnapsToDevicePixels = true
                };

                var thumbnailGrid = new Grid
                {
                    Width = thumbWidth + 6,
                    Height = thumbHeight + 6
                };
                var thumbnailContentGrid = new Grid
                {
                    Width = thumbWidth,
                    Height = thumbHeight,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                thumbnailContentGrid.Children.Add(img);
                thumbnailContentGrid.Children.Add(new VideoThumbnailOverlay
                {
                    IsVideo = VideoThumbnailOverlay.IsVlcVideoPath(path)
                });
                var animatedOverlay = new AnimatedThumbnailOverlay();
                thumbnailContentGrid.Children.Add(animatedOverlay);
                var bookmarkIndicator = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 0,0 L 22,0 L 0,22 Z"),
                    Width = 22,
                    Height = 22,
                    Stretch = Stretch.Fill,
                    Fill = new SolidColorBrush(Color.FromRgb(0x16, 0x8B, 0xFF)),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Visibility = _isBookmarked?.Invoke(path) == true ? Visibility.Visible : Visibility.Collapsed,
                    IsHitTestVisible = false
                };
                thumbnailContentGrid.Children.Add(bookmarkIndicator);
                _bookmarkIndicators.Add((path, bookmarkIndicator));
                var thumbnailOutline = new Border
                {
                    Width = thumbWidth + 6,
                    Height = thumbHeight + 6,
                    Margin = new Thickness(0),
                    BorderThickness = new Thickness(3),
                    BorderBrush = Brushes.Transparent,
                    Background = Brushes.Transparent,
                    CornerRadius = new CornerRadius(6),
                    IsHitTestVisible = false
                };
                thumbnailGrid.Children.Add(thumbnailContentGrid);
                thumbnailGrid.Children.Add(thumbnailOutline);
                var selectionIndicator = new Border
                {
                    Width = 28,
                    Height = 28,
                    Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
                    CornerRadius = new CornerRadius(3),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(4, 4, 8, 4),
                    Visibility = Visibility.Collapsed,
                    IsHitTestVisible = false
                };
                selectionIndicator.Child = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 2,9 L 7,14 L 17,3"),
                    Stroke = Brushes.White,
                    StrokeThickness = 3,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    Margin = new Thickness(4)
                };
                thumbnailContentGrid.Children.Add(selectionIndicator);
                border.Child = thumbnailGrid;

                if (AnimatedImageDetector.IsSupportedAnimatedImagePath(path))
                    _ = SetAnimatedOverlayAsync(path, animatedOverlay, cancellationToken);

                int clickCountOnMouseDown = 0;
                border.MouseLeftButtonDown += (_, e) => clickCountOnMouseDown = e.ClickCount;
                border.MouseLeftButtonUp += (s, e) =>
                {
                    if (e.ChangedButton != MouseButton.Left || clickCountOnMouseDown == 0)
                        return;

                    int clickCount = clickCountOnMouseDown;
                    clickCountOnMouseDown = 0;
                    HandleThumbnailClick(path, clickCount);
                    e.Handled = true;
                };
                border.ContextMenu = BulkTagContextMenu.Create(
                    SelectAllItems,
                    ClearSelection,
                    () => OpenSelectedInNewWindowsRequested?.Invoke(SelectedFilePaths) ?? Task.CompletedTask,
                    target => OpenSelectedOnPageRequested?.Invoke(SelectedFilePaths, target) ?? Task.CompletedTask,
                    () => SelectedFilePaths.Count == 1,
                    ViewImageDetailsForSelection,
                    () => SendSelectedToFilmstripRequested?.Invoke(SelectedFilePaths) ?? Task.CompletedTask,
                    SortItemsAsync,
                    () => _sortOrder,
                    RaiseBulkTagEditRequested,
                    () => RaiseBulkBookmarkEditRequested(add: true),
                    () => RaiseBulkBookmarkEditRequested(add: false));
                border.ContextMenuOpening += Thumbnail_ContextMenuOpening;

                // hover handled via XAML style/animation; no code-behind transform here

                PART_Panel.Children.Add(border);
                _selectionIndicators[border] = selectionIndicator;
                _thumbnailOutlines[border] = thumbnailOutline;
                UpdateThumbnailOutline(border);

                // ensure clipping within rounded border
                border.ClipToBounds = true;

                BitmapSource? src = null;
                if (preload != null && preload.TryGet(path, out var cached))
                {
                    src = cached;
                }

                else
                {
                    string ext = Path.GetExtension(path)?.ToLowerInvariant() ?? "";

                    bool isVideo = (ext == ".webm" || ext == ".mkv" || ext == ".mp4");

                    if (isVideo)
                    {
                        try
                        {
                            // Ask ThumbnailService for a cached/generated thumbnail
                            src = await ThumbnailService.GetThumbnailAsync(path, (int)thumbWidth, (int)thumbHeight);
                        }
                        catch
                        {
                            src = null;
                        }
                        if (src == null)
                        {
                            string failPath = Path.Combine(AppContext.BaseDirectory, "no-thumbnail.png");
                            if (File.Exists(failPath))
                            {
                                src = new BitmapImage(new Uri(failPath));
                            }
                        }
                    }
                    else
                    {
                        try
                        {
                            src = await Task.Run(() =>
                            {
                                var tmp = new BitmapImage();
                                tmp.BeginInit();
                                tmp.CacheOption = BitmapCacheOption.OnLoad;
                                tmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                                tmp.DecodePixelHeight = (int)Math.Max(64, thumbHeight * 2);
                                tmp.UriSource = new Uri(path);
                                tmp.EndInit();
                                tmp.Freeze();
                                return (BitmapSource)tmp;
                            }, cancellationToken);
                        }
                        catch 
                        { 
                            string failPath = Path.Combine(AppContext.BaseDirectory, "no-thumbnail.png");
                            if (File.Exists(failPath))
                            {
                                src = new BitmapImage(new Uri(failPath));
                            }
                        }
                    }
                }

                // Check again before updating UI with loaded image
                if (cancellationToken.IsCancellationRequested)
                    return;

                if (src != null)
                {
                    src = CreateIndependentThumbnailSource(src, (int)Math.Ceiling(thumbWidth * 2), (int)Math.Ceiling(thumbHeight * 2));

                    // center-crop the source to match thumbnail aspect ratio
                    int sw = src.PixelWidth;
                    int sh = src.PixelHeight;
                    if (sw > 0 && sh > 0)
                    {
                        double targetRatio = thumbWidth / thumbHeight;
                        int cropW, cropH, cropX, cropY;
                        double srcRatio = (double)sw / (double)sh;
                        if (srcRatio > targetRatio)
                        {
                            // source is wider -> crop width
                            cropH = sh;
                            cropW = (int)Math.Round(sh * targetRatio);
                            cropX = (sw - cropW) / 2;
                            cropY = 0;
                        }
                        else
                        {
                            // source is taller -> crop height
                            cropW = sw;
                            cropH = (int)Math.Round(sw / targetRatio);
                            cropX = 0;
                            cropY = (sh - cropH) / 2;
                        }

                        var cb = new CroppedBitmap(src, new Int32Rect(cropX, cropY, Math.Max(1, cropW), Math.Max(1, cropH)));
                        await Dispatcher.InvokeAsync(() => {
                            if (!cancellationToken.IsCancellationRequested)
                                img.Source = cb;
                        }, System.Windows.Threading.DispatcherPriority.Background);
                    }
                    else
                    {
                        await Dispatcher.InvokeAsync(() => {
                            if (!cancellationToken.IsCancellationRequested)
                                img.Source = src;
                        }, System.Windows.Threading.DispatcherPriority.Background);
                    }
                }
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                await Dispatcher.InvokeAsync(() => PART_ScrollViewer.ScrollToLeftEnd());
                UpdateOverflowIndicators();
                UpdateSelectionUi();
            }
        }

        internal void HandleThumbnailClick(string path, int clickCount)
        {
            if (clickCount >= 2)
            {
                bool openNew = PART_OpenInNewWindow.IsChecked == true;
                ThumbnailClicked?.Invoke(path, openNew);
                return;
            }

            SelectFile(path, Keyboard.Modifiers);
        }

        private static BitmapSource CreateIndependentThumbnailSource(BitmapSource source, int maxWidth, int maxHeight)
        {
            double scale = Math.Min(1.0, Math.Min(maxWidth / (double)source.PixelWidth, maxHeight / (double)source.PixelHeight));
            if (scale >= 1.0)
                return source;

            int width = Math.Max(1, (int)Math.Round(source.PixelWidth * scale));
            int height = Math.Max(1, (int)Math.Round(source.PixelHeight * scale));
            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen())
            {
                context.DrawImage(source, new Rect(0, 0, width, height));
            }

            var thumbnail = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            thumbnail.Render(drawing);
            thumbnail.Freeze();
            return thumbnail;
        }

        private async Task SetAnimatedOverlayAsync(string path, AnimatedThumbnailOverlay overlay, CancellationToken cancellationToken)
        {
            bool isAnimated = await AnimatedImageDetector.IsAnimatedAsync(path);
            if (cancellationToken.IsCancellationRequested)
                return;

            await Dispatcher.InvokeAsync(() =>
            {
                if (!cancellationToken.IsCancellationRequested)
                    overlay.IsAnimated = isAnimated;
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
                AdjustThumbnailSizes();
        }

        internal void AdjustThumbnailSizes()
        {
            var sv = PART_ScrollViewer;
            if (sv == null) return;

            // Determine which child is currently at the visual center of the viewport so
            // we can keep that child visually stable during resize.
            double viewportCenter = sv.HorizontalOffset + sv.ViewportWidth / 2.0;
            FrameworkElement? centerChild = null;
            double cumulative = 0;
            for (int i = 0; i < PART_Panel.Children.Count; i++)
            {
                if (PART_Panel.Children[i] is FrameworkElement fe)
                {
                    double w = fe.ActualWidth;
                    double left = cumulative;
                    double right = left + w;
                    if (viewportCenter >= left && viewportCenter <= right)
                    {
                        centerChild = fe;
                        break;
                    }
                    cumulative += w;
                }
            }

            double availableHeight = PART_ScrollViewer.ActualHeight;
            if (availableHeight < 40) availableHeight = 90;
            double thumbHeight = Math.Max(48, availableHeight - 18);
            double thumbWidth = Math.Round(thumbHeight * 1.6);

            foreach (var child in PART_Panel.Children)
            {
                if (child is Border b && b.Child is Grid thumbnailGrid &&
                    thumbnailGrid.Children.OfType<Grid>().FirstOrDefault(grid => grid.Children.OfType<Image>().Any()) is Grid thumbnailContentGrid &&
                    thumbnailContentGrid.Children.OfType<Image>().FirstOrDefault() is Image img)
                {
                    b.Width = thumbWidth + 6;
                    b.Height = thumbHeight + 6;
                    thumbnailGrid.Width = thumbWidth + 6;
                    thumbnailGrid.Height = thumbHeight + 6;
                    thumbnailContentGrid.Width = thumbWidth;
                    thumbnailContentGrid.Height = thumbHeight;
                    img.Width = thumbWidth;
                    img.Height = thumbHeight;
                    if (_thumbnailOutlines.TryGetValue(b, out Border? outline))
                    {
                        outline.Width = thumbWidth + 6;
                        outline.Height = thumbHeight + 6;
                    }
                }
            }

            UpdateOverflowIndicators();
        }

        private void UpdateOverflowIndicators()
        {
            var sv = PART_ScrollViewer;
            if (sv == null) return;
            var leftRect = this.FindName("PART_LeftFade") as FrameworkElement;
            var rightRect = this.FindName("PART_RightFade") as FrameworkElement;
            if (leftRect == null || rightRect == null) return;

            bool canScrollLeft = sv.HorizontalOffset > 1.0;
            bool canScrollRight = sv.HorizontalOffset < (sv.ExtentWidth - sv.ViewportWidth - 1.0);

            leftRect.Visibility = canScrollLeft ? Visibility.Visible : Visibility.Collapsed;
            rightRect.Visibility = canScrollRight ? Visibility.Visible : Visibility.Collapsed;
        }

        public void ScrollByOffset(double offset)
        {
            var sv = PART_ScrollViewer;
            if (sv == null) return;
            double target = Math.Clamp(sv.HorizontalOffset + offset, 0, sv.ScrollableWidth);
            if (target != sv.HorizontalOffset)
                HideActiveThumbnailToolTip();
            sv.ScrollToHorizontalOffset(target);
        }

        public bool IsPointerOverOptions => PART_OptionsScrollViewer.IsMouseOver;

        public void ScrollOptionsByOffset(double offset)
        {
            var scrollViewer = PART_OptionsScrollViewer;
            double target = Math.Clamp(scrollViewer.HorizontalOffset + offset, 0, scrollViewer.ScrollableWidth);
            if (target != scrollViewer.HorizontalOffset)
                HideActiveThumbnailToolTip();
            scrollViewer.ScrollToHorizontalOffset(target);
        }

        private void PART_OptionsScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.HorizontalChange != 0)
                HideActiveThumbnailToolTip();

            bool optionsFit = e.ExtentWidth <= e.ViewportWidth + 1;
            PART_OptionsPanel.HorizontalAlignment = optionsFit ? HorizontalAlignment.Center : HorizontalAlignment.Left;

            if (optionsFit && PART_OptionsScrollViewer.HorizontalOffset > 0)
                PART_OptionsScrollViewer.ScrollToHorizontalOffset(0);
        }

        private void HideActiveThumbnailToolTip()
        {
            if (_activeThumbnailToolTip?.IsOpen == true)
                _activeThumbnailToolTip.IsOpen = false;
        }

        public bool CloseAfterSelect => PART_CloseAfterSelect.IsChecked == true;
        public bool OpenInNewWindow => PART_OpenInNewWindow.IsChecked == true;
        public bool ResizeWindow => PART_Resize.IsChecked == true;

        /// <summary>
        /// Returns true if there are retained filmstrip contents available globally.
        /// </summary>
        public static bool HasRetainedContents => _retainedFilmstripContents?.Length > 0;

        /// <summary>
        /// Gets the retained filmstrip contents, or null if none are retained.
        /// </summary>
        public static string[]? GetRetainedContents => _retainedFilmstripContents;

        /// <summary>
        /// Gets the current filmstrip file list by examining child borders in PART_Panel.
        /// </summary>
        private string[] GetCurrentFilmstripFiles()
        {
            var panel = this.FindName("PART_Panel") as StackPanel;
            if (panel == null) return Array.Empty<string>();

            return panel.Children.OfType<Border>()
                .Where(b => b.Tag is string)
                .Select(b => (string)b.Tag)
                .ToArray();
        }

        internal static string GetTooltipFileName(string path)
        {
            const int maxLength = 48;
            string fileName = Path.GetFileName(path);
            if (fileName.Length <= maxLength)
                return fileName;

            string extension = Path.GetExtension(fileName);
            if (string.IsNullOrEmpty(extension))
                return fileName.Substring(0, maxLength - 1) + "…";

            string suffix = $"… [{extension}]";
            int stemLength = Math.Max(0, maxLength - suffix.Length);
            string stem = Path.GetFileNameWithoutExtension(fileName);
            return stem.Substring(0, Math.Min(stem.Length, stemLength)) + suffix;
        }

        private void PART_RetainContents_Checked(object sender, RoutedEventArgs e)
        {
            // Save current filmstrip contents and mark this instance as the last retained
            _retainedFilmstripContents = GetCurrentFilmstripFiles();

            // Clear the retain checkbox in all other instances globally
            ClearRetainCheckboxInAllOtherInstances(this);
        }

        private void PART_RetainContents_Unchecked(object sender, RoutedEventArgs e)
        {
            // Clear retained contents from memory and uncheck all instances globally
            _retainedFilmstripContents = null;

            // Clear retain checkbox in all instances (including this one, but SetRetainCheckboxCheckedSilently
            // will prevent recursive event triggers)
            ClearRetainCheckboxInAllInstances();
        }

        /// <summary>
        /// Sets the retain checkbox state for this instance without triggering the Checked/Unchecked events.
        /// </summary>
        public void SetRetainCheckboxCheckedSilently(bool isChecked)
        {
            // Ensure we're on the UI thread
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => SetRetainCheckboxCheckedSilently(isChecked));
                return;
            }

            CheckBox? checkbox = null;

            // Try to find the checkbox by name
            try
            {
                checkbox = this.FindName("PART_RetainContents") as CheckBox;
            }
            catch
            {
                // FindName might fail in some scenarios
            }

            // If FindName didn't work, search the visual tree directly
            if (checkbox == null)
            {
                checkbox = FindVisualChild<CheckBox>(this, "PART_RetainContents");
            }

            if (checkbox != null)
            {
                // Temporarily disable event handlers
                checkbox.Checked -= PART_RetainContents_Checked;
                checkbox.Unchecked -= PART_RetainContents_Unchecked;

                try
                {
                    // Set the property using SetCurrentValue to avoid property change notifications
                    checkbox.SetCurrentValue(ToggleButton.IsCheckedProperty, isChecked);
                }
                finally
                {
                    // Re-add event handlers even if setting the value failed
                    checkbox.Checked += PART_RetainContents_Checked;
                    checkbox.Unchecked += PART_RetainContents_Unchecked;
                }
            }
        }

        /// <summary>
        /// Helper to find a CheckBox in the visual tree by name.
        /// </summary>
        private static T? FindVisualChild<T>(DependencyObject parent, string name) where T : FrameworkElement
        {
            if (parent == null) return null;

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t && t.Name == name)
                {
                    return t;
                }

                var result = FindVisualChild<T>(child, name);
                if (result != null)
                    return result;
            }

            return null;
        }

        /// <summary>
        /// Marks this instance as displaying retained contents.
        /// </summary>
        public void MarkAsDisplayingRetainedContents()
        {
            SetRetainCheckboxCheckedSilently(true);
        }

        /// <summary>
        /// Clears the retain checkbox in the specified instance without triggering events.
        /// </summary>
        private static void ClearCheckboxInInstance(FilmStripControl instance)
        {
            if (instance != null)
            {
                instance.SetRetainCheckboxCheckedSilently(false);
            }
        }

        /// <summary>
        /// Clears the retain checkbox in all instances except the specified one.
        /// </summary>
        public static void ClearRetainCheckboxInAllOtherInstances(FilmStripControl exceptInstance)
        {
            lock (_allInstances)
            {
                foreach (var instance in _allInstances)
                {
                    if (instance != exceptInstance)
                    {
                        ClearCheckboxInInstance(instance);
                    }
                }
            }
        }

        /// <summary>
        /// Clears the retain checkbox in all instances globally.
        /// </summary>
        private static void ClearRetainCheckboxInAllInstances()
        {
            lock (_allInstances)
            {
                foreach (var instance in _allInstances)
                {
                    ClearCheckboxInInstance(instance);
                }
            }
        }

        /// <summary>
        /// Clears the retain checkbox on this specific instance only, without affecting global retain state or other windows.
        /// Used when an explicit filmstrip target is sent to this window.
        /// </summary>
        public void ClearRetainCheckboxOnThisInstanceOnly()
        {
            SetRetainCheckboxCheckedSilently(false);
        }

        /// <summary>
        /// Returns a public accessor to the FilmStripControl instance from a FilmStripWindow.
        /// </summary>
        public static FilmStripControl? GetControlFromWindow(Window? window)
        {
            if (window is FilmStripWindow fsw)
            {
                return fsw.Content as FilmStripControl;
            }
            return null;
        }
    }
}
