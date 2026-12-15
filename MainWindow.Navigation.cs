using System.Windows.Controls;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows.Controls.Primitives;

namespace Cloudless
{
    public partial class MainWindow : Window
    {
        private async void OpenImage_Click(object sender, RoutedEventArgs e)
        {
            await OpenImage();
        }
        private void MinimizeWindow(CloudlessWindowState? stateFromWorkspaceLoad = null)
        {
            if (stateFromWorkspaceLoad != null)
            {
                stateUponMinimizing = stateFromWorkspaceLoad;
                stateUponMinimizing.IsMinimized = false;
            }
            else
                stateUponMinimizing = GetWindowState(GetZOrderForCurrentProcessWindows());
            this.WindowState = WindowState.Minimized;
        }
        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
            MinimizeWindow();
        }
        private void OpenPreferences_Click(object sender, RoutedEventArgs e)
        {
            OpenPreferences();
        }
        private void OpenPreferences()
        {
            var configWindow = new ConfigurationWindow(this);

            // Center the window relative to the main application window
            configWindow.Owner = this; // Set the owner to the main window
            configWindow.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            if (configWindow.ShowDialog() == true)
            {
                // Save the new preference
                bool zenModeSettingChanged = Cloudless.Properties.Settings.Default.DisableZenMode != configWindow.DisableZenMode;
                var previousSortOrder = Cloudless.Properties.Settings.Default.ImageDirectorySortOrder;
                PersistConfigurationSettings(configWindow);

                ThemeManager.ApplyTheme(Cloudless.Properties.Settings.Default["Theme"] as string ?? "Light");

                if (!previousSortOrder.Equals(configWindow.SelectedSortOrder))
                {
                    SortImageFilesArray();
                }

                SetBackground();

                if (zenModeSettingChanged)
                {
                    foreach (var window in Application.Current.Windows.OfType<MainWindow>().Where(window => window.isZen).ToList())
                        window.Zen(false);
                }

                ApplyDisplayMode();

                SetStartup(enable: Cloudless.Properties.Settings.Default.StartOnWindowsStart);

                if (!Cloudless.Properties.Settings.Default.PreloadImages && _preloadManager != null)
                {
                    _preloadManager.Clear();
                }
                else
                {
                    _preloadManager?.PreloadWindow(currentImageIndex, imageFiles);
                }
            }
        }

        internal static void PersistConfigurationSettings(ConfigurationWindow configurationWindow)
        {
            var settings = Cloudless.Properties.Settings.Default;
            settings.DisplayMode = configurationWindow.SelectedDisplayMode;
            settings.ForAutoWindowSizingLeaveSpaceAroundBoundsIfNearScreenSizeAndToggle = configurationWindow.ForAutoWindowSizingLeaveSpaceAroundBoundsIfNearScreenSizeAndToggle;
            settings.PixelsSpaceAroundBounds = configurationWindow.SpaceAroundBounds;
            settings.ResizeWindowToNewImageWhenOpeningThroughApp = configurationWindow.ResizeWindowToNewImageWhenOpeningThroughApp;
            settings.BorderOnMainWindow = configurationWindow.BorderOnMainWindow;
            settings.SlightlyTransparentSecondaryWindows = configurationWindow.SlightlyTransparentSecondaryWindows;
            settings.ComicModeTopRight = configurationWindow.ComicModeTopRight;
            settings.LoopGifs = configurationWindow.LoopGifs;
            settings.MuteMessages = configurationWindow.MuteMessages;
            settings.AlwaysOnTopByDefault = configurationWindow.AlwaysOnTopByDefault;
            settings.MaxCompressedCopySizeMB = configurationWindow.MaxCompressedCopySizeMB;
            settings.Background = configurationWindow.SelectedBackground;
            settings.ImageDirectorySortOrder = configurationWindow.SelectedSortOrder;
            settings.CommandPaletteValidCommandIndicator = configurationWindow.SelectedCommandPaletteValidCommandIndicator;
            settings.DisableSmartZoom = configurationWindow.DisableSmartZoom;
            settings.DisableZenMode = configurationWindow.DisableZenMode;
            settings.ImgBBKey = configurationWindow.ImgBBKey;
            settings.StartOnWindowsStart = configurationWindow.StartOnWindowsStart;
            settings.PreloadImages = configurationWindow.PreloadImages;
            settings.ComicModeMouseControlScroll = configurationWindow.ComicModeMouseExplorationScroll;
            settings.DisableMouseWheelDirectoryNavigation = configurationWindow.DisableMouseWheelDirectoryNavigation;
            settings.DisablePageTurnNumeralOverlay = configurationWindow.DisablePageTurnNumeralOverlay;
            settings.HideWorkspaceWindowsDuringLoad = configurationWindow.HideWorkspaceWindowsDuringLoad;
            settings.MoreMenuAtTopOfContextMenu = configurationWindow.MoreMenuAtTopOfContextMenu;
            settings.FilmStripCloseAfterward = configurationWindow.FilmStripCloseAfterward;
            settings.FilmStripOpenImageInNewWindow = configurationWindow.FilmStripOpenImageInNewWindow;
            settings.StartVideosMuted = configurationWindow.StartVideosMuted;
            settings.ResumeVideosFromPreviousPosition = configurationWindow.ResumeVideosFromPreviousPosition;
            settings.UseManualVideoControls = configurationWindow.UseManualVideoControls;
            settings.ToggleVideoPlaybackOnClick = configurationWindow.ToggleVideoPlaybackOnClick;
            settings.AutoSelectSubtitleTrack = configurationWindow.AutoSelectSubtitleTrack;
            settings.SubtitleTrackNameContains = configurationWindow.SubtitleTrackNameContains;
            settings.MaxVideoVolume = configurationWindow.MaxVideoVolume;
            settings["Theme"] = configurationWindow.SelectedTheme ?? "Light";

            if (Application.Current != null)
            {
                foreach (Window window in Application.Current.Windows)
                {
                    if (window is MainWindow mainWindow)
                    {
                        mainWindow.EnforceConfiguredVideoVolumeLimit();
                        mainWindow.RefreshAutomaticSubtitleTrackSelection();
                        mainWindow.RebuildImageContextMenu();
                    }
                }
            }

            settings.Save();
            SecondaryWindowOpacity.ApplyToOpenWindows();
        }

        private void OpenRecentImagesWindow()
        {
            var win = new GalleryWindow(
                recentFiles.Take(MaxRecentFilesInGallery),
                title: "Recent Images Gallery",
                defaultSortLabel: "Default: recency of opening");
            win.Owner = this;
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            win.Show();
        }
        public void SetBackground()
        {
            string selectedBackground = Properties.Settings.Default.Background;
            if (selectedBackground == "white")
            {
                this.Background = new SolidColorBrush(new System.Windows.Media.Color() { ScR = 1, ScG = 1, ScB = 1, ScA = 1 });
            }
            else if (selectedBackground == "transparent")
            {
                this.Background = new SolidColorBrush(new System.Windows.Media.Color() { ScA = 0 });
            }
            else  // "black"
            {
                this.Background = new SolidColorBrush(new System.Windows.Media.Color() { ScA = 1 });
            }
        }

        private void SetDimensions_Click(object sender, RoutedEventArgs e)
        {
            SetDimensions();
        }
        private void SetDimensions()
        {
            var setDimensionsWindow = new SetDimensionsWindow(this.Width, this.Height);

            // Center the window relative to the main application window
            setDimensionsWindow.Owner = this; // Set the owner to the main window
            setDimensionsWindow.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            if (setDimensionsWindow.ShowDialog() == true)
            {
                ResizeWindow(setDimensionsWindow.NewWidth, setDimensionsWindow.NewHeight);
                CenterWindowOnCurrentScreen();
            }
        }
        private async void DuplicateWindow_Click(object sender, RoutedEventArgs e)
        {
            await DuplicateWindow();
        }

        private void NewWindow_Click(object sender, RoutedEventArgs e) => OpenNewWindow();

        private void OpenNewWindow()
        {
            var newWindow = new MainWindow("");
            newWindow.Show();
            newWindow.Activate();
        }

        private async Task DuplicateWindow()
        {
            var state = GetWindowState(GetZOrderForCurrentProcessWindows());
            state.Left += 20;  // make new window appear a bit down and right to make it more clear there is a new window, similar to typical Windows behavior
            state.Top += 20;

            var duplicateWindow = new MainWindow("");
            if (!string.IsNullOrEmpty(currentlyDisplayedImagePath))
            {
                await duplicateWindow.LoadImage(currentlyDisplayedImagePath, false);
            }

            await duplicateWindow.ApplyWindowState(state);
            await duplicateWindow.PostProcessLoadedWindow(state, isDuplicating: true);
            await duplicateWindow.RestoreVideoPanZoomAfterLayout(state);
        }
        private void About_Click(object sender, RoutedEventArgs e)
        {
            About();
        }
        private void About()
        {
            var aboutWindow = new AboutWindow(CURRENT_VERSION);

            // Center the window relative to the main application window
            aboutWindow.Owner = this; // Set the owner to the main window
            aboutWindow.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            aboutWindow.Show();
        }
        private void HotkeyRef_Click(object sender, RoutedEventArgs e)
        {
            HotkeyRef();
        }
        private void HotkeyRef()
        {
            var hkrWindow = new HotkeyRefWindow();

            // Center the window relative to the main application window
            hkrWindow.Owner = this; // Set the owner to the main window
            // could make this not stay above main window, by not setting the owner.
            hkrWindow.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            hkrWindow.Show();
        }
        private void CommandPaletteRef_Click(object sender, RoutedEventArgs e)
        {
            CommandPaletteRef();
        }
        private void MouseModeRef_Click(object sender, RoutedEventArgs e)
        {
            MouseModeRef();
        }
        private void MouseModeRef()
        {
            var mmrWindow = new MouseModeRefWindow();

            mmrWindow.Owner = this;
            mmrWindow.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            mmrWindow.Show();
        }
        private CommandRefWindow CommandPaletteRef()
        {
            var cprWindow = new CommandRefWindow();

            // Center the window relative to the main application window
            cprWindow.Owner = this; // Set the owner to the main window
            // could make this not stay above main window, by not setting the owner.
            cprWindow.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            cprWindow.Show();
            return cprWindow;
        }
        private async Task ToggleFullscreen(bool allowWhenLayoutLocked = false)
        {
            if (MainWindow.LayoutLocked && !allowWhenLayoutLocked)
            {
                NotifyLayoutLockRestriction();
                return;
            }

            if (MainWindow.LayoutLocked)
            {
                ResizeMode = ResizeMode.CanResize;  // temporarily allow resizing to enable fullscreen toggle, else there are a few pixels left open on all sides upon maximizing.
            }

            await ToggleCropMode(false);
            if (WindowState == WindowState.Normal)
            {
                WindowStyle = WindowStyle.None;
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowStyle = WindowStyle.None;
                WindowState = WindowState.Normal;
            }

            if (MainWindow.LayoutLocked && WindowState == WindowState.Normal)
            {
                ResizeMode = ResizeMode.NoResize;
            }
        }
        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
        private void ImageInfo_Click(object sender, RoutedEventArgs e)
        {
            ImageInfo();
        }
        private void ToggleFilmStrip_Click(object sender, RoutedEventArgs e)
        {
            ToggleFilmStrip();
        }
        private void ImageInfo()
        {
            ShowImageInfoForPath(currentlyDisplayedImagePath);
        }

        internal void ShowImageInfoForPath(string? imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath))
                return;

            var imageInfoWindow = new ImageInfoWindow(imagePath, this)
            {
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            imageInfoWindow.ShowDialog();
        }
        private async Task UpdateContextMenuState(bool isStartUp = false)
        {
            PrepareZoomMenu();

            // Enable/disable "Image Info" based on loaded image
            var imageInfoMenuItem = ImageContextMenu.Items.OfType<MenuItem>().FirstOrDefault(m => ((m.Header as string) ?? m.Header?.ToString() ?? "").Equals("Image Info"));
            if (imageInfoMenuItem != null)
                imageInfoMenuItem.IsEnabled = !string.IsNullOrEmpty(currentlyDisplayedImagePath);

            UpdateVideoTrackMenus();
            await UpdateZoomMenuHeaderAsync();

            await UpdateRecentFilesMenu(isStartUp);
            await UpdateBookmarksMenuState();
        }

        private async Task UpdateZoomMenuHeaderAsync()
        {
            var zoomMenuItem = ImageContextMenu.Items.OfType<MenuItem>().FirstOrDefault(m => ((m.Header as string) ?? m.Header?.ToString() ?? "").StartsWith("Zoom"));
            if (zoomMenuItem == null)
                return;

            zoomMenuItem.Header = "Zoom";
            if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer video)
            {
                double? trueResolutionScale = await GetVideoTrueResolutionScaleAsync(video);
                if (trueResolutionScale is > 0)
                {
                    double realScale = video.GetVideoZoom() / trueResolutionScale.Value;
                    zoomMenuItem.Header = $"Zoom ({(int)double.Round(realScale * 100)}%)";
                }
            }
            else if (ImageDisplay != null && ImageDisplay.Source is BitmapSource bitmap && imageScaleTransform != null)
            {
                double imageWidth = ImageDisplay.ActualWidth;
                double imageTrueWidth = bitmap.PixelWidth;
                if (imageTrueWidth > 0)
                {
                    double realScale = imageWidth / imageTrueWidth * imageScaleTransform.ScaleX;
                    zoomMenuItem.Header = $"Zoom ({(int)double.Round(realScale * 100)}%)";
                }
            }
        }

        private void UpdateVideoTrackMenus()
        {
            if (_audioTrackMenu == null || _subtitleTrackMenu == null)
                return;

            _audioTrackMenu.Items.Clear();
            _subtitleTrackMenu.Items.Clear();

            if (VideoHost.Content is not Cloudless.PluginBase.IVideoPlayer videoPlayer)
            {
                _audioTrackMenu.Items.Add(new MenuItem { Header = "No video loaded", IsEnabled = false });
                _subtitleTrackMenu.Items.Add(new MenuItem { Header = "No video loaded", IsEnabled = false });
                _audioTrackMenu.IsEnabled = false;
                _subtitleTrackMenu.IsEnabled = false;
                return;
            }

            var audioTracks = videoPlayer.GetAudioTracks().ToList();
            if (audioTracks.Any(track => track.Id != -1))
            {
                if (audioTracks.All(track => track.Id != -1))
                    audioTracks.Insert(0, new Cloudless.PluginBase.MediaTrackInfo(-1, "Off"));

                int currentAudioTrackId = videoPlayer.GetCurrentAudioTrackId();
                foreach (var track in audioTracks)
                    _audioTrackMenu.Items.Add(CreateVideoTrackMenuItem(track, currentAudioTrackId, isSubtitle: false));
                _audioTrackMenu.IsEnabled = true;
            }
            else
            {
                _audioTrackMenu.Items.Add(new MenuItem { Header = "No audio tracks", IsEnabled = false });
                _audioTrackMenu.IsEnabled = false;
            }

            var subtitleTracks = videoPlayer.GetSubtitleTracks().ToList();
            if (subtitleTracks.All(track => track.Id != -1))
                subtitleTracks.Insert(0, new Cloudless.PluginBase.MediaTrackInfo(-1, "Off"));

            int currentSubtitleTrackId = videoPlayer.GetCurrentSubtitleTrackId();
            foreach (var track in subtitleTracks)
                _subtitleTrackMenu.Items.Add(CreateVideoTrackMenuItem(track, currentSubtitleTrackId, isSubtitle: true));
            _subtitleTrackMenu.IsEnabled = true;
        }

        private MenuItem CreateVideoTrackMenuItem(Cloudless.PluginBase.MediaTrackInfo track, int currentTrackId, bool isSubtitle)
        {
            string trackName = string.IsNullOrWhiteSpace(track.Name) ? $"Track {track.Id}" : track.Name;
            bool isSelected = track.Id == currentTrackId;
            var item = new MenuItem
            {
                Header = trackName,
                IsCheckable = true,
                IsChecked = isSelected,
                Tag = track.Id
            };

            item.Click += (sender, _) =>
            {
                if (sender is not MenuItem selectedItem || VideoHost.Content is not Cloudless.PluginBase.IVideoPlayer currentPlayer)
                    return;

                int trackId = (int)selectedItem.Tag;
                bool succeeded = isSubtitle
                    ? currentPlayer.SetSubtitleTrack(trackId)
                    : currentPlayer.SetAudioTrack(trackId);
                if (!succeeded)
                    Message($"Failed to select {(isSubtitle ? "subtitle" : "audio")} track.");

                UpdateVideoTrackMenus();
            };

            return item;
        }
        private void OpenMessageHistory_Click(object sender, RoutedEventArgs e)
        {
            OpenMessageHistory();
        }

        private void OpenMessageHistory()
        {
            if (overlayManager == null)
                PrepareOverlayWindow();
            if (overlayManager is not { } manager)
                return;

            var historyWindow = new MessageHistoryWindow(manager);
            historyWindow.Owner = this;
            historyWindow.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            historyWindow.Show();
        }

        private async void ShowContextMenu()
        {
            PrepareZoomMenu();
            await UpdateZoomMenuHeaderAsync();
            UpdateVideoTrackMenus();
            ContextMenu menu = ImageContextMenu;
            menu.PlacementTarget = this;
            menu.HorizontalOffset = 0;
            menu.VerticalOffset = 0;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        public bool leftOrRightNavInProgress = false;  // to prevent multiple rapid left/right nav inputs from causing issues like skipping images or going to wrong image
        private async Task GoToPreviousImage()
        {
            if (await TryNavigateNonstandardFilmstripAsync(-1))
                return;

            if (imageFiles == null || leftOrRightNavInProgress) return;

            try
            {
                leftOrRightNavInProgress = true;

                // Go to the previous image
                currentImageIndex = (currentImageIndex == 0) ? imageFiles.Length - 1 : currentImageIndex - 1;
                await DisplayImage(currentImageIndex, true);

                if (Cloudless.Properties.Settings.Default.ResizeWindowToNewImageWhenOpeningThroughApp)
                {
                    await ResizeWindowToImage();
                    CenterWindowOnCurrentScreen();
                }
            }
            finally
            {
                leftOrRightNavInProgress = false;
            }
        }

        private async Task GoToNextImage()
        {
            if (await TryNavigateNonstandardFilmstripAsync(1))
                return;

            if (imageFiles == null || leftOrRightNavInProgress) return;

            try
            {
                leftOrRightNavInProgress = true;

                // Go to the next image
                currentImageIndex = (currentImageIndex == imageFiles.Length - 1) ? 0 : currentImageIndex + 1;
                await DisplayImage(currentImageIndex, true);

                if (Cloudless.Properties.Settings.Default.ResizeWindowToNewImageWhenOpeningThroughApp)
                {
                    await ResizeWindowToImage();
                    CenterWindowOnCurrentScreen();
                }
            }
            finally
            {
                leftOrRightNavInProgress = false;
            }
        }
    }
}
