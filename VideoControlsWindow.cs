using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Cloudless.PluginBase;

namespace Cloudless
{
    public partial class VideoControlsWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;

        private MainWindow? _ownerWindow;
        private bool _isUserSeeking = false;
        private bool _wasPlayingBeforeSeek = false;
        private long _cachedDurationMs = -1;
        private DispatcherTimer? _positionTimer;
        private long _latestVlcPositionMs = 0;
        private long _latestVlcEventTickMs = 0;
        private double _seekDragThumbHalfWidth = 0.0;
        //private long _previousVlcPositionMs = 0;
        //private long _previousVlcEventTickMs = 0;
        private long _lastAppliedPositionMs = 0;
        private Cloudless.PluginBase.IVideoPlayer? _subscribedPlayer;
        private bool _isUserAdjustingVolume = false;
        private double _volumeDragThumbHalfWidth = 0.0;
        private DispatcherTimer? _zOrderRestoreTimer;
        private DispatcherTimer? _liveSeekTimer;
        private double _pendingSeekPositionMs;
        private double? _lastLiveSeekPositionMs;
        // Track the previous position to detect rising-edge (when video enters end zone)
        private long _previousTriggerDetectionPositionMs = -1;
        private const long TRIGGER_END_THRESHOLD_MS = 50;

        public VideoControlsWindow()
        {
            InitializeComponent();
            SecondaryWindowOpacity.Apply(this);
            VolumeSlider.SizeChanged += VolumeSlider_SizeChanged;
            Loaded += (_, _) => UpdateVolumeLimit();

            // Set initial dimensions
            Width = 832;
            // Increase height to ensure controls (button and slider thumb) are not clipped at the bottom
            Height = 120;
            ShowInTaskbar = false;

            SourceInitialized += VideoControlsWindow_SourceInitialized;

            // Set up event handlers
            SeekingSlider.PreviewMouseMove += SeekingSlider_PreviewMouseMove;

            _liveSeekTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(50)
            };
            _liveSeekTimer.Tick += LiveSeekTimer_Tick;
            Closed += (_, _) => StopLiveSeekTimer();

            InitializePositionTimer();
        }

        public bool IsLoopModeDropDownOpen => LoopModeComboBox.IsDropDownOpen;

        private void LoopModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_ownerWindow == null || LoopModeComboBox?.SelectedItem is not ComboBoxItem selectedItem)
                return;

            var mode = selectedItem.Tag?.ToString() == nameof(VideoLoopMode.Stop)
                ? VideoLoopMode.Stop
                : selectedItem.Tag?.ToString() == nameof(VideoLoopMode.ContinueAlong)
                    ? VideoLoopMode.ContinueAlong
                    : VideoLoopMode.Loop;
            _ownerWindow.SetVideoLoopMode(mode);
        }

        private void VideoControlsWindow_SourceInitialized(object? sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            exStyle = (exStyle | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
        }

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private void EnsureSubscribedToPlayer(IVideoPlayer player)
        {
            if (player == null) return;
            if (_subscribedPlayer == player) return;
            UnsubscribeFromPlayer();
            _subscribedPlayer = player;
            _subscribedPlayer.TimeChanged += Player_TimeChanged_Local;
        }

        private void UnsubscribeFromPlayer()
        {
            if (_subscribedPlayer != null)
            {
                _subscribedPlayer.TimeChanged -= Player_TimeChanged_Local;
                _subscribedPlayer = null;
            }
        }

        // Local handler attached directly to the IVideoPlayer.TimeChanged event.
        // Runs on the VLC thread; only stores atomic sample data and does minimal logging.
        private void Player_TimeChanged_Local(object? sender, VideoTimeChangedEventArgs e)
        {
            //try
            //{
                var player = sender as IVideoPlayer;
                if (player == null) return;
                long durationMs = (long)player.GetDuration().TotalMilliseconds;
                if (durationMs <= 0) return;
                long pos = Math.Min(e.TimeMilliseconds, durationMs);
                Interlocked.Exchange(ref _latestVlcPositionMs, pos);
                Interlocked.Exchange(ref _latestVlcEventTickMs, Environment.TickCount64);
            //}
            //catch { }
        }

        private void InitializePositionTimer()
        {
            _positionTimer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _positionTimer.Tick += PositionTimer_Tick;
        }

        public void StartPositionUpdates()
        {
            if (_positionTimer != null && !_positionTimer.IsEnabled)
            {
                _positionTimer.Start();
                RefreshFromVideoPlayer();
            }
        }

        public void StopPositionUpdates()
        {
            _positionTimer?.Stop();
        }

        private void PositionTimer_Tick(object? sender, EventArgs e)
        {
            if (_isUserSeeking)
                return;

            RefreshFromVideoPlayer();
        }

        private void RefreshFromVideoPlayer()
        {
            if (_isUserSeeking || _ownerWindow == null)
                return;

            var videoPlayer = _ownerWindow.VideoHost.Content as IVideoPlayer;
            if (videoPlayer == null)
                return;

            ApplyLatestPosition(videoPlayer);
            RefreshVolumeFromPlayer(videoPlayer);
            RefreshPlaybackState(videoPlayer);
            try
            {
                // If this window was marked waiting but playback has resumed or user has moved away from the
                // configured loop start via seeking, clear the waiting state so UI updates correctly.
                if (_ownerWindow != null && _ownerWindow.VideoSyncWaiting)
                {
                    bool playing = !videoPlayer.IsPaused();
                    long posMs = (long)videoPlayer.GetPosition().TotalMilliseconds;

                    // Determine threshold relative to loop start if present. If a custom loop start is set,
                    // being paused at that start should still be considered "waiting". Only if the position
                    // moves past a small grace window beyond the loop start should we clear waiting.
                    long loopStartMs = 0;
                    bool hasLoopStart = false;
                    try { hasLoopStart = _ownerWindow.VideoLoopStart.HasValue; } catch { hasLoopStart = false; }
                    if (hasLoopStart)
                    {
                        try { loopStartMs = (long)_ownerWindow.VideoLoopStart.Value.TotalMilliseconds; } catch { loopStartMs = 0; }
                    }

                    bool movedOffStart;
                    const long graceMs = 250;
                    if (hasLoopStart)
                    {
                        movedOffStart = posMs > (loopStartMs + graceMs);
                    }
                    else
                    {
                        movedOffStart = posMs > graceMs;
                    }

                    if (playing || movedOffStart)
                    {
                        _ownerWindow.NotifySyncWaiting(false);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"RefreshFromVideoPlayer sync-clear error: {ex.Message}");
                throw;
            }
            UpdateSyncIndicator();
            UpdateTriggerIndicator();
            UpdateNoAudioIndicator(videoPlayer);
        }

        private void RefreshPlaybackState(IVideoPlayer videoPlayer, bool? setTo = null)
        {
            try
            {
                bool paused = setTo != null ? setTo.Value : videoPlayer.IsPaused();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (PlayPauseButton != null)
                        {
                            // When paused, the action should be "Play"; when playing, action is "Pause"
                            PlayPauseButton.Content = paused ? "Play" : "Pause";
                        }
                    }
                    catch { }
                }));
            }
            catch { }
        }

        private void UpdateSyncIndicator()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_ownerWindow == null || SyncIndicator == null)
                    return;

                bool synced = false;
                bool waiting = false;
                synced = _ownerWindow.VideoIsSynced; 
                waiting = _ownerWindow.VideoSyncWaiting;

                if (!synced)
                {
                    SyncIndicator.Text = "";
                    SyncIndicator.Visibility = Visibility.Collapsed;
                }
                else
                {
                    SyncIndicator.Visibility = Visibility.Visible;
                    if (waiting)
                    {
                        SyncIndicator.Text = "S⏳";
                        SyncIndicator.SetResourceReference(TextBlock.ForegroundProperty, "SyncWaitingIndicatorBrush");
                        SyncIndicator.ToolTip = "Synced: waiting for other videos";
                    }
                    else
                    {
                        SyncIndicator.Text = "S";
                        SyncIndicator.SetResourceReference(TextBlock.ForegroundProperty, "SyncIndicatorBrush");
                        SyncIndicator.ToolTip = "Synced";
                    }
                }
            }));
        }

        private void UpdateTriggerIndicator()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_ownerWindow == null || TriggerIndicator == null)
                    return;

                // Get the trigger count and current hit count from the owner window
                int triggerCount = _ownerWindow.GetSlideshowTriggerCount();
                int hitCount = _ownerWindow.GetSlideshowTriggerHitCount();

                if (triggerCount <= 0)
                {
                    TriggerIndicator.Text = "";
                    TriggerIndicator.Visibility = Visibility.Collapsed;
                }
                else
                {
                    TriggerIndicator.Visibility = Visibility.Visible;
                    TriggerIndicator.Text = $"T: {hitCount}/{triggerCount}";
                    TriggerIndicator.ToolTip = $"Trigger: {hitCount}/{triggerCount} hits";
                }
            }));
        }

        private void UpdateNoAudioIndicator(IVideoPlayer videoPlayer)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (NoAudioIndicator == null || videoPlayer == null)
                    return;

                bool hasAudio = videoPlayer.HasAudio();
                if (hasAudio)
                {
                    NoAudioIndicator.Text = "";
                    NoAudioIndicator.Visibility = Visibility.Collapsed;
                }
                else
                {
                    NoAudioIndicator.Visibility = Visibility.Visible;
                    NoAudioIndicator.Text = "🔇";
                    NoAudioIndicator.ToolTip = "No audio track";
                }
            }));
        }

        /// <summary>
        /// Reset the trigger end detection state. Called when trigger is reset or page is revealed.
        /// This ensures we can properly count the next video end as a new completion.
        /// </summary>
        public void ResetTriggerEndDetectionTimer()
        {
            _previousTriggerDetectionPositionMs = -1;
        }

        private void RefreshVolumeFromPlayer(IVideoPlayer videoPlayer)
        {
            try
            {
                double rawVolume = videoPlayer.GetVolume();
                double vol = MainWindow.ClampVideoVolume(rawVolume);
                if (rawVolume != vol)
                    _ownerWindow?.SetVideoVolume(videoPlayer, vol);

                // If user is actively dragging the volume control, do not override their input
                if (_isUserAdjustingVolume) return;

                bool muted = videoPlayer.IsMuted();

                // Update UI on dispatcher (should already be on UI thread for timer but ensure safety)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        UpdateVolumeLimit();
                        VolumeSlider.Value = MainWindow.ClampVideoVolume(vol);
                        VolumePercentText.Text = $"{(int)Math.Round(VolumeSlider.Value)}%";
                        // Show action label: when currently muted, button should offer to "Unmute" and vice versa
                        // Update button label text to reflect the action it will perform
                        if (MuteButton != null)
                        {
                            MuteButton.Content = muted ? "Unmute" : "Mute";
                        }
                        // Update volume slider thumb appearance to reflect mute state
                        UpdateVolumeSilderThumbStyle(muted);
                    }
                    catch { }
                }));
            }
            catch { }
        }

        private void UpdateVolumeSilderThumbStyle(bool isMuted)
        {
            if (VolumeSlider == null) return;

            // Get the thumb from the slider's template
            var thumb = GetThumbFromSlider(VolumeSlider);
            if (thumb == null) return;

            if (isMuted)
            {
                // Apply the muted thumb style (red X)
                thumb.Style = (Style)FindResource("VolumeSliderMutedThumbStyle");
            }
            else
            {
                // Apply the normal thumb style (circle)
                thumb.Style = (Style)FindResource("SliderThumbStyle");
            }
        }

        private Thumb? GetThumbFromSlider(Slider slider)
        {
            if (slider.Template == null) return null;

            // Get the track from the slider template
            var track = slider.Template.FindName("PART_Track", slider) as Track;
            if (track == null) return null;

            // Get the thumb from the track
            return track.Thumb as Thumb;
        }

        private void ApplyLatestPosition(IVideoPlayer videoPlayer)
        {
            long durationMs = (long)videoPlayer.GetDuration().TotalMilliseconds;
            if (durationMs > 0)
            {
                if (_cachedDurationMs != durationMs)
                {
                    _cachedDurationMs = durationMs;
                    SeekingSlider.Maximum = durationMs;
                    DurationText.Text = FormatTime(TimeSpan.FromMilliseconds(durationMs));
                }

                // Read the latest VLC-reported position/timestamp atomically
                long latestPos = Interlocked.Read(ref _latestVlcPositionMs);
                long latestTick = Interlocked.Read(ref _latestVlcEventTickMs);

                long positionMs;
                // If player is paused, prefer the player's current position (SeekTo updates this immediately).
                // Relying on the last sampled TimeChanged value when paused can be stale because TimeChanged
                // events may stop while paused. Use GetPosition() to reflect manual seeks instantly.
                if (videoPlayer.IsPaused())
                {
                    positionMs = (long)videoPlayer.GetPosition().TotalMilliseconds;
                }
                else if (latestPos > 0 && latestTick > 0)
                {
                    // Only extrapolate from the latest sample if it's recent; otherwise rely on GetPosition()
                    long now = Environment.TickCount64;
                    long age = now - latestTick;
                    const long maxSampleAgeMs = 500; // if sample older than this, don't extrapolate
                    if (age <= maxSampleAgeMs)
                    {
                        long delta = age;
                        positionMs = (long)Math.Min(latestPos + delta, durationMs);
                    }
                    else
                    {
                        positionMs = (long)videoPlayer.GetPosition().TotalMilliseconds;
                    }
                }
                else
                {
                    positionMs = (long)videoPlayer.GetPosition().TotalMilliseconds;
                }

                if (positionMs != _lastAppliedPositionMs)
                {
                    _lastAppliedPositionMs = positionMs;
                    SeekingSlider.Value = (int)Math.Min(positionMs, durationMs);
                    CurrentTimeText.Text = FormatTime(TimeSpan.FromMilliseconds(positionMs));
                    UpdateLoopMarkers();
                }
            }
        }

        public void UpdateLoopMarkers(bool clear = false)
        {
            if (clear)
            {
                if (StartMarker != null)
                    StartMarker.Visibility = Visibility.Collapsed;
                // Try to collapse trigger marker if present in XAML namescope
                try
                {
                    var trg = MarkerCanvas?.FindName("TriggerMarker") as FrameworkElement;
                    if (trg != null)
                        trg.Visibility = Visibility.Collapsed;
                }
                catch { }
                if (EndMarker != null)
                    EndMarker.Visibility = Visibility.Collapsed;
                return;
            }

            if (_ownerWindow == null || MarkerCanvas == null)
                return;

            var videoPlayer = _ownerWindow.VideoHost.Content as IVideoPlayer;
            if (videoPlayer == null)
                return;

            double durationMs = Math.Max(1, videoPlayer.GetDuration().TotalMilliseconds);

            var start = _ownerWindow.VideoLoopStart;
            var end = _ownerWindow.VideoLoopEnd;

            var thumb = FindVisualChild<Thumb>(SeekingSlider);
            var track = FindVisualChild<Track>(SeekingSlider);
            double thumbWidth = thumb?.ActualWidth ?? 0.0;
            double usableWidth;
            if (track != null && track.ActualWidth > 0)
                usableWidth = Math.Max(1.0, track.ActualWidth - thumbWidth);
            else
                usableWidth = Math.Max(1.0, SeekingSlider.ActualWidth - thumbWidth);

            double thumbHalf = thumbWidth / 2.0;
            double rectHeight = StartMarker?.Height ?? 14;
            double top = Math.Max(0, (SeekingSlider.ActualHeight - rectHeight) / 2.0);

            void PositionMarker(FrameworkElement marker, TimeSpan? time, double verticalOffset = 0)
            {
                if (marker == null) return;
                if (time.HasValue && durationMs > 0)
                {
                    double ratio = time.Value.TotalMilliseconds / durationMs;
                    ratio = Math.Max(0, Math.Min(1, ratio));
                    double effectiveX = ratio * usableWidth;
                    double left = effectiveX + thumbHalf;
                    Canvas.SetLeft(marker, left - (marker.Width / 2.0));
                    Canvas.SetTop(marker, top + verticalOffset);
                    marker.Visibility = Visibility.Visible;
                }
                else
                {
                    marker.Visibility = Visibility.Collapsed;
                }
            }

            PositionMarker(StartMarker, start);

            TimeSpan? flagTime = _ownerWindow?.VideoFlag;
            var flag = MarkerCanvas?.FindName("FlagMarker") as FrameworkElement;
            if (flag != null)
                PositionMarker(flag, flagTime);

            // If this window's page is registered as a slideshow trigger, show the trigger marker.
            bool isRegisteredTrigger = false;
            try
            {
                if (_ownerWindow != null)
                    isRegisteredTrigger = SlideshowManager.AllPagesHaveTriggers(new System.Collections.Generic.List<int> { _ownerWindow.GetCurrentPageIndex() });
            }
            catch { }

            if (isRegisteredTrigger)
            {
                TimeSpan? triggerTime = end.HasValue ? end : TimeSpan.FromMilliseconds(durationMs);
                try
                {
                    var trg = MarkerCanvas?.FindName("TriggerMarker") as FrameworkElement;
                    if (trg != null)
                        PositionMarker(trg, triggerTime, -13); // move 13px higher
                }
                catch { }
            }
            else
            {
                try
                {
                    var trg = MarkerCanvas?.FindName("TriggerMarker") as FrameworkElement;
                    if (trg != null)
                        trg.Visibility = Visibility.Collapsed;
                }
                catch { }
            }

            PositionMarker(EndMarker, end);
        }

        public void AttachToOwner(MainWindow owner)
        {
            _ownerWindow = owner;
            UpdateLoopMode(owner.SelectedVideoLoopMode);
            UpdateVolumeLimit();
            // NOTE: Deliberately NOT setting this.Owner = owner to avoid WPF automatically bringing
            // the owner window to the foreground when this window is shown. Instead, we manage the
            // z-order relationship ourselves using SetWindowPos.

            // Subscribe to owner window changes to reposition
            owner.LocationChanged += Owner_LocationOrSizeChanged;
            owner.SizeChanged += Owner_LocationOrSizeChanged;
            owner.StateChanged += Owner_StateChanged;

            AlignToOwner();
            // Handle keyboard input so space toggles playback when focus is within this control
            this.PreviewKeyDown += VideoControlsWindow_PreviewKeyDown;
        }

        public void UpdateLoopMode(VideoLoopMode mode)
        {
            if (LoopModeComboBox != null)
                LoopModeComboBox.SelectedIndex = mode switch
                {
                    VideoLoopMode.Stop => 1,
                    VideoLoopMode.ContinueAlong => 2,
                    _ => 0
                };
        }

        public void UpdateVolumeLimit()
        {
            if (VolumeSlider == null)
                return;

            int maximumVolume = MainWindow.ConfiguredMaxVideoVolume;
            VolumeSlider.Maximum = maximumVolume;
            if (!_isUserAdjustingVolume)
            {
                VolumeSlider.Value = MainWindow.ClampVideoVolume(VolumeSlider.Value);
                VolumePercentText.Text = $"{(int)Math.Round(VolumeSlider.Value)}%";
            }

            Volume100PercentTick.Visibility = maximumVolume > 100 ? Visibility.Visible : Visibility.Collapsed;
            UpdateVolume100PercentTickPosition();
        }

        private void VolumeSlider_SizeChanged(object sender, SizeChangedEventArgs e) =>
            UpdateVolume100PercentTickPosition();

        private void UpdateVolume100PercentTickPosition()
        {
            if (VolumeSlider == null || Volume100PercentTick == null || VolumeSlider.Maximum <= 100)
                return;

            Track? track = FindVisualChild<Track>(VolumeSlider);
            Thumb? thumb = FindVisualChild<Thumb>(VolumeSlider);
            double thumbWidth = thumb?.ActualWidth ?? 0;
            double trackWidth = track?.ActualWidth ?? VolumeSlider.ActualWidth;
            double usableWidth = Math.Max(0, trackWidth - thumbWidth);
            double tickX = thumbWidth / 2 + usableWidth * (100 / VolumeSlider.Maximum);
            Canvas.SetLeft(Volume100PercentTick, tickX - Volume100PercentTick.Width / 2);
            Canvas.SetTop(Volume100PercentTick, (VolumeSlider.ActualHeight - Volume100PercentTick.Height) / 2 + 2);
        }

        public void DetachFromOwner()
        {
            if (_ownerWindow != null)
            {
                _ownerWindow.LocationChanged -= Owner_LocationOrSizeChanged;
                _ownerWindow.SizeChanged -= Owner_LocationOrSizeChanged;
                _ownerWindow.StateChanged -= Owner_StateChanged;
            }
            UnsubscribeFromPlayer();
            this.PreviewKeyDown -= VideoControlsWindow_PreviewKeyDown;
            _ownerWindow = null;
        }

        private void VideoControlsWindow_PreviewKeyDown(object? sender, System.Windows.Input.KeyEventArgs e)
        {
            // Forward all key input to the owner window so global hotkeys work even when this control is focused.
            
            if (_ownerWindow != null)
            {
                var ps = PresentationSource.FromVisual(_ownerWindow);
                var previewArgs = new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice, ps, Environment.TickCount, e.Key)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent
                };
                _ownerWindow.RaiseEvent(previewArgs);

                var keyArgs = new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice, ps, Environment.TickCount, e.Key)
                {
                    RoutedEvent = Keyboard.KeyDownEvent
                };
                _ownerWindow.RaiseEvent(keyArgs);

                // If owner handled the key, mark event handled here as well
                e.Handled = previewArgs.Handled || keyArgs.Handled;
                
            }
        }

        public void AlignToOwner()
        {
            if (_ownerWindow == null) 
                return;

            const double margin = 7;
            IntPtr ownerHandle = new WindowInteropHelper(_ownerWindow).Handle;
            if (!WindowPositioning.TryGetBounds(_ownerWindow, out Rect ownerBounds))
                return;

            double scale = WindowPositioning.GetDpiScale(ownerHandle);
            double marginPixels = margin * scale;
            double targetWidth;
            double left;
            double top;
            if (_ownerWindow.WindowState == WindowState.Maximized && GetMonitorWorkArea(ownerHandle) is RECT workArea)
            {
                targetWidth = Math.Max(200 * scale, workArea.Right - workArea.Left - marginPixels * 2);
                left = workArea.Left + marginPixels;
                top = workArea.Bottom - ActualHeight * scale - marginPixels;
            }
            else
            {
                targetWidth = Math.Max(200 * scale, ownerBounds.Width - marginPixels * 2);
                left = ownerBounds.Left + marginPixels;
                top = ownerBounds.Bottom - ActualHeight * scale - marginPixels;
            }

            double shadowOffset = 13 * scale;
            double height = Math.Max(ActualHeight, Height) * scale;
            WindowPositioning.SetPhysicalBounds(this, left - shadowOffset, top + shadowOffset,
                targetWidth + shadowOffset * 2, height);
        }

        private void Owner_LocationOrSizeChanged(object? sender, EventArgs e)
        {
            AlignToOwner();
        }

        private void Owner_StateChanged(object? sender, EventArgs e)
        {
            AlignToOwner();
        }

        public void UpdateSeekingBar(IVideoPlayer videoPlayer)
        {
            if (videoPlayer == null) return;

            // Ensure we are subscribed to the player's TimeChanged events so we get raw samples
            EnsureSubscribedToPlayer(videoPlayer);

            TimeSpan duration = videoPlayer.GetDuration();
            TimeSpan position = videoPlayer.GetPosition();

            if (duration <= TimeSpan.Zero)
            {
                SeekingSlider.Maximum = 1000;
                SeekingSlider.Value = 0;
                _cachedDurationMs = -1;
                _latestVlcPositionMs = 0;
                _lastAppliedPositionMs = 0;
            }
            else
            {
                _cachedDurationMs = (long)duration.TotalMilliseconds;
                SeekingSlider.Maximum = _cachedDurationMs;
                _latestVlcPositionMs = (long)position.TotalMilliseconds;
                _lastAppliedPositionMs = -1;
                SeekingSlider.Value = (int)_latestVlcPositionMs;
            }

            CurrentTimeText.Text = FormatTime(position);
            DurationText.Text = FormatTime(duration);
            // Also refresh volume UI when we first update the seeking bar
            RefreshVolumeFromPlayer(videoPlayer);
        }

        public void OnVideoTimeChanged(VideoTimeChangedEventArgs e, IVideoPlayer? videoPlayer)
        {
            if (_isUserSeeking || videoPlayer == null)
            {
                return;
            }

            long durationMs = (long)videoPlayer.GetDuration().TotalMilliseconds;
            if (durationMs > 0)
            {
                if (_cachedDurationMs != durationMs)
                {
                    _cachedDurationMs = durationMs;
                    SeekingSlider.Maximum = durationMs;
                    DurationText.Text = FormatTime(TimeSpan.FromMilliseconds(durationMs));
                }

                Interlocked.Exchange(ref _latestVlcPositionMs, Math.Min(e.TimeMilliseconds, durationMs));
                Interlocked.Exchange(ref _latestVlcEventTickMs, Environment.TickCount64);
            }

            try
            {
                // Detect wrap-to-start / natural end for slideshow triggers.
                // If this owner window's page has a registered trigger, signal the slideshow manager.
                if (_ownerWindow != null && videoPlayer != null)
                {
                    long pos = e.TimeMilliseconds;
                    long dur = (long)Math.Max(0, videoPlayer.GetDuration().TotalMilliseconds);

                    bool isRegisteredTrigger = SlideshowManager.AllPagesHaveTriggers(new System.Collections.Generic.List<int> { _ownerWindow.GetCurrentPageIndex() });

                    if (isRegisteredTrigger)
                    {
                        // Also detect wrap (pos == 0 and we were not at 0 before)
                        bool isWrap = pos == 0 && _previousTriggerDetectionPositionMs != 0;
                        bool hasCustomEnd = videoPlayer.GetCustomEnd() != null;

                        if (isWrap && !hasCustomEnd)  // this flow is for no custom end; custom end has its own flow for trigger detection.
                        {
                            // Increment the hit counter exactly once per playback end
                            int triggerCount = _ownerWindow.GetSlideshowTriggerCount();
                            _ownerWindow.IncrementSlideshowTriggerHitCount();
                            int hitCount = _ownerWindow.GetSlideshowTriggerHitCount();

                            // Update UI immediately to show the hit
                            UpdateTriggerIndicator();

                            // Check if we've reached the required number of hits
                            if (triggerCount > 0 && hitCount >= triggerCount)
                            {
                                // Prevent rapid duplicate signals by simple debounce
                                try
                                {
                                    var now = DateTime.UtcNow;
                                    // use a static-ish field per window via Tag on owner to avoid adding more fields here
                                    var lastSignalObj = _ownerWindow.Tag as System.Collections.Hashtable;
                                    if (lastSignalObj == null)
                                    {
                                        lastSignalObj = new System.Collections.Hashtable();
                                        _ownerWindow.Tag = lastSignalObj;
                                    }
                                    var key = "LastSlideshowSignalUtc";
                                    DateTime last = DateTime.MinValue;
                                    if (lastSignalObj.ContainsKey(key))
                                        last = (DateTime)lastSignalObj[key];

                                    if ((now - last).TotalMilliseconds > 500 && SlideshowManager.HasSufficientTimePassedSinceLastTrigger_ConsumeIfYes()) // 500ms debounce
                                    {
                                        lastSignalObj[key] = now;
                                        Console.WriteLine($"[SlideshowTrigger] Page {_ownerWindow.GetCurrentPageIndex()} trigger fired (pos={pos} dur={dur})");
                                        SlideshowManager.SignalTriggerFired(_ownerWindow.GetCurrentPageIndex());
                                        // Reset hit count after firing
                                        _ownerWindow.ResetSlideshowTriggerHitCount();
                                        UpdateTriggerIndicator();
                                    }
                                }
                                catch (Exception ex)
                                {
                                    Console.WriteLine($"[SlideshowTrigger] Signal error: {ex.Message}");
                                }
                            }
                        }

                        // Update previous position for next edge detection
                        _previousTriggerDetectionPositionMs = pos;
                    }
                }
            }
            catch { }
        }

        private string FormatTime(TimeSpan timeSpan)
        {
            int totalSeconds = (int)timeSpan.TotalSeconds;
            int hours = totalSeconds / 3600;
            int minutes = (totalSeconds % 3600) / 60;
            int seconds = totalSeconds % 60;

            if (hours > 0)
                return $"{hours}:{minutes:D2}:{seconds:D2}";
            else
                return $"{minutes}:{seconds:D2}";
        }

        private void SeekingSlider_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            _isUserSeeking = true;

            var videoPlayer = _ownerWindow?.VideoHost.Content as IVideoPlayer;
            if (videoPlayer != null)
            {
                // Try to infer whether the player was playing just before the seek by looking at recent time samples
                bool inferredPlaying = false;

                //long latest = Interlocked.Read(ref _latestVlcPositionMs);
                //long prev = Interlocked.Read(ref _previousVlcPositionMs);
                long latestTick = Interlocked.Read(ref _latestVlcEventTickMs);
                //long prevTick = Interlocked.Read(ref _previousVlcEventTickMs);
                long now = Environment.TickCount64;

                // Consider it playing if position advanced between recent samples and the samples are recent
                if (latestTick > 0 && now - latestTick < 1000)  // && latest > prev
                {
                    inferredPlaying = true;
                }

                // Fallback to direct check if inference failed
                if (!inferredPlaying)
                {
                    _wasPlayingBeforeSeek = !videoPlayer.IsPaused();
                }
                else
                {
                    _wasPlayingBeforeSeek = true;
                }

                if (_wasPlayingBeforeSeek)
                {
                    // Pause the video when user starts seeking
                    videoPlayer.TogglePause();
                }
            }

            // Handle click anywhere on the slider track (not just thumb drag)
            Point clickPosition = e.GetPosition(SeekingSlider);
            // Determine thumb half width and track usable width for centering
            try
            {
                var thumb = FindVisualChild<Thumb>(SeekingSlider);
                var track = FindVisualChild<Track>(SeekingSlider);
                if (thumb != null && thumb.ActualWidth > 0)
                    _seekDragThumbHalfWidth = thumb.ActualWidth / 2.0;
                else
                    _seekDragThumbHalfWidth = 0.0;

                double usableWidth;
                double posOnTrackX;
                if (track != null && track.ActualWidth > 0)
                {
                    usableWidth = Math.Max(1.0, track.ActualWidth - (thumb?.ActualWidth ?? 0.0));
                    var posOnTrack = e.GetPosition(track);
                    posOnTrackX = posOnTrack.X;
                }
                else
                {
                    // Fallback to slider dimensions
                    usableWidth = Math.Max(1.0, SeekingSlider.ActualWidth - (_seekDragThumbHalfWidth * 2.0));
                    posOnTrackX = clickPosition.X;
                }

                double effectiveX = posOnTrackX - _seekDragThumbHalfWidth;
                double ratio = effectiveX / usableWidth;
                ratio = Math.Max(0, Math.Min(1, ratio)); // Clamp to 0-1

                double newValue = ratio * (SeekingSlider.Maximum - SeekingSlider.Minimum) + SeekingSlider.Minimum;
                SeekingSlider.Value = newValue;
            }
            catch (Exception ex)
            {
                // Log and fallback to simple behavior
                System.Diagnostics.Debug.WriteLine($"SeekingSlider_PreviewMouseDown mapping failed: {ex}");
                double ratio = clickPosition.X / SeekingSlider.ActualWidth;
                ratio = Math.Max(0, Math.Min(1, ratio));
                double newValue = ratio * (SeekingSlider.Maximum - SeekingSlider.Minimum) + SeekingSlider.Minimum;
                SeekingSlider.Value = newValue;
            }

            // Capture mouse so subsequent moves while button is down will continue seeking
            SeekingSlider.CaptureMouse();
            ScheduleLiveSeek(SeekingSlider.Value);
        }

        private void SeekingSlider_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            _isUserSeeking = false;
            StopLiveSeekTimer();

            var videoPlayer = _ownerWindow?.VideoHost.Content as IVideoPlayer;
            if (videoPlayer != null)
            {
                // Convert from milliseconds back to TimeSpan
                TimeSpan targetPosition = _ownerWindow?.NormalizeVideoSeekTarget(videoPlayer,
                    TimeSpan.FromMilliseconds(SeekingSlider.Value)) ?? TimeSpan.FromMilliseconds(SeekingSlider.Value);
                videoPlayer.SeekTo(targetPosition);

                // Resume playback after seeking only if it was playing before the seek began
                if (_wasPlayingBeforeSeek)
                {
                    if (videoPlayer.IsPaused())
                    {
                        videoPlayer.TogglePause();
                    }
                }
                // Any user-initiated seek should clear the "waiting" sync state for this window
                _ownerWindow?.NotifySyncWaiting(false);
            }

            if (videoPlayer != null)
            {
                UpdateSeekingBar(videoPlayer);
            }
            SeekingSlider.ReleaseMouseCapture();
        }

        private void SeekRelativeButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button ||
                !int.TryParse(button.Tag?.ToString(), out int offsetSeconds) ||
                _ownerWindow?.VideoHost.Content is not IVideoPlayer videoPlayer)
            {
                return;
            }

            double targetMilliseconds = videoPlayer.GetPosition().TotalMilliseconds + offsetSeconds * 1000.0;
            TimeSpan target = _ownerWindow.NormalizeVideoSeekTarget(videoPlayer, TimeSpan.FromMilliseconds(targetMilliseconds));

            try
            {
                videoPlayer.SeekTo(target);
                _ownerWindow.NotifySyncWaiting(false);
                UpdateSeekingBar(videoPlayer);
            }
            catch (Exception ex)
            {
                _ownerWindow.Message($"Failed to seek video: {ex.Message}");
            }
        }

        private void SeekingSlider_PreviewMouseMove(object? sender, System.Windows.Input.MouseEventArgs e)
        {
            // If user is in the middle of a seek initiated by mouse down, update the thumb position to follow the cursor
            if (!_isUserSeeking) return;

            if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;

            double newValue = SeekingSlider.Value;
            try
            {
                var thumb = FindVisualChild<Thumb>(SeekingSlider);
                var track = FindVisualChild<Track>(SeekingSlider);
                double usableWidth;
                double posOnTrackX;
                if (track != null && track.ActualWidth > 0)
                {
                    usableWidth = Math.Max(1.0, track.ActualWidth - (thumb?.ActualWidth ?? 0.0));
                    var posOnTrack = e.GetPosition(track);
                    posOnTrackX = posOnTrack.X;
                }
                else
                {
                    usableWidth = Math.Max(1.0, SeekingSlider.ActualWidth - (_seekDragThumbHalfWidth * 2.0));
                    var pos = e.GetPosition(SeekingSlider);
                    posOnTrackX = pos.X;
                }

                double effectiveX = posOnTrackX - _seekDragThumbHalfWidth;
                double ratio = effectiveX / usableWidth;
                ratio = Math.Max(0, Math.Min(1, ratio));
                newValue = ratio * (SeekingSlider.Maximum - SeekingSlider.Minimum) + SeekingSlider.Minimum;
                SeekingSlider.Value = newValue;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"SeekingSlider_PreviewMouseMove mapping failed: {ex}");
                Point pos = e.GetPosition(SeekingSlider);
                double ratio = pos.X / SeekingSlider.ActualWidth;
                ratio = Math.Max(0, Math.Min(1, ratio));
                newValue = ratio * (SeekingSlider.Maximum - SeekingSlider.Minimum) + SeekingSlider.Minimum;
                SeekingSlider.Value = newValue;
            }

            // Update current time text for immediate feedback
            var durationMs = SeekingSlider.Maximum;
            if (durationMs > 0)
            {
                var time = TimeSpan.FromMilliseconds(Math.Min(newValue, durationMs));
                CurrentTimeText.Text = FormatTime(time);
            }

            ScheduleLiveSeek(newValue);
        }

        private void ScheduleLiveSeek(double value)
        {
            if (_ownerWindow?.VideoHost.Content is not IVideoPlayer videoPlayer)
                return;

            _pendingSeekPositionMs = Math.Clamp(value, SeekingSlider.Minimum, SeekingSlider.Maximum);
            if (_liveSeekTimer?.IsEnabled == false)
            {
                ApplyLiveSeek(videoPlayer, _pendingSeekPositionMs);
                _lastLiveSeekPositionMs = _pendingSeekPositionMs;
                _liveSeekTimer.Start();
            }
        }

        private void LiveSeekTimer_Tick(object? sender, EventArgs e)
        {
            if (!_isUserSeeking || _ownerWindow?.VideoHost.Content is not IVideoPlayer videoPlayer)
            {
                _liveSeekTimer?.Stop();
                return;
            }

            if (_lastLiveSeekPositionMs == _pendingSeekPositionMs)
                return;

            ApplyLiveSeek(videoPlayer, _pendingSeekPositionMs);
            _lastLiveSeekPositionMs = _pendingSeekPositionMs;
        }

        private void ApplyLiveSeek(IVideoPlayer videoPlayer, double positionMilliseconds)
        {
            TimeSpan targetPosition = _ownerWindow!.NormalizeVideoSeekTarget(
                videoPlayer, TimeSpan.FromMilliseconds(positionMilliseconds));
            videoPlayer.SeekTo(targetPosition);
        }

        private void StopLiveSeekTimer()
        {
            _liveSeekTimer?.Stop();
            _lastLiveSeekPositionMs = null;
        }

        // Volume control handlers
        private void MuteButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var videoPlayer = _ownerWindow?.VideoHost.Content as IVideoPlayer;
                if (videoPlayer == null) return;

                bool isMuted = videoPlayer.IsMuted();
                if (isMuted)
                {
                    _ownerWindow?.EnforceConfiguredVideoVolumeLimit();
                    videoPlayer.Unmute();
                }
                else
                {
                    videoPlayer.Mute();
                }

                // Immediately refresh UI
                RefreshVolumeFromPlayer(videoPlayer);
                RefreshPlaybackState(videoPlayer);
            }
            catch { }
        }

        private void VolumeSlider_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            _isUserAdjustingVolume = true;

            // Compute initial thumb width for mapping
            try
            {
                var thumb = FindVisualChild<Thumb>(VolumeSlider);
                var track = FindVisualChild<Track>(VolumeSlider);
                if (thumb != null && thumb.ActualWidth > 0)
                    _volumeDragThumbHalfWidth = thumb.ActualWidth / 2.0;
                else
                    _volumeDragThumbHalfWidth = 0.0;

                double usableWidth;
                double posOnTrackX;
                if (track != null && track.ActualWidth > 0)
                {
                    usableWidth = Math.Max(1.0, track.ActualWidth - (thumb?.ActualWidth ?? 0.0));
                    var posOnTrack = e.GetPosition(track);
                    posOnTrackX = posOnTrack.X;
                }
                else
                {
                    usableWidth = Math.Max(1.0, VolumeSlider.ActualWidth - (_volumeDragThumbHalfWidth * 2.0));
                    var pos = e.GetPosition(VolumeSlider);
                    posOnTrackX = pos.X;
                }

                double effectiveX = posOnTrackX - _volumeDragThumbHalfWidth;
                double ratio = effectiveX / usableWidth;
                ratio = Math.Max(0, Math.Min(1, ratio));

                double newValue = ratio * (VolumeSlider.Maximum - VolumeSlider.Minimum) + VolumeSlider.Minimum;
                VolumeSlider.Value = newValue;
            }
            catch
            {
                Point clickPosition = e.GetPosition(VolumeSlider);
                double ratio = clickPosition.X / VolumeSlider.ActualWidth;
                ratio = Math.Max(0, Math.Min(1, ratio));
                double newValue = ratio * (VolumeSlider.Maximum - VolumeSlider.Minimum) + VolumeSlider.Minimum;
                VolumeSlider.Value = newValue;
            }

            VolumeSlider.CaptureMouse();
        }

        private void VolumeSlider_PreviewMouseMove(object? sender, System.Windows.Input.MouseEventArgs e)
        {
            if (!_isUserAdjustingVolume) return;
            if (e.LeftButton != MouseButtonState.Pressed) return;

            double newValue = VolumeSlider.Value;
            try
            {
                var thumb = FindVisualChild<Thumb>(VolumeSlider);
                var track = FindVisualChild<Track>(VolumeSlider);
                double usableWidth;
                double posOnTrackX;
                if (track != null && track.ActualWidth > 0)
                {
                    usableWidth = Math.Max(1.0, track.ActualWidth - (thumb?.ActualWidth ?? 0.0));
                    var posOnTrack = e.GetPosition(track);
                    posOnTrackX = posOnTrack.X;
                }
                else
                {
                    usableWidth = Math.Max(1.0, VolumeSlider.ActualWidth - (_volumeDragThumbHalfWidth * 2.0));
                    var pos = e.GetPosition(VolumeSlider);
                    posOnTrackX = pos.X;
                }

                double effectiveX = posOnTrackX - _volumeDragThumbHalfWidth;
                double ratio = effectiveX / usableWidth;
                ratio = Math.Max(0, Math.Min(1, ratio));
                newValue = ratio * (VolumeSlider.Maximum - VolumeSlider.Minimum) + VolumeSlider.Minimum;
                VolumeSlider.Value = newValue;
            }
            catch
            {
                Point pos = e.GetPosition(VolumeSlider);
                double ratio = pos.X / VolumeSlider.ActualWidth;
                ratio = Math.Max(0, Math.Min(1, ratio));
                newValue = ratio * (VolumeSlider.Maximum - VolumeSlider.Minimum) + VolumeSlider.Minimum;
                VolumeSlider.Value = newValue;
            }

            // Update percent label live
            VolumePercentText.Text = $"{(int)Math.Round(VolumeSlider.Value)}%";
        }

        private void VolumeSlider_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isUserAdjustingVolume) return;
            _isUserAdjustingVolume = false;

            var videoPlayer = _ownerWindow?.VideoHost.Content as IVideoPlayer;
            if (videoPlayer != null)
            {
                int vol = (int)Math.Round(MainWindow.ClampVideoVolume(VolumeSlider.Value));
                _ownerWindow?.SetVideoVolume(videoPlayer, vol);
                VolumeSlider.Value = vol;
                VolumePercentText.Text = $"{vol}%";
            }

            VolumeSlider.ReleaseMouseCapture();
        }

        private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var videoPlayer = _ownerWindow?.VideoHost.Content as IVideoPlayer;
                if (videoPlayer == null) return;

                _ownerWindow?.ToggleVideoPlaybackFromUserInput(videoPlayer);

                if (_ownerWindow != null && !videoPlayer.IsPaused())
                    _ownerWindow.NotifySyncWaiting(false);

                // Update UI immediately
                RefreshPlaybackState(videoPlayer);  // TODO use setTo within, for snappier UX perhaps
            }
            catch (Exception ex)
            {
                Console.WriteLine($"PlayPauseButton_Click error: {ex.Message}");
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        private const uint MONITOR_DEFAULTTONEAREST = 2;

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public uint cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        private RECT? GetMonitorWorkArea(IntPtr hwnd)
        {
            //try
            //{
            IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            if (monitor == IntPtr.Zero) return null;

            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(mi);
            if (GetMonitorInfo(monitor, ref mi))
            {
                return mi.rcWork;
            }
            //}
            //catch (Exception ex)
            //{
            //    Debug.WriteLine($"GetMonitorWorkArea failed: {ex}");
            //}
            return null;
        }

        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) return null;
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) return t;
                var result = FindVisualChild<T>(child);
                if (result != null) return result;
            }
            return null;
        }

        /// <summary>
        /// Ensures this window stays positioned above the owner window without changing z-order of the owner.
        /// This uses a timer to continuously maintain the z-order relationship.
        /// </summary>
        public void EnsureZOrderAboveOwner()
        {
            if (_ownerWindow == null) return;

            IntPtr thisHwnd = new WindowInteropHelper(this).Handle;
            IntPtr ownerHwnd = new WindowInteropHelper(_ownerWindow).Handle;
            if (thisHwnd == IntPtr.Zero || ownerHwnd == IntPtr.Zero ||
                GetWindow(ownerHwnd, GW_HWNDPREV) == thisHwnd)
                return;

            // Schedule the z-order restoration to happen after Windows has finished its window reordering.
            // This is necessary because a single click triggers window activation, which Windows processes
            // asynchronously. By scheduling with a small delay, we ensure our SetWindowPos call happens
            // after Windows has completed its activation handling.
            ScheduleZOrderRestore();
        }

        private void ScheduleZOrderRestore()
        {
            // If a restore is already scheduled, don't schedule another
            if (_zOrderRestoreTimer?.IsEnabled == true)
                return;

            if (_zOrderRestoreTimer == null)
            {
                _zOrderRestoreTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
                {
                    Interval = TimeSpan.FromMilliseconds(10)
                };
                _zOrderRestoreTimer.Tick += (s, e) =>
                {
                    _zOrderRestoreTimer.Stop();
                    RestoreZOrder();
                };
            }

            _zOrderRestoreTimer.Start();
        }

        private void RestoreZOrder()
        {
            if (_ownerWindow == null) return;

            IntPtr thisHwnd = new WindowInteropHelper(this).Handle;
            IntPtr ownerHwnd = new WindowInteropHelper(_ownerWindow).Handle;

            if (thisHwnd == IntPtr.Zero || ownerHwnd == IntPtr.Zero) return;

            if (GetWindow(ownerHwnd, GW_HWNDPREV) == thisHwnd)
                return;

            // Get the window that is currently just above the owner window in z-order
            IntPtr windowAboveOwner = GetWindow(ownerHwnd, GW_HWNDPREV);

            // Position this window just above the owner (right after the window that was above owner)
            if (windowAboveOwner != IntPtr.Zero)
            {
                SetWindowPos(thisHwnd, windowAboveOwner, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
            }
            else
            {
                // If no window above owner, bring to top
                SetWindowPos(thisHwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        private const uint GW_HWNDPREV = 3;  // Get previous window (window above in z-order)
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
    }
}
