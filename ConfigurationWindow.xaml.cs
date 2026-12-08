using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Cloudless
{
    public partial class ConfigurationWindow : Window
    {
        private static readonly HttpClient PluginManifestClient = new()
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        private const string WebpManifestUrl = "https://raw.githubusercontent.com/ktschroeder/Cloudless/master/Cloudless.AnimatedWebpPlugin/manifest.json";
        private const string VlcManifestUrl = "https://raw.githubusercontent.com/ktschroeder/Cloudless/master/Cloudless.VlcPlugin/manifest.json";
        private const string GitHubTreeUrl = "https://api.github.com/repos/ktschroeder/Cloudless/git/trees/master?recursive=1";
        private const string WebpArchivePath = "Cloudless.AnimatedWebpPlugin/HostedPlugin/AnimatedWebPPlugin.zip";
        private const string VlcArchivePart0Path = "Cloudless.VlcPlugin/HostedPlugin/VlcPlugin_0.zip";
        private const string VlcArchivePart1Path = "Cloudless.VlcPlugin/HostedPlugin/VlcPlugin_1.zip";
        private static readonly object HostedPluginSizesLock = new();
        private static Dictionary<string, long>? _cachedHostedPluginSizes;
        private static DateTimeOffset _hostedPluginSizesCachedAt;
        private static Task<Dictionary<string, long>>? _hostedPluginSizesRequest;

        public string SelectedDisplayMode { get; private set; }
        public string SelectedBackground { get; private set; }
        public string SelectedTheme { get; private set; }
        public string SelectedCommandPaletteValidCommandIndicator { get; private set; }
        public string SelectedSortOrder { get; private set; }
        public bool ForAutoWindowSizingLeaveSpaceAroundBoundsIfNearScreenSizeAndToggle { get; private set; }
        public int SpaceAroundBounds {  get; private set; }
        public bool ResizeWindowToNewImageWhenOpeningThroughApp {  get; private set; }
        public bool BorderOnMainWindow { get; private set; }
        public bool SlightlyTransparentSecondaryWindows { get; private set; }
        public bool ComicModeTopRight { get; private set; }
        public bool LoopGifs { get; private set; }
        public bool MuteMessages { get; private set; }
        public bool AlwaysOnTopByDefault { get; private set; }
        public double MaxCompressedCopySizeMB { get; private set; }
        public bool DisableSmartZoom { get; private set; }
        public bool DisableZenMode { get; private set; }
        public string ImgBBKey { get; private set; }
        public bool StartOnWindowsStart { get; private set; }
        public int MouseLongHoldMs { get; private set; }
        public bool PreloadImages { get; private set; }
        public bool ComicModeMouseExplorationScroll { get; private set; }
        public bool DisableMouseWheelDirectoryNavigation { get; private set; }
        public bool DisablePageTurnNumeralOverlay { get; private set; }
        public bool HideWorkspaceWindowsDuringLoad { get; private set; }
        public bool FilmStripCloseAfterward { get; private set; }
        public bool FilmStripOpenImageInNewWindow { get; private set; }
        public bool StartVideosMuted { get; private set; }
        public bool ResumeVideosFromPreviousPosition { get; private set; }
        public bool UseManualVideoControls { get; private set; }
        public bool ToggleVideoPlaybackOnClick { get; private set; }
        public bool AutoSelectSubtitleTrack { get; private set; }
        public string SubtitleTrackNameContains { get; private set; }
        public int MaxVideoVolume { get; private set; }

        private MainWindow _mw;

        public ConfigurationWindow(MainWindow mw)
        {
            InitializeComponent();
            SecondaryWindowOpacity.Apply(this);

            _mw = mw;

            var currentDisplayMode = Cloudless.Properties.Settings.Default.DisplayMode;
            // Set the current selection
            if (currentDisplayMode == "StretchToFit")
                DisplayModeDropdown.SelectedIndex = 0;
            else if (currentDisplayMode == "ZoomToFill")
                DisplayModeDropdown.SelectedIndex = 1;
            else if (currentDisplayMode == "BestFit")
                DisplayModeDropdown.SelectedIndex = 2;
            else if (currentDisplayMode == "BestFitWithoutZooming")
                DisplayModeDropdown.SelectedIndex = 3;
            SelectedDisplayMode = currentDisplayMode;

            var currentForAutoWindowSizingLeaveSpaceAroundBoundsIfNearScreenSizeAndToggle = Cloudless.Properties.Settings.Default.ForAutoWindowSizingLeaveSpaceAroundBoundsIfNearScreenSizeAndToggle;
            ForAutoWindowSizingLeaveSpaceAroundBoundsIfNearScreenSizeAndToggleCheckbox.IsChecked = currentForAutoWindowSizingLeaveSpaceAroundBoundsIfNearScreenSizeAndToggle;
            ForAutoWindowSizingLeaveSpaceAroundBoundsIfNearScreenSizeAndToggle = currentForAutoWindowSizingLeaveSpaceAroundBoundsIfNearScreenSizeAndToggle;

            var currentSpaceAroundBounds = Cloudless.Properties.Settings.Default.PixelsSpaceAroundBounds;
            SpaceAroundBoundsTextBox.Text = currentSpaceAroundBounds.ToString();
            SpaceAroundBounds = currentSpaceAroundBounds;

            var currentResizeWindowToNewImageWhenOpeningThroughApp = Cloudless.Properties.Settings.Default.ResizeWindowToNewImageWhenOpeningThroughApp;
            ResizeWindowToNewImageWhenOpeningThroughAppCheckbox.IsChecked = currentResizeWindowToNewImageWhenOpeningThroughApp;
            ResizeWindowToNewImageWhenOpeningThroughApp = currentResizeWindowToNewImageWhenOpeningThroughApp;

            var currentBorderOnMainWindow = Cloudless.Properties.Settings.Default.BorderOnMainWindow;
            BorderOnMainWindowCheckbox.IsChecked = currentBorderOnMainWindow;
            BorderOnMainWindow = currentBorderOnMainWindow;

            var currentSlightlyTransparentSecondaryWindows = Cloudless.Properties.Settings.Default.SlightlyTransparentSecondaryWindows;
            SlightlyTransparentSecondaryWindowsCheckbox.IsChecked = currentSlightlyTransparentSecondaryWindows;
            SlightlyTransparentSecondaryWindows = currentSlightlyTransparentSecondaryWindows;

            var currentComicModeTopRight = Cloudless.Properties.Settings.Default.ComicModeTopRight;
            ComicModeTopRightCheckbox.IsChecked = currentComicModeTopRight;
            ComicModeTopRight = currentComicModeTopRight;

            var currentLoopGifs = Cloudless.Properties.Settings.Default.LoopGifs;
            LoopGifsCheckbox.IsChecked = currentLoopGifs;
            LoopGifs = currentLoopGifs;
            
            var currentMuteMessages = Cloudless.Properties.Settings.Default.MuteMessages;
            MuteMessagesCheckbox.IsChecked = currentMuteMessages;
            MuteMessages = currentMuteMessages;

            var currentAlwaysOnTopByDefault = Cloudless.Properties.Settings.Default.AlwaysOnTopByDefault;
            AlwaysOnTopByDefaultCheckbox.IsChecked = currentAlwaysOnTopByDefault;
            AlwaysOnTopByDefault = currentAlwaysOnTopByDefault;

            var currentDisableSmartZoom = Cloudless.Properties.Settings.Default.DisableSmartZoom;
            DisableSmartZoomCheckbox.IsChecked = currentDisableSmartZoom;
            DisableSmartZoom = currentDisableSmartZoom;

            var currentDisableZenMode = Cloudless.Properties.Settings.Default.DisableZenMode;
            DisableZenModeCheckbox.IsChecked = currentDisableZenMode;
            DisableZenMode = currentDisableZenMode;

            var currentStartOnWindowsStartCheckbox = Cloudless.Properties.Settings.Default.StartOnWindowsStart;
            StartOnWindowsStartCheckbox.IsChecked = currentStartOnWindowsStartCheckbox;
            StartOnWindowsStart = currentStartOnWindowsStartCheckbox;

            var currentPreloadImagesCheckbox = Cloudless.Properties.Settings.Default.PreloadImages;
            PreloadImagesCheckbox.IsChecked = currentPreloadImagesCheckbox;
            PreloadImages = currentPreloadImagesCheckbox;

            var currentComicModeMouseExplorationScroll = Cloudless.Properties.Settings.Default.ComicModeMouseControlScroll;
            ComicModeMouseExplorationScrollCheckbox.IsChecked = currentComicModeMouseExplorationScroll;
            ComicModeMouseExplorationScroll = currentComicModeMouseExplorationScroll;

            DisableMouseWheelDirectoryNavigation = Cloudless.Properties.Settings.Default.DisableMouseWheelDirectoryNavigation;
            DisableMouseWheelDirectoryNavigationCheckbox.IsChecked = DisableMouseWheelDirectoryNavigation;

            DisablePageTurnNumeralOverlay = Cloudless.Properties.Settings.Default.DisablePageTurnNumeralOverlay;
            DisablePageTurnNumeralOverlayCheckbox.IsChecked = DisablePageTurnNumeralOverlay;

            HideWorkspaceWindowsDuringLoad = Cloudless.Properties.Settings.Default.HideWorkspaceWindowsDuringLoad;
            HideWorkspaceWindowsDuringLoadCheckbox.IsChecked = HideWorkspaceWindowsDuringLoad;

            var currentFilmStripCloseAfterward = Cloudless.Properties.Settings.Default.FilmStripCloseAfterward;
            FilmStripCloseAfterwardCheckbox.IsChecked = currentFilmStripCloseAfterward;
            FilmStripCloseAfterward = currentFilmStripCloseAfterward;

            var currentFilmStripOpenImageInNewWindow = Cloudless.Properties.Settings.Default.FilmStripOpenImageInNewWindow;
            FilmStripOpenImageInNewWindowCheckbox.IsChecked = currentFilmStripOpenImageInNewWindow;
            FilmStripOpenImageInNewWindow = currentFilmStripOpenImageInNewWindow;

            var currentStartVideosMuted = Cloudless.Properties.Settings.Default.StartVideosMuted;
            StartVideosMutedCheckbox.IsChecked = currentStartVideosMuted;
            StartVideosMuted = currentStartVideosMuted;

            var currentResumeVideosFromPreviousPosition = Cloudless.Properties.Settings.Default.ResumeVideosFromPreviousPosition;
            ResumeVideosFromPreviousPositionCheckbox.IsChecked = currentResumeVideosFromPreviousPosition;
            ResumeVideosFromPreviousPosition = currentResumeVideosFromPreviousPosition;

            var currentUseManualVideoControls = Cloudless.Properties.Settings.Default.UseManualVideoControls;
            UseManualVideoControlsCheckbox.IsChecked = currentUseManualVideoControls;
            UseManualVideoControls = currentUseManualVideoControls;

            var currentToggleVideoPlaybackOnClick = Cloudless.Properties.Settings.Default.ToggleVideoPlaybackOnClick;
            ToggleVideoPlaybackOnClickCheckbox.IsChecked = currentToggleVideoPlaybackOnClick;
            ToggleVideoPlaybackOnClick = currentToggleVideoPlaybackOnClick;

            AutoSelectSubtitleTrack = Cloudless.Properties.Settings.Default.AutoSelectSubtitleTrack;
            AutoSelectSubtitleTrackCheckbox.IsChecked = AutoSelectSubtitleTrack;
            SubtitleTrackNameContains = Cloudless.Properties.Settings.Default.SubtitleTrackNameContains;
            SubtitleTrackNameContainsTextBox.Text = SubtitleTrackNameContains;

            MaxVideoVolume = MainWindow.ConfiguredMaxVideoVolume;
            MaxVideoVolumeDropdown.SelectedIndex = MaxVideoVolume switch
            {
                125 => 1,
                150 => 2,
                200 => 3,
                _ => 0
            };

            var currentBackground = Cloudless.Properties.Settings.Default.Background;
            // Set the current selection
            if (currentBackground == "black")
                BackgroundDropdown.SelectedIndex = 0;
            else if (currentBackground == "white")
                BackgroundDropdown.SelectedIndex = 1;
            else if (currentBackground == "transparent")
                BackgroundDropdown.SelectedIndex = 2;
            SelectedBackground = currentBackground;

            var currentSortOrder = Cloudless.Properties.Settings.Default.ImageDirectorySortOrder;
            // Set the current selection
            if (currentSortOrder == "FileNameAscending")
                SortDropdown.SelectedIndex = 0;
            else if (currentSortOrder == "FileNameDescending")
                SortDropdown.SelectedIndex = 1;
            else if (currentSortOrder == "DateModifiedAscending")
                SortDropdown.SelectedIndex = 2;
            else if (currentSortOrder == "DateModifiedDescending")
                SortDropdown.SelectedIndex = 3;
            SelectedSortOrder = currentSortOrder;

            var currentMaxCompressedCopySizeMB = Cloudless.Properties.Settings.Default.MaxCompressedCopySizeMB;
            MaxCompressedCopySizeMBTextBox.Text = currentMaxCompressedCopySizeMB.ToString();
            MaxCompressedCopySizeMB = currentMaxCompressedCopySizeMB;

            var currentImgBBKey = Cloudless.Properties.Settings.Default.ImgBBKey;
            ImgBBKeyTextBox.Text = currentImgBBKey;
            ImgBBKey = currentImgBBKey;

            var currentTheme = Cloudless.Properties.Settings.Default["Theme"] as string;
            if (string.IsNullOrEmpty(currentTheme) || currentTheme == "Light")
                ThemeDropdown.SelectedIndex = 0;
            else if (currentTheme == "Dark")
                ThemeDropdown.SelectedIndex = 1;
            SelectedTheme = currentTheme ?? "Light";

            SelectedCommandPaletteValidCommandIndicator = Cloudless.Properties.Settings.Default.CommandPaletteValidCommandIndicator;
            CommandPaletteValidCommandIndicatorDropdown.SelectedIndex = SelectedCommandPaletteValidCommandIndicator switch
            {
                "TextGreen" => 1,
                "GreenBorder" => 2,
                "Checkmark" => 3,
                _ => 0
            };

            var currentMouseLongHoldMs = Cloudless.Properties.Settings.Default.MouseLongPressMS;
            MouseLongHoldMSTextBox.Text = currentMouseLongHoldMs.ToString();
            MouseLongHoldMs = currentMouseLongHoldMs;

            var webpPlugin = PluginManager.GetPluginForFiletype("webp");
            var vlcPlugin = PluginManager.GetPluginForFiletype("webm");

            _ = UpdatePluginVersionStatusAsync("Animated WebP", webpPlugin?.PluginVersion, webpPlugin?.MinAppVersion, WebpManifestUrl, WebpStatusText, WebpInstallButton);
            _ = UpdatePluginVersionStatusAsync("WebM/MKV/MP4", vlcPlugin?.PluginVersion, vlcPlugin?.MinAppVersion, VlcManifestUrl, VlcStatusText, VlcInstallButton);
            _ = UpdateHostedPluginSizesAsync();
        }

        private static async Task<Dictionary<string, long>> FetchHostedPluginSizesAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, GitHubTreeUrl);
            request.Headers.UserAgent.ParseAdd("Cloudless");
            using var response = await PluginManifestClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;
            if (root.TryGetProperty("truncated", out var truncated) && truncated.GetBoolean())
                throw new InvalidDataException("The GitHub tree response was truncated.");

            var wantedPaths = new HashSet<string>(StringComparer.Ordinal)
            {
                WebpArchivePath,
                VlcArchivePart0Path,
                VlcArchivePart1Path
            };
            var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var entry in root.GetProperty("tree").EnumerateArray())
            {
                if (entry.GetProperty("type").GetString() != "blob")
                    continue;

                string? path = entry.GetProperty("path").GetString();
                if (path != null && wantedPaths.Contains(path))
                    sizes[path] = entry.GetProperty("size").GetInt64();
            }

            if (sizes.Count != wantedPaths.Count)
                throw new InvalidDataException("The GitHub tree did not include all hosted plugin archives.");

            return sizes;
        }

        private async Task UpdateHostedPluginSizesAsync()
        {
            try
            {
                var sizes = await GetHostedPluginSizesAsync();
                WebpDescriptionText.Text = $"Animated WEBP support ({FormatDownloadSize(sizes[WebpArchivePath])} download)";
                long vlcTotalSize = sizes[VlcArchivePart0Path] + sizes[VlcArchivePart1Path];
                VlcDescriptionText.Text = $"WEBM/MKV/MP4 support ({FormatDownloadSize(vlcTotalSize)} download)";
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to retrieve hosted plugin archive sizes: {ex.Message}");
                WebpDescriptionText.Text = "Animated WEBP support (download size unavailable)";
                VlcDescriptionText.Text = "WEBM/MKV/MP4 support (download size unavailable)";
            }
        }

        private static async Task<Dictionary<string, long>> GetHostedPluginSizesAsync()
        {
            Task<Dictionary<string, long>> request;
            lock (HostedPluginSizesLock)
            {
                if (_cachedHostedPluginSizes != null && DateTimeOffset.UtcNow - _hostedPluginSizesCachedAt < TimeSpan.FromMinutes(10))
                    return _cachedHostedPluginSizes;

                request = _hostedPluginSizesRequest ??= FetchHostedPluginSizesAsync();
            }

            try
            {
                var sizes = await request;
                lock (HostedPluginSizesLock)
                {
                    if (ReferenceEquals(_hostedPluginSizesRequest, request))
                    {
                        _cachedHostedPluginSizes = sizes;
                        _hostedPluginSizesCachedAt = DateTimeOffset.UtcNow;
                        _hostedPluginSizesRequest = null;
                    }
                }

                return sizes;
            }
            catch
            {
                lock (HostedPluginSizesLock)
                {
                    if (ReferenceEquals(_hostedPluginSizesRequest, request))
                        _hostedPluginSizesRequest = null;
                }

                throw;
            }
        }

        private static string FormatDownloadSize(long bytes) => $"{bytes / 1_000_000d:0.#} MB";

        private async Task UpdatePluginVersionStatusAsync(string pluginName, string? installedVersion, string? installedMinAppVersion, string manifestUrl, TextBlock statusText, Button installButton)
        {
            statusText.Text = installedVersion == null
                ? "Checking hosted version..."
                : $"Installed version {installedVersion}; minimum Cloudless version {installedMinAppVersion ?? "unknown"}; checking hosted version...";

            try
            {
                string json = await PluginManifestClient.GetStringAsync(manifestUrl);
                var manifest = JsonSerializer.Deserialize<PluginManifest>(json);
                if (manifest == null || !Version.TryParse(manifest.PluginVersion, out var hostedVersion))
                    throw new InvalidDataException("The hosted plugin manifest has no valid version.");
                string minimumAppVersion = string.IsNullOrWhiteSpace(manifest.MinAppVersion)
                    ? ""
                    : $" Minimum Cloudless version {manifest.MinAppVersion}.";

                if (installedVersion == null)
                {
                    statusText.Text = $"Hosted version {manifest.PluginVersion} is available; plugin is not installed.{minimumAppVersion}";
                    installButton.Content = $"Download and install {manifest.PluginVersion}";
                    return;
                }

                if (Version.TryParse(installedVersion, out var currentVersion))
                {
                    int comparison = currentVersion.CompareTo(hostedVersion);
                    if (comparison == 0)
                    {
                        statusText.Text = $"Installed version {installedVersion} matches hosted version {manifest.PluginVersion}.{minimumAppVersion}";
                        installButton.Content = $"Re-download current version ({installedVersion})";
                    }
                    else if (comparison < 0)
                    {
                        statusText.Text = $"Installed version {installedVersion}; newer hosted version {manifest.PluginVersion} is available.{minimumAppVersion}";
                        installButton.Content = $"Download and update to {manifest.PluginVersion}";
                    }
                    else
                    {
                        statusText.Text = $"Installed version {installedVersion} is newer than hosted version {manifest.PluginVersion}.{minimumAppVersion}";
                        installButton.Content = $"Download hosted version {manifest.PluginVersion}";
                    }
                }
                else
                {
                    statusText.Text = $"Installed version {installedVersion}; hosted version {manifest.PluginVersion}.{minimumAppVersion}";
                    installButton.Content = $"Download and install/update {manifest.PluginVersion}";
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to check hosted {pluginName} plugin version: {ex.Message}");
                statusText.Text = installedVersion == null
                    ? "Could not check hosted version. The download remains available."
                    : $"Installed version {installedVersion}; minimum Cloudless version {installedMinAppVersion ?? "unknown"}; could not check hosted version. The download remains available.";
            }
        }
        private void Window_MouseDown(object sender, MouseButtonEventArgs e) { WindowHelper.HandleMouseDown(this, e); }
        
        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            WindowHelper.HandleKeyDown(this, e);
        }
        
        private void Cancel_Click(object sender, RoutedEventArgs e) { WindowHelper.Close_Click(this, e); }
        private void Save_Click(object sender, RoutedEventArgs e)
        {
            ReadSettingsFromControls();
            DialogResult = true;
            Close();
        }

        internal void ReadSettingsFromControls()
        {
            if (DisplayModeDropdown.SelectedIndex == 0)
                SelectedDisplayMode = "StretchToFit";
            else if (DisplayModeDropdown.SelectedIndex == 1)
                SelectedDisplayMode = "ZoomToFill";
            else if (DisplayModeDropdown.SelectedIndex == 2)
                SelectedDisplayMode = "BestFit";
            else if (DisplayModeDropdown.SelectedIndex == 3)
                SelectedDisplayMode = "BestFitWithoutZooming";

            if (BackgroundDropdown.SelectedIndex == 0)
                SelectedBackground = "black";
            if (BackgroundDropdown.SelectedIndex == 1)
                SelectedBackground = "white";
            if (BackgroundDropdown.SelectedIndex == 2)
                SelectedBackground = "transparent";

            if (SortDropdown.SelectedIndex == 0)
                SelectedSortOrder = "FileNameAscending";
            else if (SortDropdown.SelectedIndex == 1)
                SelectedSortOrder = "FileNameDescending";
            else if (SortDropdown.SelectedIndex == 2)
                SelectedSortOrder = "DateModifiedAscending";
            else if (SortDropdown.SelectedIndex == 3)
                SelectedSortOrder = "DateModifiedDescending";

            ForAutoWindowSizingLeaveSpaceAroundBoundsIfNearScreenSizeAndToggle = ForAutoWindowSizingLeaveSpaceAroundBoundsIfNearScreenSizeAndToggleCheckbox.IsChecked ?? false;

            var parsed = int.TryParse(SpaceAroundBoundsTextBox.Text.Trim(), out int space);
            SpaceAroundBounds = parsed ? space : 0;

            ResizeWindowToNewImageWhenOpeningThroughApp = ResizeWindowToNewImageWhenOpeningThroughAppCheckbox.IsChecked ?? false;

            BorderOnMainWindow = BorderOnMainWindowCheckbox.IsChecked ?? false;
            SlightlyTransparentSecondaryWindows = SlightlyTransparentSecondaryWindowsCheckbox.IsChecked ?? false;

            ComicModeTopRight = ComicModeTopRightCheckbox.IsChecked ?? false;

            LoopGifs = LoopGifsCheckbox.IsChecked ?? false;
            MuteMessages = MuteMessagesCheckbox.IsChecked ?? false;
            AlwaysOnTopByDefault = AlwaysOnTopByDefaultCheckbox.IsChecked ?? false;
            DisableSmartZoom = DisableSmartZoomCheckbox.IsChecked ?? false;
            DisableZenMode = DisableZenModeCheckbox.IsChecked ?? false;
            StartOnWindowsStart = StartOnWindowsStartCheckbox.IsChecked ?? false;
            PreloadImages = PreloadImagesCheckbox.IsChecked ?? false;
            ComicModeMouseExplorationScroll = ComicModeMouseExplorationScrollCheckbox.IsChecked ?? false;
            DisableMouseWheelDirectoryNavigation = DisableMouseWheelDirectoryNavigationCheckbox.IsChecked ?? false;
            DisablePageTurnNumeralOverlay = DisablePageTurnNumeralOverlayCheckbox.IsChecked ?? false;
            HideWorkspaceWindowsDuringLoad = HideWorkspaceWindowsDuringLoadCheckbox.IsChecked ?? false;
            FilmStripCloseAfterward = FilmStripCloseAfterwardCheckbox.IsChecked ?? false;
            FilmStripOpenImageInNewWindow = FilmStripOpenImageInNewWindowCheckbox.IsChecked ?? false;
            StartVideosMuted = StartVideosMutedCheckbox.IsChecked ?? false;
            ResumeVideosFromPreviousPosition = ResumeVideosFromPreviousPositionCheckbox.IsChecked ?? false;
            UseManualVideoControls = UseManualVideoControlsCheckbox.IsChecked ?? false;
            ToggleVideoPlaybackOnClick = ToggleVideoPlaybackOnClickCheckbox.IsChecked ?? false;
            AutoSelectSubtitleTrack = AutoSelectSubtitleTrackCheckbox.IsChecked ?? false;
            SubtitleTrackNameContains = SubtitleTrackNameContainsTextBox.Text.Trim();

            int selectedMaxVideoVolume = 100;
            if (MaxVideoVolumeDropdown.SelectedItem is ComboBoxItem maxVideoVolumeItem &&
                int.TryParse(maxVideoVolumeItem.Tag?.ToString(), out int parsedMaxVideoVolume) &&
                parsedMaxVideoVolume is 100 or 125 or 150 or 200)
            {
                selectedMaxVideoVolume = parsedMaxVideoVolume;
            }
            MaxVideoVolume = selectedMaxVideoVolume;

            var parsedSize = double.TryParse(MaxCompressedCopySizeMBTextBox.Text.Trim(), out double size);
            MaxCompressedCopySizeMB = parsedSize ? size : 10.0;
            ImgBBKey = ImgBBKeyTextBox.Text.Trim();
            if (int.TryParse(MouseLongHoldMSTextBox.Text, out int ms))
                MouseLongHoldMs = ms;

            // Theme selection
            if (ThemeDropdown.SelectedIndex == 0)
                SelectedTheme = "Light";
            else if (ThemeDropdown.SelectedIndex == 1)
                SelectedTheme = "Dark";
            else
                SelectedTheme = "Light";

            SelectedCommandPaletteValidCommandIndicator =
                (CommandPaletteValidCommandIndicatorDropdown.SelectedItem as ComboBoxItem)?.Tag as string ?? "None";
        }

        private void SetDefaultButton_Click(object sender, RoutedEventArgs e)
        {
            OpenDefaultAppsSettings();
        }

        private void OpenDefaultAppsSettings()
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:defaultapps",
                UseShellExecute = true
            });
        }

        private async void InstallWebP_Click(object sender, RoutedEventArgs e)
        {
            WebpInstallButton.IsEnabled = false;

            var progress = new Progress<string>(msg =>
            {
                WebpStatusText.Text = msg; // TextBlock in UI
            });

            var success = await PluginManager.InstallPluginAsync(
                pluginName: "WebP",
                downloadUrl: "https://raw.github.com/ktschroeder/Cloudless/master/Cloudless.AnimatedWebpPlugin/HostedPlugin/AnimatedWebPPlugin.zip",
                progress: progress);

            if (success)
            {
                var plugin = PluginManager.GetPluginForFiletype("webp");
                if (plugin != null)
                {
                    _ = Task.Run(() => plugin.WarmupAsync());
                    await UpdatePluginVersionStatusAsync("Animated WebP", plugin.PluginVersion, plugin.MinAppVersion, WebpManifestUrl, WebpStatusText, WebpInstallButton);
                }
                else
                {
                    WebpStatusText.Text = "Installation completed, but the installed plugin version could not be verified.";
                }
            }

            WebpInstallButton.IsEnabled = true;
        }

        private async void InstallVlc_Click(object sender, RoutedEventArgs e)
        {
            VlcInstallButton.IsEnabled = false;

            var progress = new Progress<string>(msg =>
            {
                VlcStatusText.Text = msg; // TextBlock in UI
            });

            bool success = await PluginManager.InstallPluginAsync(
                pluginName: "Vlc",
                downloadUrl: "https://raw.github.com/ktschroeder/Cloudless/master/Cloudless.VlcPlugin/HostedPlugin/VlcPlugin_0.zip",
                progress: progress);

            if (success)
            {
                success = await PluginManager.InstallPluginAsync(
                    pluginName: "Vlc",
                    downloadUrl: "https://raw.github.com/ktschroeder/Cloudless/master/Cloudless.VlcPlugin/HostedPlugin/VlcPlugin_1.zip",
                    progress: progress,
                    continuingInstallInParts: true);
            }

            if (success)
            {
                var plugin = PluginManager.GetPluginForFiletype("webm");
                if (plugin != null)
                {
                    _ = Task.Run(() => plugin.WarmupAsync());
                    await UpdatePluginVersionStatusAsync("WebM/MKV/MP4", plugin.PluginVersion, plugin.MinAppVersion, VlcManifestUrl, VlcStatusText, VlcInstallButton);
                }
                else
                {
                    VlcStatusText.Text = "Installation completed, but the installed plugin version could not be verified.";
                }
            }

            VlcInstallButton.IsEnabled = true;
        }

        private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e) { WindowHelper.HandleMouseWheel(this, e); }
    }
}
