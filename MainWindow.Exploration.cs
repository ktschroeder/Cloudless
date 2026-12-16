using AnimatedImage.Wpf;
using Cloudless.PluginBase;
using Cloudless.Models;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Cloudless
{
    public partial class MainWindow : Window
    {
        private System.Windows.Threading.DispatcherTimer? _videoControlsIdleTimer;
        private System.Windows.Threading.DispatcherTimer? _videoControlsMonitorTimer;

        private void EnterExplorationMode(bool silent = false, bool simulateZoomlessBestFit = false)
        {
            var wasExplorationMode = isExplorationMode;

            string displayMode = Cloudless.Properties.Settings.Default.DisplayMode;

            if (!isCropMode)
                switch (displayMode)
                {
                    case "StretchToFit":
                    case "ZoomToFill":
                    case "BestFit":
                        // To clear out weirdness and prepare for zooming/panning, apply display for zoomless best fit.
                        // This is cleaner than doing nothing, pending future work to make this more seamless (particularly for ZoomToFill).
                        simulateZoomlessBestFit = true;
                        break;
                    default:
                        break;
                }

            if (simulateZoomlessBestFit)
            {
                Vector explorationEntryScale = new(1, 1);
                if (!isCropMode && !isComicMode && ImageDisplay.Source is BitmapSource bitmap)
                {
                    explorationEntryScale = ViewportGeometry.GetExplorationEntryScale(
                        new Size(bitmap.PixelWidth, bitmap.PixelHeight),
                        new Size(ActualWidth, ActualHeight),
                        displayMode);
                }

                ApplyDisplayMode(true);
                UpdateLayout();
                if (!isCropMode && !isComicMode && ImageDisplay.Source is BitmapSource && imageScaleTransform is { } scaleTransform)
                {
                    scaleTransform.ScaleX = explorationEntryScale.X;
                    scaleTransform.ScaleY = explorationEntryScale.Y;
                }
            }

            isExplorationMode = true;
            ImageDisplay.Stretch = System.Windows.Media.Stretch.Uniform;

            if (!wasExplorationMode && !silent && !isComicMode)
                Message("Entered Exploration Mode (zoom and pan)");
        }
        private void ApplyDisplayMode(bool simulateZoomlessBestFit = false, bool silent = false)
        {
            var wasExplorationMode = isExplorationMode;
            isExplorationMode = false;
            _hasCroppedViewport = false;

            string displayMode = Cloudless.Properties.Settings.Default.DisplayMode;
            if (simulateZoomlessBestFit || isComicMode)
                displayMode = "BestFitWithoutZooming";
            bool loopGifs = Cloudless.Properties.Settings.Default.LoopGifs;
            bool alwaysOnTopByDefault = Cloudless.Properties.Settings.Default.AlwaysOnTopByDefault;

            // These lines allow the non-best fit display modes to render properly.
            ImageDisplay.Width = Double.NaN; // Reset explicit width
            ImageDisplay.Height = Double.NaN; // Reset explicit height  // TODO some weirdness here sometimes?
            ImageDisplay.Margin = new Thickness(0); // Reset margin

            if (!isComicMode)
            {
                ResetPan();
                ResetZoom();
            }
            else
            {
                ApplyComicModePan();
            }

            // Apply display mode for stretching
            switch (displayMode)
            {
                case "StretchToFit":
                    ImageDisplay.Stretch = System.Windows.Media.Stretch.Fill;
                    break;
                case "ZoomToFill":
                    ImageDisplay.Stretch = System.Windows.Media.Stretch.UniformToFill;
                    break;
                case "BestFit":
                    ImageDisplay.Stretch = System.Windows.Media.Stretch.Uniform;
                    UpdateMargins();  // TODO maybe not needed but added during crop madness
                    break;
                case "BestFitWithoutZooming":
                    ImageDisplay.Stretch = System.Windows.Media.Stretch.None; // Prevent automatic stretching
                    // ^^^ this is undone at the end of CenterImageIfNeeded? Sets to Uniform. TODO.
                    // Center and scale the image as needed
                    ScaleImageToWindow();
                    UpdateMargins();
                    // Ensure the image is not clipped by setting Stretch to Uniform // Later note TODO, this contradicts stretch mode given for zoomless best fit, and is only used in this mode too.
                    ImageDisplay.Stretch = Stretch.Uniform;
                    break;
                default:
                    ImageDisplay.Stretch = System.Windows.Media.Stretch.Uniform; // Default to BestFit
                    break;
            }

            UpdateBorderColor();

            if (loopGifs)
            {
                ImageBehavior.SetRepeatBehavior(ImageDisplay, RepeatBehavior.Forever);
            }
            else
            {
                ImageBehavior.SetRepeatBehavior(ImageDisplay, new RepeatBehavior(1));
            }

            if (Cloudless.Properties.Settings.Default.AlwaysOnTopByDefault && !Bottommost)
            {
                Topmost = true;
            }

            if (wasExplorationMode && !silent && !isComicMode)
                Message("Entered Display Mode");
        }
        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!isCropMode && !isExplorationMode && Cloudless.Properties.Settings.Default.DisplayMode.StartsWith("Best"))
                ScaleImageToWindow();
            else if (isCropMode && VideoHost.Content is Cloudless.PluginBase.IVideoPlayer videoPlayer)
            {
                if (!WorkspaceLoadInProgress)
                {
                    var videoPan = videoPlayer.GetVideoPan();
                    Point currentVideoCenter = GetVideoHostScreenCenter();
                    double targetPanX = cropModeStartingVideoPanX + cropModeStartingVideoCenterX - currentVideoCenter.X;
                    double targetPanY = cropModeStartingVideoPanY + cropModeStartingVideoCenterY - currentVideoCenter.Y;
                    videoPlayer.PanVideoBy(targetPanX - videoPan.Item1, targetPanY - videoPan.Item2, constrainToBounds: false);
                }
            }
            else if (isCropMode && ImageDisplay.Source is BitmapSource && imageTranslateTransform != null)
            {
                if (!WorkspaceLoadInProgress)
                {
                    double heightDiff = cropModeStartingWindowHeight - ActualHeight;
                    double widthDiff = cropModeStartingWindowWidth - ActualWidth;
                    double topDiff = cropModeStartingWindowTop - Top;
                    double leftDiff = cropModeStartingWindowLeft - Left;

                    imageTranslateTransform.Y = cropModeStartingImagePosY + heightDiff / 2.0 + topDiff;
                    imageTranslateTransform.X = cropModeStartingImagePosX + widthDiff / 2.0 + leftDiff;
                }
            }
            else if (!isCropMode && _hasCroppedViewport && ImageDisplay.Source is BitmapSource)
            {
                ScaleImageZoomWithWindow(e.PreviousSize, e.NewSize);
            }
            else if (!isCropMode && _hasCroppedViewport && VideoHost.Content is Cloudless.PluginBase.IVideoPlayer croppedVideo)
            {
                ScaleVideoPanWithWindow(croppedVideo, e.PreviousSize, e.NewSize);
            }


            bool preserveSelectionViewport = _hasCroppedViewport && isExplorationMode && !isCropMode;
            if (!preserveSelectionViewport && !isExplorationMode && Cloudless.Properties.Settings.Default.DisplayMode == "BestFitWithoutZooming")
            {
                UpdateMargins();
                // Ensure the image is not clipped by setting Stretch to Uniform // Later note TODO, this contradicts stretch mode given for zoomless best fit, and is only used in this mode too.
                ImageDisplay.Stretch = Stretch.Uniform;
            }
            else
            {
                UpdateMargins();
                if (!isCropMode && !preserveSelectionViewport)
                {
                    ClampTransformToIntuitiveBounds();
                }
            }
        }

        private void ScaleImageZoomWithWindow(Size previousSize, Size newSize)
        {
            if (imageScaleTransform == null || imageTranslateTransform == null ||
                previousSize.Width <= 0 || previousSize.Height <= 0 ||
                newSize.Width <= 0 || newSize.Height <= 0)
            {
                return;
            }

            double requestedScale = ViewportGeometry.GetWindowResizeScale(previousSize, newSize);
            if (!double.IsFinite(requestedScale) || requestedScale <= 0)
                return;

            double scale = ViewportGeometry.ConstrainZoomScale(
                requestedScale,
                imageScaleTransform.ScaleX,
                imageScaleTransform.ScaleY,
                Cloudless.Properties.Settings.Default.DisableSmartZoom);

            imageScaleTransform.ScaleX *= scale;
            imageScaleTransform.ScaleY *= scale;
            imageTranslateTransform.X *= scale;
            imageTranslateTransform.Y *= scale;
        }

        private void ScaleVideoPanWithWindow(IVideoPlayer videoPlayer, Size previousSize, Size newSize)
        {
            double scale = ViewportGeometry.GetWindowResizeScale(previousSize, newSize);
            if (!double.IsFinite(scale) || scale <= 0)
                return;

            var pan = videoPlayer.GetVideoPan();
            videoPlayer.PanVideoBy(pan.Item1 * (scale - 1), pan.Item2 * (scale - 1), constrainToBounds: false);
        }

        private Point GetVideoHostScreenCenter()
        {
            if (VideoHost.ActualWidth <= 0 || VideoHost.ActualHeight <= 0)
                return new Point(Left + ActualWidth / 2, Top + ActualHeight / 2);

            Point centerInWindow = VideoHost.TranslatePoint(
                new Point(VideoHost.ActualWidth / 2, VideoHost.ActualHeight / 2), this);
            return new Point(Left + centerInWindow.X, Top + centerInWindow.Y);
        }

        private void ScaleImageToWindow()
        {
            if (ImageDisplay.Source is BitmapSource bitmap)
            {
                double imageWidth = bitmap.PixelWidth;
                double imageHeight = bitmap.PixelHeight;
                double windowWidth = this.ActualWidth;
                double windowHeight = this.ActualHeight;

                // Calculate scaling factor to fit the image within the window
                double scaleX = windowWidth / imageWidth;
                double scaleY = windowHeight / imageHeight;

                // Ensure the image scales down if the window is smaller
                double scale = Math.Min(1, Math.Min(scaleX, scaleY)); // No upscaling

                // Apply scaled dimensions to ImageDisplay
                ImageDisplay.Width = imageWidth * scale;
                ImageDisplay.Height = imageHeight * scale;
            }
        }


        private WindowState OldWindowState { get; set; }  // TAG windows_wpf_borders_bad
        protected override void OnStateChanged(EventArgs e)  // TAG windows_wpf_borders_bad
        {
            base.OnStateChanged(e);

            // TODO I guess make this a power user setting with explanation. Windows+WPF is apparently bad at handling border when maximized with AllowsTransparency==true.
            // Code and more discussion: https://stackoverflow.com/questions/29391063/wpf-maximized-window-bigger-than-screen
            //const int HACK_BORDER_GARBAGE = 7;  // was SystemParameters.WindowResizeBorderThickness which got 4
            Thickness HACK_THICKNESS = GetHackBorderSizeWhenFullscreen();
            // 7. magic number. Good on my system. Calculated as "correct" in that the detected window dimensions vary from the ImageDisplay dimensions by these amounts exactly.
            // ...on that note, maybe can reliably calculate these numbers dynamically per user/system. Will return to this. TODO

            this.BorderThickness = this.WindowState switch
            {
                WindowState.Maximized => InflateBorder(HACK_THICKNESS),
                WindowState.Normal or WindowState.Minimized when this.OldWindowState == WindowState.Maximized => DeflateBorder(HACK_THICKNESS),
                _ => this.BorderThickness
            };
            this.OldWindowState = this.WindowState;
        }
        private Thickness InflateBorder(Thickness thickness)  // TAG windows_wpf_borders_bad
        {
            double left = this.BorderThickness.Left + thickness.Left;
            double top = this.BorderThickness.Top + thickness.Top;
            double right = this.BorderThickness.Right + thickness.Right;
            double bottom = this.BorderThickness.Bottom + thickness.Bottom;
            return new Thickness(left, top, right, bottom);
        }
        private Thickness DeflateBorder(Thickness thickness)  // TAG windows_wpf_borders_bad
        {
            // We are maxing against 0 because negative borders are forbidden and cause exceptions deeper in WPF.
            // This would happen specifically when the user enters fullscreen while in display mode, then enters exploration mode, then leaves fullscreen. I didn't dig deeper into why.
            // The resulting inner WPF exception in one instance of the app crashes all open instances.
            double left = Math.Max(0, this.BorderThickness.Left - thickness.Left);
            double top = Math.Max(0, this.BorderThickness.Top - thickness.Top);
            double right = Math.Max(0, this.BorderThickness.Right - thickness.Right);
            double bottom = Math.Max(0, this.BorderThickness.Bottom - thickness.Bottom);
            return new Thickness(left, top, right, bottom);
        }
        private Thickness GetHackBorderSizeWhenFullscreen()  // TAG windows_wpf_borders_bad
        {
            return new Thickness(7, 7, 7, 7);
        }
        private void UpdateMargins()
        {
            if (ImageDisplay.Source is BitmapSource bitmap)
            {
                // Center the image display
                double windowWidth = this.ActualWidth;
                double windowHeight = this.ActualHeight;

                if (this.WindowState == WindowState.Maximized)
                {
                    var hackThickness = GetHackBorderSizeWhenFullscreen();
                    windowWidth -= hackThickness.Left * 2;
                    windowHeight -= hackThickness.Top * 2;
                }

                double marginX = (windowWidth - ImageDisplay.Width) / 2;
                double marginY = (windowHeight - ImageDisplay.Height) / 2;
                marginX = Double.IsNaN(marginX) ? 0 : marginX;
                marginY = Double.IsNaN(marginY) ? 0 : marginY;

                if (isCropMode || _hasCroppedViewport)
                {
                    ImageDisplay.Margin = new Thickness(
                    marginX,
                    marginY,
                    marginX,
                    marginY
                    );
                }
                else
                    ImageDisplay.Margin = new Thickness(
                        Math.Max(0, marginX),
                        Math.Max(0, marginY),
                        Math.Max(0, marginX),
                        Math.Max(0, marginY)
                    );
            }
        }
        private void StopPanning()
        {
            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Spotlight)
            {
                isPanningImage = false;
                RefreshGlobalMouseModeCursor();
            }
            else if (!MouseExplorationMode && !MouseCommandMode)
            {
                // Revert to open hand cursor when mouse is released, if still applicable
                if (Keyboard.Modifiers == ModifierKeys.Control && ImageDisplay.IsMouseOver)
                    this.Cursor = Cursors.Hand;
                // Otherwise return to default
                else
                    this.Cursor = Cursors.Arrow;
            }

            isPanningImage = false;
            ImageDisplay.ReleaseMouseCapture();
            UpdateCropModeInfo();
        }

        private void ResizeWindow(double width, double height)
        {
            if (isExplorationMode) ApplyDisplayMode();  // exit exploration mode
            this.Width = width;  // each of these lines may result in an invocation of window_sizeChange
            this.Height = height;
        }
        private void RepositionWindow(double left, double top)
        {
            this.Left = left;
            this.Top = top;
        }
        private async Task ResizeWindowToImage(bool silent = false)
        {
            if (isExplorationMode) ApplyDisplayMode(silent: silent);  // exit exploration mode
            if (ImageDisplay.Source is BitmapSource bitmap)
            {
                double imageWidth = bitmap.PixelWidth;
                double imageHeight = bitmap.PixelHeight;

                // Get the screen's working area (excluding taskbar)
                var workingArea = System.Windows.SystemParameters.WorkArea;
                double screenWidth = workingArea.Width;
                double screenHeight = workingArea.Height;

                if (Cloudless.Properties.Settings.Default.ForAutoWindowSizingLeaveSpaceAroundBoundsIfNearScreenSizeAndToggle)
                {
                    if (!autoResizingSpaceIsToggled)
                    {
                        int buffer = Cloudless.Properties.Settings.Default.PixelsSpaceAroundBounds;
                        screenWidth -= 2 * buffer;
                        screenHeight -= 2 * buffer;
                    }

                }

                Size newSize = ViewportGeometry.FitWithinBounds(imageWidth, imageHeight, screenWidth, screenHeight);

                // Set the window size
                this.Width = newSize.Width;
                this.Height = newSize.Height;
            }
            else if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer videoPlayer)
            {
                (int, int)? dims = null;
                try
                {
                    // Try multiple short attempts to get dimensions from the plugin. Some plugins
                    // populate dimensions only after playback starts and may take a moment.
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    TimeSpan maxWait = TimeSpan.FromSeconds(2); // total wait time
                    TimeSpan perTry = TimeSpan.FromMilliseconds(200);
                    while (sw.Elapsed < maxWait)
                    {
                        try
                        {
                            // attempt to get dimensions with a small per-call timeout
                            dims = await videoPlayer.GetDimensions().WaitAsync(perTry);
                        }
                        catch (TimeoutException) { dims = null; }

                        if (dims != null && dims.Value.Item1 > 0 && dims.Value.Item2 > 0)
                            break;

                        await Task.Delay(100);
                    }
                }
                catch (NullReferenceException nre)
                {
                    Message("Error getting video dimensions: " + nre.Message);
                }

                if (dims != null)
                {
                    double videoWidth = dims.Value.Item1;
                    double videoHeight = dims.Value.Item2;
                    // Get the screen's working area (excluding taskbar)
                    var workingArea = System.Windows.SystemParameters.WorkArea;
                    double screenWidth = workingArea.Width;
                    double screenHeight = workingArea.Height;
                    Size newSize = ViewportGeometry.FitWithinBounds(videoWidth, videoHeight, screenWidth, screenHeight);
                    // Set the window size
                    this.Width = newSize.Width;
                    this.Height = newSize.Height;
                }
            }
        }

        public async Task ResizeImageToFillWindow() 
        {
            if (!isExplorationMode)
                EnterExplorationMode();

            if (ImageDisplay.Source is BitmapSource bitmap)
            {
                double imageWidth = bitmap.PixelWidth;
                double imageHeight = bitmap.PixelHeight;

                double windowWidth = this.ActualWidth;  // can include fullscreen margin hack if needed
                double windowHeight = this.ActualHeight;

                var imageLandscapeness = imageWidth / imageHeight;
                var windowLandscapeness = windowWidth / windowHeight;
                bool imageIsLandscaperThanWindow = imageLandscapeness > windowLandscapeness;
                if (imageIsLandscaperThanWindow)
                {
                    // zoom so that height matches wiwndow. width will be cut-off.
                    var targetRealScale = windowHeight / imageHeight;
                    await ZoomFromCenterToGivenScale(targetRealScale);
                }
                else
                {
                    // zoom so that width matches wiwndow. height will be cut-off.
                    var targetRealScale = windowWidth / imageWidth;
                    await ZoomFromCenterToGivenScale(targetRealScale);
                }
            }
        }

        private void CenterWindowForStartup()
        {
            var workingArea = SystemParameters.WorkArea;
            var left = (workingArea.Width - this.Width) / 2 + workingArea.Left;
            var top = (workingArea.Height - this.Height) / 2 + workingArea.Top;
            RepositionWindow(left, top);
        }

        private void CenterWindowOnCurrentScreen()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            IntPtr hMonitor = MonitorFromWindow(hwnd, 2); // 2 = MONITOR_DEFAULTTONEAREST

            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(mi);

            if (GetMonitorInfo(hMonitor, ref mi))
            {
                // Work area coordinates are in physical pixels
                var workArea = mi.rcWork;

                // Convert physical pixels to WPF's Device Independent Pixels (DIPs)
                var source = PresentationSource.FromVisual(this);
                double dpiScaling = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;

                double screenWidth = (workArea.Right - workArea.Left) / dpiScaling;
                double screenHeight = (workArea.Bottom - workArea.Top) / dpiScaling;
                double screenLeft = workArea.Left / dpiScaling;
                double screenTop = workArea.Top / dpiScaling;

                this.Left = screenLeft + (screenWidth - this.ActualWidth) / 2;
                this.Top = screenTop + (screenHeight - this.ActualHeight) / 2;
            }
        }

        private void ClampTransformToIntuitiveBounds(Vector? delta = null)
        {
            if (imageScaleTransform == null || imageTranslateTransform == null) throw new NullReferenceException();

            // Get current image dimensions including any scaling (zoom)
            double scaledWidth = ImageDisplay.ActualWidth * imageScaleTransform.ScaleX;
            double scaledHeight = ImageDisplay.ActualHeight * imageScaleTransform.ScaleY;

            // Get bounds of the window or container
            double containerWidth = this.ActualWidth;
            double containerHeight = this.ActualHeight;

            var translation = ViewportGeometry.ClampTranslation(
                imageTranslateTransform.X,
                imageTranslateTransform.Y,
                delta,
                scaledWidth,
                scaledHeight,
                containerWidth,
                containerHeight,
                constrainToBounds: !Cloudless.Properties.Settings.Default.DisableSmartZoom);

            // Apply constrained translation
            imageTranslateTransform.X = translation.X;
            imageTranslateTransform.Y = translation.Y;

            UpdateCropModeInfo();
        }
        private async Task ZoomFromCenter(bool zoomIn)
        {
            if (VideoHost.Content is IVideoPlayer video)
            {
                double videoZoomDelta = zoomIn ? 1.1 : 1 / 1.1;
                SetVideoZoomAtPoint(video, video.GetVideoZoom() * videoZoomDelta, GetVideoZoomCenter());
                return;
            }

            if (!isExplorationMode) EnterExplorationMode();

            // Get window center relative to the image
            Point windowCenter = new Point(PrimaryWindow.ActualWidth / 2, PrimaryWindow.ActualHeight / 2);

            // Zoom factor
            double zoomDelta = zoomIn ? 1.1 : 1 / 1.1;

            await Zoom(windowCenter, zoomDelta: zoomDelta);
        }

        private async Task ZoomFromCenterToGivenScale(double scale)
        {
            if (VideoHost.Content is IVideoPlayer video)
            {
                double? trueResolutionScale = await GetVideoTrueResolutionScaleAsync(video);
                if (!trueResolutionScale.HasValue)
                {
                    Message("Unable to determine video dimensions for zooming.");
                    return;
                }

                SetVideoZoomAtPoint(video, scale * trueResolutionScale.Value, GetVideoZoomCenter());
                return;
            }

            if (!isExplorationMode) EnterExplorationMode();

            // Get window center relative to the image
            Point windowCenter = new Point(PrimaryWindow.ActualWidth / 2, PrimaryWindow.ActualHeight / 2);

            // consider scenario where scale is unintuitive due to window resizing
            if (ImageDisplay != null && ImageDisplay.Source is BitmapSource bitmap)
            {
                double imageWidth = ImageDisplay.ActualWidth;
                double imageTrueWidth = bitmap.PixelWidth;

                scale *= imageTrueWidth / imageWidth;
            }

            await Zoom(windowCenter, zoomFinal: scale);
        }

        private void SetVideoZoomAtPoint(IVideoPlayer video, double scale, Point point, bool constrainScale = true)
        {
            if (constrainScale)
            {
                double minScale = Cloudless.Properties.Settings.Default.DisableSmartZoom ? 0.01 : 1.0;
                double maxScale = Cloudless.Properties.Settings.Default.DisableSmartZoom ? double.MaxValue : 10.0;
                scale = Math.Clamp(scale, minScale, maxScale);
            }

            video.SetVideoZoom(Math.Max(0.01, scale), point.X, point.Y, !Cloudless.Properties.Settings.Default.DisableSmartZoom);
            VideoHost.InvalidateVisual();
            InvalidateVisual();
            if (isCropMode)
                UpdateCropModeInfo();
            _ = UpdateZoomMenuHeaderAsync();
        }

        private Point GetVideoZoomCenter() => new(VideoHost.ActualWidth / 2, VideoHost.ActualHeight / 2);

        private async Task<double?> GetVideoTrueResolutionScaleAsync(IVideoPlayer video)
        {
            var dimensions = await video.GetDimensions();
            double hostWidth = VideoHost.ActualWidth;
            double hostHeight = VideoHost.ActualHeight;
            if (dimensions == null || dimensions.Value.Item1 <= 0 || dimensions.Value.Item2 <= 0 || hostWidth <= 0 || hostHeight <= 0)
                return null;

            double fitScale = Math.Min(hostWidth / dimensions.Value.Item1, hostHeight / dimensions.Value.Item2);
            return fitScale > 0 ? 1 / fitScale : null;
        }

        private async Task ZoomVideoToTrueResolutionAsync(IVideoPlayer video)
        {
            double? trueResolutionScale = await GetVideoTrueResolutionScaleAsync(video);
            if (!trueResolutionScale.HasValue)
            {
                Message("Unable to determine video dimensions for zooming.");
                return;
            }

            SetVideoZoomAtPoint(video, trueResolutionScale.Value, GetVideoZoomCenter(), constrainScale: false);
        }

        private async Task Zoom(Point zoomOrigin, double? zoomDelta = null, double? zoomFinal = null)
        {
            if (zoomDelta == null && zoomFinal == null)
                throw new ArgumentException("Cannot zoom with null delta and null final");
            if (zoomDelta != null && zoomFinal != null)
                throw new ArgumentException("Cannot zoom with both a delta and a final");

            if (!isExplorationMode) EnterExplorationMode();

            if (imageScaleTransform == null || imageTranslateTransform == null) throw new NullReferenceException();

            double derivedDelta = zoomDelta != null ? (double)zoomDelta : ((double)(zoomFinal ?? 1) / imageScaleTransform.ScaleX);

            // Calculate new scale
            double newScaleX = imageScaleTransform.ScaleX * derivedDelta;
            double newScaleY = imageScaleTransform.ScaleY * derivedDelta;

            // Get bounds of the window or container
            double containerWidth = PrimaryWindow.ActualWidth;
            double containerHeight = PrimaryWindow.ActualHeight;

            // Get the image dimensions at 1.0x scale
            double imageOriginalWidth = ImageDisplay.ActualWidth;
            double imageOriginalHeight = ImageDisplay.ActualHeight;

            // Determine the minimum allowable scale based on fitting logic
            double minScaleX = imageOriginalWidth > containerWidth ? containerWidth / imageOriginalWidth : 1.0;
            double minScaleY = imageOriginalHeight > containerHeight ? containerHeight / imageOriginalHeight : 1.0;

            // Use the larger of the two minimum scales to prevent simultaneous black bars
            double minScale = Math.Max(minScaleX, minScaleY);

            if (!Cloudless.Properties.Settings.Default.DisableSmartZoom)
            {
                // Enforce zoom limits
                newScaleX = Math.Max(minScale, Math.Min(10, newScaleX));
                newScaleY = Math.Max(minScale, Math.Min(10, newScaleY));
            }

            // Get current image dimensions including any scaling (zoom)
            double scaledWidth = imageOriginalWidth * newScaleX;
            double scaledHeight = imageOriginalHeight * newScaleY;

            // Adjust translation to zoom around the zoom origin (namely the cursor position or center of window)
            double offsetX = zoomOrigin.X - imageTranslateTransform.X - (PrimaryWindow.ActualWidth / 2);
            double offsetY = zoomOrigin.Y - imageTranslateTransform.Y - (PrimaryWindow.ActualHeight / 2);

            imageTranslateTransform.X -= offsetX * (derivedDelta - 1);
            imageTranslateTransform.Y -= offsetY * (derivedDelta - 1);

            if (!Cloudless.Properties.Settings.Default.DisableSmartZoom)
            {
                // Constrain translations to keep the image bound within the window
                double maxTranslateX = Math.Max(0, (scaledWidth - containerWidth) / 2);
                double minTranslateX = -maxTranslateX;
                imageTranslateTransform.X = Math.Min(Math.Max(imageTranslateTransform.X, minTranslateX), maxTranslateX);

                double maxTranslateY = Math.Max(0, (scaledHeight - containerHeight) / 2);
                double minTranslateY = -maxTranslateY;
                imageTranslateTransform.Y = Math.Min(Math.Max(imageTranslateTransform.Y, minTranslateY), maxTranslateY);
            }

            // Apply new scale
            imageScaleTransform.ScaleX = newScaleX;
            imageScaleTransform.ScaleY = newScaleY;

            await UpdateContextMenuState();

            UpdateCropModeInfo();
        }
        private void ResetZoom()
        {
            if (imageScaleTransform == null || imageTranslateTransform == null) throw new NullReferenceException();
            imageScaleTransform.ScaleX = 1.0;
            imageScaleTransform.ScaleY = 1.0;
        }
        private void ResetZoomToTrueResolution()
        {
            if (!isExplorationMode) EnterExplorationMode();

            if (ImageDisplay.Source is BitmapSource bitmap)
            {
                if (imageScaleTransform == null || imageTranslateTransform == null) throw new NullReferenceException();
                imageScaleTransform.ScaleX = 1.0 / ImageDisplay.ActualWidth * bitmap.PixelWidth;
                imageScaleTransform.ScaleY = 1.0 / ImageDisplay.ActualHeight * bitmap.PixelHeight;
            }
            //UpdateMargins();
            ClampTransformToIntuitiveBounds();
        }
        private void ResetPan()
        {
            StopPanning();
            if (imageScaleTransform == null || imageTranslateTransform == null) throw new NullReferenceException();
            imageTranslateTransform.X = 0;
            imageTranslateTransform.Y = 0;
        }
        private void ApplyComicModePan()
        {
            StopPanning();
            if (imageScaleTransform == null || imageTranslateTransform == null) throw new NullReferenceException();

            // slightly hacky but fine. We pan to a corner by setting transform to an extreme, then clamping.
            if (Cloudless.Properties.Settings.Default.ComicModeTopRight)
            {
                // pan to top-right
                imageTranslateTransform.X = -9999;
                imageTranslateTransform.Y = 9999;
            }
            else
            {
                // pan to top-left
                imageTranslateTransform.X = 9999;
                imageTranslateTransform.Y = 9999;
            }

            ClampTransformToIntuitiveBounds();
        }
        private void RotateImage90Degrees()
        {
            RotateImage(90);
        }

        private void RotateImage(double angle)
        {
            if (ImageDisplay.Source is not BitmapSource bitmapSource)
            {
                Message("No image is currently loaded for you to rotate.");
                return;
            }

            if (currentlyDisplayedImagePath?.ToLower().EndsWith(".gif") ?? false)
            {
                Message("This app does not support rotating GIFs.");
                return;
            }

            // Create a TransformedBitmap to apply the rotation
            TransformedBitmap rotatedBitmap = new TransformedBitmap();
            rotatedBitmap.BeginInit();
            rotatedBitmap.Source = bitmapSource;
            rotatedBitmap.Transform = new RotateTransform(angle);
            rotatedBitmap.EndInit();

            // Set the rotated image as the source
            ImageDisplay.Source = rotatedBitmap;
            ApplyDisplayMode();  // could add an option to also ResizeWindowToImage() when rotating, but realistically may be rarely desired
            // No need to reset explicitly when changing images, since Source is just reassigned.
        }
        private void ResizeWindowToRemoveBestFitBars()
        {
            if (isExplorationMode) ApplyDisplayMode();

            string displayMode = Cloudless.Properties.Settings.Default.DisplayMode;

            switch (displayMode)
            {
                case "BestFit":
                case "BestFitWithoutZooming":
                    break;
                default:
                    return;
            }

            var newHeight = ImageDisplay.Height;
            var newWidth = ImageDisplay.Width;

            if (displayMode.Equals("BestFit"))
            {
                if (ImageDisplay.Source is BitmapSource bitmap)
                {
                    double imageWidth = bitmap.PixelWidth;
                    double imageHeight = bitmap.PixelHeight;

                    bool windowIsMoreLandscapeThanImage = (this.Width / this.Height) > (imageWidth / imageHeight);

                    if (windowIsMoreLandscapeThanImage)
                    {
                        newWidth = imageWidth * (this.Height / imageHeight);
                    }
                    else
                    {
                        newHeight = imageHeight * (this.Width / imageWidth);
                    }
                }
            }

            // Center the window
            var top = this.Top + (this.Height - newHeight) / 2;
            var left = this.Left + (this.Width - newWidth) / 2;
            RepositionWindow(left, top);
            // Apply size changes
            ResizeWindow(newWidth, newHeight);

        }

        private void MaximizeVerticalDimension()
        {
            var wa = SystemParameters.WorkArea;
            RepositionWindow(this.Left, wa.Top);
            ResizeWindow(this.Width, wa.Height);
        }

        public void NextBackground()
        {
            string selectedBackground = Properties.Settings.Default.Background;
            string nextBackground;
            if (selectedBackground == "white")
            {
                nextBackground = "transparent";
            }
            else if (selectedBackground == "transparent")
            {
                nextBackground = "black";
            }
            else  // "black"
            {
                nextBackground = "white";
            }
            Properties.Settings.Default.Background = nextBackground;

            SetBackground();
        }

        private void UpdateCropModeInfo()
        {
            if (isCropMode)
            {
                cropModeStartingWindowHeight = this.ActualHeight;
                cropModeStartingWindowWidth = this.ActualWidth;
                cropModeStartingWindowTop = this.Top;
                cropModeStartingWindowLeft = this.Left;

                if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer videoPlayer)
                {
                    var videoPan = videoPlayer.GetVideoPan();
                    cropModeStartingVideoPanX = videoPan.Item1;
                    cropModeStartingVideoPanY = videoPan.Item2;
                    Point videoCenter = GetVideoHostScreenCenter();
                    cropModeStartingVideoCenterX = videoCenter.X;
                    cropModeStartingVideoCenterY = videoCenter.Y;
                }
                else if (imageTranslateTransform != null)
                {
                    cropModeStartingImagePosX = imageTranslateTransform.X;
                    cropModeStartingImagePosY = imageTranslateTransform.Y;
                }
            }
        }

        bool _currentImageEverCropped = false;
        private async Task ToggleCropMode(bool? setTo = null, bool silent = false)
        {
            if ((setTo == true || (setTo == null && isCropMode == false)) && !_currentImageEverCropped && !isExplorationMode)
            {
                EnterExplorationMode(silent: true, simulateZoomlessBestFit: true);  // without this, we get an odd bug where the image display changes weirdly, if cropping prior to pan/zoom, permanently until loading new image.
                _currentImageEverCropped = true;
            }

            if (setTo.HasValue)
            {
                if (setTo == isCropMode)
                    return;
                isCropMode = setTo.Value;
            }
            else
                isCropMode = !isCropMode;

            if (isCropMode && ImageDisplay.Source is BitmapSource)
            {
                UpdateLayout();
                if (ImageDisplay.ActualWidth > 0 && ImageDisplay.ActualHeight > 0)
                {
                    ImageDisplay.Width = ImageDisplay.ActualWidth;
                    ImageDisplay.Height = ImageDisplay.ActualHeight;
                }
            }

            if (!isCropMode && isDrawingSelection)
                ExitSelectionMode(silent: true);

            SetWindowCropMode(isCropMode);

            if (isCropMode)
            {
                _hasCroppedViewport = false;
                UpdateCropModeInfo();
            }
            else if (ImageDisplay.Source is BitmapSource || VideoHost.Content is Cloudless.PluginBase.IVideoPlayer)
            {
                _hasCroppedViewport = true;
            }

            if (isCropMode && !silent)
            {
                UpdateBorderColor();
                UpdateLayout();
                VideoHost.UpdateLayout();
            }

            if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer videoPlayer)
                videoPlayer.SetVideoCropMode(isCropMode);

            if (!isCropMode && !silent)
            {
                UpdateBorderColor();
                UpdateLayout();
            }

            UpdateCropModeInfo();

            if (!silent)
            {
                string message = isCropMode ? "Entered Cropping Mode" : "Exited Cropping Mode";
                Message(message);
            }
        }

        private void UpdateBorderColor()
        {
            BorderBrush = null;
            BorderThickness = new Thickness(0);

            bool useBorder = Cloudless.Properties.Settings.Default.BorderOnMainWindow;
            if (useBorder)
            {
                MainBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Black);
                MainBorder.BorderThickness = new Thickness(2);
            }
            else
            {
                MainBorder.BorderBrush = null;
                MainBorder.BorderThickness = new Thickness(0);
            }
        }

        public void RevealDirectoryInExplorer(string path)
        {
            try
            {
                // Validate that the file path exists
                if (!Directory.Exists(path))
                {
                    Message($"Directory {path} does not exist");
                    return;
                }

                // Use Process.Start to reveal the file in File Explorer
                string argument = $"\"{path}\"";
                Process.Start(new ProcessStartInfo("explorer.exe", argument)
                {
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                // Handle unexpected errors
                Message($"An error occurred while revealing directory {path}: {ex.Message}");
            }
        }

        public void RevealImageInExplorer(string imagePath)
        {
            try
            {
                if (string.IsNullOrEmpty(imagePath))
                {
                    Message("Cannot reveal image in Explorer: image path is empty.");
                    return;
                }

                if (!File.Exists(imagePath))
                {
                    Message("File does not exist: " + imagePath);
                    return;
                }

                string argument = $"/select,\"{imagePath}\"";
                Process.Start(new ProcessStartInfo("explorer.exe", argument)
                {
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Message($"An error occurred while revealing image: {ex.Message}");
            }
        }

        private void ToggleComicMode()
        {
            if (!isComicMode)
            {
                if (!isExplorationMode)
                    EnterExplorationMode(silent: true);
                isComicMode = true;
                Message("Entered Comic Mode");
            }
            else
            {
                isComicMode = false;
                Message("Exited Comic Mode");
            }
        }

        private VideoControlsWindow? _videoControlsWindow;
        private bool _videoControlsVisible = false;
        private Point _lastVideoControlsMonitorPosition;
        private bool _hasLastVideoControlsMonitorPosition;

        public void InitializeVideoControls()
        {
            try
            {
                _videoControlsWindow = new VideoControlsWindow();
                _videoControlsWindow.AttachToOwner(this);
                _videoControlsWindow.Hide(); // Hidden by default
            }
            catch (Exception ex)
            {
                // This occurs when the user opens a workspace file directly from Windows File Explorer,
                // probably happening on a window used only for startup.
                Message($"Failed to initialize video controls: {ex.Message}");
            }
        }

        public void ToggleVideoControlsVisibility()
        {
            if (VideoHost.Content is not Cloudless.PluginBase.IVideoPlayer)
            {
                HideVideoControlsForMediaChange();
                return;
            }

            _videoControlsVisible = !_videoControlsVisible;

            if (_videoControlsVisible)
            {
                _videoControlsWindow?.Show();
                _videoControlsWindow?.AlignToOwner();
                _videoControlsWindow?.EnsureZOrderAboveOwner();

                UpdateVideoControls();
                _videoControlsWindow?.StartPositionUpdates();

                // Hook into the video player's time changed event if available
                AttachToVideoPlayerEvents();

                ShowCursorIfHidden();

                // Only attach auto-hide logic if NOT in manual mode
                if (!Cloudless.Properties.Settings.Default.UseManualVideoControls)
                {
                    if (_videoControlsWindow != null)
                    {
                        _videoControlsWindow.MouseEnter += VideoControlsWindow_MouseEnter;
                        _videoControlsWindow.MouseLeave += VideoControlsWindow_MouseLeave;
                    }
                    _videoControlsMonitorTimer?.Start();
                }
            }
            else
            {
                _videoControlsWindow?.StopPositionUpdates();
                _videoControlsWindow?.Hide();
                DetachFromVideoPlayerEvents();

                // Detach auto-hide handlers if they were attached
                if (_videoControlsWindow != null)
                {
                    _videoControlsWindow.MouseEnter -= VideoControlsWindow_MouseEnter;
                    _videoControlsWindow.MouseLeave -= VideoControlsWindow_MouseLeave;
                }
                if (Cloudless.Properties.Settings.Default.UseManualVideoControls)
                    _videoControlsMonitorTimer?.Stop();

                // Restart cursor hide timer when controls are hidden
                if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer && Cloudless.Properties.Settings.Default.UseManualVideoControls)
                {
                    _cursorIdleTimer?.Stop();
                    if (_cursorIdleTimer != null)
                        _cursorIdleTimer.Interval = TimeSpan.FromMilliseconds(CursorHideDelayMs);
                    _cursorIdleTimer?.Start();
                }
            }
        }

        public void InitializeAutoVideoControls()
        {
            _videoControlsIdleTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _videoControlsIdleTimer.Tick += (s, e) =>
            {
                if (_videoControlsWindow?.IsLoopModeDropDownOpen == true)
                    return;

                HideVideoControlsAuto();
                _videoControlsIdleTimer.Stop();
            };

            _videoControlsMonitorTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _videoControlsMonitorTimer.Tick += (s, e) =>
            {
                if (VideoHost.Content is not IVideoPlayer ||
                    Cloudless.Properties.Settings.Default.UseManualVideoControls)
                {
                    _videoControlsMonitorTimer.Stop();
                    _hasLastVideoControlsMonitorPosition = false;
                    return;
                }

                if (_videoControlsWindow != null)
                    _videoControlsVisible = _videoControlsWindow.IsVisible;

                if (!GetCursorPos(out POINT cursor))
                    return;

                Point currentPosition = new(cursor.X, cursor.Y);
                bool moved = _hasLastVideoControlsMonitorPosition && currentPosition != _lastVideoControlsMonitorPosition;
                _lastVideoControlsMonitorPosition = currentPosition;
                _hasLastVideoControlsMonitorPosition = true;

                IntPtr hwndUnder = WindowFromPoint(cursor);
                if (hwndUnder == IntPtr.Zero)
                    return;

                IntPtr root = GetAncestor(hwndUnder, 2); // GA_ROOT
                IntPtr ownerHwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                IntPtr controlsHwnd = (_videoControlsWindow != null) ? new System.Windows.Interop.WindowInteropHelper(_videoControlsWindow).Handle : IntPtr.Zero;

                if (_videoControlsVisible)
                {
                    if (root == ownerHwnd)
                        _videoControlsWindow?.EnsureZOrderAboveOwner();
                    else if (root != controlsHwnd)
                        HideVideoControlsAuto();
                    return;
                }

                if (moved && root == ownerHwnd && DateTime.UtcNow >= _videoControlsSuppressUntil)
                {
                    ShowVideoControlsAuto();
                    _videoControlsIdleTimer?.Stop();
                    _videoControlsIdleTimer?.Start();
                }
            };
        }

        public void ShowVideoControlsAuto(bool force = false)
        {
            if (!force && DateTime.UtcNow < _videoControlsSuppressUntil)
                return;

            // Respect user preference: if manual-only mode is enabled, do not auto-show.
            if (Cloudless.Properties.Settings.Default.UseManualVideoControls)
                return;

            if (VideoHost.Content is not Cloudless.PluginBase.IVideoPlayer)
            {
                HideVideoControlsForMediaChange();
                return;
            }

            _videoControlsMonitorTimer?.Start();

            if (_videoControlsWindow == null)
                InitializeVideoControls();

            if (!_videoControlsVisible)
            {
                _videoControlsVisible = true;
                _videoControlsWindow?.Show();
                _videoControlsWindow?.AlignToOwner();
                _videoControlsWindow?.EnsureZOrderAboveOwner();
                UpdateVideoControls();
                _videoControlsWindow?.StartPositionUpdates();
                AttachToVideoPlayerEvents();
                ShowCursorIfHidden();

                if (!Cloudless.Properties.Settings.Default.UseManualVideoControls)
                {
                    if (_videoControlsWindow != null)
                    {
                        _videoControlsWindow.MouseEnter += VideoControlsWindow_MouseEnter;
                        _videoControlsWindow.MouseLeave += VideoControlsWindow_MouseLeave;
                    }
                    _videoControlsMonitorTimer?.Start();
                }
            }
        }

        public void HideVideoControlsAuto()
        {
            if (!_videoControlsVisible) return;
            if (_videoControlsWindow?.IsLoopModeDropDownOpen == true) return;
            // If user prefers manual-only controls, do not auto-hide
            if (Cloudless.Properties.Settings.Default.UseManualVideoControls)
                return;
            // Suppress immediate auto-show to avoid flicker when hiding/revealing rapidly
            _videoControlsSuppressUntil = DateTime.UtcNow.AddMilliseconds(50);
            // Detach handlers
                if (_videoControlsWindow != null)
                {
                    _videoControlsWindow.MouseEnter -= VideoControlsWindow_MouseEnter;
                    _videoControlsWindow.MouseLeave -= VideoControlsWindow_MouseLeave;
                }
            _cursorIdleTimer?.Stop();

            _videoControlsWindow?.StopPositionUpdates();
            _videoControlsWindow?.Hide();
            _videoControlsVisible = false;

            if (!SlideshowManager.UseTriggers)
            {
                DetachFromVideoPlayerEvents();
            }

            // Start cursor hide timer when controls are hidden
            if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer)
            {
                _cursorIdleTimer?.Start();
            }
        }

        private void HideVideoControlsForMediaChange()
        {
            _videoControlsIdleTimer?.Stop();
            _videoControlsMonitorTimer?.Stop();
            _hasLastVideoControlsMonitorPosition = false;
            _cursorIdleTimer?.Stop();
            _videoControlsVisible = false;

            if (_videoControlsWindow != null)
            {
                _videoControlsWindow.MouseEnter -= VideoControlsWindow_MouseEnter;
                _videoControlsWindow.MouseLeave -= VideoControlsWindow_MouseLeave;
                _videoControlsWindow.StopPositionUpdates();
                _videoControlsWindow.Hide();
            }

            ShowCursorIfHidden();
        }

        private void VideoControlsWindow_MouseEnter(object? sender, System.Windows.Input.MouseEventArgs e)
        {
            _videoControlsIdleTimer?.Stop();
            ShowVideoControlsAuto(force: true);
            ShowCursorIfHidden();
        }

        private void VideoControlsWindow_MouseLeave(object? sender, System.Windows.Input.MouseEventArgs e)
        {
            // If cursor is outside both the owner window and the controls window, hide immediately.
            _videoControlsIdleTimer?.Stop();
            if (!GetCursorPos(out POINT cursor))
            {
                HideVideoControlsAuto();
                return;
            }

            IntPtr hwndUnder = WindowFromPoint(cursor);
            if (hwndUnder == IntPtr.Zero)
            {
                HideVideoControlsAuto();
                return;
            }

            IntPtr root = GetAncestor(hwndUnder, 2); // GA_ROOT
            IntPtr ownerHwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            IntPtr controlsHwnd = (_videoControlsWindow != null) ? new System.Windows.Interop.WindowInteropHelper(_videoControlsWindow).Handle : IntPtr.Zero;

            if (root == ownerHwnd || root == controlsHwnd)
            {
                _videoControlsIdleTimer?.Start();
            }
            else
            {
                HideVideoControlsAuto();
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT pt);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        private void AttachToVideoPlayerEvents()
        {
            if (VideoHost.Content is IVideoPlayer videoPlayer)
            {
                videoPlayer.TimeChanged += VideoPlayer_TimeChanged;
            }
        }

        // TODO remove if not needed
        private void DetachFromVideoPlayerEvents()
        {
            //if (VideoHost.Content is IVideoPlayer videoPlayer)
            //{
            //    videoPlayer.TimeChanged -= VideoPlayer_TimeChanged;
            //}
        }

        private void VideoPlayer_TimeChanged(object? sender, VideoTimeChangedEventArgs e)
        {


            if (_videoControlsWindow == null)
                return;

            var videoPlayer = VideoHost.Content as IVideoPlayer;
            if (videoPlayer == null)
                return;



            _videoControlsWindow.OnVideoTimeChanged(e, videoPlayer);
        }

        private void UpdateVideoControls()
        {
            if (_videoControlsWindow == null) return;

            var videoPlayer = VideoHost.Content as IVideoPlayer;
            if (videoPlayer != null)
            {
                _videoControlsWindow.UpdateSeekingBar(videoPlayer);
            }
        }

        public void ResetCustomVideoLoop()
        {
            this._videoLoopStart = null;
            this._videoLoopEnd = null;

            _videoControlsWindow?.UpdateLoopMarkers(clear: true);

            if (VideoHost.Content is not IVideoPlayer vp)
                return;

            vp.SetLoopRange(TimeSpan.Zero, null);
            ApplyVideoStopAtEnd(vp);
        }

        private void InitializeCursorAutoHide()
        {
            _cursorIdleTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(CursorHideDelayMs) };
            _cursorIdleTimer.Tick += (s, e) =>
            {
                HideCursorIfVideoPlaying();
                _cursorIdleTimer.Stop();
            };
        }

        private void InitializeCursorAutoHideForVideo()
        {
            if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer)
            {
                _cursorIdleTimer?.Stop();
                if (_cursorIdleTimer != null)
                    _cursorIdleTimer.Interval = TimeSpan.FromMilliseconds(CursorHideDelayMs);
                _cursorIdleTimer?.Start();
            }
        }

        private void HideCursorIfVideoPlaying()
        {
            if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Spotlight)
                return;

            // Only hide cursor if:
            // 1. A video is currently playing
            // 2. The cursor is over the main window (not the controls)
            // 3. The cursor is not already hidden
            if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer)
            {
                if (!_cursorIsHidden)
                {
                    // Check if cursor is over the main window but not over video controls
                    if (GetCursorPos(out POINT cursor))
                    {
                        IntPtr hwndUnder = WindowFromPoint(cursor);
                        IntPtr root = GetAncestor(hwndUnder, 2); // GA_ROOT
                        IntPtr ownerHwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                        IntPtr controlsHwnd = (_videoControlsWindow != null) ? new System.Windows.Interop.WindowInteropHelper(_videoControlsWindow).Handle : IntPtr.Zero;

                        // Hide cursor only if it's over the main window, not the controls
                        if (root == ownerHwnd && root != controlsHwnd)
                        {
                            this.Cursor = Cursors.None;
                            _cursorIsHidden = true;
                        }
                    }
                }
            }
        }

        private void ShowCursorIfHidden()
        {
            if (MouseModeRadialManager.IsActiveFor(this))
            {
                Cursor = Cursors.None;
                return;
            }

            if (_cursorIsHidden)
            {
                _cursorIsHidden = false;
                if (GlobalMouseModeManager.CurrentMode == CloudlessMouseMode.Normal)
                    Cursor = Cursors.Arrow;
                else
                    ApplyGlobalMouseModeCursor(GlobalMouseModeManager.CurrentMode);
            }

            // Reset the idle timer when there's activity during video playback
            if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer)
            {
                _cursorIdleTimer?.Stop();
                if (_cursorIdleTimer != null)
                    _cursorIdleTimer.Interval = TimeSpan.FromMilliseconds(CursorHideDelayMs);
                _cursorIdleTimer?.Start();
            }
        }
        public void CleanupVideoControls()
        {
            if (_videoControlsWindow != null)
            {
                _videoControlsWindow.StopPositionUpdates();
                _videoControlsWindow.DetachFromOwner();
                _videoControlsWindow.Close();
                _videoControlsWindow = null;
            }

            // Ensure cursor is shown when cleaning up video
            _cursorIdleTimer?.Stop();
            ShowCursorIfHidden();
        }

        public bool SendWindowToBackInProgress = false;
        public void SendWindowToBack()
        {
            if (LayoutLocked)
            {
                NotifyLayoutLockRestriction();
                return;
            }

            SendWindowToBackInProgress = true;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            // SWP_NOACTIVATE is removed here because we WANT it to handle the focus change 
            // but drop its physical visual layer to the bottom.
            SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
            SendWindowToBackInProgress = false;
        }

        private void MainWindow_Activated(object? sender, EventArgs e)
        {
            if (Bottommost && !LayoutLocked)
                SendWindowToBack();

            if (LayoutLocked)
                RestoreLockedWindowZOrder(this);

            if (overlayWindow?.IsVisible == true)
                overlayWindow.EnsureZOrderAboveOwner(this);

            // Ensure video controls window stays on top if it's currently visible
            if (_videoControlsVisible && _videoControlsWindow != null)
            {
                _videoControlsWindow.EnsureZOrderAboveOwner();
            }
        }

        /// <summary>
        /// Move the window by the specified integer deltas (device-independent pixels).
        /// </summary>
        /// <param name="dx">Delta X in device-independent pixels (positive moves right)</param>
        /// <param name="dy">Delta Y in device-independent pixels (positive moves down)</param>
        private void NudgeWindow(int dx, int dy)
        {
            // Use RepositionWindow so behavior (clamping/snap/etc.) is consistent with other moves
            double newLeft = this.Left + dx;
            double newTop = this.Top + dy;
            RepositionWindow(newLeft, newTop);
        }

        internal static void ApplyLayoutLockState(bool isLocked)
        {
            LayoutLocked = isLocked;
            if (Application.Current != null)
            {
                foreach (MainWindow window in Application.Current.Windows.OfType<MainWindow>())
                    window.ResizeMode = isLocked && window.WindowState != WindowState.Maximized
                        ? ResizeMode.NoResize
                        : ResizeMode.CanResize;
            }

            if (isLocked)
                CaptureLockedWindowZOrder();
            else
                LockedWindowZOrder.Clear();
        }

        private static void CaptureLockedWindowZOrder()
        {
            LockedWindowZOrder.Clear();
            if (Application.Current == null)
                return;

            Dictionary<IntPtr, int> zOrder = GetZOrderForCurrentProcessWindows();
            foreach (MainWindow window in Application.Current.Windows.OfType<MainWindow>()
                         .Select(window => (Window: window, Handle: new WindowInteropHelper(window).Handle))
                         .Where(item => item.Handle != IntPtr.Zero && zOrder.ContainsKey(item.Handle))
                         .OrderBy(item => zOrder[item.Handle])
                         .Select(item => item.Window))
            {
                LockedWindowZOrder.Add(new WeakReference<MainWindow>(window));
            }
        }

        private static void RestoreLockedWindowZOrder(MainWindow activatedWindow)
        {
            LockedWindowZOrder.RemoveAll(reference => !reference.TryGetTarget(out _));
            List<MainWindow> orderedWindows = LockedWindowZOrder
                .Select(reference => reference.TryGetTarget(out MainWindow? window) ? window : null)
                .Where(window => window != null)
                .Cast<MainWindow>()
                .ToList();

            int currentIndex = orderedWindows.IndexOf(activatedWindow);
            if (currentIndex < 0)
            {
                CaptureLockedWindowZOrder();
                return;
            }

            IntPtr windowHandle = new WindowInteropHelper(activatedWindow).Handle;
            if (windowHandle == IntPtr.Zero)
                return;

            MainWindow? precedingWindow = orderedWindows
                .Take(currentIndex)
                .LastOrDefault(window => window.Topmost == activatedWindow.Topmost);
            if (precedingWindow != null)
            {
                IntPtr precedingHandle = new WindowInteropHelper(precedingWindow).Handle;
                if (precedingHandle != IntPtr.Zero)
                    SetWindowPos(windowHandle, precedingHandle, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
                return;
            }

            SetWindowPos(windowHandle, IntPtr.Zero, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
        }

        private static void RemoveFromLockedWindowZOrder(MainWindow window)
        {
            LockedWindowZOrder.RemoveAll(reference =>
                !reference.TryGetTarget(out MainWindow? target) || ReferenceEquals(target, window));
        }

        // Native structures for Monitor info
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork; // This is the "Working Area" (no taskbar)
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    }
}
