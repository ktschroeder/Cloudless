//using WpfAnimatedGif;
using AnimatedImage.Wpf;
using Cloudless.PluginBase;
using Cloudless.Properties;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;
using Point = System.Windows.Point;

namespace Cloudless
{
    public partial class MainWindow : Window
    {
        private bool isDraggingWindow = false;
        private Point initialMouseScreenPosition;
        private Point initialWindowPosition;
        private IVideoPlayer? _videoPlaybackClickCandidate;
        private Point _videoPlaybackClickStartScreenPosition;
        private bool _videoWindowMovePending;
        private bool isSelectionDragPending;
        private bool isDraggingSelectionGroup;
        private bool selectionDragWindowWasSelected;
        private bool selectionDragThresholdCrossed;
        private bool isMarqueeSelectionPending;
        private bool isDraggingMarqueeSelection;
        private bool isMousePagingDragPending;
        private bool _annotationMouseCaptured;
        private bool _annotationRightButtonHeld;
        private bool _annotationControlsChordUsed;
        private bool _arrangementCtrlGesturePending;
        private bool _arrangementCtrlDragActive;
        private bool _arrangementRightCollisionGestureUsed;
        private bool _arrangementRightContextMenuPending;
        private bool _rightClickFineZoomed;
        private bool _rightDoubleClickModeSwapPending;
        private bool _suppressNextMagnifierResizeRightClick;
        private long _lastRightClickUpTimestamp = -1;
        private DateTime _lastLayoutLockRestrictionMessageAt = DateTime.MinValue;
        private bool _layoutLockMovePending;
        private Point _arrangementCtrlDragStartScreenPosition;
        private Point _arrangementCtrlDragInitialWindowPosition;
        private Point mousePagingDragStartScreenPosition;
        private Point mousePagingDragInitialWindowPosition;
        private MainWindow[] mousePagingDragWindows = Array.Empty<MainWindow>();
        internal bool AvoidOverlap { get; private set; }
        private bool IsTemporaryCollisionDragActive => ShouldUseTemporaryCollisionDrag(
            isDraggingWindow,
            IsControlKeyDown(),
            GlobalMouseModeManager.CurrentMode,
            IsMouseButtonDown(VK_RBUTTON));
        private Point selectionDragStartScreenPosition;
        private Point selectionDragInitialWindowPosition;
        private MainWindow[] selectionDragWindows = Array.Empty<MainWindow>();
        private Point[] selectionDragInitialPositions = Array.Empty<Point>();
        public bool Bottommost = false;

        internal void SetAvoidOverlap(bool avoidOverlap) => AvoidOverlap = avoidOverlap;

        internal static bool ShouldUseTemporaryCollisionDrag(
            bool isDragging,
            bool controlDown,
            CloudlessMouseMode mode,
            bool rightButtonDown) =>
            isDragging && (controlDown || (mode == CloudlessMouseMode.Arrangement && rightButtonDown));

        internal static bool ShouldSuppressArrangementRightClickContextMenu(
            bool collisionGestureUsed,
            CloudlessMouseMode mode,
            bool isDragging,
            bool leftButtonDown) =>
            collisionGestureUsed || (mode == CloudlessMouseMode.Arrangement && isDragging && leftButtonDown);

        private const int VK_LBUTTON = 0x01;
        private const int VK_RBUTTON = 0x02;
        private const int VK_CONTROL = 0x11;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        private static bool IsMouseButtonDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

        private static bool IsControlKeyDown() => IsMouseButtonDown(VK_CONTROL);

        private void SetWindowDragging(bool isDragging)
        {
            if (isDraggingWindow == isDragging)
                return;

            isDraggingWindow = isDragging;
            SpotlightOverlayWindow.SetWindowDragging(this, isDragging);
        }

        private void NotifyLayoutLockRestriction()
        {
            if (!MainWindow.LayoutLocked)
                return;

            DateTime now = DateTime.UtcNow;
            if (now - _lastLayoutLockRestrictionMessageAt < TimeSpan.FromSeconds(2))
                return;

            _lastLayoutLockRestrictionMessageAt = now;
            Message("Layout lock is enabled. Press Ctrl+Alt+F to disable it.");
        }

        private void ToggleAvoidOverlapWithFeedback()
        {
            SetAvoidOverlap(!AvoidOverlap);
            Message($"Collision avoidance {(AvoidOverlap ? "enabled" : "disabled")}");
        }

        //Window snapping preference:
        // TODO make this a configurable setting (an advanced setting)
        //- option 1 (fluid & snapless): Native Windows snapping is disabled. When starting to drag window, regardless of whether you are holding SHIFT, you may press/release SHIFT at-will during the drag and the window will intuitively switch between constrained drag and free drag modes.
        //- option 2 (default): When you start dragging, you will enter one of two paths during the drag: If you were not initially holding Shift, native Windows snapping will be enabled, but you cannot enter constrained drag mode by then pressing SHIFT. If you were initially holding Shift, you will see behavior as described in option 1 above.
        private bool fluidSnaplessDragPreference = false;
        // It isn't feasible to dynamically switch between DragMove (needed for Windows's native snapping) and constrained movement in the same drag. DragMove prevents hitting Window_MouseMove.

        // MouseDown: Start Dragging
        public Point TargetCenterForQuickCommandDisplay;
        private bool isPanningVideo = false;
        private Point videoPanLastMousePos;

        private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                _videoPlaybackClickCandidate = null;
                _videoWindowMovePending = false;

                if (MainWindow.ShouldToggleVideoPlaybackOnClick(
                        Cloudless.Properties.Settings.Default.ToggleVideoPlaybackOnClick,
                        GlobalMouseModeManager.CurrentMode) &&
                    VideoHost.Content is IVideoPlayer videoPlayer &&
                    VideoHost.ActualWidth > 0 && VideoHost.ActualHeight > 0)
                {
                    Point videoHostPosition = e.GetPosition(VideoHost);
                    if (new Rect(0, 0, VideoHost.ActualWidth, VideoHost.ActualHeight).Contains(videoHostPosition))
                    {
                        _videoPlaybackClickCandidate = videoPlayer;
                        _videoPlaybackClickStartScreenPosition = GetVideoClickScreenPosition(e);
                    }
                }
            }

            if (e.ChangedButton == MouseButton.Right)
            {
                _rightClickFineZoomed = false;

                if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Arrangement &&
                    isDraggingWindow && e.LeftButton == MouseButtonState.Pressed)
                {
                    _arrangementRightCollisionGestureUsed = true;
                    _arrangementRightContextMenuPending = false;
                    return;
                }

                if (e.ClickCount == 2 && GlobalMouseModeManager.CurrentMode != CloudlessMouseMode.Annotation)
                {
                    HandleRightDoubleClick(e);
                    return;
                }
            }

            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Arrangement &&
                e.ChangedButton == MouseButton.Left &&
                IsControlKeyDown())
            {
                _arrangementCtrlGesturePending = true;
                _arrangementCtrlDragActive = false;
                _arrangementCtrlDragStartScreenPosition = PointToScreen(e.GetPosition(this));
                _arrangementCtrlDragInitialWindowPosition = new Point(Left, Top);
                LostMouseCapture += Window_LostMouseCapture;
                Mouse.Capture(this);
                if (e.ChangedButton == MouseButton.Left)
                    e.Handled = true;
                return;
            }

            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Annotation &&
                _annotationOverlayWindow != null &&
                (e.ChangedButton == MouseButton.Left || e.ChangedButton == MouseButton.Right))
            {
                CloseQuickCommandWindow();
                if (e.ChangedButton == MouseButton.Left)
                {
                    if (_annotationRightButtonHeld)
                    {
                        _annotationControlsChordUsed = true;
                        _lastRightClickUpTimestamp = -1;
                        _rightDoubleClickModeSwapPending = false;
                        ImageContextMenu.IsOpen = false;
                        OpenAnnotationControlWindow(preserveAnnotationMouseCapture: true);
                        e.Handled = true;
                        return;
                    }

                    _annotationOverlayWindow.BeginAnnotationInput(e.GetPosition(this));
                    CaptureAnnotationMouse();
                }
                else if (e.ChangedButton == MouseButton.Right)
                {
                    _annotationRightButtonHeld = true;
                    _annotationControlsChordUsed = false;
                    CaptureAnnotationMouse();
                }

                e.Handled = true;
                return;
            }

            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Paging && e.ChangedButton == MouseButton.Left)
            {
                CloseQuickCommandWindow();
                isMousePagingDragPending = true;
                mousePagingDragStartScreenPosition = PointToScreen(e.GetPosition(this));
                mousePagingDragInitialWindowPosition = new Point(Left, Top);
                mousePagingDragWindows = GlobalMouseModeManager.IsSelected(this)
                    ? GlobalMouseModeManager.GetSelectedWindows()
                    : new[] { this };
                LostMouseCapture += Window_LostMouseCapture;
                Mouse.Capture(this);
                return;
            }

            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Selection && e.ChangedButton == MouseButton.Left)
            {
                GlobalMouseModeManager.ResetOverlapWindowCycle();
                if (PresentationSource.FromVisual(this) == null)
                {
                    GlobalMouseModeManager.ToggleSelection(this);
                    e.Handled = true;
                    return;
                }

                isSelectionDragPending = true;
                isDraggingSelectionGroup = false;
                selectionDragWindowWasSelected = GlobalMouseModeManager.IsSelected(this);
                selectionDragThresholdCrossed = false;
                isMarqueeSelectionPending = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                isDraggingMarqueeSelection = false;
                selectionDragStartScreenPosition = PointToScreen(e.GetPosition(this));
                selectionDragInitialWindowPosition = new Point(Left, Top);
                selectionDragWindows = Array.Empty<MainWindow>();
                selectionDragInitialPositions = Array.Empty<Point>();
                LostMouseCapture += Window_LostMouseCapture;
                Mouse.Capture(this);
                e.Handled = true;
            }
        }

        private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (_videoPlaybackClickCandidate == null || e.LeftButton != MouseButtonState.Pressed)
                return;

            Point currentScreenPosition = GetVideoClickScreenPosition(e);
            if (!MainWindow.HasExceededVideoClickDragThreshold(
                    _videoPlaybackClickStartScreenPosition,
                    currentScreenPosition,
                    SystemParameters.MinimumHorizontalDragDistance,
                    SystemParameters.MinimumVerticalDragDistance))
                return;

            _videoPlaybackClickCandidate = null;
            if (_videoWindowMovePending)
            {
                _videoWindowMovePending = false;
                SetWindowDragging(true);
                if (!fluidSnaplessDragPreference &&
                    !Keyboard.IsKeyDown(Key.LeftShift) && !Keyboard.IsKeyDown(Key.RightShift))
                {
                    try
                    {
                        ReleaseCapture();
                        SendMessage(
                            WindowHandle,
                            WmSysCommand,
                            (IntPtr)(ScMove | HtCaption),
                            IntPtr.Zero);
                    }
                    finally
                    {
                        SetWindowDragging(false);
                    }
                }
                else
                {
                    Mouse.Capture(this);
                }
            }
        }

        private void Window_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            try
            {
                IVideoPlayer? videoPlayer = _videoPlaybackClickCandidate;
                _videoPlaybackClickCandidate = null;
                if (videoPlayer == null ||
                    !MainWindow.ShouldToggleVideoPlaybackOnClick(
                        Cloudless.Properties.Settings.Default.ToggleVideoPlaybackOnClick,
                        GlobalMouseModeManager.CurrentMode) ||
                    !ReferenceEquals(VideoHost.Content, videoPlayer))
                {
                    return;
                }

                bool wasPaused = videoPlayer.IsPaused();
                ToggleVideoPlaybackFromUserInput(videoPlayer);
                if (wasPaused)
                    NotifySyncWaiting(false);
            }
            catch (Exception ex)
            {
                Message($"Failed to toggle video playback: {ex.Message}");
            }
            finally
            {
                _videoWindowMovePending = false;
            }
        }

        internal void ToggleVideoPlaybackFromUserInput(IVideoPlayer videoPlayer, bool? pause = null)
        {
            bool wasPaused = videoPlayer.IsPaused();
            bool shouldPause = pause ?? !wasPaused;
            if (pause.HasValue && pause.Value == wasPaused)
                return;

            if (!shouldPause)
                EnforceConfiguredVideoVolumeLimit();

            if (pause.HasValue)
                videoPlayer.TogglePause(shouldPause);
            else
                videoPlayer.TogglePause();

            ShowVideoPlaybackToast(isPlaying: !shouldPause);
        }

        private void ShowVideoPlaybackToast(bool isPlaying)
        {
            try
            {
                _videoPlaybackToastOverlay?.Close();
                _videoPlaybackToastOverlay = new VideoPlaybackToastOverlay(this);
                _videoPlaybackToastOverlay.ShowPlaybackState(isPlaying);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to display video playback toast: {ex.Message}");
            }
        }

        private Point GetVideoClickScreenPosition(MouseEventArgs e)
        {
            return GetCursorPos(out POINT cursorPosition)
                ? new Point(cursorPosition.X, cursorPosition.Y)
                : PointToScreen(e.GetPosition(this));
        }

        private const int WmSysCommand = 0x0112;
        private const int ScMove = 0xF010;
        private const int HtCaption = 2;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int message, IntPtr wParam, IntPtr lParam);

        private void BeginSelectionGroupDrag()
        {
            if (!GlobalMouseModeManager.IsSelected(this))
                GlobalMouseModeManager.SelectWindow(this);

            selectionDragWindows = GlobalMouseModeManager.GetSelectedWindows();
            selectionDragInitialPositions = selectionDragWindows
                .Select(window => new Point(window.Left, window.Top))
                .ToArray();
            WindowCollisionManager.BeginGroupMove(selectionDragWindows);
            isDraggingSelectionGroup = true;
        }

        private void MoveSelectionGroup(Vector mouseDelta)
        {
            if (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift))
            {
                if (Math.Abs(mouseDelta.X) > Math.Abs(mouseDelta.Y))
                    mouseDelta.Y = 0;
                else
                    mouseDelta.X = 0;
            }

            for (int index = 0; index < selectionDragWindows.Length; index++)
            {
                MainWindow window = selectionDragWindows[index];
                Point start = selectionDragInitialPositions[index];
                window.RepositionWindow(start.X + mouseDelta.X, start.Y + mouseDelta.Y);
            }
        }

        private void MoveUnselectedWindow(Vector mouseDelta)
        {
            if (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift))
            {
                if (Math.Abs(mouseDelta.X) > Math.Abs(mouseDelta.Y))
                    mouseDelta.Y = 0;
                else
                    mouseDelta.X = 0;
            }

            RepositionWindow(
                selectionDragInitialWindowPosition.X + mouseDelta.X,
                selectionDragInitialWindowPosition.Y + mouseDelta.Y);
        }

        private void SnapSelectionGroupToDisplayTop()
        {
            double downwardAdjustment = 0;
            foreach (MainWindow window in selectionDragWindows)
                downwardAdjustment = Math.Max(downwardAdjustment, GetMonitorTopInDips(window) - window.Top);

            if (downwardAdjustment <= 0)
                return;

            // we do this proactively to get ahead of Windows's native snap behavior for windows 
            // above the top of the display, which might otherwise impact individual windows
            // in the selection, causing inconsistency/drift
            foreach (MainWindow window in selectionDragWindows)
                window.Top += downwardAdjustment;
        }

        private static double GetMonitorTopInDips(MainWindow window)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            IntPtr monitor = MonitorFromWindow(handle, 2);
            MONITORINFO monitorInfo = new() { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref monitorInfo))
                return SystemParameters.VirtualScreenTop;

            double dpiScale = PresentationSource.FromVisual(window)?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
            return monitorInfo.rcMonitor.Top / dpiScale;
        }

        private void Window_MouseEnter(object sender, MouseEventArgs e)
        {
            RefreshGlobalMouseModeCursor();
        }

        private void Window_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                _layoutLockMovePending = false;

            // Ensure video controls window stays on top if it's currently visible
            if (_videoControlsVisible && _videoControlsWindow != null)
            {
                _videoControlsWindow.EnsureZOrderAboveOwner();
            }

            if (isMousePagingDragPending && e.ChangedButton == MouseButton.Left)
                return;

            if (e.ChangedButton == MouseButton.Middle && e.ButtonState == MouseButtonState.Pressed)
            {
                Point currentMousePosition = e.GetPosition(this);

                TargetCenterForQuickCommandDisplay = currentMousePosition;

                MiddleClickDown();
                return;
            }

            CloseQuickCommandWindow();

            // Route to selection mode if active
            if (isDrawingSelection)
            {
                Point windowPoint = e.GetPosition(this);
                SelectionMode_MouseDown(windowPoint);
                return;
            }

            if (e.LeftButton == MouseButtonState.Pressed && e.ClickCount == 1)
            {
                if (ShouldPanImageOnLeftMouseDown(GlobalMouseModeManager.CurrentMode, Keyboard.Modifiers))
                {
                    if (!isExplorationMode) EnterExplorationMode();

                    if (!MouseExplorationMode && !MouseCommandMode)
                        this.Cursor = Cursors.SizeAll;
                    // If a video plugin is active, perform video panning instead
                    if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer videoPlayer)
                    {
                        isPanningImage = false;
                        isPanningVideo = true;
                        videoPanLastMousePos = e.GetPosition(this);
                        // Capture mouse so subsequent moves are received
                        this.CaptureMouse();
                    }
                    else
                    {
                        isPanningImage = true;
                        lastMousePosition = e.GetPosition(this);
                        ImageDisplay.CaptureMouse(); // bookmark line. captured mouse position could be different than expected due to subsequent automatic panning such as to center/bound image?
                    }
                }
                else if (WindowState == WindowState.Maximized)
                {
                    // TODO avoided some grief by just disabling this functionality until it works fully.
                    // Frankly not needed functionality anyway
                    //isDraggingWindowFromFullscreen = true;

                    // TODO weirdness here that is new? or maybe not.
                    // may help: when going fullscreen and dragging out of it, set tracked "window position" to middle of screen instead of real last position that it would otherwise return to.
                }
                else if (WindowState == WindowState.Normal)
                {
                    if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Magnifier)
                        return;

                    // Prevent user-initiated moves when layout lock is enabled
                    if (MainWindow.LayoutLocked)
                    {
                        _layoutLockMovePending = true;
                        initialMouseScreenPosition = PointToScreen(e.GetPosition(this));
                        return;
                    }

                    if (_videoPlaybackClickCandidate != null)
                    {
                        _videoWindowMovePending = true;
                        initialMouseScreenPosition = _videoPlaybackClickStartScreenPosition;
                        initialWindowPosition = new Point(Left, Top);
                        return;
                    }

                    SetWindowDragging(true);
                    initialMouseScreenPosition = PointToScreen(e.GetPosition(this)); // Use screen coordinates
                    initialWindowPosition = new Point(this.Left, this.Top);

                    if (fluidSnaplessDragPreference || Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift))
                        Mouse.Capture(this);  // Capture mouse for consistent dragging
                    else
                        DragMove();
                }
            }
        }

        // MouseMove: Handle Dragging with Axis Constraining
        private async void Window_MouseMove(object sender, MouseEventArgs e)
        {
            ShowCursorIfHidden();
            RefreshGlobalMouseModeCursor();

            if (_layoutLockMovePending)
            {
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    _layoutLockMovePending = false;
                }
                else
                {
                    Point currentMouseScreenPosition = PointToScreen(e.GetPosition(this));
                    Vector mouseDelta = currentMouseScreenPosition - initialMouseScreenPosition;
                    if (Math.Abs(mouseDelta.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                        Math.Abs(mouseDelta.Y) >= SystemParameters.MinimumVerticalDragDistance)
                    {
                        _layoutLockMovePending = false;
                        NotifyLayoutLockRestriction();
                    }

                    return;
                }
            }

            if (MouseModeRadialManager.IsActiveFor(this) && _middleClickCaptureActive)
            {
                MouseModeRadialManager.UpdateHighlight(this, PointToScreen(e.GetPosition(this)));
                Cursor = Cursors.None;
                return;
            }

            if (_arrangementCtrlGesturePending && e.LeftButton == MouseButtonState.Pressed)
            {
                Point currentScreenPosition = PointToScreen(e.GetPosition(this));
                Vector mouseDelta = currentScreenPosition - _arrangementCtrlDragStartScreenPosition;
                if (!_arrangementCtrlDragActive &&
                    (Math.Abs(mouseDelta.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                     Math.Abs(mouseDelta.Y) >= SystemParameters.MinimumVerticalDragDistance))
                {
                    _arrangementCtrlDragActive = true;
                    SetWindowDragging(true);
                    if (MainWindow.LayoutLocked)
                        NotifyLayoutLockRestriction();
                }

                if (_arrangementCtrlDragActive && !MainWindow.LayoutLocked && WindowState == WindowState.Normal)
                {
                    RepositionWindow(
                        _arrangementCtrlDragInitialWindowPosition.X + mouseDelta.X,
                        _arrangementCtrlDragInitialWindowPosition.Y + mouseDelta.Y);
                }

                return;
            }

            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Annotation && e.LeftButton == MouseButtonState.Pressed)
            {
                _annotationOverlayWindow?.ContinueAnnotationInput(e.GetPosition(this));
                return;
            }

            if (isMousePagingDragPending && e.LeftButton == MouseButtonState.Pressed)
            {
                if (!MainWindow.LayoutLocked && WindowState == WindowState.Normal)
                {
                    Point currentScreenPosition = PointToScreen(e.GetPosition(this));
                    Vector mouseDelta = currentScreenPosition - mousePagingDragStartScreenPosition;
                    if (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift))
                    {
                        if (Math.Abs(mouseDelta.X) > Math.Abs(mouseDelta.Y))
                            mouseDelta.Y = 0;
                        else
                            mouseDelta.X = 0;
                    }

                    RepositionWindow(
                        mousePagingDragInitialWindowPosition.X + mouseDelta.X,
                        mousePagingDragInitialWindowPosition.Y + mouseDelta.Y);
                }
                else if (MainWindow.LayoutLocked)
                {
                    NotifyLayoutLockRestriction();
                }

                return;
            }

            if (isSelectionDragPending && e.LeftButton == MouseButtonState.Pressed)
            {
                Point currentScreenPosition = PointToScreen(e.GetPosition(this));
                Vector mouseDelta = currentScreenPosition - selectionDragStartScreenPosition;
                if (isMarqueeSelectionPending)
                {
                    if (!isDraggingMarqueeSelection &&
                        (Math.Abs(mouseDelta.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                         Math.Abs(mouseDelta.Y) >= SystemParameters.MinimumVerticalDragDistance))
                        isDraggingMarqueeSelection = true;

                    if (isDraggingMarqueeSelection)
                        GlobalMouseModeManager.SetMarqueeSelectionRectangle(this, CreateScreenRectangle(selectionDragStartScreenPosition, currentScreenPosition));

                    return;
                }

                if (!selectionDragThresholdCrossed)
                {
                    if (Math.Abs(mouseDelta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                        Math.Abs(mouseDelta.Y) < SystemParameters.MinimumVerticalDragDistance)
                        return;

                    selectionDragThresholdCrossed = true;
                }

                if (MainWindow.LayoutLocked)
                {
                    NotifyLayoutLockRestriction();
                    return;
                }

                if (WindowState != WindowState.Normal)
                    return;

                if (selectionDragWindowWasSelected)
                {
                    if (!isDraggingSelectionGroup)
                        BeginSelectionGroupDrag();
                    MoveSelectionGroup(mouseDelta);
                }
                else
                {
                    MoveUnselectedWindow(mouseDelta);
                }
                return;
            }

            // Route to selection mode if active
            if (isDrawingSelection)
            {
                Point windowPoint = e.GetPosition(this);
                SelectionMode_MouseMove(windowPoint);
                return;
            }

            if (isPanningImage)
            {
                if (!isExplorationMode) EnterExplorationMode();

                Point currentMousePosition = e.GetPosition(this);
                Vector delta = currentMousePosition - lastMousePosition;
                ClampTransformToIntuitiveBounds(delta);
                lastMousePosition = currentMousePosition;
            }
            else if (isPanningVideo && _videoPlaybackClickCandidate == null)
            {
                // Video panning: send delta to video player
                Point current = e.GetPosition(this);
                Vector delta = current - videoPanLastMousePos;
                videoPanLastMousePos = current;

                if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer videoPlayer)
                {
                    videoPlayer.PanVideoBy(delta.X, delta.Y, !Cloudless.Properties.Settings.Default.DisableSmartZoom);
                    if (isCropMode)
                        UpdateCropModeInfo();
                    InvalidateVisual();
                }
            }
            else if (isDraggingWindowFromFullscreen && WindowState == WindowState.Maximized)
            {
                // Handle dragging window out of fullscreen
                Point cursorPosition = e.GetPosition(this);
                await ToggleFullscreen();
                SetWindowDragging(true);  // this will then hit the below if-block

                // TODO center window on cursor

                //DragMove();  // TODO exception here if you click and drag from fullscreen, and without releasing, drag to top of display to again enter fullscreen, then release.
            }

            if (isDraggingWindow && e.LeftButton == MouseButtonState.Pressed)
            {
                Mouse.Capture(this);  // Capture mouse for consistent dragging

                Point currentMouseScreenPosition = PointToScreen(e.GetPosition(this)); // Screen coordinates
                Vector mouseDelta = currentMouseScreenPosition - initialMouseScreenPosition;

                double newLeft = initialWindowPosition.X + mouseDelta.X;
                double newTop = initialWindowPosition.Y + mouseDelta.Y;

                if (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift))
                {
                    if (Math.Abs(mouseDelta.X) > Math.Abs(mouseDelta.Y))
                    {
                        // Horizontal movement only
                        RepositionWindow(newLeft, initialWindowPosition.Y);
                    }
                    else
                    {
                        // Vertical movement only
                        RepositionWindow(initialWindowPosition.X, newTop);
                    }
                }
                else
                {
                    RepositionWindow(newLeft, newTop);
                }
            }

            if (!isPanningImage && Keyboard.Modifiers == ModifierKeys.Control && ImageDisplay.IsMouseOver &&
                GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Normal)
            {
                this.Cursor = Cursors.Hand;  // could be better custom cursor
            }

            // Ensure our visibility flag matches the actual controls window state to avoid
            // stale state where _videoControlsVisible is true but the window isn't shown.
            if (_videoControlsWindow != null)
            {
                _videoControlsVisible = _videoControlsWindow.IsVisible;
            }

            if (!Cloudless.Properties.Settings.Default.UseManualVideoControls && DateTime.UtcNow >= _videoControlsSuppressUntil)
            {
                if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer && !_videoControlsVisible)
                {
                    ShowVideoControlsAuto();
                    _videoControlsIdleTimer?.Stop();
                    _videoControlsIdleTimer?.Start();
                }
                else if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer)
                {
                    // already visible: reset idle timer
                    _videoControlsIdleTimer?.Stop();
                    _videoControlsIdleTimer?.Start();
                }
            }
    }

        // MouseUp: Stop Dragging
        private async void Window_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                _layoutLockMovePending = false;

            if (_arrangementCtrlGesturePending && e.ChangedButton == MouseButton.Left)
            {
                if (!_arrangementCtrlDragActive)
                    ToggleAvoidOverlapWithFeedback();

                _arrangementCtrlGesturePending = false;
                _arrangementCtrlDragActive = false;
                SetWindowDragging(false);
                LostMouseCapture -= Window_LostMouseCapture;
                if (Mouse.Captured == this)
                    Mouse.Capture(null);
                e.Handled = true;
                return;
            }

            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Annotation &&
                (e.ChangedButton == MouseButton.Left || e.ChangedButton == MouseButton.Right))
            {
                if (e.ChangedButton == MouseButton.Right)
                    return;

                if (_annotationControlsChordUsed)
                {
                    e.Handled = true;
                    return;
                }

                _annotationOverlayWindow?.EndAnnotationInput();
                ReleaseAnnotationMouseCapture();
                e.Handled = true;
                return;
            }

            if (isMousePagingDragPending && e.ChangedButton == MouseButton.Left)
            {
                EndMousePagingDrag(releaseCapture: true);
                e.Handled = true;
                return;
            }

            if (isSelectionDragPending && e.ChangedButton == MouseButton.Left)
            {
                if (isDraggingMarqueeSelection)
                {
                    Point endScreenPosition = PointToScreen(e.GetPosition(this));
                    Rect selectionRectangle = CreateScreenRectangle(selectionDragStartScreenPosition, endScreenPosition);
                    GlobalMouseModeManager.SetMarqueeSelectionRectangle(this, null);
                    SelectWindowsIntersecting(selectionRectangle);
                }
                else if (!isMarqueeSelectionPending && isDraggingSelectionGroup)
                {
                    SnapSelectionGroupToDisplayTop();
                    WindowCollisionManager.EndGroupMove();
                }
                else if (!isMarqueeSelectionPending && !selectionDragThresholdCrossed)
                    GlobalMouseModeManager.ToggleSelection(this);

                isSelectionDragPending = false;
                isDraggingSelectionGroup = false;
                selectionDragWindowWasSelected = false;
                selectionDragThresholdCrossed = false;
                isMarqueeSelectionPending = false;
                isDraggingMarqueeSelection = false;
                selectionDragWindows = Array.Empty<MainWindow>();
                selectionDragInitialPositions = Array.Empty<Point>();
                LostMouseCapture -= Window_LostMouseCapture;
                Mouse.Capture(null);
                e.Handled = true;
                return;
            }

            // Route to selection mode if active
            if (isDrawingSelection && e.LeftButton == MouseButtonState.Released)
            {
                Point windowPoint = e.GetPosition(this);
                await SelectionMode_MouseUp(windowPoint);
                return;
            }

            if (e.ChangedButton == MouseButton.Middle && e.ButtonState == MouseButtonState.Released)
            {
                await MiddleClickUp();
                return;
            }

            if (isPanningImage)
            {
                StopPanning();
            }

            if (isPanningVideo)
            {
                isPanningVideo = false;
                try { this.ReleaseMouseCapture(); } catch { }
                InvalidateVisual();
            }

            if (isDraggingWindow)
            {
                Mouse.Capture(null);  // Release mouse capture
            }

            if (_videoWindowMovePending)
            {
                _videoWindowMovePending = false;
                if (Mouse.Captured == this)
                    Mouse.Capture(null);
            }

            SetWindowDragging(false);
            isDraggingWindowFromFullscreen = false;
            await UpdateContextMenuState();  // for zoom amount, which may change when window is resized
        }

        private static Rect CreateScreenRectangle(Point start, Point end) => new(
            Math.Min(start.X, end.X),
            Math.Min(start.Y, end.Y),
            Math.Abs(end.X - start.X),
            Math.Abs(end.Y - start.Y));

        private static void SelectWindowsIntersecting(Rect selectionRectangle)
        {
            if (selectionRectangle.IsEmpty || selectionRectangle.Width <= 0 || selectionRectangle.Height <= 0)
                return;

            foreach (MainWindow window in Application.Current.Windows.OfType<MainWindow>())
            {
                if (!window.IsVisible || window.WindowState == WindowState.Minimized || PresentationSource.FromVisual(window) == null)
                    continue;

                if (!GetWindowRect(window.WindowHandle, out MarqueeWindowRectangle nativeBounds))
                    continue;

                Rect windowBounds = new(
                    nativeBounds.Left,
                    nativeBounds.Top,
                    nativeBounds.Right - nativeBounds.Left,
                    nativeBounds.Bottom - nativeBounds.Top);
                if (selectionRectangle.IntersectsWith(windowBounds))
                    GlobalMouseModeManager.SelectWindow(window);
            }
        }

        private void Window_LostMouseCapture(object sender, MouseEventArgs e)
        {
            LostMouseCapture -= Window_LostMouseCapture;
            _videoPlaybackClickCandidate = null;
            _videoWindowMovePending = false;
            _arrangementCtrlGesturePending = false;
            _arrangementCtrlDragActive = false;
            SetWindowDragging(false);
            if (isMousePagingDragPending)
                EndMousePagingDrag(releaseCapture: false);

            if (isMarqueeSelectionPending)
                GlobalMouseModeManager.SetMarqueeSelectionRectangle(this, null);

            isSelectionDragPending = false;
            if (isDraggingSelectionGroup)
                WindowCollisionManager.EndGroupMove();
            isDraggingSelectionGroup = false;
            selectionDragWindowWasSelected = false;
            selectionDragThresholdCrossed = false;
            isMarqueeSelectionPending = false;
            isDraggingMarqueeSelection = false;
            selectionDragWindows = Array.Empty<MainWindow>();
            selectionDragInitialPositions = Array.Empty<Point>();
        }

        private void CaptureAnnotationMouse()
        {
            if (_annotationMouseCaptured)
                return;

            LostMouseCapture += AnnotationInput_LostMouseCapture;
            _annotationMouseCaptured = Mouse.Capture(this);
            if (!_annotationMouseCaptured)
                LostMouseCapture -= AnnotationInput_LostMouseCapture;
        }

        private void ReleaseAnnotationMouseCapture()
        {
            if (!_annotationMouseCaptured)
                return;

            _annotationMouseCaptured = false;
            LostMouseCapture -= AnnotationInput_LostMouseCapture;
            if (Mouse.Captured == this)
                Mouse.Capture(null);
        }

        private void AnnotationInput_LostMouseCapture(object sender, MouseEventArgs e)
        {
            LostMouseCapture -= AnnotationInput_LostMouseCapture;
            _annotationMouseCaptured = false;
            if (_annotationControlsChordUsed)
                _lastRightClickUpTimestamp = -1;
            _annotationRightButtonHeld = false;
            _annotationControlsChordUsed = false;
            _annotationOverlayWindow?.EndAnnotationInput();
        }

        private void EndMousePagingDrag(bool releaseCapture)
        {
            isMousePagingDragPending = false;
            mousePagingDragWindows = Array.Empty<MainWindow>();
            LostMouseCapture -= Window_LostMouseCapture;
            if (releaseCapture)
                Mouse.Capture(null);
        }

        public async Task SimulateKeyEvent(Key key, bool shift, bool control, bool alt, bool isRepeat = false)
        {
            bool markEndOfDuplication = control && !alt && !_duplicating && key == Key.D;

            await ProcessKeyEvent(key, shift, control, alt, isRepeat);

            if (markEndOfDuplication)
                _duplicating = true;
        }

        public async void External_KeyDown(object sender, KeyEventArgs e)
        {
            ModifierKeys modifiers = Keyboard.Modifiers;
            bool control = (modifiers & ModifierKeys.Control) != 0;
            bool alt = (modifiers & ModifierKeys.Alt) != 0;
            bool shift = (modifiers & ModifierKeys.Shift) != 0;

            await SimulateKeyEvent(e.Key, shift, control, alt, e.IsRepeat);
        }

        private async void Window_KeyDown(object sender, KeyEventArgs e)
        {
            ShowCursorIfHidden();

            ModifierKeys modifiers = Keyboard.Modifiers;
            bool control = (modifiers & ModifierKeys.Control) != 0;
            bool alt = (modifiers & ModifierKeys.Alt) != 0;
            bool shift = (modifiers & ModifierKeys.Shift) != 0;

            if (_commandPaletteWindow != null && _commandPaletteWindow.IsVisible && _commandPaletteWindow.IsFocused)
            {
                // Let the command palette handle this key; prevent main window hotkeys
                return;
            }

            bool markEndOfDuplication = control && !alt && !_duplicating && e.Key == Key.D;

            var key = e.Key;

            // capture ALT + num key events that otherwise get swallowed by Windows as system inputs
            if (alt && (IsNumberKey(e.SystemKey) || e.SystemKey == Key.Left || e.SystemKey == Key.Right || e.SystemKey == Key.Up || e.SystemKey == Key.Down || e.SystemKey == Key.H))
            {
                key = e.SystemKey;
            }

            await ProcessKeyEvent(key, shift, control, alt, e.IsRepeat);

            if (markEndOfDuplication)
                _duplicating = false;

            e.Handled = true;
        }

        private bool _duplicating = false;  // TODO fix better; this is a band-aid for odd issue where hotkey D is recorded twice when duplicating specifically an open GIF.
        private static bool _positionFromKeysEnabled;

        internal static Vector? GetPositionFromKeysDelta(Key key) => key switch
        {
            Key.Left or Key.A => new Vector(-1, 0),
            Key.Right or Key.D => new Vector(1, 0),
            Key.Up or Key.W => new Vector(0, -1),
            Key.Down or Key.S => new Vector(0, 1),
            _ => null
        };

        internal static int GetKeyboardNudgeMultiplier(bool isRepeat) => isRepeat ? 20 : 1;

        private void NudgeWindowFromKey(int dx, int dy, bool isRepeat)
        {
            if (MainWindow.LayoutLocked)
            {
                NotifyLayoutLockRestriction();
                return;
            }

            int multiplier = GetKeyboardNudgeMultiplier(isRepeat);
            try
            {
                NudgeWindow(dx * multiplier, dy * multiplier);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Nudge error: {ex.Message}");
            }
        }

        private static bool IsNumberKey(Key key) =>
            (key >= Key.D0 && key <= Key.D9) || (key >= Key.NumPad0 && key <= Key.NumPad9);

        private static Key NormalizeNumberKey(Key key) => key switch
        {
            Key.NumPad0 => Key.D0,
            Key.NumPad1 => Key.D1,
            Key.NumPad2 => Key.D2,
            Key.NumPad3 => Key.D3,
            Key.NumPad4 => Key.D4,
            Key.NumPad5 => Key.D5,
            Key.NumPad6 => Key.D6,
            Key.NumPad7 => Key.D7,
            Key.NumPad8 => Key.D8,
            Key.NumPad9 => Key.D9,
            _ => key
        };

        private async Task ProcessKeyEvent(Key key, bool shift, bool control, bool alt, bool isRepeat)
        {
            key = NormalizeNumberKey(key);

            // Alt + arrow keys: page navigation (previous/next page)
            if (alt && !control && (key == Key.Left || key == Key.Right || key == Key.Up || key == Key.Down))
            {
                int current = GetCurrentPageIndex();
                int target = current;
                if (key == Key.Left || key == Key.Up)
                    target = current == 1 ? 20 : current - 1;
                else
                    target = current == 20 ? 1 : current + 1;

                SwapViewToPage(target);
                return;
            }

            // Ctrl+Alt+Shift + Arrow -> nudge window by one pixel, or faster while held
            if (control && alt && shift && (key == Key.Left || key == Key.Right || key == Key.Up || key == Key.Down))
            {
                int dx = 0, dy = 0;
                switch (key)
                {
                    case Key.Left: dx = -1; break;
                    case Key.Right: dx = 1; break;
                    case Key.Up: dy = -1; break;
                    case Key.Down: dy = 1; break;
                }

                NudgeWindowFromKey(dx, dy, isRepeat);
                return;
            }

            if (_positionFromKeysEnabled && !shift && !control && !alt && GetPositionFromKeysDelta(key) is Vector directionDelta)
            {
                NudgeWindowFromKey((int)directionDelta.X, (int)directionDelta.Y, isRepeat);
                return;
            }

            if (control && alt && shift && key == Key.H)
            {
                await LoadHomeWorkspace();
                return;
            }

            if (!shift && alt && !control && key >= Key.D0 && key <= Key.D9)
            {
                switch (key)
                {
                    case Key.D1: SwapViewToPage(1); break;
                    case Key.D2: SwapViewToPage(2); break;
                    case Key.D3: SwapViewToPage(3); break;
                    case Key.D4: SwapViewToPage(4); break;
                    case Key.D5: SwapViewToPage(5); break;
                    case Key.D6: SwapViewToPage(6); break;
                    case Key.D7: SwapViewToPage(7); break;
                    case Key.D8: SwapViewToPage(8); break;
                    case Key.D9: SwapViewToPage(9); break;
                    case Key.D0: SwapViewToPage(10); break;
                }
                return;
            }

            if (shift && !alt && !control && key >= Key.D0 && key <= Key.D9)
            {
                switch (key)
                {
                    case Key.D1: SwapViewToPage(11); break;
                    case Key.D2: SwapViewToPage(12); break;
                    case Key.D3: SwapViewToPage(13); break;
                    case Key.D4: SwapViewToPage(14); break;
                    case Key.D5: SwapViewToPage(15); break;
                    case Key.D6: SwapViewToPage(16); break;
                    case Key.D7: SwapViewToPage(17); break;
                    case Key.D8: SwapViewToPage(18); break;
                    case Key.D9: SwapViewToPage(19); break;
                    case Key.D0: SwapViewToPage(20); break;
                }
                return;
            }

            // switch mouse mode
            if (!shift && !alt && !control && key >= Key.D0 && key <= Key.D9)
            {
                switch (key)
                {
                    case Key.D1: GlobalMouseModeManager.SetMode(CloudlessMouseMode.Normal); break;
                    case Key.D2: GlobalMouseModeManager.SetMode(CloudlessMouseMode.Exploration); break;
                    case Key.D3: GlobalMouseModeManager.SetMode(CloudlessMouseMode.Spotlight); break;
                    case Key.D4: GlobalMouseModeManager.SetMode(CloudlessMouseMode.Selection); break;
                    case Key.D5: GlobalMouseModeManager.SetMode(CloudlessMouseMode.Arrangement); break;
                    case Key.D6: GlobalMouseModeManager.SetMode(CloudlessMouseMode.Paging); break;
                    case Key.D7: GlobalMouseModeManager.SetMode(CloudlessMouseMode.Magnifier); break;
                    case Key.D8: GlobalMouseModeManager.SetMode(CloudlessMouseMode.Annotation); break;
                    case Key.D9: break;
                    case Key.D0: break;
                }
                return;
            }

            // Hotkeys for custom user commands when Control+Alt modifiers are used
            // Ctrl+Alt+[1..8] => commands 9..16 (indexes 8..15)
            // Ctrl+Alt+Shift+[1..8] => commands 17..24 (indexes 16..23)
            if (control && alt && !shift && key >= Key.D1 && key <= Key.D8)
            {
                int k = (int)(key - Key.D1); // 0..7
                int idx = 8 + k; // 8..15
                await RunUserCommand(idx);
                return;
            }

            // Ctrl+Alt+F toggles global layout lock (prevents moving/resizing)
            if (control && alt && !shift && key == Key.F)
            {
                MainWindow.ApplyLayoutLockState(!MainWindow.LayoutLocked);
                string status = MainWindow.LayoutLocked ? "enabled" : "disabled";
                // Message all windows
                foreach (Window w in Application.Current.Windows)
                {
                    if (w is MainWindow mw)
                    {
                        mw.Message($"Layout lock {status}");
                    }
                }

                return;
            }

            // Ctrl+Shift+C reopens the most recently closed window
            if (control && shift && !alt && key == Key.C)
            {
                var closedWindowState = ClosedWindowsHistory.RestoreNextClosedWindow();
                if (closedWindowState != null)
                {
                    // Create a new window with the restored state, following the same pattern as workspace loading
                    var newWindow = new MainWindow(closedWindowState.ImagePath ?? "");
                    newWindow.WorkspaceLoadInProgress = true;

                    // Schedule async restoration on dispatcher to ensure proper order
                    newWindow.Dispatcher.BeginInvoke(async () =>
                    {
                        try
                        {
                            // Follow the workspace loading pattern:
                            // 1. Pre-position the window
                            if (closedWindowState.MonitorLeft.HasValue && closedWindowState.MonitorTop.HasValue)
                            {
                                newWindow.Left = closedWindowState.MonitorLeft.Value + 20;
                                newWindow.Top = closedWindowState.MonitorTop.Value + 20;
                            }
                            else
                            {
                                newWindow.Left = closedWindowState.Left;
                                newWindow.Top = closedWindowState.Top;
                            }

                            // 2. Load the image/media
                            if (!string.IsNullOrEmpty(closedWindowState.ImagePath))
                            {
                                await newWindow.LoadImage(closedWindowState.ImagePath, false);
                            }

                            // 3. Apply window state (zoom, pan, maximized) - non-maximized done here
                            if (!closedWindowState.IsMaximized)
                            {
                                await newWindow.ApplyWindowState(closedWindowState);
                            }

                            newWindow.Show();

                            // 4. Apply maximized state after showing window
                            if (closedWindowState.IsMaximized)
                            {
                                await newWindow.ApplyWindowState(closedWindowState);
                            }

                            // 5. Run post-processing asynchronously
                            await newWindow.PostProcessLoadedWindowDeferred(closedWindowState);
                        }
                        catch (Exception ex)
                        {
                            newWindow.Message($"Error restoring window: {ex.Message}");
                            newWindow.WorkspaceLoadInProgress = false;
                        }
                    }, System.Windows.Threading.DispatcherPriority.Normal);
                }
                else
                {
                    Message("No recently closed windows to restore");
                }
                return;
            }

            if (control && alt && shift && key >= Key.D1 && key <= Key.D8)
            {
                int k = (int)(key - Key.D1); // 0..7
                int idx = 16 + k; // 16..23
                await RunUserCommand(idx);
                return;
            }

            if (key == Key.F11)
            {
                await ToggleFullscreen();
                return;
            }

            // Toggle video controls visibility
            if (key == Key.U && !control && !alt && !shift)
            {
                ToggleVideoControlsVisibility();
                return;
            }

            if (key == Key.Escape)
            {
                if (IsCommandPaletteVisible())
                {
                    CloseCommandPalette();
                }
                else if (isDrawingSelection)
                {
                    ExitSelectionMode();
                }
                else if (WindowState == WindowState.Maximized)
                {
                    WindowStyle = WindowStyle.None;
                    WindowState = WindowState.Normal;
                }
                return;
            }

            if (key == Key.D)
            {
                if (control && !alt && !_duplicating)
                {
                    _duplicating = true;
                    await DuplicateWindow();
                    return;
                }
                else if (control && alt)
                {
                    ToggleDebugInfoWindow();
                    return;
                }

                // do nothing for unmodified Key.D. We handle that near Key.Right later in this method.
            }

            if (key == Key.N)
            {
                if (control && !alt)
                {
                    OpenNewWindow();
                    return;
                }
            }

            // Video seeking: Ctrl+Left/Right to seek 5s, Ctrl+Alt+Left/Right to seek 60s
            // Fine seeking: Ctrl+Shift+Left/Right for frame-by-frame or fine seek
            if ((key == Key.Left || key == Key.Right) && control)
            {
                // First, attempt to handle animated images (GIF/WEBP/etc.) via AnimatedImage controller
                object? animationController = null;
                try
                {
                    // Prefer animated webp plugin controller if available
                    var animatedWebpPlugin = PluginManager.GetPluginByName("Animated WEBP Plugin");
                    if (animatedWebpPlugin != null && animatedWebpPlugin.SupportsFileTypes.Contains("webp") && !string.IsNullOrEmpty(currentlyDisplayedImagePath) && currentlyDisplayedImagePath.ToLower().EndsWith(".webp"))
                    {
                        try
                        {
                            animationController = animatedWebpPlugin.GetAnimationController(ImageDisplay);
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Failed retrieving animation controller from plugin: {ex.Message}");
                        }
                    }

                    if (animationController == null)
                    {
                        animationController = ImageBehavior.GetAnimationController(ImageDisplay);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error getting animation controller: {ex.Message}");
                }

                if (animationController != null)
                {
                    try
                    {
                        var type = animationController.GetType();

                        // Find GotoFrame method
                        var gotoMethod = type.GetMethod("GotoFrame") ?? type.GetMethod("GoToFrame");

                        // Find frame count property
                        int? frameCount = null;
                        var propFrameCount = type.GetProperty("FrameCount") ?? type.GetProperty("Frames") ?? type.GetProperty("FrameLength");
                        if (propFrameCount != null)
                        {
                            var val = propFrameCount.GetValue(animationController);
                            if (val is int fc) frameCount = fc;
                        }

                        // Find current frame index
                        int? currentIndex = null;
                        var propCurrent = type.GetProperty("CurrentFrameIndex") ?? type.GetProperty("CurrentFrame") ?? type.GetProperty("FrameIndex");
                        if (propCurrent != null)
                        {
                            var val = propCurrent.GetValue(animationController);
                            if (val is int ci) currentIndex = ci;
                        }

                        if (gotoMethod != null && frameCount.HasValue && currentIndex.HasValue)
                        {
                            int deltaFrames;
                            if (shift)
                                deltaFrames = 1; // fine
                            else if (alt)
                                deltaFrames = 60; // broad
                            else
                                deltaFrames = 5; // normal

                            int dir = key == Key.Right ? 1 : -1;
                            int target = currentIndex.Value + (deltaFrames * dir);
                            if (target < 0) target = 0;
                            if (target >= frameCount.Value) target = frameCount.Value - 1;

                            // Invoke GotoFrame
                            gotoMethod.Invoke(animationController, new object[] { target });
                            return;
                        }
                        else
                        {
                            Console.WriteLine("Animation controller does not expose required frame properties/methods for seeking.");
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Animated seek error: {ex.Message}");
                    }
                }

                // If not an animated image or couldn't seek, fall back to video seeking
                var vp = VideoHost.Content as IVideoPlayer;
                if (vp != null)
                {
                    if (shift)
                    {
                        if (key == Key.Right)
                            vp.SeekFineForward();
                        else
                            vp.SeekFineBackward();
                        return;
                    }

                    int seconds = alt ? 60 : 5;
                    TimeSpan delta = TimeSpan.FromSeconds(seconds * (key == Key.Right ? 1 : -1));

                    TimeSpan current = vp.GetPosition();
                    TimeSpan duration = vp.GetDuration();

                    TimeSpan target = current + delta;
                    if (target < TimeSpan.Zero)
                        target = TimeSpan.Zero;
                    if (duration > TimeSpan.Zero && target > duration)
                        target = duration;

                    vp.SeekTo(target);
                    return;
                }
            }

            // set window dimensions to image if possible
            if (key == Key.F)
            {
                if (control)
                {
                    ToggleFilmStrip();
                    return;
                }
                else
                {
                    autoResizingSpaceIsToggled = !autoResizingSpaceIsToggled;
                    await ResizeWindowToImage();
                    CenterWindowOnCurrentScreen();
                    return;
                }  
            }

            if (key == Key.O)
            {
                await OpenImage();
                return;
            }

            if (key == Key.Z)
            {
                if (control && !alt && GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Annotation)
                {
                    bool succeeded = shift
                        ? _annotationOverlayWindow?.Redo() == true
                        : _annotationOverlayWindow?.Undo() == true;
                    if (!succeeded)
                        Message(shift ? "Nothing to redo in annotation history." : "Nothing to undo in annotation history.");
                }
                else if (control && alt)
                    ZenOrUnzenAllWindows();
                else
                {
                    if (isZen)
                        RemoveZen(true);
                    else
                        Zen(isWelcome);
                }
                
                return;
            }

            if (key == Key.H)
            {
                if (control && !alt)
                    CommandPaletteRef();
                else if (alt && !control)
                    MouseModeRef();
                else
                    HotkeyRef();
                return;
            }

            if (key == Key.V && !(control))
            {
                MaximizeVerticalDimension();
                return;
            }

            if (key == Key.C)
            {
                if (control && alt)
                {
                    CopyCompressedImageToClipboardAsJpgFile();
                }
                else if (control)
                {
                    CopyImageToClipboard();
                }
                else
                {
                    Close();
                }

                return;
            }

            if (key == Key.P)
            {
                OpenPreferences();
                return;
            }

            if (key == Key.X)
            {
                ShowContextMenu();
                return;
            }

            if (key == Key.A && control)
            {
                About();
                return;
            }

            // Toggle Topmost (always-on-top) for this window
            if (key == Key.T)
            {
                if (control)
                {
                    if (Bottommost)
                    {
                        Bottommost = false;
                        Topmost = true;
                        Topmost = false;
                    }
                    else
                    {
                        Topmost = false;
                        SendWindowToBack();
                        Bottommost = true;
                    }
                }
                else
                {
                    Bottommost = false;
                    Topmost = !Topmost;
                }

                Message(control
                    ? (Bottommost ? "Always on bottom enabled." : "Always on bottom disabled.")
                    : (Topmost ? "Always on top enabled." : "Always on top disabled."));
                return;
            }

            if (key == Key.I && control && !alt && !shift)
            {
                GlobalMouseModeManager.InvertSelection();
                return;
            }

            if (key == Key.I)
            {
                ImageInfo();
                return;
            }

            if (key == Key.Q)
            {
                if (control)
                {
                    // Ctrl+Q: Enter selection mode for crop-to-selection
                    await EnterSelectionMode();
                }
                else if (WindowState != WindowState.Maximized)
                {
                    // Q: Toggle crop mode
                    await ToggleCropMode();
                }
                return;
            }

            if (key == Key.M)
            {
                if (control && shift)
                {
                    OpenMessageHistory();
                }
                else if (control)
                {
                    ToggleMute();
                }
                else
                {
                    MinimizeWindow();
                }

                return;
            }

            if (key == Key.R)
            {
                if (control)
                {
                    OpenRecentImagesWindow();
                }
                else
                {
                    RotateImage90Degrees();
                }

                return;
            }

            if (key == Key.K)
            {
                ResizeWindowToRemoveBestFitBars();
                return;
            }

            if (key == Key.B)
            {
                if (control)
                {
                    OpenBookmarksGalleryWindow();
                    return;
                }

                if (string.IsNullOrEmpty(currentlyDisplayedImagePath))
                {
                    Message("No image is displayed.");
                    return;
                }

                if (bookmarkManager == null)
                    return;

                bool isCurrentBookmarked = bookmarkManager.IsBookmarked(currentlyDisplayedImagePath);

                if (shift)
                {
                    if (isCurrentBookmarked)
                    {
                        bookmarkManager.RemoveBookmark(currentlyDisplayedImagePath);
                        Message("Bookmark removed.");
                    }
                    else
                    {
                        Message("Cannot un-bookmark: Image isn't bookmarked.");
                    }
                }
                else
                {
                    if (!isCurrentBookmarked)
                    {
                        bookmarkManager.AddBookmark(currentlyDisplayedImagePath);
                        Message("Bookmark added.");
                    }
                    else
                    {
                        Message("Cannot bookmark: Image is already bookmarked.");
                    }
                }
                RefreshAllBookmarkIndicators();
                _ = UpdateBookmarksMenu();
                return;
            }

            if (key == Key.L)
            {
                if (control)
                    await Quickload();
                else
                    await ResizeImageToFillWindow();
                return;
            }

            if (key == Key.E)
            {
                if (control)
                    ToggleComicMode();
                else if (!string.IsNullOrEmpty(currentlyDisplayedImagePath))
                    RevealImageInExplorer(currentlyDisplayedImagePath);
                return;
            }

            if (key == Key.S)
            {
                if (control)
                    Quicksave();
                return;
            }

            if (key == Key.W)
            {
                if (!string.IsNullOrEmpty(currentlyDisplayedImagePath)){
                    if (control && alt)
                    {
                        try
                        {
                            Bitmap wallpaperBitmap = CreateImageForWallpaper();
                            WallpaperHelper.SetWallpaper(wallpaperBitmap);
                            Message("Wallpaper set from view");
                        }
                        catch
                        {
                            Message("Failed to set wallpaper from view. Make sure there are no visible margins.");
                        }
                    }
                    else if (control)
                    {
                        WallpaperHelper.SetWallpaper(currentlyDisplayedImagePath);
                        Message("Wallpaper set from image.");
                    }
                }

                return;
            }

            if (key == Key.G)
            {
                NextBackground();
                return;
            }

            if (key == Key.Space)
            {
                // bandaid fix for issue where controller gets null upon opening app directly for a GIF
                if (animationController == null && currentlyDisplayedImagePath != null)
                {
                    var animatedWebpPlugin = PluginManager.GetPluginForFiletype("webp");
                    if (animatedWebpPlugin != null && animatedWebpPlugin.SupportsFileTypes.Contains("webp") && currentlyDisplayedImagePath.ToLower().EndsWith(".webp"))
                    {
                        try
                        {
                            var ac = (ImageAnimationController?)animatedWebpPlugin.GetAnimationController(ImageDisplay);
                            animationController = ac;
                            if (ac == null)
                                throw new Exception("Got null from plugin");
                        }
                        catch (Exception ex)
                        {
                            Message("Failure retrieving animation controller: " + ex.Message);
                        }
                    }
                    else
                    {
                        animationController = ImageBehavior.GetAnimationController(ImageDisplay);
                    }
                }
                    

                // TODO changing loop preference while a gif is playing causes these controls to stop working until loading another GIF.
                if (animationController != null)
                {
                    if (control)
                    {
                        animationController.GotoFrame(0);
                    }
                    else
                    {
                        // play or pause GIF
                        if (animationController.IsComplete)
                            animationController.GotoFrame(0);
                        else if (animationController.IsPaused)
                            animationController.Play();
                        else
                            animationController.Pause();
                    }
                }

                if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer player)
                {
                    if (control && currentlyDisplayedImagePath != null)
                    {
                        //player.SetMedia(new Uri(currentlyDisplayedImagePath));
                        //await player.Play(new Uri(currentlyDisplayedImagePath));
                        EnforceConfiguredVideoVolumeLimit();
                        player.Restart();
                    }
                    else
                    {
                        //if (player.GetDimensions() != null)  // crude check for whether media is loaded and can be played
                        //{
                            ToggleVideoPlaybackFromUserInput(player);
                        //}
                    }
                }

                return;
            }

            if (key == Key.OemSemicolon) // && Keyboard.Modifiers == ModifierKeys.Shift)  // i.e. colon ':' but allow semicolon for convenience
            {
                if (!control && !alt)
                {
                    OpenCommandPalette();
                }
                else if (alt)  // TODO somehow, we don't get here for just ALT, even to this method apparently. Works for CTRL ALT.
                {
                    //OpenPopOutCommandPaletteWindow();
                }
                else
                {
                    // Repeat previous command when CTRL is held
                    LoadCommandHistory();
                    await ExecuteCommand(CommandHistory.LastOrDefault() ?? "");
                }
            }

            // navigating in directory
            if (((imageFiles != null && imageFiles.Length != 0) || ShouldNavigateFilmstripContents) && !control && !alt)
            {
                // TODO for some reason, these are hit twice per key press, specifically if the image to be loaded is a WEBM. Band-aid fix is to use a flag.
                if (key == Key.Left || key == Key.A)
                {
                    await GoToPreviousImage();
                    return; 
                }
                else if (key == Key.Right || key == Key.D)
                {
                    await GoToNextImage();
                    return;
                }
            }

            if (control && !alt)
            {
                if (key == Key.OemPlus || key == Key.Add) // Zoom In
                {
                    await ZoomFromCenter(true);
                }
                else if (key == Key.OemMinus || key == Key.Subtract) // Zoom Out
                {
                    await ZoomFromCenter(false);
                }
                else if (key == Key.D0 || key == Key.NumPad0) // Reset to Best Fit
                {
                    if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer video)
                    {
                        video.ResetVideoPanZoom();
                        VideoHost.InvalidateVisual();
                        InvalidateVisual();
                        if (isCropMode)
                            UpdateCropModeInfo();
                    }
                    else
                    {
                        ResetPan();
                        ResetZoom();
                    }
                }
                else if (key == Key.D9 || key == Key.NumPad9) // True Resolution (100%)
                {
                    if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer video)
                    {
                        await ZoomVideoToTrueResolutionAsync(video);
                    }
                    else
                    {
                        ResetZoomToTrueResolution();
                    }
                }
                else if (key >= Key.D1 && key <= Key.D8) // Hotkeys for custom user commands
                {
                    switch (key)
                    {
                        case Key.D1: await RunUserCommand(0); break;
                        case Key.D2: await RunUserCommand(1); break;
                        case Key.D3: await RunUserCommand(2); break;
                        case Key.D4: await RunUserCommand(3); break;
                        case Key.D5: await RunUserCommand(4); break;
                        case Key.D6: await RunUserCommand(5); break;
                        case Key.D7: await RunUserCommand(6); break;
                        case Key.D8: await RunUserCommand(7); break;
                    }
                }
            }

            if (key == Key.LeftCtrl || key == Key.RightCtrl)
            {
                if (!MouseModeRadialManager.IsActiveFor(this) && !isPanningImage && ImageDisplay.IsMouseOver && !MouseExplorationMode && !MouseCommandMode)
                {
                    this.Cursor = Cursors.Hand;
                }
            }
        }
        private void Window_KeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl)
            {
                foreach (MainWindow window in GlobalMouseModeManager.GetWindows())
                {
                    if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Spotlight)
                    {
                        window.ApplyGlobalMouseModeCursor(CloudlessMouseMode.Spotlight);
                        continue;
                    }

                    if (!MouseModeRadialManager.IsActiveFor(window) &&
                        !window.isPanningImage &&
                        !window._cursorIsHidden &&
                        GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Normal)
                    {
                        window.Cursor = Cursors.Arrow;
                    }
                }
            }
        }
        private void Window_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text))
            {
                e.Effects = DragDropEffects.Copy;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }

            e.Handled = true;
        }
        private async void Window_Drop(object sender, DragEventArgs e)
        {
            try
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    // Handle file drop
                    string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                    if (files.Length > 0 && IsSupportedImageFile(files[0]))
                    {
                        await LoadImage(files[0], true);
                    }
                }
                else if (e.Data.GetDataPresent(DataFormats.Text))
                {
                    // Handle URL drop
                    string url = (string)e.Data.GetData(DataFormats.Text);
                    if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && IsSupportedImageUri(uri))
                    {
                        DownloadAndLoadImage(uri);
                    }
                }
            }
            catch (Exception ex)
            {
                Message($"Failed to load the dragged content: {ex.Message}");
            }
        }

        private async Task ApplyFineMouseWheelZoom(MouseWheelEventArgs e)
        {
            double zoomDelta = e.Delta > 0 ? 1.005 : 1 / 1.005;
            if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer videoPlayer)
            {
                try
                {
                    SetVideoZoomAtPoint(videoPlayer, videoPlayer.GetVideoZoom() * zoomDelta, e.GetPosition(VideoHost));
                    InvalidateVisual();
                }
                catch (Exception ex)
                {
                    Message($"Failed to set video zoom: {ex.Message}");
                }

                return;
            }

            if (!isExplorationMode)
                EnterExplorationMode();

            await Zoom(e.GetPosition(PrimaryWindow), zoomDelta: zoomDelta);
        }

        private async void OnMouseWheelZoom(object sender, MouseWheelEventArgs e)
        {
            if (MouseModeRadialManager.IsActiveFor(this))
            {
                e.Handled = true;
                return;
            }

            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Spotlight &&
                (Keyboard.Modifiers & ModifierKeys.Control) == 0)
            {
                e.Handled = true;
                return;
            }

            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Magnifier)
            {
                e.Handled = true;
                return;
            }

            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Paging)
            {
                HandleMousePagingWheel(e.Delta);
                e.Handled = true;
                return;
            }

            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Exploration && IsMouseButtonDown(VK_RBUTTON))
            {
                _rightClickFineZoomed = true;
                await ApplyFineMouseWheelZoom(e);
                e.Handled = true;
                return;
            }

            ModifierKeys modifiers = Keyboard.Modifiers;
            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Arrangement ||
                (IsControlKeyDown() &&
                 (modifiers & (ModifierKeys.Alt | ModifierKeys.Shift)) == (ModifierKeys.Alt | ModifierKeys.Shift)))
            {  // scale window up or down from center as anchor
                e.Handled = true;

                if (MainWindow.LayoutLocked)
                {
                    NotifyLayoutLockRestriction();
                    return;
                }

                if (WindowState != WindowState.Normal)
                    return;

                double currentWidth = ActualWidth;
                double currentHeight = ActualHeight;
                if (currentWidth <= 0 || currentHeight <= 0 || !double.IsFinite(Left) || !double.IsFinite(Top))
                    return;

                double scalePerNotch = GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Arrangement
                    ? GetArrangementScalePerNotch(modifiers)
                    : 1.05;
                double scaleFactor = Math.Pow(scalePerNotch, e.Delta / 120.0);
                double minScale = Math.Max(
                    Math.Max(100, MinWidth) / currentWidth,
                    Math.Max(100, MinHeight) / currentHeight);
                double maxScale = Math.Min(
                    Math.Min(MaxWidth / currentWidth, MaxHeight / currentHeight),
                    GetCurrentDisplayHeight() / currentHeight);
                double minimumAllowedScale = Math.Min(1, minScale);
                maxScale = Math.Max(minimumAllowedScale, maxScale);
                scaleFactor = Math.Clamp(scaleFactor, minimumAllowedScale, maxScale);

                double newWidth = currentWidth * scaleFactor;
                double newHeight = currentHeight * scaleFactor;
                double centerX = Left + currentWidth / 2;
                double centerY = Top + currentHeight / 2;

                Width = newWidth;
                Height = newHeight;
                Left = centerX - newWidth / 2;
                Top = centerY - newHeight / 2;
                return;
            }

            Point screenPosition = PointToScreen(e.GetPosition(this));
            if (await HandleSelectionModeMouseWheel(e.Delta, modifiers, screenPosition))
            {
                e.Handled = true;
                return;
            }

            bool comicScrollMode = Cloudless.Properties.Settings.Default.ComicModeMouseControlScroll;

            if (MouseExplorationMode && comicScrollMode && isComicMode && imageTranslateTransform != null)
            {
                // In comic scroll mode, mouse wheel scrolls vertically.
                imageTranslateTransform.Y += e.Delta > 0 ? 100 : -100;

                // clamp vertically
                if (!isCropMode)
                {
                    ClampTransformToIntuitiveBounds();
                }
            }

            else if (IsControlKeyDown() || MouseExplorationMode)
            {
                // If a video player is active, delegate zooming to it so it can handle airspace appropriately
                var maybeVideo = VideoHost.Content as Cloudless.PluginBase.IVideoPlayer;
                if (maybeVideo != null)
                {
                    Point cursorPosition = e.GetPosition(VideoHost);

                    double zoomDelta = e.Delta > 0 ? 1.1 : 1 / 1.1;
                    if (Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt))
                    {
                        zoomDelta = e.Delta > 0 ? 1.005 : 1 / 1.005;
                    }

                    try
                    {
                        SetVideoZoomAtPoint(maybeVideo, maybeVideo.GetVideoZoom() * zoomDelta, cursorPosition);
                        // ensure video display is refreshed
                        //Dispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.Render);
                        InvalidateVisual();
                    }
                    catch (Exception ex)
                    {
                        Message($"Failed to set video zoom: {ex.Message}");
                    }

                    e.Handled = true;
                }
                else
                {
                    if (!isExplorationMode) EnterExplorationMode();

                    // Get current mouse position relative to the image
                    Point cursorPosition = e.GetPosition(PrimaryWindow);

                    // Zoom factor
                    double zoomDelta = e.Delta > 0 ? 1.1 : 1 / 1.1;

                    if (Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt))
                    {
                        zoomDelta = e.Delta > 0 ? 1.005 : 1 / 1.005;  // finer zooming for greater precision
                    }

                    await Zoom(cursorPosition, zoomDelta: zoomDelta);

                    e.Handled = true;
                }
            }
            else if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Normal &&
                     Cloudless.Properties.Settings.Default.DisableMouseWheelDirectoryNavigation)
            {
                e.Handled = true;
            }
            else
            {
                if (e.Delta > 0)
                {
                    await GoToPreviousImage();
                }
                else
                {
                    await GoToNextImage();
                }
            }
        }

        internal void HandleMousePagingWheel(int delta)
        {
            if (delta == 0)
                return;

            int pageDirection = delta > 0 ? -1 : 1;
            int currentPageIndex = GetCurrentPageIndex();
            int targetPageIndex = (currentPageIndex - 1 + pageDirection + 20) % 20 + 1;

            if (isMousePagingDragPending)
            {
                foreach (MainWindow window in mousePagingDragWindows)
                    window.AdvancePageForMouseCarry(pageDirection);
            }

            SwapViewToPage(targetPageIndex);
        }

        internal static double GetArrangementScalePerNotch(ModifierKeys modifiers)
        {
            bool fine = (modifiers & ModifierKeys.Alt) != 0;
            bool coarse = (modifiers & ModifierKeys.Shift) != 0;
            return fine == coarse ? 1.05 : fine ? 1.01 : 1.20;
        }

        internal async Task<bool> HandleSelectionModeMouseWheel(int delta, ModifierKeys modifiers, Point screenPosition)
        {
            if (!MouseCommandMode)
                return false;

            if (modifiers == ModifierKeys.Control)
            {
                GlobalMouseModeManager.ResetOverlapWindowCycle();
                await ExecuteCommand(delta > 0 ? "p previous" : "p next");
                return true;
            }

            return modifiers == ModifierKeys.None &&
                GlobalMouseModeManager.CycleOverlappingWindows(this, screenPosition, delta);
        }

        private double GetCurrentDisplayHeight()
        {
            IntPtr monitor = MonitorFromWindow(new WindowInteropHelper(this).Handle, 2);
            MONITORINFO monitorInfo = new() { cbSize = Marshal.SizeOf<MONITORINFO>() };

            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref monitorInfo))
            {
                double dpiScaleY = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
                return (monitorInfo.rcMonitor.Bottom - monitorInfo.rcMonitor.Top) / dpiScaleY;
            }

            return SystemParameters.PrimaryScreenHeight;
        }

        private async void Window_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                await ToggleFullscreen();
            }
        }
        private async void Window_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_suppressNextMagnifierResizeRightClick)
            {
                _suppressNextMagnifierResizeRightClick = false;
                _lastRightClickUpTimestamp = -1;
                e.Handled = true;
                return;
            }

            if (ShouldSuppressArrangementRightClickContextMenu(
                    _arrangementRightCollisionGestureUsed,
                    GlobalMouseModeManager.CurrentMode,
                    isDraggingWindow,
                    e.LeftButton == MouseButtonState.Pressed))
            {
                _arrangementRightCollisionGestureUsed = false;
                _arrangementRightContextMenuPending = false;
                _lastRightClickUpTimestamp = -1;
                e.Handled = true;
                return;
            }

            if (_rightDoubleClickModeSwapPending)
            {
                _rightDoubleClickModeSwapPending = false;
                e.Handled = true;
                return;
            }

            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Annotation)
            {
                bool controlsChordUsed = _annotationControlsChordUsed;
                _annotationRightButtonHeld = false;
                _annotationControlsChordUsed = false;
                ReleaseAnnotationMouseCapture();
                e.Handled = true;

                if (controlsChordUsed)
                {
                    _lastRightClickUpTimestamp = -1;
                    _rightDoubleClickModeSwapPending = false;
                    return;
                }

                long annotationRightUpTime = Environment.TickCount64;
                bool isAnnotationDoubleClick = _lastRightClickUpTimestamp >= 0 &&
                    annotationRightUpTime - _lastRightClickUpTimestamp <= GetDoubleClickTime();
                _lastRightClickUpTimestamp = isAnnotationDoubleClick ? -1 : annotationRightUpTime;
                if (isAnnotationDoubleClick)
                {
                    HandleRightDoubleClick(e, suppressNextMouseUp: false);
                    return;
                }

                _rightClickFineZoomed = false;
                await OpenImageContextMenuAt(e.GetPosition(this));
                return;
            }

            long now = Environment.TickCount64;
            bool isQuickDoubleClick = _lastRightClickUpTimestamp >= 0 &&
                now - _lastRightClickUpTimestamp <= GetDoubleClickTime();
            _lastRightClickUpTimestamp = isQuickDoubleClick ? -1 : now;
            if (isQuickDoubleClick)
            {
                HandleRightDoubleClick(e, suppressNextMouseUp: false);
                return;
            }

            if (_rightClickFineZoomed)
            {
                _rightClickFineZoomed = false;
                e.Handled = true;
                return;
            }

            await OpenImageContextMenuAt(e.GetPosition(this));
            e.Handled = true;
        }

        internal void SuppressNextMagnifierResizeRightClick() =>
            _suppressNextMagnifierResizeRightClick = true;

        private void ImageContextMenu_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Right)
                e.Handled = true;
        }

        private void ImageContextMenu_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Right)
                return;

            if (_rightDoubleClickModeSwapPending)
            {
                _rightDoubleClickModeSwapPending = false;
                e.Handled = true;
                return;
            }

            long now = Environment.TickCount64;
            bool isQuickDoubleClick = _lastRightClickUpTimestamp >= 0 &&
                now - _lastRightClickUpTimestamp <= GetDoubleClickTime();
            _lastRightClickUpTimestamp = isQuickDoubleClick ? -1 : now;
            if (isQuickDoubleClick)
                HandleRightDoubleClick(e, suppressNextMouseUp: false);

            e.Handled = true;
        }

        private void HandleRightDoubleClick(MouseButtonEventArgs e)
        {
            HandleRightDoubleClick(e, suppressNextMouseUp: true);
        }

        private void HandleRightDoubleClick(MouseButtonEventArgs e, bool suppressNextMouseUp)
        {
            _lastRightClickUpTimestamp = -1;
            _rightDoubleClickModeSwapPending = suppressNextMouseUp;
            ImageContextMenu.IsOpen = false;
            if (!GlobalMouseModeManager.SwapToPreviousMode())
                Message("No previous mouse mode.");
            e.Handled = true;
        }

        [DllImport("user32.dll")]
        private static extern uint GetDoubleClickTime();

        private async Task OpenImageContextMenuAt(Point mousePos)
        {
            await UpdateZoomMenuHeaderAsync();
            UpdateVideoTrackMenus();
            ImageContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
            ImageContextMenu.PlacementTarget = this;
            ImageContextMenu.HorizontalOffset = mousePos.X;
            ImageContextMenu.VerticalOffset = mousePos.Y;
            ImageContextMenu.IsOpen = true;
        }

        private DispatcherTimer? _middleClickDoubleClickTimer;
        private bool _middleClickCaptureActive;
        private bool _middleClickCancelled;

        private void MiddleClickDown()
        {
            _middleClickCancelled = false;
            _middleClickCaptureActive = Mouse.Capture(this);
            if (_middleClickCaptureActive)
                LostMouseCapture += MiddleClick_LostMouseCapture;

            OpenMouseModeRadialWindow();
        }

        private async Task MiddleClickUp()
        {
            if (_middleClickCancelled)
            {
                CloseMouseModeRadialWindow();
                ReleaseMiddleClickCapture();
                _middleClickCancelled = false;
                return;
            }

            Point screenPosition = PointToScreen(Mouse.GetPosition(this));
            CloudlessMouseMode? selectedMode = MouseModeRadialManager.GetModeAtScreenPosition(this, screenPosition);
            CloseMouseModeRadialWindow();
            ReleaseMiddleClickCapture();

            if (selectedMode.HasValue)
            {
                _middleClickDoubleClickTimer?.Stop();
                CloseQuickCommandWindow();
                GlobalMouseModeManager.SetMode(selectedMode.Value);
                return;
            }

            if (_middleClickDoubleClickTimer?.IsEnabled == true)
            {
                _middleClickDoubleClickTimer.Stop();
                CloseQuickCommandWindow();
                await ToggleCropMode();
                return;
            }

            _middleClickDoubleClickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _middleClickDoubleClickTimer.Tick += (_, _) => _middleClickDoubleClickTimer.Stop();
            _middleClickDoubleClickTimer.Start();
            OpenQuickCommandWindow();
        }

        private void OpenMouseModeRadialWindow()
        {
            Point anchor = PointToScreen(TargetCenterForQuickCommandDisplay);
            MouseModeRadialManager.Show(
                this,
                anchor,
                PointToScreen(Mouse.GetPosition(this)),
                GlobalMouseModeManager.CurrentMode);
            Cursor = Cursors.None;
        }

        private void CloseMouseModeRadialWindow()
        {
            bool wasOpen = MouseModeRadialManager.Close(this);
            if (wasOpen)
                ApplyGlobalMouseModeCursor(GlobalMouseModeManager.CurrentMode);
        }

        private void ReleaseMiddleClickCapture()
        {
            if (!_middleClickCaptureActive)
                return;

            _middleClickCaptureActive = false;
            LostMouseCapture -= MiddleClick_LostMouseCapture;
            if (Mouse.Captured == this)
                Mouse.Capture(null);
        }

        private void MiddleClick_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (!_middleClickCaptureActive)
                return;

            _middleClickCaptureActive = false;
            LostMouseCapture -= MiddleClick_LostMouseCapture;
            _middleClickCancelled = true;
            CloseMouseModeRadialWindow();
        }

        public QuickCommandWindow? QuickCommandDisplay = null;
        private void OpenQuickCommandWindow()
        {
            if (QuickCommandDisplay != null)
                CloseQuickCommandWindow();

            QuickCommandWindow quickCommandWindow = new(this)
            {
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            Point screenPoint = PointToScreen(TargetCenterForQuickCommandDisplay);
            RoutedEventHandler? loadedHandler = null;
            loadedHandler = (_, _) =>
            {
                quickCommandWindow.Loaded -= loadedHandler;
                try
                {
                    double tabHeight = (quickCommandWindow.FindName("TabPanel") as FrameworkElement)?.ActualHeight ?? 0;
                    double centerYFromTop = tabHeight + (quickCommandWindow.ActualHeight - tabHeight) / 2;
                    quickCommandWindow.Left = screenPoint.X - quickCommandWindow.ActualWidth / 2;
                    quickCommandWindow.Top = screenPoint.Y - centerYFromTop;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.WriteLine($"Failed to position quick command window: {ex}");
                }
            };
            quickCommandWindow.Loaded += loadedHandler;
            quickCommandWindow.Show();
            QuickCommandDisplay = quickCommandWindow;
        }

        public void CloseQuickCommandWindow()
        {
            if (QuickCommandDisplay != null)
            {
                QuickCommandDisplay.Close();
                QuickCommandDisplay = null;
            }
        }
        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_NCHITTEST = 0x0084;
            const int WM_CONTEXTMENU = 0x007B;
            const int WM_RBUTTONDOWN = 0x0204;
            const int WM_RBUTTONUP = 0x0205;
            const int WM_NCRBUTTONDOWN = 0x00A4;
            const int WM_NCRBUTTONUP = 0x00A5;
            const int HTCLIENT = 1;
            const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTBOTTOM = 15;
            const int HTTOPLEFT = 13, HTTOPRIGHT = 14, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

            bool isRightButtonDownMessage = msg == WM_RBUTTONDOWN || msg == WM_NCRBUTTONDOWN;
            bool isRightButtonUpMessage = msg == WM_RBUTTONUP || msg == WM_NCRBUTTONUP;
            bool isArrangementRightChord = GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Arrangement &&
                isDraggingWindow && IsMouseButtonDown(VK_LBUTTON);
            if (isRightButtonDownMessage && !isArrangementRightChord)
            {
                bool staleCollisionGesture = _arrangementRightCollisionGestureUsed ||
                    _arrangementRightContextMenuPending;
                _arrangementRightCollisionGestureUsed = false;
                _arrangementRightContextMenuPending = false;
                if (staleCollisionGesture)
                    _lastRightClickUpTimestamp = -1;
            }

            if (isRightButtonUpMessage)
            {
                if (_arrangementRightCollisionGestureUsed)
                {
                    _arrangementRightContextMenuPending = true;
                    _lastRightClickUpTimestamp = -1;
                }
            }

            if (msg == WM_CONTEXTMENU && _arrangementRightContextMenuPending)
            {
                _arrangementRightCollisionGestureUsed = false;
                _arrangementRightContextMenuPending = false;
                _lastRightClickUpTimestamp = -1;
                handled = true;
                return IntPtr.Zero;
            }

            if (!isRightButtonUpMessage &&
                GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Arrangement &&
                isDraggingWindow && IsMouseButtonDown(VK_LBUTTON) && IsMouseButtonDown(VK_RBUTTON))
            {
                _arrangementRightCollisionGestureUsed = true;
            }

            if (isRightButtonDownMessage && isArrangementRightChord)
            {
                _arrangementRightCollisionGestureUsed = true;
            }

            if (msg == WM_NCHITTEST)
            {
                if (isDrawingSelection)
                {
                    handled = true;
                    return (IntPtr)HTCLIENT;
                }

                // If layout lock is enabled, don't allow resizing by reporting client area for hit tests
                if (MainWindow.LayoutLocked)
                {
                    handled = true;
                    return (IntPtr)HTCLIENT;
                }
                // Convert mouse coordinates
                int x = lParam.ToInt32() & 0xFFFF; // LOWORD
                int y = lParam.ToInt32() >> 16;    // HIWORD
                Point mousePos = new Point(x, y);

                // Get window rectangle
                Rect windowRect = new Rect(this.Left, this.Top, this.ActualWidth, this.ActualHeight);

                const int edgeThreshold = 10; // Edge detection threshold in pixels

                // Left edge
                if (mousePos.X >= windowRect.Left && mousePos.X < windowRect.Left + edgeThreshold)
                {
                    handled = true;
                    if (mousePos.Y >= windowRect.Top && mousePos.Y < windowRect.Top + edgeThreshold)
                        return (IntPtr)HTTOPLEFT;
                    if (mousePos.Y >= windowRect.Bottom - edgeThreshold && mousePos.Y <= windowRect.Bottom)
                        return (IntPtr)HTBOTTOMLEFT;
                    return (IntPtr)HTLEFT;
                }

                // Right edge
                if (mousePos.X >= windowRect.Right - edgeThreshold && mousePos.X <= windowRect.Right)
                {
                    handled = true;
                    if (mousePos.Y >= windowRect.Top && mousePos.Y < windowRect.Top + edgeThreshold)
                        return (IntPtr)HTTOPRIGHT;
                    if (mousePos.Y >= windowRect.Bottom - edgeThreshold && mousePos.Y <= windowRect.Bottom)
                        return (IntPtr)HTBOTTOMRIGHT;
                    return (IntPtr)HTRIGHT;
                }

                // Top edge
                if (mousePos.Y >= windowRect.Top && mousePos.Y < windowRect.Top + edgeThreshold)
                {
                    handled = true;
                    return (IntPtr)HTTOP;
                }

                // Bottom edge
                if (mousePos.Y >= windowRect.Bottom - edgeThreshold && mousePos.Y <= windowRect.Bottom)
                {
                    handled = true;
                    return (IntPtr)HTBOTTOM;
                }

                // Default behavior for client area
                handled = false; // Allow propagation for right-click menu
                return (IntPtr)HTCLIENT;
            }

            bool temporaryCollisionDrag = IsTemporaryCollisionDragActive;
            if ((msg == WM_MOVING || msg == WM_SIZING) && (AvoidOverlap || temporaryCollisionDrag) &&
                !MainWindow.LayoutLocked && WindowState == WindowState.Normal &&
                WindowCollisionManager.TryGetBounds(this, out Rect currentBounds))
            {
                RECT proposedNativeBounds = Marshal.PtrToStructure<RECT>(lParam);
                Rect proposedBounds = new(
                    proposedNativeBounds.Left,
                    proposedNativeBounds.Top,
                    proposedNativeBounds.Right - proposedNativeBounds.Left,
                    proposedNativeBounds.Bottom - proposedNativeBounds.Top);
                Rect constrainedBounds = WindowCollisionManager.Constrain(
                    this,
                    currentBounds,
                    proposedBounds,
                    isResizing: msg == WM_SIZING,
                    includeAllPeers: temporaryCollisionDrag);

                proposedNativeBounds.Left = (int)Math.Round(constrainedBounds.Left);
                proposedNativeBounds.Top = (int)Math.Round(constrainedBounds.Top);
                proposedNativeBounds.Right = (int)Math.Round(constrainedBounds.Right);
                proposedNativeBounds.Bottom = (int)Math.Round(constrainedBounds.Bottom);
                Marshal.StructureToPtr(proposedNativeBounds, lParam, true);
                handled = true;
                return new IntPtr(1);
            }

            if (msg == WM_WINDOWPOSCHANGING)
            {
                if (Marshal.PtrToStructure(lParam, typeof(WINDOWPOS)) is not WINDOWPOS wp)
                    return IntPtr.Zero;
                bool needsWriteBack = false;

                if (Bottommost && !SendWindowToBackInProgress)
                {
                    wp.flags |= SWP_NOZORDER;
                    needsWriteBack = true;
                }

                temporaryCollisionDrag = IsTemporaryCollisionDragActive;
                if ((AvoidOverlap || temporaryCollisionDrag || WindowCollisionManager.IsInGroupMove(this)) && !MainWindow.LayoutLocked && WindowState == WindowState.Normal &&
                    WindowCollisionManager.TryGetBounds(this, out Rect movingWindowBounds))
                {
                    bool noMove = (wp.flags & SWP_NOMOVE) != 0;
                    bool noSize = (wp.flags & SWP_NOSIZE) != 0;
                    Rect proposedBounds = new(
                        noMove ? movingWindowBounds.Left : wp.x,
                        noMove ? movingWindowBounds.Top : wp.y,
                        noSize ? movingWindowBounds.Width : Math.Max(1, wp.cx),
                        noSize ? movingWindowBounds.Height : Math.Max(1, wp.cy));
                    Rect constrainedBounds = WindowCollisionManager.Constrain(
                        this,
                        movingWindowBounds,
                        proposedBounds,
                        !noSize,
                        includeAllPeers: temporaryCollisionDrag);

                    if (!noMove)
                    {
                        wp.x = (int)Math.Round(constrainedBounds.Left);
                        wp.y = (int)Math.Round(constrainedBounds.Top);
                    }
                    if (!noSize)
                    {
                        wp.cx = (int)Math.Round(constrainedBounds.Width);
                        wp.cy = (int)Math.Round(constrainedBounds.Height);
                    }

                    needsWriteBack = true;
                }

                if (needsWriteBack)
                    Marshal.StructureToPtr(wp, lParam, true);
            }

            return IntPtr.Zero;
        }

        // Win32 Constants
        private const int WM_SIZING = 0x0214;
        private const int WM_MOVING = 0x0216;
        private const int WM_WINDOWPOSCHANGING = 0x0046;
        private const uint SWP_NOZORDER = 0x0004;
        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hwnd, out MarqueeWindowRectangle rectangle);


        // Struct required to parse the WM_WINDOWPOSCHANGING message payload
        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x;
            public int y;
            public int cx;
            public int cy;
            public uint flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MarqueeWindowRectangle
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }
    }
}
