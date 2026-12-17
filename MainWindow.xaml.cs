using AnimatedImage.Wpf;
using Cloudless.Properties;
using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using Path = System.IO.Path;
using Point = System.Windows.Point;

namespace Cloudless
{
    public partial class MainWindow : Window
    {
        // When true, user layout changes such as moving, resizing, fullscreen toggling, and Z-order changes are locked globally.
        public static bool LayoutLocked = false;
        private static readonly List<WeakReference<MainWindow>> LockedWindowZOrder = new();

        public const string CURRENT_VERSION = "0.16.1.002";
#if DEBUG
        public const bool LOCAL_DEV = true;  // never gets hit TODO
#else
        public const bool LOCAL_DEV = false;
#endif



        #region Fields

        private static readonly Mutex recentFilesMutex = new(false, "CloudlessRecentFilesMutex");
        private static int leakReportScheduled;
        private static readonly string recentFilesPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Cloudless",
            "recent_files.json");

        public static readonly string workspaceFilesPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Cloudless", "workspaces");

        //public static readonly string systemWorkspaceFilesPath = Path.Combine(
        //    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        //    "Cloudless", "workspaces", "system");

        public static readonly string pluginsFilesPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Cloudless", "plugins");

        public static readonly string droppedInFilesPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Cloudless", "dropped_in_files");

        public IntPtr WindowHandle =>
            new WindowInteropHelper(this).Handle;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);

        private string? currentDirectory;
        private string[]? imageFiles;
        private int currentImageIndex;
        private bool autoResizingSpaceIsToggled;
        private bool isExplorationMode;
        private bool isComicMode = false;
        private string? currentlyDisplayedImagePath;

        private bool isCropMode;
        private double cropModeStartingImagePosX = 0;
        private double cropModeStartingImagePosY = 0;
        private double cropModeStartingVideoPanX = 0;
        private double cropModeStartingVideoPanY = 0;
        private double cropModeStartingVideoCenterX = 0;
        private double cropModeStartingVideoCenterY = 0;
        private double cropModeStartingWindowWidth = 0;
        private double cropModeStartingWindowHeight = 0;
        private double cropModeStartingWindowTop = 0;
        private double cropModeStartingWindowLeft = 0;
        public bool WorkspaceLoadInProgress = false;
        public int WorkspaceLoadZOrder;
        public string? imageOriginalWorkspaceName;

        // Video playback state (retained across video loads in this window)
        private bool _windowVideoIsMuted = false;
        private double _windowVideoVolume = 100;

        // Whether the current window's video (if any) was paused at the time that the view is changed to a different page.
        private bool _videoPausedBeforeUserChangedPage = false;

        private OverlayMessageManager? overlayManager;
        private OverlayMessageWindow? overlayWindow;
        private VideoPlaybackToastOverlay? _videoPlaybackToastOverlay;
        private DebugInfoWindow? _debugInfoWindow;
        private AnnotationOverlayWindow? _annotationOverlayWindow;
        private AnnotationControlWindow? _annotationControlWindow;
        private HwndSource? _hwndSource;

        private const int MaxRecentFilesInGallery = 30;
        private const int MaxRecentFilesInContextWindow = 5;
        private List<string> recentFiles = new();

        private BookmarkManager? bookmarkManager;
        public bool NonstandardFilmstrip = false;

        public List<string> CommandHistory = new();
        public int CommandHistoryIndex = -1;
        public List<string> UserCommands = new List<string>(8);

        // Expose loop start/end for video controls
        public TimeSpan? VideoLoopStart => _videoLoopStart;
        public TimeSpan? VideoLoopEnd => _videoLoopEnd;
        // Optional per-window seek flag (exposed to video controls)
        private TimeSpan? _videoFlag = null;
        public TimeSpan? VideoFlag => _videoFlag;

        private Point lastMousePosition;

        private bool isDraggingWindowFromFullscreen = false;
        private bool isPanningImage = false;

        // Cursor auto-hide for video playback
        private DispatcherTimer? _cursorIdleTimer;
        private bool _cursorIsHidden = false;
        public const int CursorHideDelayMs = 1500;
        private DispatcherTimer? _memoryTimer;

        public ScaleTransform? imageScaleTransform = new ScaleTransform();
        public TranslateTransform? imageTranslateTransform = new TranslateTransform();

        private TextBlock? NoImageMessage = null;
        private MenuItem? _audioTrackMenu;
        private MenuItem? _subtitleTrackMenu;

        private ImageAnimationController? animationController;

        private string? initialImageToLoad;

        private CloudlessWindowState? stateUponMinimizing = null;

        private PreloadManager? _preloadManager;
        private MultifunctionalOverlayWindow? _multifunctionalOverlayWindow;

        private int windowPageIndex = 0;  // "0" as not-yet-assigned. Valid indices here are 1-8.

        public bool GlobalStartup = false;
        public double MemoryMB = 0;
        private DateTime _videoControlsSuppressUntil = DateTime.MinValue;
        #endregion

        #region Setup
        public MainWindow(string filePath, double windowW, double windowH, bool workspaceLoad = false)
        {
            // Stop any running slideshow when a new window is created
            StopSlideshow();

            initialImageToLoad = filePath;
            Setup(workspaceLoad);

            if ((Path.GetExtension(filePath) ?? "").ToLower().Equals(".cloudless"))
            {
                return;
            }

            if (string.IsNullOrEmpty(initialImageToLoad))
            {
                Zen(true);
            }

            ResizeWindow(windowW, windowH);
            CenterWindowForStartup();  // maybe redundant call. at some point look for other redundant calls to improve cleanliness/performance
        }
        public MainWindow(string? filePath, bool startUp = false, bool workspaceLoad = false)
        {
            //filePath = "C:\\Users\\Admin\\Downloads\\rocket.gif";  // uncomment for debugging as if opening app directly for a file
            // Stop any running slideshow when a new window is created
            StopSlideshow();

            initialImageToLoad = filePath;
            GlobalStartup = startUp;
            Setup();

            if ((Path.GetExtension(filePath) ?? "").ToLower().Equals(".cloudless"))
            {
                return;
            }

            if (string.IsNullOrEmpty(initialImageToLoad))
            {
                Zen(true);
            }

            CenterWindowForStartup();
        }
        private async Task ExecuteCloudlessFile(string filePath)
        {
            // TODO if things get too complicated here, we can just open a blank instance as normal, then execute merge command as normal. Consider whether there is already a cloudless instance open.
            string workspaceName = Path.GetFileNameWithoutExtension(filePath);
            await LoadWorkspace(workspaceName);  // TODO consider whether to merge instead here. Maybe user config to choose?
        }
        private void OnClose()
        {
            // Record this window's state to the closed windows history before closing
            try
            {
                var zOrderMap = GetZOrderForCurrentProcessWindows();
                var windowState = GetWindowState(zOrderMap);
                ClosedWindowsHistory.RecordClosedWindow(windowState);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to record closed window to history: {ex.Message}");
            }

            // Unsubscribe from slideshow events
            SlideshowManager.SlideshowStarted -= OnSlideshowStarted;
            SlideshowManager.SlideshowStopped -= OnSlideshowStopped;

            // Stop any running slideshow when a window is closed
            StopSlideshow();
            SetSync(false);
            SetVideoBufferingPlayer(null);

            _filmStripWindow?.Close();
            _commandPaletteWindow?.Close();
            _debugInfoWindow?.Close();
            _videoPlaybackToastOverlay?.Close();
            _videoPlaybackToastOverlay = null;
            _annotationControlWindow?.Close();
            _annotationOverlayWindow?.Close();
            overlayWindow?.Close();
            CleanupVideoControls();

            // Dispose of media elements to protect against memory leaks

            // Detach any keyboard handler from the video control
            if (VideoHost.Content is UIElement _oldVideoUi)
            {
                _oldVideoUi.PreviewKeyDown -= VideoControl_PreviewKeyDown;
            }

            if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer videoPlayer)
            {
                StopAutomaticSubtitleTrackSelection();
                SaveCurrentVideoPosition();
                videoPlayer.Stop();
                videoPlayer.Dispose();
            }

            VideoHost.Content = null;


            _preloadManager?.Clear();
            _preloadManager?.Dispose();
            _preloadManager = null;


            ReleaseDisplayedImage();

            // Unsubscribe from static/long-lived events so this window can be GC'd
            CompositionTarget.Rendering -= UpdateDebugInfo;

            this.PreviewMouseWheel -= OnMouseWheelZoom;

            // Stop any timers that may be active
            _middleClickDoubleClickTimer?.Stop();
            CloseMouseModeRadialWindow();
            ReleaseMiddleClickCapture();
            _resizeStarTimer?.Stop();
            _shootingStarTimer?.Stop();
            _cursorIdleTimer?.Stop();
            _memoryTimer?.Stop();

            // Tear down Zen-mode storyboards so their clocks stop rooting this window
            try
            {
                RemoveZen(true);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"Failed to remove Zen mode during window close: {ex}");
            }
            
            // Remove WndProc hook if present
            _hwndSource?.RemoveHook(WndProc);
            _hwndSource = null;

            // Dispose overlay manager to cancel any pending UI continuations and allow collection
            overlayManager?.Dispose();
            overlayManager = null;

            // Mark this window as closed for diagnostics
            Cloudless.Diagnostics.LeakTracker.MarkClosed(this);

#if DEBUG
            if (Interlocked.CompareExchange(ref leakReportScheduled, 1, 0) == 0)
            {
                Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(3000);
                        string tempPath = Cloudless.Diagnostics.LeakTracker.WriteReportToTempFile();
                        Debug.WriteLine($"Leak diagnostic written: {tempPath}");
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"LeakTracker run failed: {ex.Message}");
                    }
                    finally
                    {
                        Interlocked.Exchange(ref leakReportScheduled, 0);
                    }
                });
            }
#endif

        }

        /// <summary>
        /// Called when slideshow is started globally (from any window).
        /// </summary>
        private void OnSlideshowStarted()
        {
            // Message will be shown by the window that initiated it via StartSlideshow
        }

        /// <summary>
        /// Called when slideshow is stopped globally (from any window).
        /// Displays a message on all windows informing them the slideshow has stopped.
        /// </summary>
        private void OnSlideshowStopped()
        {
            Message("Slideshow stopped");
        }

        private void Setup(bool workspaceLoad = false)
        {
            InitializeComponent();
            ResizeMode = LayoutLocked ? ResizeMode.NoResize : ResizeMode.CanResize;
            var moreMenu = ImageContextMenu.Items.OfType<MenuItem>()
                .FirstOrDefault(item => item.Header?.ToString() == "More...");
            _audioTrackMenu = moreMenu?.Items.OfType<MenuItem>()
                .FirstOrDefault(item => item.Header?.ToString() == "Audio Track");
            _subtitleTrackMenu = moreMenu?.Items.OfType<MenuItem>()
                .FirstOrDefault(item => item.Header?.ToString() == "Subtitle Track");

            Cloudless.Diagnostics.LeakTracker.Register(this, "MainWindow");

            _preloadManager = new PreloadManager(Dispatcher);

            Closing += (sender, e) => OnClose();
            Closed += (sender, e) =>
            {
                GlobalMouseModeManager.Unregister(this);
                RemoveFromLockedWindowZOrder(this);
            };
            GlobalMouseModeManager.Register(this);

            // Subscribe to global slideshow events to message this window when slideshow state changes
            SlideshowManager.SlideshowStarted += OnSlideshowStarted;
            SlideshowManager.SlideshowStopped += OnSlideshowStopped;

            windowPageIndex = GetCurrentPageIndex();

            isExplorationMode = false;
            //ToggleCropMode(false);  // this used to be uncommented, but I don't see how crop mode could be enabled at this line.
            //NoImageMessage.Visibility = Visibility.Visible;
            ImageDisplay.Visibility = Visibility.Collapsed;
            CompositionTarget.Rendering += UpdateDebugInfo;

            ApplyDisplayMode();  // mostly not needed here but always-top and border and stuff is relevant

            this.KeyDown += Window_KeyDown;

            this.Activated += MainWindow_Activated;
            this.GotFocus += (_, _) => MainWindow_Activated(this, EventArgs.Empty);
            this.GotKeyboardFocus += (_, _) => MainWindow_Activated(this, EventArgs.Empty);
            // Auto video controls: initialize timer and subscribe to enter/leave
            InitializeAutoVideoControls();
            this.MouseEnter += (s, e) => 
            { 
                if (!Cloudless.Properties.Settings.Default.UseManualVideoControls) 
                { 
                    if (_videoControlsWindow != null)
                        _videoControlsVisible = _videoControlsWindow.IsVisible;
                        
                    ShowVideoControlsAuto(force: false);
                    _videoControlsIdleTimer?.Stop();
                    _videoControlsIdleTimer?.Start(); 
                } 
            };
            this.MouseLeave += (s, e) =>
            {
                _videoControlsIdleTimer?.Stop();
                // If controls window exists and pointer is over it, keep visible via timer
                if (_videoControlsWindow != null)
                {
                    if (_videoControlsWindow.IsMouseOver)
                    {
                        _videoControlsIdleTimer?.Start();
                    }
                    else
                    {
                        HideVideoControlsAuto();
                    }
                }
                else
                {
                    HideVideoControlsAuto();
                }
            };
            
            RenderOptions.SetBitmapScalingMode(ImageDisplay, BitmapScalingMode.HighQuality);  // Without this, lines can appear jagged, especially for larger images that are scaled down

            InitializeZooming();
            InitializePanning();

            NoImageMessage = new TextBlock
            {
                Name = "NoImageMessage",
                Text = "Welcome to Cloudless.\n\nNo media is loaded.\nRight click or press 'x' for options.\n\nPress 'z' to toggle Zen.",
                Foreground = Brushes.White,
                FontSize = 20,
                Padding = new Thickness(20),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Visibility = Visibility.Visible,
            };

            SetBackground();

            // Initialize BookmarkManager
            bookmarkManager = new BookmarkManager();

            InitializeZenMode();

            if (!workspaceLoad)
            {
                ThemeManager.ApplyThemeToWindow(this);
            }

            _ = CheckForUpdatesAsync();  // fire and forget check for newer app version


            _memoryTimer = new DispatcherTimer();
            _memoryTimer.Interval = TimeSpan.FromSeconds(1);
            _memoryTimer.Tick += (s, e) =>
            {
                using (Process currentProcess = Process.GetCurrentProcess())
                {
                    long memoryBytes = currentProcess.PrivateMemorySize64;
                    double memoryMegaBytes = memoryBytes / (1024.0 * 1024.0);

                    MemoryMB = memoryMegaBytes;
                }
            };
            _memoryTimer.Start();
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {

            // Prepare overlay message window using same pattern as command palette/film strip
            PrepareOverlayWindow();

            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Annotation)
                ApplyGlobalMouseModeCursor(CloudlessMouseMode.Annotation);

            _ = UpdateContextMenuState(isStartUp: true);

            if (initialImageToLoad != null && (Path.GetExtension(initialImageToLoad) ?? "").ToLower().Equals(".cloudless"))
            {
                await ExecuteCloudlessFile(initialImageToLoad);
            }
            else if (!string.IsNullOrEmpty(initialImageToLoad) && WorkspaceLoadInProgress == false)
            {
                await LoadImage(initialImageToLoad, false);
                Activate();
            }



            //Topmost = true;
            //Topmost = false;
            //Focus();

            //// Pre-create and pre-warm a CommandPaletteWindow so first open is fast
            //try
            //{
            //    try
            //    {
            //        _commandPaletteWindow = new CommandPaletteWindow(this);
            //        // Show invisibly to force WPF/DWM initialization (HWND, composition resources)
            //        _commandPaletteWindow.Opacity = 0;
            //        _commandPaletteWindow.Show();
            //        Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            //        _commandPaletteWindow.AlignToOwner(this);
            //        _commandPaletteWindow.AttachOwnerHandlers(this);
            //        _commandPaletteWindow.Hide();
            //        _commandPaletteWindow.Opacity = 1;
            //    }
            //    catch { }
            //}
            //catch { }
            PrepareCommandPalette();

            InitializeVideoControls();
            InitializeCursorAutoHide();

            //_commandPaletteWindow.Opacity = 0;
            //_commandPaletteWindow.Show();
            //Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            //_commandPaletteWindow.Hide();
            //_commandPaletteWindow.Opacity = 1;

            GlobalStartup = false;
        }

        public void PrepareCommandPalette()
        {
            _commandPaletteWindow = new CommandPaletteWindow(this);
            _commandPaletteWindow.AlignToOwner(this);
            _commandPaletteWindow.AttachOwnerHandlers(this);
            _commandPaletteWindow.Hide();
        }

        public void PrepareOverlayWindow()
        {
            overlayWindow = new OverlayMessageWindow();
            overlayWindow.AlignToOwner(this);
            overlayWindow.AttachOwnerHandlers(this);
            overlayWindow.Hide();

            // Use the overlay window's message stack if available
            if (overlayWindow.MessageStack != null)
                overlayManager = new OverlayMessageManager(overlayWindow.MessageStack);
            else
                overlayManager = new OverlayMessageManager(MessageOverlayStack);

            if (GlobalStartup)
            {
                overlayManager.ClearMessageHistory();
            }
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(handle);
            _hwndSource?.AddHook(WndProc);
        }
        private void InitializeZooming()
        {
            ImageDisplay.RenderTransform = imageScaleTransform;
            ImageDisplay.RenderTransformOrigin = new Point(0.5, 0.5);
            this.PreviewMouseWheel += OnMouseWheelZoom;
        }
        private void InitializePanning()
        {
            TransformGroup transformGroup = new TransformGroup();
            transformGroup.Children.Add(imageScaleTransform);
            transformGroup.Children.Add(imageTranslateTransform);

            ImageDisplay.RenderTransform = transformGroup;
        }
        #endregion



        private void UpdateDebugInfo(object? sender, EventArgs e)
        {
            if (ImageDisplay == null || _debugInfoWindow?.IsVisible != true)
                return;

            // Window dimensions
            double windowWidth = this.ActualWidth;
            double windowHeight = this.ActualHeight;

            // Image dimensions
            double imageWidth = ImageDisplay.ActualWidth;
            double imageHeight = ImageDisplay.ActualHeight;

            // Image scale
            double? scaleX = imageScaleTransform?.ScaleX;
            double? scaleY = imageScaleTransform?.ScaleY;

            // Image translation
            double? translateX = imageTranslateTransform?.X;
            double? translateY = imageTranslateTransform?.Y;

            // Cursor position relative to the window
            Point cursorPosition = Mouse.GetPosition(this);

            // Cursor position relative to the image
            Point cursorPositionImage = Mouse.GetPosition(ImageDisplay);

            string displayMode = Cloudless.Properties.Settings.Default.DisplayMode;

            double? imageTrueWidth = null;
            double? imageTrueHeight = null;
            double? realScale = null;
            double? tloX = null;  // Top Left Origin, as opposed to central origin. These values are with respect to coordinates on the original image in original dimensions.
            double? tloY = null;  // This TLO debug info is to help sort out the advanced wallpaper feature
            double? tloWidth = null;
            double? tloHeight = null;
            if (ImageDisplay.Source is BitmapSource bitmap)
            {
                imageTrueWidth = bitmap.PixelWidth;
                imageTrueHeight = bitmap.PixelHeight;
                if (!imageTrueWidth.HasValue || !scaleX.HasValue)
                    return;
                realScale = imageWidth / imageTrueWidth.Value * scaleX.Value;  // ignores nuance if x and y scales don't match, i.e. stretching

                if (WindowState == WindowState.Maximized)
                {
                    var diff = GetHackBorderSizeWhenFullscreen().Left * 2;
                    windowHeight -= diff;
                    windowWidth -= diff;
                }

                // evil graphics math
                tloX = imageTrueWidth / 2 - (translateX + windowWidth / 2) / realScale;
                tloY = imageTrueHeight / 2 - (translateY + windowHeight / 2) / realScale;
                tloWidth = windowWidth / realScale;
                tloHeight = windowHeight / realScale;
            }

            var preloadKeys = _preloadManager != null ? _preloadManager.GetPreloadCacheKeys() : new List<string>();
            string pageSummary = FormatDebugPageSummary(Application.Current.Windows
                .OfType<MainWindow>()
                .Select(window => (
                    PageIndex: window.windowPageIndex,
                    HasMedia: !string.IsNullOrEmpty(window.currentlyDisplayedImagePath),
                    IsMinimized: window.WindowState == WindowState.Minimized)));

            // Debug text
            string debugText =
            $"Window Dimensions: {windowWidth:F2} x {windowHeight:F2}\n" +
            $"Image Rendered Dimensions: {imageWidth:F2} x {imageHeight:F2}\n" +
            (imageTrueWidth.HasValue && imageTrueHeight.HasValue
                ? $"Image True Dimensions: {imageTrueWidth:F2} x {imageTrueHeight:F2}\n"
                : "Image True Dimensions: N/A\n"
            ) +
            $"Left Margin: {ImageDisplay.Margin.Left:F2}\n" +
            $"Top Margin: {ImageDisplay.Margin.Top:F2}\n" +
            $"Scale: X={scaleX:F2}, Y={scaleY:F2}\n" +
            $"Real Zoom: {realScale ?? 0:F2}\n" +
            $"Translation: X={translateX:F2}, Y={translateY:F2}\n" +
            $"Effective crop rect with TLO: X={tloX ?? 0:F2}, Y={tloY ?? 0:F2}\n" +
            $"Effective crop rect with TLO: Width={tloWidth ?? 0:F2}, Height={tloHeight ?? 0:F2}\n" +
            $"Cursor (Window): X={cursorPosition.X:F2}, Y={cursorPosition.Y:F2}\n" +
            $"Cursor (Image): X={cursorPositionImage.X:F2}, Y={cursorPositionImage.Y:F2}\n" +
            $"ImageDisplay stretch enum: {ImageDisplay.Stretch.ToString():F2}\n" +
            $"Display mode setting: {displayMode:F2}\n" +
            $"Window page index: {windowPageIndex:F2}\n" +
            $"Global page index: {Settings.Default.CurrentPage:F2}\n" +
            $"{pageSummary}\n" +
            $"Allocated memory (global): {MemoryMB:F2} MB";

            foreach (var key in preloadKeys)
                debugText += $"Preload Cache: {key}\n";

            _debugInfoWindow.DebugText = debugText;
        }

        internal static string FormatDebugPageSummary(IEnumerable<(int PageIndex, bool HasMedia, bool IsMinimized)> windows)
        {
            var pages = windows
                .GroupBy(window => window.PageIndex)
                .OrderBy(page => page.Key)
                .Select(page =>
                {
                    int total = page.Count();
                    int active = page.Count(window => window.HasMedia);
                    int empty = total - active;
                    int minimized = page.Count(window => window.IsMinimized);
                    return $"p{page.Key}: {total}t, {active}a, {empty}e, {minimized}m";
                });
            string summary = string.Join(". ", pages);
            return summary.Length > 0 ? $"Pages: {summary}." : "Pages: none";
        }

        private void ToggleDebugInfoWindow()
        {
            _debugInfoWindow ??= new DebugInfoWindow(this);
            if (_debugInfoWindow.IsVisible)
            {
                _debugInfoWindow.Hide();
                return;
            }

            _debugInfoWindow.AlignToOwner();
            _debugInfoWindow.Show();
        }

        internal string? LastMessage { get; private set; }

        public void Message(string message, TimeSpan? duration = null)
        {
            LastMessage = message;
            duration ??= TimeSpan.FromSeconds(1.5);

            // Ensure overlay window is visible and aligned so it appears above HwndHost-based video players
            if (overlayWindow != null)
            {
                try
                {
                    overlayWindow.Owner = this;
                }
                catch (InvalidOperationException)
                {
                    // tried to set owner to a closed window
                    return;
                }
                overlayWindow.AlignToOwner(this);
                if (!overlayWindow.IsVisible)
                {
                    // Show without activating owner
                    overlayWindow.Show();
                }
                overlayWindow.EnsureZOrderAboveOwner(this);
            }

            bool mute = Cloudless.Properties.Settings.Default.MuteMessages || windowPageIndex != GetCurrentPageIndex();

            overlayManager?.ShowOverlayMessage(message, (TimeSpan)duration, mute);
        }

        private void ShowLoadingOverlay(string text1 = "Loading...", string text2 = "")
        {
            LoadingText1.Text = text1;
            LoadingText2.Text = text2;
            LoadingOverlay.Visibility = Visibility.Visible;
            LoadingOverlay.UpdateLayout();   // force immediate render
        }

        private void HideLoadingOverlay()
        {
            LoadingOverlay.Visibility = Visibility.Collapsed;
        }

        private static void ZenOrUnzenAllWindows()  // a bit slow for larger workspaces. make concurrent probs.
        {
            int zenCount = 0;
            var windows = Application.Current.Windows.OfType<MainWindow>();
            foreach (var window in windows)
            {
                if (window.isZen)
                    zenCount++;
            }

            if (zenCount == windows.Count())  // then all windows are currently zen. So un-zen them all.
            {
                foreach (var window in windows)
                {
                    window.RemoveZen();
                }
            }
            else
            {
                foreach (var window in windows)
                {
                    window.Zen(false);
                }
            }
        }

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "Cloudless";

        public void SetStartup(bool enable)
        {
            bool isLocalDevelopment = LOCAL_DEV;
            if (isLocalDevelopment)
                return;

            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);

                if (key == null)
                    return;

                if (enable)
                {
                    string exePath = Process.GetCurrentProcess().MainModule!.FileName!;
                    key.SetValue(AppName, $"\"{exePath}\"  --background");
                }
                else
                {
                    key.DeleteValue(AppName, false);
                }
            }
            catch (Exception ex)
            {
                Message("Error setting startup: " + ex.Message);
            }
        }

        public bool IsStartupEnabled()
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);

            var value = key?.GetValue(AppName) as string;
            return !string.IsNullOrEmpty(value);
        }

        // Toggle play/pause when space is pressed while focus is on the video control
        private void VideoControl_PreviewKeyDown(object? sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Space)
            {
                if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer player)
                {
                    ToggleVideoPlaybackFromUserInput(player);
                    if (!player.IsPaused())
                        this.NotifySyncWaiting(false);
                    e.Handled = true;
                }
            }
            else if (e.Key == System.Windows.Input.Key.U)
            {
                ToggleVideoControlsVisibility();
                e.Handled = true;
            }
        }

        public bool MouseExplorationMode => GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Exploration;
        public bool MouseCommandMode => GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Selection;
        private Cursor? _mouseCommandCursor;
        private Cursor? _mousePagingCursor;
        private Cursor? _arrangementCursor;

        internal static bool ShouldPanImageOnLeftMouseDown(CloudlessMouseMode mode, ModifierKeys modifiers)
        {
            if (mode == CloudlessMouseMode.Arrangement || mode == CloudlessMouseMode.Magnifier)
                return false;

            if (mode == CloudlessMouseMode.Spotlight)
                return modifiers == ModifierKeys.Control;

            return mode == CloudlessMouseMode.Exploration
                ? (modifiers & ModifierKeys.Control) == 0
                : modifiers == ModifierKeys.Control;
        }

        internal static bool ShouldToggleVideoPlaybackOnClick(bool settingEnabled, CloudlessMouseMode mode) =>
            settingEnabled && (mode is CloudlessMouseMode.Normal or CloudlessMouseMode.Exploration);

        internal static bool HasExceededVideoClickDragThreshold(
            Point start,
            Point current,
            double minimumHorizontalDistance,
            double minimumVerticalDistance) =>
            Math.Abs(current.X - start.X) >= minimumHorizontalDistance ||
            Math.Abs(current.Y - start.Y) >= minimumVerticalDistance;

        internal static int ConfiguredMaxVideoVolume =>
            Properties.Settings.Default.MaxVideoVolume is 125 or 150 or 200
                ? Properties.Settings.Default.MaxVideoVolume
                : 100;

        internal static double ClampVideoVolume(double volume) =>
            double.IsFinite(volume) ? Math.Clamp(volume, 0, ConfiguredMaxVideoVolume) : 0;

        internal void SetVideoVolume(Cloudless.PluginBase.IVideoPlayer player, double volume)
        {
            int safeVolume = (int)Math.Round(ClampVideoVolume(volume));
            _windowVideoVolume = safeVolume;
            player.SetVolume(safeVolume);
        }

        internal void EnforceConfiguredVideoVolumeLimit()
        {
            if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer player)
                SetVideoVolume(player, player.GetVolume());
            else
                _windowVideoVolume = (int)Math.Round(ClampVideoVolume(_windowVideoVolume));

            _videoControlsWindow?.UpdateVolumeLimit();
        }

        internal void ApplyGlobalMouseModeCursor(CloudlessMouseMode mode)
        {
            if (MouseModeRadialManager.IsActiveFor(this))
            {
                Cursor = Cursors.None;
                return;
            }

            if (mode == CloudlessMouseMode.Annotation && IsLoaded)
                _annotationOverlayWindow ??= new AnnotationOverlayWindow(this);
            _annotationOverlayWindow?.SetAnnotationMode(mode == CloudlessMouseMode.Annotation);

            if (mode != CloudlessMouseMode.Annotation)
            {
                ReleaseAnnotationMouseCapture();
                _annotationControlWindow?.Close();
                _annotationControlWindow = null;
            }

            if (mode == CloudlessMouseMode.Normal)
            {
                Cursor = Cursors.Arrow;
                _cursorIsHidden = false;
                return;
            }

            _cursorIdleTimer?.Stop();
            _cursorIsHidden = false;
            Cursor = GetMouseModeCursor(mode);
        }

        private void OpenAnnotationControlWindow()
        {
            OpenAnnotationControlWindow(preserveAnnotationMouseCapture: false);
        }

        private void OpenAnnotationControlWindow(bool preserveAnnotationMouseCapture)
        {
            if (GlobalMouseModeManager.CurrentMode != CloudlessMouseMode.Annotation || _annotationOverlayWindow == null)
                return;

            if (_annotationControlWindow?.IsVisible == true)
            {
                if (!preserveAnnotationMouseCapture)
                    ReleaseAnnotationMouseCapture();
                _annotationOverlayWindow.SetControlsVisible(true, _annotationControlWindow);
                _annotationControlWindow.Activate();
                return;
            }

            if (!preserveAnnotationMouseCapture)
                ReleaseAnnotationMouseCapture();
            _annotationControlWindow = new AnnotationControlWindow(this, _annotationOverlayWindow);
            _annotationControlWindow.Closed += (_, _) =>
            {
                _annotationControlWindow = null;
                _annotationOverlayWindow?.SetControlsVisible(false);
            };
            _annotationControlWindow.Show();
            _annotationControlWindow.PositionNearCursor();
            _annotationOverlayWindow.SetControlsVisible(true, _annotationControlWindow);
        }

        internal Cursor GetMouseModeCursor(CloudlessMouseMode mode) => mode switch
        {
            CloudlessMouseMode.Exploration => Cursors.ScrollAll,
            CloudlessMouseMode.Selection => GetMouseCommandCursor(),
            CloudlessMouseMode.Paging => GetMousePagingCursor(),
            CloudlessMouseMode.Arrangement => GetArrangementCursor(),
            CloudlessMouseMode.Annotation => _annotationOverlayWindow?.AnnotationCursor ?? Cursors.Pen,
            CloudlessMouseMode.Spotlight => GetSpotlightCursor(),
            _ => Cursors.Arrow
        };

        private Cursor GetSpotlightCursor()
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || !ImageDisplay.IsMouseOver)
                return Cursors.None;

            return isPanningImage ? Cursors.SizeAll : Cursors.Hand;
        }

        internal void RefreshGlobalMouseModeCursor()
        {
            if (GlobalMouseModeManager.CurrentMode != CloudlessMouseMode.Normal)
                ApplyGlobalMouseModeCursor(GlobalMouseModeManager.CurrentMode);
        }

        internal void SetWindowSelected(bool isSelected)
        {
            if (isSelected)
                RecreateMultifunctionalOverlayWindow();
            else
                _multifunctionalOverlayWindow?.SetSelected(false);
        }

        internal void EnsureAuxiliaryWindowsAboveOwner()
        {
            _multifunctionalOverlayWindow?.EnsureZOrderAboveOwner();
            if (_videoControlsVisible)
                _videoControlsWindow?.EnsureZOrderAboveOwner();
        }

        internal void SetWindowCropMode(bool isCropMode)
        {
            if (isCropMode)
                RecreateMultifunctionalOverlayForMode(cropMode: true);
            else
                _multifunctionalOverlayWindow?.SetCropMode(false);
        }

        internal void SetCropSelectionRectangle(Rect? rectangle)
        {
            if (rectangle.HasValue)
                _multifunctionalOverlayWindow ??= new MultifunctionalOverlayWindow(this);

            _multifunctionalOverlayWindow?.SetCropSelectionRectangle(rectangle);
        }

        // We recreate this each time because otherwise WPF shows one frame of the old version of the window in some situations.
        internal void RecreateMultifunctionalOverlayWindow()
        {
            RecreateMultifunctionalOverlayForMode(isCropMode);
        }

        private void RecreateMultifunctionalOverlayForMode(bool cropMode)
        {
            bool isSelected = GlobalMouseModeManager.IsSelected(this);
            MultifunctionalOverlayWindow? previousOverlay = _multifunctionalOverlayWindow;
            Rect? cropSelectionRectangle = previousOverlay?.CropSelectionRectangle;
            _multifunctionalOverlayWindow = null;
            previousOverlay?.Close();

            _multifunctionalOverlayWindow = new MultifunctionalOverlayWindow(this);
            _multifunctionalOverlayWindow.SetSelected(isSelected);
            _multifunctionalOverlayWindow.SetCropMode(cropMode);
            _multifunctionalOverlayWindow.SetCropSelectionRectangle(cropSelectionRectangle);
        }

        private Cursor GetMouseCommandCursor()
        {
            if (_mouseCommandCursor != null)
                return _mouseCommandCursor;

            try
            {
                var streamInfo = Application.GetResourceStream(
                    // use if issue (TODO): var streamInfo = Application.GetResourceStream(new Uri("custom_cursor.cur", UriKind.Relative));
                    new Uri("pack://application:,,,/Cloudless;component/custom_cursor.cur", UriKind.Absolute));
                if (streamInfo?.Stream == null)
                    return Cursors.Cross;

                using (streamInfo.Stream)
                    _mouseCommandCursor = new Cursor(streamInfo.Stream);
            }
            catch (IOException)
            {
                _mouseCommandCursor = Cursors.Cross;
            }

            return _mouseCommandCursor;
        }

        private Cursor GetMousePagingCursor()
        {
            if (_mousePagingCursor != null)
                return _mousePagingCursor;

            try
            {
                var streamInfo = Application.GetResourceStream(
                    new Uri("pack://application:,,,/Cloudless;component/page-cursor.cur", UriKind.Absolute));
                if (streamInfo?.Stream == null)
                    return Cursors.ScrollNS;

                using (streamInfo.Stream)
                    _mousePagingCursor = new Cursor(streamInfo.Stream);
            }
            catch (IOException)
            {
                _mousePagingCursor = Cursors.ScrollNS;
            }

            return _mousePagingCursor;
        }

        private Cursor GetArrangementCursor()
        {
            if (_arrangementCursor != null)
                return _arrangementCursor;

            try
            {
                var streamInfo = Application.GetResourceStream(
                    new Uri("pack://application:,,,/Cloudless;component/custom-cursor-arrangement.cur", UriKind.Absolute));
                if (streamInfo?.Stream == null)
                    return Cursors.Hand;

                using (streamInfo.Stream)
                    _arrangementCursor = new Cursor(streamInfo.Stream);
            }
            catch (IOException)
            {
                _arrangementCursor = Cursors.Hand;
            }

            return _arrangementCursor;
        }

        private MenuItem CreateFullWidthSeparator()
        {
            var sep = new MenuItem();
            sep.IsEnabled = false;
            sep.Padding = new Thickness(0);
            sep.Style = (Style)FindResource("ContextMenuFullWidthSeparator");
            sep.Tag = "FULL_WIDTH_SEPARATOR";
            return sep;
        }

        // Rebuild the ImageContextMenu programmatically to ensure a fresh visual tree that picks up theme changes.
        public void RebuildImageContextMenu()
        {
            var cm = new ContextMenu();
            cm.PreviewMouseDown += ImageContextMenu_PreviewMouseDown;
            cm.PreviewMouseUp += ImageContextMenu_PreviewMouseUp;

            // Title (disabled)
            var title = new MenuItem { Header = "Cloudless", IsEnabled = false, FontWeight = FontWeights.Bold };
            title.SetResourceReference(MenuItem.ForegroundProperty, "SecondaryForeground");
            cm.Items.Add(title);

            // Keep only the primary separator after the title to match original layout
            cm.Items.Add(CreateFullWidthSeparator());

            var moreMenu = new MenuItem { Header = "More..." };
            moreMenu.ItemsPanel = (ItemsPanelTemplate)FindResource("FullWidthItemsPanelTemplate");
            bool moreMenuAtTop = Cloudless.Properties.Settings.Default.MoreMenuAtTopOfContextMenu;
            if (moreMenuAtTop)
            {
                cm.Items.Add(moreMenu);
                cm.Items.Add(CreateFullWidthSeparator());
            }

            var closeItem = new MenuItem { Header = "Close" };
            closeItem.Click += Exit_Click;
            cm.Items.Add(closeItem);

            var minimizeItem = new MenuItem { Header = "Minimize" };
            minimizeItem.Click += Minimize_Click;
            cm.Items.Add(minimizeItem);

            var openImageItem = new MenuItem { Header = "Open Image" };
            openImageItem.Click += OpenImage_Click;
            cm.Items.Add(openImageItem);

            // Zoom menu (populated by PrepareZoomMenu)
            var zoomMenu = new MenuItem { Header = "Zoom" };
            this.ZoomMenu = zoomMenu; // reassign field so Populate methods work
            // Ensure submenu uses full-width items panel so separators stretch
            zoomMenu.ItemsPanel = (ItemsPanelTemplate)FindResource("FullWidthItemsPanelTemplate");
            cm.Items.Add(zoomMenu);

            var mouseModeMenu = new MenuItem { Header = "Mouse Mode" };
            mouseModeMenu.SubmenuOpened += MouseModeMenu_SubmenuOpened;
            mouseModeMenu.ItemsPanel = (ItemsPanelTemplate)FindResource("FullWidthItemsPanelTemplate");
            var mouseModeReferenceItem = new MenuItem { Header = "Mouse Mode Reference" };
            mouseModeReferenceItem.Click += MouseModeRef_Click;
            mouseModeMenu.Items.Add(mouseModeReferenceItem);
            mouseModeMenu.Items.Add(CreateFullWidthSeparator());
            foreach (CloudlessMouseMode mode in Enum.GetValues<CloudlessMouseMode>())
                mouseModeMenu.Items.Add(CreateMouseModeMenuItem(mode));
            cm.Items.Add(mouseModeMenu);

            _audioTrackMenu = new MenuItem { Header = "Audio Track", IsEnabled = false };

            _subtitleTrackMenu = new MenuItem { Header = "Subtitle Track", IsEnabled = false };

            // Recent files menu (populated dynamically)
            var recentMenu = new MenuItem { Header = "Recent Images" };
            recentMenu.SubmenuOpened += RecentFilesMenu_SubmenuOpened;
            this.RecentFilesMenu = recentMenu; // reassign field
            // Apply full-width items panel to recent submenu as well
            recentMenu.ItemsPanel = (ItemsPanelTemplate)FindResource("FullWidthItemsPanelTemplate");
            cm.Items.Add(recentMenu);



            /*
             * <MenuItem x:Name="BookmarksMenu" Header="Bookmarks" SubmenuOpened="BookmarksMenu_SubmenuOpened">
                        <!-- Items will be populated dynamically -->
                    </MenuItem>
             */
            var bookmarkMenu = new MenuItem { Header = "Bookmarks" };
            bookmarkMenu.SubmenuOpened += BookmarksMenu_SubmenuOpened;
            this.BookmarksMenu = bookmarkMenu; // reassign field
            // Apply full-width items panel to recent submenu as well
            bookmarkMenu.ItemsPanel = (ItemsPanelTemplate)FindResource("FullWidthItemsPanelTemplate");
            bookmarkMenu.Items.Add(new MenuItem { Header = "Loading bookmarks...", IsEnabled = false });
            cm.Items.Add(bookmarkMenu);


            var toggleFilmStripItem = new MenuItem { Header = "Toggle Film Strip" };
            toggleFilmStripItem.Click += ToggleFilmStrip_Click;
            cm.Items.Add(toggleFilmStripItem);

            var imageInfoItem = new MenuItem { Header = "Image Info" };
            imageInfoItem.Click += ImageInfo_Click;
            cm.Items.Add(imageInfoItem);

            var setDimensionsItem = new MenuItem { Header = "Set Dimensions" };
            setDimensionsItem.Click += SetDimensions_Click;

            var preferencesItem = new MenuItem { Header = "Preferences" };
            preferencesItem.Click += OpenPreferences_Click;
            cm.Items.Add(preferencesItem);

            var aboutItem = new MenuItem { Header = "About" };
            aboutItem.Click += About_Click;
            cm.Items.Add(aboutItem);

            var duplicateWindowItem = new MenuItem { Header = "Duplicate Window" };
            duplicateWindowItem.Click += DuplicateWindow_Click;
            cm.Items.Add(duplicateWindowItem);

            var newWindowItem = new MenuItem { Header = "New Window" };
            newWindowItem.Click += NewWindow_Click;
            cm.Items.Add(newWindowItem);

            var zenItem = new MenuItem { Header = "Zen" };
            zenItem.Click += Zen_Click;
            cm.Items.Add(zenItem);

            if (!moreMenuAtTop)
            {
                cm.Items.Add(CreateFullWidthSeparator());
                cm.Items.Add(moreMenu);
            }

            var wallpaperMenu = new MenuItem { Header = "Set Desktop Wallpaper" };
            wallpaperMenu.ItemsPanel = (ItemsPanelTemplate)FindResource("FullWidthItemsPanelTemplate");
            var originalWallpaperItem = new MenuItem { Header = "Original Image" };
            originalWallpaperItem.Click += (_, _) => SetOriginalImageAsWallpaper();
            wallpaperMenu.Items.Add(originalWallpaperItem);
            var viewWallpaperItem = new MenuItem { Header = "Current Pan/Zoom/Crop" };
            viewWallpaperItem.Click += (_, _) => SetCurrentViewAsWallpaper();
            wallpaperMenu.Items.Add(viewWallpaperItem);
            moreMenu.Items.Add(wallpaperMenu);

            var rotateMenu = new MenuItem { Header = "Rotate Image" };
            rotateMenu.ItemsPanel = (ItemsPanelTemplate)FindResource("FullWidthItemsPanelTemplate");
            rotateMenu.Items.Add(CreateRotationMenuItem("90° clockwise", 90));
            rotateMenu.Items.Add(CreateRotationMenuItem("180°", 180));
            rotateMenu.Items.Add(CreateRotationMenuItem("90° counterclockwise", -90));
            moreMenu.Items.Add(rotateMenu);

            var sendToPageMenu = CreatePageTargetMenu("Send Window to Page", async target =>
                await ExecuteCommand($"p {target} send"));
            moreMenu.Items.Add(sendToPageMenu);

            var alwaysOnTopItem = new MenuItem { Header = "Always on Top", IsCheckable = true };
            var alwaysOnBottomItem = new MenuItem { Header = "Always on Bottom", IsCheckable = true };
            alwaysOnTopItem.Click += (_, _) =>
            {
                ToggleAlwaysOnTop();
                alwaysOnTopItem.IsChecked = Topmost;
                alwaysOnBottomItem.IsChecked = Bottommost;
            };
            alwaysOnBottomItem.Click += (_, _) =>
            {
                ToggleAlwaysOnBottom();
                alwaysOnTopItem.IsChecked = Topmost;
                alwaysOnBottomItem.IsChecked = Bottommost;
            };
            moreMenu.Items.Add(alwaysOnTopItem);
            moreMenu.Items.Add(alwaysOnBottomItem);

            var slideshowMenu = new MenuItem { Header = "Slideshow" };
            slideshowMenu.ItemsPanel = (ItemsPanelTemplate)FindResource("FullWidthItemsPanelTemplate");
            var pauseSlideshowItem = new MenuItem { Header = "Pause" };
            pauseSlideshowItem.Click += (_, _) => SlideshowManager.Pause();
            slideshowMenu.Items.Add(pauseSlideshowItem);
            var resumeSlideshowItem = new MenuItem { Header = "Resume" };
            resumeSlideshowItem.Click += (_, _) => SlideshowManager.Resume();
            slideshowMenu.Items.Add(resumeSlideshowItem);
            var stopSlideshowItem = new MenuItem { Header = "Stop" };
            stopSlideshowItem.Click += (_, _) => SlideshowManager.Stop();
            slideshowMenu.Items.Add(stopSlideshowItem);
            var nextSlideshowItem = new MenuItem { Header = "Next" };
            nextSlideshowItem.Click += (_, _) => SlideshowManager.NextSlideshowPage();
            slideshowMenu.Items.Add(nextSlideshowItem);
            moreMenu.Items.Add(slideshowMenu);

            var selectionMenu = new MenuItem { Header = "Selection", IsEnabled = false };
            selectionMenu.ItemsPanel = (ItemsPanelTemplate)FindResource("FullWidthItemsPanelTemplate");
            var closeSelectionItem = new MenuItem { Header = "Close" };
            closeSelectionItem.Click += async (_, _) => await ExecuteSelectedCommand("close");
            selectionMenu.Items.Add(closeSelectionItem);
            var minimizeSelectionItem = new MenuItem { Header = "Minimize" };
            minimizeSelectionItem.Click += async (_, _) => await ExecuteSelectedCommand("minimize");
            selectionMenu.Items.Add(minimizeSelectionItem);
            selectionMenu.Items.Add(CreatePageTargetMenu("Send to Page", async target =>
                await ExecuteSelectedCommand($"p {target} send")));
            moreMenu.Items.Add(selectionMenu);

            moreMenu.Items.Add(CreateFullWidthSeparator());

            var comicModeItem = new MenuItem { Header = "Comic Mode", IsCheckable = true };
            comicModeItem.Click += MoreToggleComicMode_Click;
            moreMenu.Items.Add(comicModeItem);

            var revealMediaItem = new MenuItem { Header = "Reveal Current Media in File Explorer" };
            revealMediaItem.Click += MoreRevealCurrentMedia_Click;
            moreMenu.Items.Add(revealMediaItem);
            moreMenu.Items.Add(setDimensionsItem);
            moreMenu.Items.Add(_audioTrackMenu);
            moreMenu.Items.Add(_subtitleTrackMenu);

            moreMenu.Items.Add(CreateFullWidthSeparator());

            var hotkeyRefItem = new MenuItem { Header = "Hotkey Reference" };
            hotkeyRefItem.Click += HotkeyRef_Click;
            moreMenu.Items.Add(hotkeyRefItem);

            var cmdPaletteRefItem = new MenuItem { Header = "Command Palette Reference" };
            cmdPaletteRefItem.Click += CommandPaletteRef_Click;
            moreMenu.Items.Add(cmdPaletteRefItem);

            var sysMsgHistoryItem = new MenuItem { Header = "System Message History" };
            sysMsgHistoryItem.Click += OpenMessageHistory_Click;
            moreMenu.Items.Add(sysMsgHistoryItem);

            var goHomeWorkspaceItem = new MenuItem { Header = "Go to Home workspace" };
            goHomeWorkspaceItem.Click += GoHomeWorkspace_Click;
            moreMenu.Items.Add(goHomeWorkspaceItem);

            var commonWorkspaceCommandsMenu = new MenuItem { Header = "Common workspace commands" };
            foreach (string command in new[]
            {
                "quicksave",
                "quickload",
                "ws origin load",
                "ws origin save",
                "ws undoload",
                "reset"
            })
            {
                var commandItem = new MenuItem { Header = command };
                commandItem.Click += async (_, _) => await ExecuteCommand(command);
                commonWorkspaceCommandsMenu.Items.Add(commandItem);
            }
            moreMenu.Items.Add(commonWorkspaceCommandsMenu);

            var recentCommandsMenu = new MenuItem { Header = "Recent commands" };
            recentCommandsMenu.ItemsPanel = (ItemsPanelTemplate)FindResource("FullWidthItemsPanelTemplate");
            recentCommandsMenu.Items.Add(new MenuItem { Header = "No Recent Commands", IsEnabled = false });
            recentCommandsMenu.SubmenuOpened += RecentCommandsMenu_SubmenuOpened;
            moreMenu.Items.Add(recentCommandsMenu);

            moreMenu.Items.Add(CreateFullWidthSeparator());

            var closeAllWindowsItem = new MenuItem { Header = "Close All Cloudless Windows" };
            closeAllWindowsItem.Click += MoreCloseAllWindows_Click;
            moreMenu.Items.Add(closeAllWindowsItem);

            moreMenu.Items.Add(CreateFullWidthSeparator());

            var shutdownItem = new MenuItem { Header = "Shutdown Cloudless" };
            shutdownItem.Click += MoreShutdownCloudless_Click;
            moreMenu.Items.Add(shutdownItem);

            // Ensure dynamic foreground/background via resource references where appropriate
            cm.SetResourceReference(Control.BackgroundProperty, "SecondaryBackground");
            cm.SetResourceReference(Control.BorderBrushProperty, "PrimaryButtonBorderBrush");
            cm.Opened += (_, _) =>
            {
                imageInfoItem.IsEnabled = !string.IsNullOrEmpty(currentlyDisplayedImagePath);
                revealMediaItem.IsEnabled = !string.IsNullOrEmpty(currentlyDisplayedImagePath);
                bool hasImageMedia = ImageDisplay.Source is BitmapSource &&
                    !string.IsNullOrEmpty(currentlyDisplayedImagePath) &&
                    VideoHost.Content is not Cloudless.PluginBase.IVideoPlayer;
                wallpaperMenu.IsEnabled = hasImageMedia;
                originalWallpaperItem.IsEnabled = hasImageMedia;
                viewWallpaperItem.IsEnabled = hasImageMedia;
                rotateMenu.IsEnabled = hasImageMedia;
                comicModeItem.IsChecked = isComicMode;
                alwaysOnTopItem.IsChecked = Topmost;
                alwaysOnBottomItem.IsChecked = Bottommost;
                bool slideshowRunning = SlideshowManager.IsRunning;
                slideshowMenu.IsEnabled = slideshowRunning;
                pauseSlideshowItem.IsEnabled = slideshowRunning && !SlideshowManager.IsPaused;
                resumeSlideshowItem.IsEnabled = slideshowRunning && SlideshowManager.IsPaused;
                stopSlideshowItem.IsEnabled = slideshowRunning;
                nextSlideshowItem.IsEnabled = slideshowRunning;
                selectionMenu.IsEnabled = GlobalMouseModeManager.SelectedWindowCount > 0;
            };
            
            // Set explicit placement and max width to prevent DPI-related positioning issues
            cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
            cm.PlacementTarget = this;
            // Set a reasonable max width to prevent menus from being too wide and triggering left-side placement
            cm.MaxWidth = 400;

            // Assign to both the grid ContextMenu and the named field
            this.MyGrid.ContextMenu = cm;
            this.ImageContextMenu = cm;

            _ = UpdateContextMenuState(isStartUp: true);
        }

        private void MoreToggleComicMode_Click(object sender, RoutedEventArgs e)
        {
            ToggleComicMode();
            if (sender is MenuItem item)
                item.IsChecked = isComicMode;
        }

        private MenuItem CreatePageTargetMenu(string header, Func<string, Task> sendToPage)
        {
            var menu = new MenuItem { Header = header };
            menu.ItemsPanel = (ItemsPanelTemplate)FindResource("FullWidthItemsPanelTemplate");
            menu.Items.Add(CreatePageTargetItem("Previous inactive", "pi", sendToPage));
            menu.Items.Add(CreatePageTargetItem("Previous active", "pa", sendToPage));
            menu.Items.Add(CreatePageTargetItem("Next active", "na", sendToPage));
            menu.Items.Add(CreatePageTargetItem("Next inactive", "ni", sendToPage));

            var pageIndexMenu = new MenuItem { Header = "Page index" };
            pageIndexMenu.ItemsPanel = (ItemsPanelTemplate)FindResource("FullWidthItemsPanelTemplate");
            for (int pageIndex = 1; pageIndex <= 20; pageIndex++)
                pageIndexMenu.Items.Add(CreatePageTargetItem(pageIndex.ToString(), pageIndex.ToString(), sendToPage));
            menu.Items.Add(pageIndexMenu);
            return menu;
        }

        private static MenuItem CreatePageTargetItem(string header, string target, Func<string, Task> sendToPage)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await sendToPage(target);
            return item;
        }

        private MenuItem CreateRotationMenuItem(string header, double angle)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => RotateImage(angle);
            return item;
        }

        private void SetOriginalImageAsWallpaper()
        {
            if (string.IsNullOrEmpty(currentlyDisplayedImagePath))
                return;

            try
            {
                WallpaperHelper.SetWallpaper(currentlyDisplayedImagePath);
                Message("Wallpaper set from image.");
            }
            catch (Exception ex)
            {
                Message($"Failed to set wallpaper from image: {ex.Message}");
            }
        }

        private void SetCurrentViewAsWallpaper()
        {
            try
            {
                using var wallpaperBitmap = CreateImageForWallpaper();
                WallpaperHelper.SetWallpaper(wallpaperBitmap);
                Message("Wallpaper set from view.");
            }
            catch (Exception ex)
            {
                Message($"Failed to set wallpaper from view. Make sure there are no visible margins. {ex.Message}");
            }
        }

        private void ToggleAlwaysOnTop()
        {
            if (LayoutLocked)
            {
                NotifyLayoutLockRestriction();
                return;
            }

            if (Topmost)
                Topmost = false;
            else
            {
                Bottommost = false;
                Topmost = true;
            }

            Message(Topmost ? "Always on top enabled." : "Always on top disabled.");
        }

        private void ToggleAlwaysOnBottom()
        {
            if (LayoutLocked)
            {
                NotifyLayoutLockRestriction();
                return;
            }

            if (Bottommost)
                Bottommost = false;
            else
            {
                Topmost = false;
                SendWindowToBack();
                Bottommost = true;
            }

            Message(Bottommost ? "Always on bottom enabled." : "Always on bottom disabled.");
        }

        private void MoreRevealCurrentMedia_Click(object sender, RoutedEventArgs e) =>
            RevealImageInExplorer(currentlyDisplayedImagePath ?? string.Empty);

        private async void MoreCloseAllWindows_Click(object sender, RoutedEventArgs e) =>
            await ExecuteCommand("close all");

        private async void MoreShutdownCloudless_Click(object sender, RoutedEventArgs e) => await ShutdownAsync();

        private MenuItem CreateMouseModeMenuItem(CloudlessMouseMode mode)
        {
            var item = new MenuItem
            {
                Tag = mode,
                IsCheckable = true
            };
            item.Click += MouseModeMenuItem_Click;
            SetMouseModeMenuItemHeader(item, mode);
            return item;
        }

        private void SetMouseModeMenuItemHeader(MenuItem item, CloudlessMouseMode mode)
        {
            bool isSelected = GlobalMouseModeManager.CurrentMode == mode;
            string modeName = mode switch
            {
                CloudlessMouseMode.Normal => "Standard",
                CloudlessMouseMode.Exploration => "Mouse Exploration",
                CloudlessMouseMode.Selection => "Selection",
                CloudlessMouseMode.Paging => "Mouse Paging",
                CloudlessMouseMode.Arrangement => "Arrangement",
                CloudlessMouseMode.Annotation => "Annotation",
                CloudlessMouseMode.Magnifier => "Magnifier",
                _ => mode.ToString()
            };
            item.Header = modeName;
            item.IsChecked = isSelected;
        }

        private void MouseModeMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem menu)
                return;

            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                if (item.Tag is CloudlessMouseMode mode)
                    SetMouseModeMenuItemHeader(item, mode);
                else if (Enum.TryParse(item.Tag?.ToString(), out mode))
                    SetMouseModeMenuItemHeader(item, mode);
            }
        }

        private void MouseModeMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem item)
                return;

            CloudlessMouseMode mode;
            if (item.Tag is CloudlessMouseMode typedMode)
                mode = typedMode;
            else if (!Enum.TryParse(item.Tag?.ToString(), out mode))
                return;

            GlobalMouseModeManager.SetMode(mode);
            if (item.Parent is MenuItem menu)
                MouseModeMenu_SubmenuOpened(menu, e);
        }
    }
}
