using Cloudless.Properties;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Cloudless
{
    public partial class MainWindow : Window
    {
        private double? _opacityBeforeWorkspaceLoad;
        private bool _shutdownInProgress;
        private static readonly SemaphoreSlim WorkspaceDirectoryReadSlots = new(2);
        private static readonly string[] ShutdownFarewellMessages =
        {
            "Take care!",
            "Come back soon!",
            "See you next time!",
            "Have a good one!"
        };

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private void SetAltTabVisibility(bool visible)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            exStyle = visible
                ? (exStyle | WS_EX_APPWINDOW) & ~WS_EX_TOOLWINDOW
                : (exStyle | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
        }

        public string GetVersion()
        {
            return CURRENT_VERSION;
        }

        public int GetWindowZIndexFromOrderMap(Dictionary<IntPtr, int> zOrderMap)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            return zOrderMap.TryGetValue(hwnd, out int z) ? z : int.MaxValue;
        }

        public CloudlessWindowState GetWindowState(Dictionary<IntPtr, int> zOrderMap)
        {
            if (imageScaleTransform == null || imageTranslateTransform == null) throw new NullReferenceException();

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int zOrder = zOrderMap.TryGetValue(hwnd, out int z) ? z : int.MaxValue;

            var renderWidth = Double.IsNaN(ImageDisplay.Width) ? ImageDisplay.ActualWidth : ImageDisplay.Width;
            var renderHeight = Double.IsNaN(ImageDisplay.Height) ? ImageDisplay.ActualHeight : ImageDisplay.Height;

            double? monitorLeft = null, monitorTop = null, monitorWidth = null, monitorHeight = null;

            Rect windowBounds = this.WindowState == System.Windows.WindowState.Maximized
                ? this.RestoreBounds
                : new Rect(this.Left, this.Top, this.Width, this.Height);

            // Get DPI scaling factor to convert WPF DIPs to device pixels
            var source = PresentationSource.FromVisual(this);
            double dpiScaling = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;

            // Use the center of the window bounds to find which monitor it's on
            // Convert to device pixels for Win32 API call
            double centerX = (windowBounds.Left + windowBounds.Width / 2) * dpiScaling;
            double centerY = (windowBounds.Top + windowBounds.Height / 2) * dpiScaling;
            POINT pt = new POINT { X = (int)centerX, Y = (int)centerY };
            IntPtr hMonitor = MonitorFromPoint(pt, 2);

            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (GetMonitorInfo(hMonitor, ref mi))
            {
                monitorLeft = mi.rcMonitor.Left;
                monitorTop = mi.rcMonitor.Top;
                monitorWidth = mi.rcMonitor.Right - mi.rcMonitor.Left;
                monitorHeight = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
            }

            var state = new CloudlessWindowState()
            {
                ImagePath = currentlyDisplayedImagePath ?? "",
                Left = Left,
                Top = Top,
                Width = Width,
                Height = Height,
                CloudlessAppVersion = GetVersion(),
                IsMaximized = this.WindowState == System.Windows.WindowState.Maximized,
                IsMinimized = this.WindowState == System.Windows.WindowState.Minimized,
                Topmost = Topmost,
                Bottommost = Bottommost,
                DisplayMode = Cloudless.Properties.Settings.Default.DisplayMode,
                Zoom = imageScaleTransform.ScaleX,  // Y would be the same as X regardless
                PanX = imageTranslateTransform.X,
                PanY = imageTranslateTransform.Y,
                ZOrder = zOrder,
                RenderWidth = renderWidth,
                RenderHeight = renderHeight,
                PageIndex = windowPageIndex,
                WindowWasMaximizedPriorToHidingForPage = windowWasMaximizedPriorToHidingForPage,
                WindowWasMinimizedPriorToHidingForPage = windowWasMinimizedPriorToHidingForPage,
                MonitorLeft = monitorLeft,
                MonitorTop = monitorTop,
                MonitorWidth = monitorWidth,
                MonitorHeight = monitorHeight
            };

            bool isVideo = !string.IsNullOrEmpty(currentlyDisplayedImagePath) && FileTypeManager.IsVideoFile(Path.GetExtension(currentlyDisplayedImagePath));
            if (isVideo)
            {
                var videoPlayer = VideoHost.Content as Cloudless.PluginBase.IVideoPlayer;
                if (videoPlayer != null)
                {
                    state.Zoom = videoPlayer.GetVideoZoom();
                    (double panX, double panY) = videoPlayer.GetVideoPan();
                    state.PanX = panX;
                    state.PanY = panY;
                } 
            }

            state = UpdateWindowStateWithVideoInfo(state);
            return state;
        }

        // Separated this from main state method above, for use when we want to augment a pre-minimalization-state for workspace save (otherwise, e.g., we miss slideshow triggers set with 'all set triggers'), since the pre-min-state is used for off-page windows during workspace save.
        public CloudlessWindowState UpdateWindowStateWithVideoInfo(CloudlessWindowState state)
        {
            if (this._videoLoopStart.HasValue)
                state.LoopStartMs = this._videoLoopStart.Value.TotalMilliseconds;
            if (this._videoLoopEnd.HasValue)
                state.LoopEndMs = this._videoLoopEnd.Value.TotalMilliseconds;
            state.LoopMode = this._videoLoopMode;
            if (this._videoFlag.HasValue)
                state.FlagMs = this._videoFlag.Value.TotalMilliseconds;

            state.IsSynced = this._isVideoSynced;
            state.SlideshowTriggerCount = this.SlideshowTriggerCount > 0 ? this.SlideshowTriggerCount : null;
            state.IsMuted = this._windowVideoIsMuted;
            state.Volume = this._windowVideoVolume;

            return state;
        }

        // returns (window count saved, distinct page count, error message if applicable). Former int can be negative for errors.
        public (int, int, string?) SaveWorkspace(string workspaceName = "MainWorkspace", bool allowOverwrite = false, bool isSystem = false)
        {
            var snapshot = CaptureWorkspaceForSave(workspaceName, allowOverwrite, isSystem);
            if (snapshot.WindowCount < 0)
                return (snapshot.WindowCount, snapshot.PageCount, snapshot.Error);

            try
            {
                WorkspacePersistence.Save(snapshot.FilePath!, snapshot.Workspace!);
                return (snapshot.WindowCount, snapshot.PageCount, null);
            }
            catch (Exception e)
            {
                return (-1, 0, e.Message);
            }
        }

        private async Task<(int, int, string?)> SaveWorkspaceAsync(string workspaceName, bool allowOverwrite, bool isSystem)
        {
            var snapshot = CaptureWorkspaceForSave(workspaceName, allowOverwrite, isSystem);
            if (snapshot.WindowCount < 0)
                return (snapshot.WindowCount, snapshot.PageCount, snapshot.Error);

            try
            {
                await WorkspacePersistence.SaveAsync(snapshot.FilePath!, snapshot.Workspace!);
                return (snapshot.WindowCount, snapshot.PageCount, null);
            }
            catch (Exception e)
            {
                return (-1, 0, e.Message);
            }
        }

        private (int WindowCount, int PageCount, string? Error, string? FilePath, CloudlessWorkspace? Workspace) CaptureWorkspaceForSave(
            string workspaceName,
            bool allowOverwrite,
            bool isSystem)
        {
            try
            {
                if (!isSystem && IsReservedWorkspaceName(workspaceName))
                    return (-3, 0, null, null, null);

                if (!Directory.Exists(workspaceFilesPath))
                    Directory.CreateDirectory(workspaceFilesPath);

                if (!IsHomeWorkspaceName(workspaceName))
                    UpdateRecentlySavedAndLoadedWorkspaceNames(workspaceName);

                string workspaceFilePath = Path.Combine(workspaceFilesPath, workspaceName + ".cloudless");
                if (!allowOverwrite && File.Exists(workspaceFilePath))
                    return (-2, 0, null, null, null);

                var workspace = new CloudlessWorkspace
                {
                    WorkspaceName = workspaceName,
                    LayoutLocked = LayoutLocked
                };
                if (AutoSlideshowConfiguration.Command is string autoSlideshowCommand)
                {
                    if (CommandSyntaxValidator.TryParseAutoSlideshowCommand(autoSlideshowCommand, out _))
                    {
                        workspace.AutoSlideshowCommand = autoSlideshowCommand;
                    }
                    else
                    {
                        AutoSlideshowConfiguration.Clear();
                        Message("Invalid auto-slideshow command was not saved.");
                    }
                }

                var zOrder = GetZOrderForCurrentProcessWindows();
                foreach (var window in Application.Current.Windows.OfType<MainWindow>())
                {
                    CloudlessWindowState state;
                    if (window.WindowState == WindowState.Minimized)
                    {
                        state = window.stateUponMinimizing?.Clone() ?? window.GetWindowState(zOrder);
                        state.IsMinimized = true;
                        state.Topmost = window.Topmost;
                        state.Bottommost = window.Bottommost;
                        state = window.UpdateWindowStateWithVideoInfo(state);
                    }
                    else
                    {
                        state = window.GetWindowState(zOrder);
                    }

                    workspace.CloudlessWindows.Add(state);
                }

                workspace.CurrentPageIndex = GetCurrentPageIndex();
                int distinctPages = workspace.CloudlessWindows.Select(state => state.PageIndex).Distinct().Count();
                return (workspace.CloudlessWindows.Count, distinctPages, null, workspaceFilePath, workspace);
            }
            catch (Exception e)
            {
                return (-1, 0, e.Message, null, null);
            }
        }

        private async Task ShutdownAsync()
        {
            if (_shutdownInProgress)
                return;

            _shutdownInProgress = true;
            LoadingWindow? loadingWindow = null;
            bool shutdownStarted = false;
            string farewellMessage = ShutdownFarewellMessages[Random.Shared.Next(ShutdownFarewellMessages.Length)];
            string WithFarewell(string detail) => $"{detail}\n\n{farewellMessage}";
            try
            {
                try
                {
                    loadingWindow = new LoadingWindow();
                    loadingWindow.SetMessage("Shutting down Cloudless...", WithFarewell("Saving undo snapshot..."));
                    loadingWindow.Show();
                    await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to show shutdown loading window: {ex}");
                    loadingWindow?.Close();
                    loadingWindow = null;
                }

                (int windowCount, _, string? error) = await SaveWorkspaceAsync(
                    UNDOCLOSEALL_NAME,
                    allowOverwrite: true,
                    isSystem: true);
                if (windowCount < 0)
                {
                    Message("Failed to save workspace before closing all windows: " + (error ?? "Unexpected error."));
                    return;
                }

                var windowsToClose = Application.Current.Windows
                    .OfType<MainWindow>()
                    .Where(window => window != this)
                    .ToArray();
                if (windowsToClose.Length > 0)
                {
                    loadingWindow?.SetMessage(
                        "Shutting down Cloudless...",
                        WithFarewell("Closing other windows..."));
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                    foreach (var window in windowsToClose)
                        window.Close();
                }

                loadingWindow?.SetMessage("Shutting down Cloudless...", WithFarewell("Stopping background services..."));
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);

                shutdownStarted = true;
                MouseModeRadialManager.Shutdown();
                Application.Current.Shutdown();
            }
            finally
            {
                loadingWindow?.Close();
                if (!shutdownStarted)
                    _shutdownInProgress = false;
            }
        }

        private async Task<bool> ResetWorkspace()
        {
            LoadingWindow? loadingWindow = null;
            try
            {
                try
                {
                    loadingWindow = new LoadingWindow();
                    loadingWindow.SetMessage("Resetting workspace...", "Saving undo snapshot...");
                    loadingWindow.Show();
                    await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to show reset loading window: {ex}");
                    loadingWindow?.Close();
                    loadingWindow = null;
                }

                LoadingWindow? progressWindow = loadingWindow;
                IProgress<LoadingStatus>? progress = progressWindow == null
                    ? null
                    : new Progress<LoadingStatus>(status =>
                    {
                        if (progressWindow.IsVisible)
                            progressWindow.SetMessage(status.Title, status.Detail, status.ProvideVlcDetail);
                    });

                (int windowCount, _, string? error) = await SaveWorkspaceAsync(
                    UNDOCLOSEALL_NAME,
                    allowOverwrite: true,
                    isSystem: true);
                if (windowCount < 0)
                {
                    Message("Failed to save workspace before closing all windows: " + (error ?? "Unexpected error."));
                    return false;
                }

                progress?.Report(new LoadingStatus("Resetting workspace...", "Switching to page 1..."));
                await ExecuteCommand("p 1");  // TODO maybe replace with direct invocation for cleaner history

                SlideshowManager.Stop();
                SlideshowManager.ClearTriggers();
                InputDisplayManager.Shutdown();
                GlobalMouseModeManager.Reset();
                LayoutLocked = false;

                var windowsToClose = Application.Current.Windows.OfType<MainWindow>().ToArray();
                for (int index = 0; index < windowsToClose.Length; index++)
                {
                    progress?.Report(new LoadingStatus(
                        "Resetting workspace...",
                        $"Closing window {index + 1} of {windowsToClose.Length}..."));
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                    windowsToClose[index].Close();
                }

                progress?.Report(new LoadingStatus("Resetting workspace...", "Creating a fresh window..."));
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                var freshWindow = new MainWindow(null, startUp: false);
                Application.Current.MainWindow = freshWindow;
                freshWindow.Show();
                freshWindow.Activate();
                loadingWindow?.Close();
                loadingWindow = null;
                freshWindow.Message("Reset done. Undo with 'ws undocloseall'.");
                return true;
            }
            finally
            {
                loadingWindow?.Close();
            }
        }

        internal static bool SaveWorkspaceBeforeCloseAll()
        {
            MainWindow? mainWindow = Application.Current?.Windows.OfType<MainWindow>().FirstOrDefault();
            if (mainWindow == null)
                return true;

            (int windowCount, _, string? error) = mainWindow.SaveWorkspace(UNDOCLOSEALL_NAME, allowOverwrite: true, isSystem: true);
            if (windowCount >= 0)
                return true;

            mainWindow.Message("Failed to save workspace before closing all windows: " + (error ?? "Unexpected error."));
            return false;
        }

        private void CloseAllOtherInstances()
        {
            foreach (var window in Application.Current.Windows
                .OfType<MainWindow>()
                .Where(window => window != this)
                .ToArray())
            {
                window.Close();
            }
        }

        private void CloseWorkspaceOriginInstances()
        {
            foreach (var window in Application.Current.Windows.OfType<MainWindow>())
            {
                if (window.imageOriginalWorkspaceName != null && window.imageOriginalWorkspaceName.Equals(this.imageOriginalWorkspaceName) && window != this)
                    window.Close();

            }
            Close();
        }

        private void CloseEmptyInstances()
        {
            foreach (var window in Application.Current.Windows.OfType<MainWindow>())
            {
                if (string.IsNullOrEmpty(window.currentlyDisplayedImagePath) && window != this)
                    window.Close();
            }

            if (string.IsNullOrEmpty(currentlyDisplayedImagePath))
                Close();
        }

        private void MinimizeAllOtherInstances()
        {
            var windowsToMinimize = Application.Current.Windows
                .OfType<MainWindow>()
                .Where(w => w != this)
                .ToList();

            foreach (var w in windowsToMinimize)
            {
                w.WindowState = WindowState.Minimized;
            }
        }

        private void MinimizeWorkspaceOriginInstances()
        {
            foreach (var window in Application.Current.Windows.OfType<MainWindow>())
            {
                if (window.imageOriginalWorkspaceName != null && window.imageOriginalWorkspaceName.Equals(this.imageOriginalWorkspaceName))
                    window.WindowState = WindowState.Minimized;
            }
        }

        private void Deflash()
        {
            int APPROACH = 2;
            foreach (var window in Application.Current.Windows.OfType<MainWindow>())
            {
                if (window.WindowState != WindowState.Minimized)  // window != this && 
                {
                    if (APPROACH == 1)
                    {
                        WindowState prevState = window.WindowState;
                        window.WindowState = WindowState.Minimized;
                        window.WindowState = prevState;
                    }
                    else if (APPROACH == 2)
                    {
                        window.Hide();
                        window.Show();
                    }
                    else if (APPROACH == 3)
                    {
                        window.Hide();
                        window.ShowInTaskbar = false;
                        window.ShowInTaskbar = true;
                        window.Show();
                    }
                    //window.ShowInTaskbar = false;
                    //window.ShowInTaskbar = true;
                }
            }
        }

        private void UnminimizeAllOtherInstances()
        {
            var windowsToUnminimize = Application.Current.Windows
                .OfType<MainWindow>()
                .Where(w => w != this)
                .ToList();

            foreach (var w in windowsToUnminimize)
            {
                w.UnminimizeWindow();
            }
        }

        private void UnminimizeWindow()
        {
            if (WindowState != WindowState.Minimized)
                return;

            windowWasMinimizedPriorToHidingForPage = false;
            if (!IsVisible)
                return;

            WindowState = WindowState.Normal;
        }

        private void UnminimizeWorkspaceOriginInstances()
        {
            foreach (var window in Application.Current.Windows.OfType<MainWindow>())
            {
                if (window.imageOriginalWorkspaceName != null && window.imageOriginalWorkspaceName.Equals(this.imageOriginalWorkspaceName))
                    window.UnminimizeWindow();
            }
        }

        public async Task<bool> PreviewWorkspace(string workspaceName = "")
        {
            // TODO adjust gallery window to account for isMinimized: add a graphic or something. Maybe reduced opacity thumb with a mini banner label.

            if (string.IsNullOrEmpty(workspaceName))
            {
                var win = new GalleryWindow(new List<string>(), title: "Workspace Preview: (none selected)", workspaceName: workspaceName);
                win.Owner = this;
                win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                win.Show();

                return true;
            }

            try
            {
                string workspaceFilePath = Path.Combine(workspaceFilesPath, workspaceName + ".cloudless");
                // TODO I think this fails if user has the file open for reading in a text editor?
                string json = File.ReadAllText(workspaceFilePath);

                var workspace = JsonSerializer.Deserialize<CloudlessWorkspace>(json);

                if (workspace == null)
                {
                    Message("Invalid workspace file.");
                    return false;
                }

                var wsFiles = workspace.CloudlessWindows.Select(cw => cw.ImagePath);

                var win = new GalleryWindow(wsFiles, title: "Workspace Preview: " + workspaceName, workspaceName: workspaceName);
                win.Owner = this;
                win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                win.Show();

                return true;
            }
            catch (FileNotFoundException)
            {
                Message("Workspace file not found.");
                return false;
            }
            catch (Exception)
            {
                Message("Unexpected error previewing workspace.");
                return false;
            }
        }

        public void RevealWorkspaceName()
        {
            if (imageOriginalWorkspaceName == null)
            {
                Message("This image did not come directly from loading a workspace.");
            }
            else
            {
                Message("Workspace: " + imageOriginalWorkspaceName);
            }
        }

        private bool RunAutoSlideshow()
        {
            if (AutoSlideshowConfiguration.Command == null)
            {
                Message("No auto-slideshow is configured.");
                return true;
            }

            if (!AutoSlideshowConfiguration.TryGetParsedCommand(out CommandParseResult? parsed))
            {
                Message("Invalid auto-slideshow command. It was not run.");
                return false;
            }

            return ExecuteSlideshowCommand(parsed!);
        }

        internal bool RunConfiguredAutoSlideshow()
        {
            return RunAutoSlideshow();
        }

        private bool SetAutoSlideshow(string command)
        {
            if (!AutoSlideshowConfiguration.TrySet(command))
            {
                Message("Invalid auto-slideshow command. Provide a slideshow-start command only, such as 'ss shuffle 180' or 'ss triggers'.");
                return false;
            }

            Message($"Auto-slideshow set: {AutoSlideshowConfiguration.Command}");
            return true;
        }

        private bool ViewAutoSlideshow()
        {
            if (AutoSlideshowConfiguration.Command == null)
            {
                Message("No auto-slideshow is configured.");
                return true;
            }

            if (!AutoSlideshowConfiguration.TryGetParsedCommand(out _))
            {
                Message("Invalid auto-slideshow command. It is not displayed as a valid command.");
                return false;
            }

            Message($"Auto-slideshow: {AutoSlideshowConfiguration.Command}");
            return true;
        }

        private bool ClearAutoSlideshow()
        {
            AutoSlideshowConfiguration.Clear();
            Message("Auto-slideshow cleared.");
            return true;
        }

        public bool RenameWorkspace(string[] workspaceNames)  // TODO should update "recent workspaces" logic to be smart about this renaming
        {
            try
            {
                if (workspaceNames.Length != 2)
                {
                    Message("Unexpected parameters. Use: ws rename [workspace name to replace] [new workspace name]");
                    return false;
                }

                string from = workspaceNames[0].Trim();
                string to = workspaceNames[1].Trim();

                string oldWorkspaceFilePath = Path.Combine(workspaceFilesPath, from + ".cloudless");
                string newWorkspaceFilePath = Path.Combine(workspaceFilesPath, to + ".cloudless");

                if (!File.Exists(oldWorkspaceFilePath))
                {
                    throw new FileNotFoundException();
                }
                if (File.Exists(newWorkspaceFilePath))
                {
                    Message("Failed to rename: there is already a workspace named " + to);
                    return false;
                }

                File.Move(oldWorkspaceFilePath, newWorkspaceFilePath);
                return true;
            }
            catch (FileNotFoundException)
            {
                Message("Workspace file not found.");
                return false;
            }
            catch (Exception)
            {
                Message("Unexpected error renaming workspace.");
                return false;
            }
        }

        public bool DeleteWorkspace(string workspaceName)
        {
            try
            {
                string workspaceFilePath = Path.Combine(workspaceFilesPath, workspaceName + ".cloudless");

                if (!File.Exists(workspaceFilePath))
                {
                    throw new FileNotFoundException();
                }

                File.Delete(workspaceFilePath);
                return true;
            }
            catch (FileNotFoundException)
            {
                Message("Workspace file not found.");
                return false;
            }
            catch (Exception)
            {
                Message("Unexpected error deleting workspace.");
                return false;
            }
        }

        // returns whether successful
        public async Task<bool> LoadWorkspace(string workspaceName = "MainWorkspace", bool merge = false)
        {
            if (IsHomeWorkspaceName(workspaceName) && !File.Exists(HomeWorkspaceFilePath))
            {
                Message("Home workspace is not configured. Save one with 'ws save home'.");
                return false;
            }

            LoadingWindow? loadingWindow = null;

            try
            {
                // Clear any slideshow trigger registrations/state before loading a new workspace
                try { SlideshowManager.ClearTriggers(); } catch { }

                // Show loading window. Set initial title to avoid a later resize that moves the window.
                loadingWindow = new LoadingWindow();
                loadingWindow.SetMessage("Loading workspace...", "Saving undo snapshot...", stage: LoadingStage.SavingSnapshot);
                loadingWindow.Show();

                // Allow the window to render
                await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            }
            catch
            {
                // If loading window fails to show, continue anyway
            }

            LoadingWindow? progressWindow = loadingWindow;
            IProgress<LoadingStatus>? progress = progressWindow == null
                ? null
                : new Progress<LoadingStatus>(status =>
                {
                    if (progressWindow.IsVisible)
                        progressWindow.SetMessage(status.Title, status.Detail, status.ProvideVlcDetail, status.Stage);
                });

            // if loading undoload, we want to save to undoload_slot, load undoload, then delete undoload and replace it with renamed undoload_slot.
            try
            {
                progress?.Report(new LoadingStatus(
                    "Loading workspace...",
                    "Saving undo snapshot...",
                    Stage: LoadingStage.SavingSnapshot));
                string snapshotName = workspaceName switch
                {
                    UNDOLOAD_NAME => UNDOLOAD_SLOT_NAME,
                    UNDOCLOSEALL_NAME => UNDOCLOSEALL_SLOT_NAME,
                    _ => UNDOLOAD_NAME
                };
                (int snapshotWindowCount, _, string? snapshotError) = await SaveWorkspaceAsync(
                    snapshotName,
                    allowOverwrite: true,
                    isSystem: true);
                if (snapshotWindowCount < 0)
                {
                    Message("Failed to save a workspace snapshot before loading: " + (snapshotError ?? "Unexpected error."));
                    loadingWindow?.Close();
                    return false;
                }
            }
            catch (Exception ex)
            {
                Message("Failed to save a workspace snapshot before loading: " + ex.Message);
                loadingWindow?.Close();
                return false;
            }

            try
            {
                if (!IsHomeWorkspaceName(workspaceName))
                    UpdateRecentlySavedAndLoadedWorkspaceNames(workspaceName);

                progress?.Report(new LoadingStatus(
                    "Loading workspace...",
                    "Reading workspace file...",
                    Stage: LoadingStage.ReadingWorkspace));
                string workspaceFilePath = Path.Combine(workspaceFilesPath, workspaceName + ".cloudless");
                // TODO I think this fails if user has the file open for reading in a text editor?
                var workspace = await WorkspacePersistence.LoadAsync(workspaceFilePath);

                if (workspace == null)
                {
                    Message("Invalid workspace file.");
                    loadingWindow?.Close();
                    return false;
                }

                workspace.WorkspaceName = workspaceName;
                ApplyLayoutLockState(workspace.LayoutLocked);

                bool hasVideoFiles = workspace.CloudlessWindows.Any(w =>
                {
                    string ext = Path.GetExtension(w.ImagePath).ToLower();
                    return ext == ".webm" || ext == ".mkv" || ext == ".mp4";
                });

                progress?.Report(new LoadingStatus(
                    "Loading workspace...",
                    merge ? "Preparing to merge workspace..." : "Closing existing windows...",
                    hasVideoFiles,
                    LoadingStage.PreparingWindows));
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                if (!merge)
                {
                    //Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    this.CloseAllOtherInstances();
                    //Thread.Sleep(150); // brief grace period (optional but helps UX)
                    MinimizeWindow();
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                    await CreateWindowsForWorkspace(workspace, progress, hasVideoFiles);
                    this.Close();
                }
                else
                {
                    await CreateWindowsForWorkspace(workspace, progress, hasVideoFiles);
                }

                bool autoSlideshowIsValid = AutoSlideshowConfiguration.Load(workspace.AutoSlideshowCommand);
                MainWindow? commandWindow = Application.Current.Windows.OfType<MainWindow>()
                    .FirstOrDefault(window => window.IsVisible && window.windowPageIndex == workspace.CurrentPageIndex)
                    ?? Application.Current.Windows.OfType<MainWindow>().FirstOrDefault(window => window.IsVisible);

                progress?.Report(new LoadingStatus(
                    "Loading workspace...",
                    autoSlideshowIsValid && AutoSlideshowConfiguration.Command != null
                        ? "Starting configured slideshow..."
                        : "Finishing workspace setup...",
                    Stage: LoadingStage.Finishing));
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                loadingWindow?.Close();
                loadingWindow = null;

                if (!autoSlideshowIsValid)
                {
                    if (commandWindow != null)
                        commandWindow.Message($"Invalid auto-slideshow command in workspace '{workspaceName}'. It was not run.");
                    else
                        MessageBox.Show($"Invalid auto-slideshow command in workspace '{workspaceName}'. It was not run.", "Cloudless", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else if (AutoSlideshowConfiguration.Command != null)
                {
                    if (commandWindow != null)
                        commandWindow.RunConfiguredAutoSlideshow();
                    else
                        MessageBox.Show($"Auto-slideshow for workspace '{workspaceName}' could not start because no windows were loaded.", "Cloudless", MessageBoxButton.OK, MessageBoxImage.Information);
                }

                return true;
            }
            catch (FileNotFoundException ex)
            {
                Message("Workspace file not found.");
                loadingWindow?.Close();
                return false;
            }
            catch (Exception ex)
            {
                Message("Unexpected error loading workspace.");
                loadingWindow?.Close();
                return false;
            }
            finally
            {
                if (Application.Current != null)
                {
                    foreach (MainWindow window in Application.Current.Windows.OfType<MainWindow>())
                        window.RestoreWorkspaceLoadVisibility();
                }

                // Close loading window when done (if it's still open)
                loadingWindow?.Close();
            }
        }

        private async Task<MainWindow> CreateWindowForWorkspace(
            CloudlessWindowState state,
            string workspaceName,
            int currentPageIndex,
            IReadOnlyDictionary<string, Task<string[]>> directoryFilesByPath)
        {
            var window = new MainWindow(state.ImagePath, state.Width, state.Height, workspaceLoad: true);
            window.WorkspaceLoadInProgress = true;
            window.WorkspaceLoadZOrder = state.ZOrder;

            // Pre-position the window before showing it to the target monitor
            // This prevents WPF from defaulting to the primary monitor
            if (state.MonitorLeft.HasValue && state.MonitorTop.HasValue)
            {
                window.Left = state.MonitorLeft.Value + 20;
                window.Top = state.MonitorTop.Value + 20;
            }
            else
            {
                window.Left = state.Left;
                window.Top = state.Top;
            }

            string? directory = Path.GetDirectoryName(state.ImagePath);
            Task<string[]>? directoryFiles = null;
            if (!string.IsNullOrEmpty(directory))
                directoryFilesByPath.TryGetValue(directory, out directoryFiles);
            await window.LoadImage(state.ImagePath, false, directoryFiles);
            if (!state.IsMaximized)  // maximized windows deferred till later to help finding proper display
                await window.ApplyWindowState(state);
            return window;
        }

        private void SuppressWorkspaceLoadVisibility()
        {
            if (!Cloudless.Properties.Settings.Default.HideWorkspaceWindowsDuringLoad || _opacityBeforeWorkspaceLoad.HasValue)
                return;

            _opacityBeforeWorkspaceLoad = Opacity;
            Opacity = 0;
        }

        internal void RestoreWorkspaceLoadVisibility()
        {
            if (_opacityBeforeWorkspaceLoad is not double opacity)
                return;

            Opacity = opacity;
            _opacityBeforeWorkspaceLoad = null;
        }

        public Task CreateWindowsForWorkspace(CloudlessWorkspace workspace) =>
            CreateWindowsForWorkspace(workspace, null, false);

        private async Task CreateWindowsForWorkspace(
            CloudlessWorkspace workspace,
            IProgress<LoadingStatus>? progress = null,
            bool provideVlcDetail = false)
        {
            var zOrderedWindows = workspace.CloudlessWindows.OrderByDescending(w => w.ZOrder).ToList();
            List<(MainWindow, CloudlessWindowState)> createdWindowsWithStates = new List<(MainWindow, CloudlessWindowState)>();

            var supportedExtensions = supportedFileTypes.ToHashSet(StringComparer.OrdinalIgnoreCase);
            string sortOrder = Settings.Default.ImageDirectorySortOrder;
            var directoryFilesByPath = new Dictionary<string, Task<string[]>>(StringComparer.OrdinalIgnoreCase);
            foreach (string directory in zOrderedWindows
                .Select(state => Path.GetDirectoryName(state.ImagePath))
                .Where(directory => !string.IsNullOrEmpty(directory))
                .Select(directory => directory!)
                .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                directoryFilesByPath[directory] = Task.Run(async () =>
                {
                    await WorkspaceDirectoryReadSlots.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        string[] files = Directory.GetFiles(directory, "*.*")
                            .Where(path => supportedExtensions.Contains(Path.GetExtension(path)))
                            .ToArray();
                        return SortImageFiles(files, sortOrder);
                    }
                    finally
                    {
                        WorkspaceDirectoryReadSlots.Release();
                    }
                });
            }

            using var imageWindowLoadSlots = new SemaphoreSlim(2);
            using var serializedWindowLoadSlots = new SemaphoreSlim(1);

            async Task<(MainWindow Window, CloudlessWindowState State)> LoadWorkspaceWindowAsync(int index)
            {
                var state = zOrderedWindows[index];
                string extension = Path.GetExtension(state.ImagePath).ToLowerInvariant();
                bool requiresSerializedLoad = extension == ".gif" || FileTypeManager.GetFileTypeByExtension(extension)?.IsVideo == true;
                SemaphoreSlim loadSlots = requiresSerializedLoad ? serializedWindowLoadSlots : imageWindowLoadSlots;
                await loadSlots.WaitAsync();
                try
                {
                    string fileName = Path.GetFileName(state.ImagePath);
                    if (fileName.Length > 48)
                        fileName = fileName[..45] + "...";
                    string detail = string.IsNullOrEmpty(fileName)
                        ? $"Loading window {index + 1} of {zOrderedWindows.Count}..."
                        : $"Loading window {index + 1} of {zOrderedWindows.Count}: {fileName}";
                    progress?.Report(new LoadingStatus(
                        "Loading workspace...",
                        detail,
                        provideVlcDetail,
                        LoadingStage.LoadingWindows));
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                    var window = await CreateWindowForWorkspace(state, workspace.WorkspaceName ?? string.Empty, workspace.CurrentPageIndex, directoryFilesByPath);
                    return (window, state);
                }
                finally
                {
                    loadSlots.Release();
                }
            }

            var windowLoadTasks = Enumerable.Range(0, zOrderedWindows.Count)
                .Select(LoadWorkspaceWindowAsync)
                .ToArray();
            createdWindowsWithStates.AddRange(await Task.WhenAll(windowLoadTasks));

            // Show all windows on UI thread
            progress?.Report(new LoadingStatus(
                "Loading workspace...",
                "Restoring windows...",
                provideVlcDetail,
                LoadingStage.RestoringWindows));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            var windowsInZOrder = createdWindowsWithStates
                .OrderByDescending(w => w.Item1.WorkspaceLoadZOrder)
                .ToList();
            foreach (var (window, _) in windowsInZOrder)
            {
                window.SuppressWorkspaceLoadVisibility();
                window.Show();
            }

            foreach (var (window, state) in windowsInZOrder)
            {
                if (state.IsMaximized)
                    await window.ApplyWindowState(state);
            }

            // Activate in reverse z-order (highest z-order last, so it ends up on top)
            foreach (var (window, _) in windowsInZOrder)
            {
                window.Activate();
            }

            // Start post-processing for all loaded windows and capture Tasks so we can
            // wait for them to complete before performing page swap. Each call returns
            // a Task which completes when the per-window deferred post-processing finishes.
            var postProcessTasks = new List<Task>();
            foreach (var (window, state) in createdWindowsWithStates.OrderByDescending(w => w.Item1.WorkspaceLoadZOrder))
            {
                var t = window.PostProcessLoadedWindowDeferred(state, workspace.WorkspaceName, workspace.CurrentPageIndex);
                if (t != null)
                    postProcessTasks.Add(t);
            }

            // Apply theme to all newly created workspace windows
            // (they were created with workspaceLoad: true, so they skipped ApplyThemeToWindow in their constructor)
            var theme = Cloudless.Properties.Settings.Default["Theme"] as string;
            foreach (var (window, _) in createdWindowsWithStates)
            {
                ThemeManager.ApplyThemeToWindow(window);
            }

            List<string> paths = zOrderedWindows.Select(w => w.ImagePath).Where(p => !string.IsNullOrEmpty(p)).ToList();
            foreach (var path in paths)
            {
                if (File.Exists(path))
                {
                    AddToRecentFiles(path, save: false);
                }
            }
            SaveRecentFiles();

            progress?.Report(new LoadingStatus(
                "Loading workspace...",
                "Restoring layout and page...",
                provideVlcDetail,
                LoadingStage.RestoringLayout));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);

            // Wait for all per-window post-processing to finish before swapping pages.
            if (postProcessTasks.Count > 0)
                await Task.WhenAll(postProcessTasks);

            if (workspace.CurrentPageIndex != GetCurrentPageIndex())
                SwapViewToPage(workspace.CurrentPageIndex);

            foreach (var (window, state) in createdWindowsWithStates
                .OrderByDescending(entry => entry.Item1.WorkspaceLoadZOrder))
            {
                window.Topmost = state.Topmost;
                window.Bottommost = state.Bottommost && !state.Topmost;
            }

            foreach (var (window, _) in createdWindowsWithStates
                .Where(entry => entry.Item2.Bottommost && !entry.Item2.Topmost)
                .OrderByDescending(entry => entry.Item1.WorkspaceLoadZOrder))
                window.SendWindowToBack();

            foreach (var (window, _) in createdWindowsWithStates)
                window.RestoreWorkspaceLoadVisibility();

        }

        public async Task ApplyWindowState(CloudlessWindowState state)
        {
            WorkspaceLoadInProgress = true;

            //Cloudless.Properties.Settings.Default.DisplayMode = state.DisplayMode;
            //ApplyDisplayMode();
            // This gets weird and complicated since all instances share the same config file. It might make sense to just default all windows to a best fit mode.
            // Anyway, it's hard to imagine a use case where someone would really want a workspace with mixed modes.

            ResizeWindow(state.Width, state.Height);
            RepositionWindow(state.Left, state.Top);

            if (state.IsMaximized)
            {
                // If we saved monitor info, place the window within that monitor prior to maximizing so it maximizes on same display
                if (state.MonitorLeft.HasValue && state.MonitorTop.HasValue)
                {
                    double targetLeft = state.MonitorLeft.Value + 20;
                    double targetTop = state.MonitorTop.Value + 20;
                    RepositionWindow(targetLeft, targetTop);

                    // Force layout to complete and window to render at new position
                    await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
                    await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Input);
                }

                await ToggleFullscreen(allowWhenLayoutLocked: true);
                await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
                await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Input);
            }

            if (state.DisplayMode.ToLower().StartsWith("best"))  // best fit or zoomless best fit
            {
                bool isVideo = FileTypeManager.IsVideoFile(Path.GetExtension(currentlyDisplayedImagePath ?? ""));
                if (isVideo)
                {
                    var videoPlayer = VideoHost.Content as Cloudless.PluginBase.IVideoPlayer;
                    if (videoPlayer != null)
                    {
                        videoPlayer.ResetVideoPanZoom();
                        videoPlayer.SetVideoZoom(state.Zoom, VideoHost.ActualWidth / 2, VideoHost.ActualHeight / 2, constrainPan: false);
                        videoPlayer.PanVideoBy(state.PanX, state.PanY, constrainToBounds: false);
                    }
                }
                else
                {
                    if (imageScaleTransform == null || imageTranslateTransform == null) throw new NullReferenceException();

                    // This essentially applies cropping
                    await ToggleCropMode(true, true);
                    ImageDisplay.Width = state.RenderWidth;
                    ImageDisplay.Height = state.RenderHeight;

                    imageScaleTransform.ScaleX = state.Zoom;
                    imageScaleTransform.ScaleY = state.Zoom;
                    imageTranslateTransform.X = state.PanX;
                    imageTranslateTransform.Y = state.PanY;

                    //ToggleCropMode(false, true);  // toggling this here is too early and causes the image to be resized undesirably.
                }
            }
        }

        internal async Task RestoreVideoPanZoomAfterLayout(CloudlessWindowState state)
        {
            if (VideoHost.Content is not Cloudless.PluginBase.IVideoPlayer videoPlayer)
                return;

            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Input);

            videoPlayer.ResetVideoPanZoom();
            var videoControl = VideoHost.Content as FrameworkElement;
            double centerX = videoControl?.ActualWidth > 0 ? videoControl.ActualWidth / 2 : VideoHost.ActualWidth / 2;
            double centerY = videoControl?.ActualHeight > 0 ? videoControl.ActualHeight / 2 : VideoHost.ActualHeight / 2;
            videoPlayer.SetVideoZoom(state.Zoom, centerX, centerY, constrainPan: false);
            videoPlayer.PanVideoBy(state.PanX, state.PanY, constrainToBounds: false);
        }

        public async Task PostProcessLoadedWindow(CloudlessWindowState state, string? workspaceName = null, int startingPageIndex = 1, bool isDuplicating = false)
        {
            Show();

            if (state.PageIndex == startingPageIndex)
            {
                if (state.IsMinimized)
                    MinimizeWindow(state);  // this must be done after calling Show() on window, or else image is re-rendered improperly later
            }
            else
            {
                if (state.WindowWasMaximizedPriorToHidingForPage)
                    WindowState = WindowState.Maximized;
                if (state.WindowWasMinimizedPriorToHidingForPage)
                    MinimizeWindow(state);
            }

            if (!isDuplicating)
                SendWindowToPage(state.PageIndex);

            Topmost = state.Topmost;
            Bottommost = state.Bottommost && !state.Topmost;
            if (Bottommost)
                SendWindowToBack();

            await ToggleCropMode(setTo: false, silent: true);

            imageOriginalWorkspaceName = workspaceName;
            SetVideoLoopMode(state.LoopMode ?? VideoLoopMode.Loop);
            // Apply any saved video loop range for this window
            try
            {
                if ((state.LoopStartMs.HasValue || state.LoopEndMs.HasValue) && VideoHost.Content is Cloudless.PluginBase.IVideoPlayer vp)
                {
                    TimeSpan? s = state.LoopStartMs.HasValue ? TimeSpan.FromMilliseconds(state.LoopStartMs.Value) : null;
                    TimeSpan? e = state.LoopEndMs.HasValue ? TimeSpan.FromMilliseconds(state.LoopEndMs.Value) : null;
                    vp.SetLoopRange(s, e);
                    // update host-side tracking fields so UI/commands reflect the loaded state
                    this._videoLoopStart = s;
                    this._videoLoopEnd = e;
                }
                ApplyVideoStopAtEnd();
                // Apply saved flag if present
                if (state.FlagMs.HasValue)
                {
                    this._videoFlag = TimeSpan.FromMilliseconds(state.FlagMs.Value);
                    // Refresh video controls UI to reflect loaded flag
                    UpdateVideoControls();
                    _videoControlsWindow?.UpdateLoopMarkers();
                }
            }
            catch (Exception ex)
            {
                // Non-fatal: plugin may not support loop ranges or may not be ready yet
                Console.WriteLine($"Failed to apply saved loop range: {ex.Message}");
            }

            if (state.SlideshowTriggerCount.HasValue && state.SlideshowTriggerCount > 0)
            {
                SetSlideshowTrigger(state.SlideshowTriggerCount.Value);
            }
            if (state.IsSynced == true)
            {
                SetSync(true);
            }

            // Apply any saved video playback state (mute and volume)
            try
            {
                if (state.IsMuted.HasValue || state.Volume.HasValue)
                {
                    // Restore mute and volume state from workspace
                    if (state.IsMuted.HasValue)
                        this._windowVideoIsMuted = state.IsMuted.Value;
                    if (state.Volume.HasValue)
                        this._windowVideoVolume = ClampVideoVolume(state.Volume.Value);

                    // If video player is already loaded, apply state immediately
                    if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer vp2)
                    {
                        if (state.IsMuted.HasValue)
                        {
                            if (state.IsMuted.Value)
                                vp2.Mute();
                            else
                                vp2.Unmute();
                        }
                        if (state.Volume.HasValue)
                            SetVideoVolume(vp2, state.Volume.Value);
                    }
                }
            }
            catch (Exception ex)
            {
                // Non-fatal: video may not be loaded yet or plugin may not support these operations
                Console.WriteLine($"Failed to apply saved video state: {ex.Message}");
            }

            ShowInTaskbar = false;  // this toggle prevents a bunch of annoying flashes for each new window in taskbar when opening a workspace from File Explrorer
            Activate();
            ShowInTaskbar = true;

            WorkspaceLoadInProgress = false;
        }

        /// <summary>
        /// Post-processing that is deferred to run asynchronously after windows are shown.
        /// All UI operations must be dispatched back to the UI thread.
        /// </summary>
        public async Task PostProcessLoadedWindowDeferred(CloudlessWindowState state, string? workspaceName = null, int startingPageIndex = 1, bool isDuplicating = false)
        {
            // All WPF operations must be marshaled back to the UI thread via Dispatcher
            await Dispatcher.InvokeAsync(async () =>
            {
                if (state.PageIndex == startingPageIndex)
                {
                    if (state.IsMinimized && state.WindowWasMinimizedPriorToHidingForPage)
                        MinimizeWindow(state);
                }
                else
                {
                    if (state.WindowWasMaximizedPriorToHidingForPage)
                        WindowState = WindowState.Maximized;
                    if (state.WindowWasMinimizedPriorToHidingForPage)
                        MinimizeWindow(state);
                }

                if (!isDuplicating)
                    SendWindowToPage(state.PageIndex);

                await ToggleCropMode(setTo: false, silent: true);

                imageOriginalWorkspaceName = workspaceName;
                SetVideoLoopMode(state.LoopMode ?? VideoLoopMode.Loop);
                // Apply any saved video loop range for this window
                try
                {
                    if ((state.LoopStartMs.HasValue || state.LoopEndMs.HasValue) && VideoHost.Content is Cloudless.PluginBase.IVideoPlayer vp)
                    {
                        TimeSpan? s = state.LoopStartMs.HasValue ? TimeSpan.FromMilliseconds(state.LoopStartMs.Value) : null;
                        TimeSpan? e = state.LoopEndMs.HasValue ? TimeSpan.FromMilliseconds(state.LoopEndMs.Value) : null;
                        this._videoLoopStart = s;
                        this._videoLoopEnd = e;
                        vp.SetLoopRange(s, e);
                    }
                    ApplyVideoStopAtEnd();
                    // Apply saved flag if present (deferred path)
                    if (state.FlagMs.HasValue)
                    {
                        this._videoFlag = TimeSpan.FromMilliseconds(state.FlagMs.Value);
                        UpdateVideoControls();
                        _videoControlsWindow?.UpdateLoopMarkers();
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Failed to apply saved loop range: {ex.Message}");
                }

                if (state.SlideshowTriggerCount.HasValue && state.SlideshowTriggerCount > 0)
                {
                    SetSlideshowTrigger(state.SlideshowTriggerCount.Value);
                }
                if (state.IsSynced == true)
                {
                    SetSync(true);
                }

                // Apply any saved video playback state (mute and volume)
                try
                {
                    if (state.IsMuted.HasValue || state.Volume.HasValue)
                    {
                        // Restore mute and volume state from workspace
                        if (state.IsMuted.HasValue)
                            this._windowVideoIsMuted = state.IsMuted.Value;
                        if (state.Volume.HasValue)
                            this._windowVideoVolume = ClampVideoVolume(state.Volume.Value);

                        // If video player is already loaded, apply state immediately
                        if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer vp2)
                        {
                            if (state.IsMuted.HasValue)
                            {
                                if (state.IsMuted.Value)
                                    vp2.Mute();
                                else
                                    vp2.Unmute();
                            }
                            if (state.Volume.HasValue)
                                SetVideoVolume(vp2, state.Volume.Value);
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Non-fatal: video may not be loaded yet or plugin may not support these operations
                    Console.WriteLine($"Failed to apply saved video state: {ex.Message}");
                }

                ShowInTaskbar = false;
                ShowInTaskbar = true;

                Topmost = state.Topmost;
                Bottommost = state.Bottommost && !state.Topmost;
                if (Bottommost)
                    SendWindowToBack();

                WorkspaceLoadInProgress = false;
            });
        }

        static Dictionary<IntPtr, int> GetZOrderForCurrentProcessWindows()
        {
            var result = new Dictionary<IntPtr, int>();
            uint currentPid = (uint)Process.GetCurrentProcess().Id;

            int z = 0;
            IntPtr hwnd = NativeMethods.GetTopWindow(IntPtr.Zero);

            while (hwnd != IntPtr.Zero)
            {
                NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);

                if (pid == currentPid)
                {
                    result[hwnd] = z++;
                }

                hwnd = NativeMethods.GetWindow(hwnd, NativeMethods.GW_HWNDNEXT);
            }

            return result;
        }

        const string QUICKSAVE_NAME = "_system_quicksave";
        const string UNDOLOAD_NAME = "_system_undoload";
        const string UNDOLOAD_SLOT_NAME = "_system_undoload_slot";
        const string UNDOCLOSEALL_NAME = "_system_undocloseall";
        const string UNDOCLOSEALL_SLOT_NAME = "_system_undocloseall_slot";
        private const string HOME_WORKSPACE_NAME = "home";
        private static string HomeWorkspaceFilePath => Path.Combine(workspaceFilesPath, HOME_WORKSPACE_NAME + ".cloudless");

        private static bool IsHomeWorkspaceName(string? workspaceName) =>
            string.Equals(workspaceName?.Trim(), HOME_WORKSPACE_NAME, StringComparison.OrdinalIgnoreCase);

        private Task<bool> LoadHomeWorkspace() => LoadWorkspace(HOME_WORKSPACE_NAME);

        private async void GoHomeWorkspace_Click(object sender, RoutedEventArgs e) => await LoadHomeWorkspace();

        private bool Quicksave()  // returns whether successful
        {
            (int windowCount, int pageCount, string? error) = SaveWorkspace(QUICKSAVE_NAME, allowOverwrite: true, isSystem: true);
            if (windowCount == -1)
            {
                Message("Failed to quicksave due to unexpected error: " + error);
                return false;
            }
            else
            {
                Message($"Quicksave done with {windowCount} windows and {pageCount} pages");
                return true;
            }
        }

        private async Task UndoCloseAll()
        {
            string path = Path.Combine(workspaceFilesPath, UNDOCLOSEALL_NAME + ".cloudless");
            if (!File.Exists(path))
            {
                Message("No workspace snapshot is available to undo the last close-all or shutdown.");
                return;
            }

            if (!await LoadWorkspace(UNDOCLOSEALL_NAME))
                return;

            string slotPath = Path.Combine(workspaceFilesPath, UNDOCLOSEALL_SLOT_NAME + ".cloudless");
            try
            {
                if (!File.Exists(slotPath))
                    throw new FileNotFoundException("The temporary undocloseall workspace was not saved.", slotPath);

                File.Delete(path);
                File.Move(slotPath, path);
            }
            catch (Exception e)
            {
                Message("Error while managing system undocloseall files: " + e.Message);
            }
        }
        private async Task Quickload()
        {
            await LoadWorkspace(QUICKSAVE_NAME);
            Message("Quickload done. You can undo this with 'ws undoload'.");
        }
        private async Task Quickmerge()
        {
            await LoadWorkspace(QUICKSAVE_NAME, true);
        }
        private async Task UndoLoad()
        {
            string path = Path.Combine(workspaceFilesPath, UNDOLOAD_NAME + ".cloudless");
            if (!File.Exists(path))
            {
                Message("No workspace snapshot is available to undo the last workspace load.");
                return;
            }

            if (!await LoadWorkspace(UNDOLOAD_NAME))
                return;

            try
            {
                File.Delete(path);
                string slotPath = Path.Combine(workspaceFilesPath, UNDOLOAD_SLOT_NAME + ".cloudless");
                File.Move(slotPath, path);
            }
            catch (Exception e)
            {
                Message("Error while managing system undoload files: " + e.Message);
            }
        }

        public static List<string> GetRecentlySavedAndLoadedWorkspaceNames()
        {
            var stringCollection = Cloudless.Properties.Settings.Default.RecentWorkspaces;
            return stringCollection?.Cast<string>().ToList() ?? new List<string>();
        }

        public void UpdateRecentlySavedAndLoadedWorkspaceNames(string workspaceName)
        {
            if (string.IsNullOrWhiteSpace(workspaceName))
                return;

            var current = GetRecentlySavedAndLoadedWorkspaceNames();
            while (current.Contains(workspaceName))
                current.Remove(workspaceName);

            current.Add(workspaceName);

            const int HISTORY_MAX_SIZE = 100;
            StringCollection sc = new StringCollection();
            sc.AddRange(current.TakeLast(HISTORY_MAX_SIZE).ToArray());
            Cloudless.Properties.Settings.Default.RecentWorkspaces = sc;
            Cloudless.Properties.Settings.Default.Save();
        }

        public static bool IsReservedWorkspaceName(string name)
        {
            name = name.ToLower().Trim();
            List<string> reservedNames = new List<string>()
            {
                "origin", "undoload", "undocloseall", "quicksave", HOME_WORKSPACE_NAME
            };

            if (reservedNames.Contains(name))
                return true;

            if (name.StartsWith("_system_"))
                return true;

            return false;
        }

        public int GetCurrentPageIndex()
        {
            if (GlobalStartup)
            {
                SetCurrentPageIndex(1);
            }

            int index = Settings.Default.CurrentPage;
            return index;
        }

        // returns whether successful
        public bool SetCurrentPageIndex(int index)
        {
            if (index < 1 || index > 20)
            {
                Message($"Invalid page index: {index}. Must be from 1 to 20.");
                return false;
            }

            Settings.Default.CurrentPage = index;
            Settings.Default.Save();
            return true;
        }

        public void StackCurrentPageWindows()
        {
            int currentPageIndex = GetCurrentPageIndex();
            var zOrder = GetZOrderForCurrentProcessWindows();
            var windowsToStack = Application.Current.Windows
                .OfType<MainWindow>()
                .Where(window => window.windowPageIndex == currentPageIndex && window.WindowState != WindowState.Minimized)
                .OrderBy(window => window.GetWindowZIndexFromOrderMap(zOrder))
                .ToList();

            if (windowsToStack.Count == 0)
            {
                Message("There are no unminimized windows on the current page to stack.");
                return;
            }

            for (int i = 0; i < windowsToStack.Count; i++)
            {
                var window = windowsToStack[i];
                if (window.WindowState == WindowState.Maximized)
                    window.WindowState = WindowState.Normal;

                window.ResizeWindow(300, 300);
                window.RepositionWindow(i * 20, i * 20);
            }

            Message($"Stacked {windowsToStack.Count} unminimized window(s) on the current page.");
        }

        private bool windowWasMinimizedPriorToHidingForPage = false;
        private bool windowWasMaximizedPriorToHidingForPage = false;

        public void HideWindowForPages(bool mustManageTriggerVideo = false)
        {
            if (VideoHost.Content is Cloudless.PluginBase.IVideoPlayer player)
            {
                _videoPausedBeforeUserChangedPage = player.IsPaused();
                if (!_videoPausedBeforeUserChangedPage)  // if playing, then pause.
                    player.TogglePause(setTo: true);
            }

            windowWasMinimizedPriorToHidingForPage = this.WindowState == WindowState.Minimized || windowWasMinimizedPriorToHidingForPage;
            windowWasMaximizedPriorToHidingForPage = this.WindowState == WindowState.Maximized || windowWasMaximizedPriorToHidingForPage;

            MinimizeWindow();
            this.Hide();
            this.ShowInTaskbar = false;
            SetAltTabVisibility(false);
        }

        public void RevealWindowForPages(bool fromSlideshow = false)
        {
            try
            {
                this.Show();
            }
            catch (InvalidOperationException ex)
            {
                // tried to show a closed window
                return;
            }

            this.ShowInTaskbar = true;
            SetAltTabVisibility(true);

            this.WindowState = windowWasMinimizedPriorToHidingForPage ? WindowState.Minimized
                : windowWasMaximizedPriorToHidingForPage ? WindowState.Maximized
                : WindowState.Normal;

            if (this.WindowState != WindowState.Minimized && !fromSlideshow)
            {
                this.Activate();
                this.Focus();
            }

            windowWasMinimizedPriorToHidingForPage = false;
            windowWasMaximizedPriorToHidingForPage = false;

            // Reset slideshow trigger hit count when returning to a page during a slideshow.
            // This ensures the video will cycle the configured number of times again.
            if (fromSlideshow && this.SlideshowTriggerCount > 0)
            {
                this._slideshowTriggerHitCount = 0;
                this.UpdateVideoControls();
                _videoControlsWindow?.ResetTriggerEndDetectionTimer();
            }

            if (!_videoPausedBeforeUserChangedPage && !string.IsNullOrEmpty(currentlyDisplayedImagePath) && VideoHost.Content is Cloudless.PluginBase.IVideoPlayer player)
            {
                var loopStart = this.VideoLoopStart;
                if (loopStart.HasValue)
                {
                    var pos = player.GetPosition();
                    if (pos < loopStart.Value)
                    {
                        player.SeekTo(loopStart.Value);
                    }
                }

                if (player.IsPaused())
                {
                    EnforceConfiguredVideoVolumeLimit();
                    player.TogglePause();
                }
            }
        }

        public void SendWindowToPage(int targetPageIndex, bool skipHide = false, bool fromFlatten = false, bool fromSwap = false)
        {
            if (targetPageIndex < 1 || targetPageIndex > 20)
            {
                Message($"Invalid page index: {targetPageIndex}. Must be from 1 to 20.");
                return;
            }

            StopSlideshow();

            int currentShownPageIndex = GetCurrentPageIndex();
            bool sendingToShownPage = currentShownPageIndex == targetPageIndex;
            bool sendingFromHiddenPageToHiddenPage = windowPageIndex != currentShownPageIndex && targetPageIndex != currentShownPageIndex;
            skipHide = skipHide || sendingToShownPage || sendingFromHiddenPageToHiddenPage;
            int sourcePageIndex = windowPageIndex;
            bool mustRevealAfterSend = sendingToShownPage && sourcePageIndex != targetPageIndex;
            

            // If this window was a slideshow trigger, unregister from the old page and attempt to re-register on the new page later
            int oldPage = windowPageIndex;
            int triggerCountBeforePageSwap = SlideshowTriggerCount;
            if (triggerCountBeforePageSwap > 0)
            {
                SlideshowManager.UnregisterTriggerPage(sourcePageIndex);
                // temporarily clear flag so re-registration will be attempted when we set it on target page
                SlideshowTriggerCount = 0;
                _slideshowTriggerHitCount = 0;
            }

            windowPageIndex = targetPageIndex;
            if (!skipHide)
                HideWindowForPages();

            if (mustRevealAfterSend)
                RevealWindowForPages();

            // we add one fresh Cloudless window to new pages for UX convenience. But if there is a window sent there, we should remove that convenience window for cleanliness.
            var blankWindowsOnTargetPage = Application.Current.Windows
                .OfType<MainWindow>()
                .Where(w => w.windowPageIndex == targetPageIndex && string.IsNullOrEmpty(w.currentlyDisplayedImagePath))
                .ToList();

            if (blankWindowsOnTargetPage.Count == 1)
            {
                var windowToRemove = blankWindowsOnTargetPage.First();
                windowToRemove.Close();
            }

            bool currentPageHasAnyWindows = Application.Current.Windows
                .OfType<MainWindow>()
                .Any(w => w.windowPageIndex == currentShownPageIndex);
            if (!fromSwap && !currentPageHasAnyWindows)
            {
                var freshWindow = new MainWindow("");
                freshWindow.Show();
                freshWindow.Activate();
                freshWindow.Focus();
                freshWindow.Message($"Created new Cloudless window since page was empty");
            }

            // If this window used to be a trigger, attempt to re-enable it on the new page (will fail if another trigger exists on that page)
            if (triggerCountBeforePageSwap > 0)
            {
                try { SetSlideshowTrigger(triggerCountBeforePageSwap); } catch { }
            }
        }

        public void SendPageToPage(int pageIndex)
        {
            if (pageIndex < 1 || pageIndex > 20)
            {
                Message($"Invalid page index: {pageIndex}. Must be from 1 to 20.");
                return;
            }

            StopSlideshow();

            int currentPageIndex = GetCurrentPageIndex();
            if (currentPageIndex == pageIndex)
            {
                Message($"Window is already on page {pageIndex}.");
                return;
            }

            var windowsToSend = Application.Current.Windows
                .OfType<MainWindow>()
                .Where(w => w.windowPageIndex == currentPageIndex)
                .ToList();

            foreach (var w in windowsToSend)
            {
                w.SendWindowToPage(pageIndex);
            }
        }

        internal void AdvancePageForMouseCarry(int direction)
        {
            int targetPageIndex = (windowPageIndex - 1 + direction + 20) % 20 + 1;
            if (targetPageIndex == windowPageIndex)
                return;

            int triggerCount = SlideshowTriggerCount;
            if (triggerCount > 0)
            {
                SlideshowManager.UnregisterTriggerPage(windowPageIndex);
                SlideshowTriggerCount = 0;
                _slideshowTriggerHitCount = 0;
            }

            windowPageIndex = targetPageIndex;
            if (triggerCount > 0)
                SetSlideshowTrigger(triggerCount);
        }

        public int ZIndexBeforePageSwap = 0;
        public void SwapViewToPage(int pageIndex, bool skipHide = false, bool fromSlideshow = false)
        {
            if (pageIndex < 1 || pageIndex > 20)
            {
                Message($"Invalid page index: {pageIndex}. Must be from 1 to 20.");
                return;
            }

            // Stop slideshow if not initiated by slideshow itself
            if (!fromSlideshow)
            {
                StopSlideshow();
            }

            int currentPageIndex = GetCurrentPageIndex();
            if (currentPageIndex == pageIndex && !skipHide && !WorkspaceLoadInProgress)
            {
                if (!fromSlideshow)
                    Message($"Already on page {pageIndex}.");
                return;
            }

            var zs = GetZOrderForCurrentProcessWindows();
            foreach (var window in Application.Current.Windows.OfType<MainWindow>())
            {
                if (window.windowPageIndex != currentPageIndex)
                    continue;

                if (window.WindowState == WindowState.Minimized)
                    window.ZIndexBeforePageSwap = window.stateUponMinimizing?.ZOrder ?? 0;
                else
                    window.ZIndexBeforePageSwap = window.GetWindowZIndexFromOrderMap(zs);
            }

            bool mustManageTriggerVideo = fromSlideshow && SlideshowManager.UseTriggers;
            if (!skipHide)
            {
                // minimize all windows on the current page, and also hide them from taskbar and alt-tab
                var windowsToHide = Application.Current.Windows
                    .OfType<MainWindow>()
                    .Where(w => w.windowPageIndex == currentPageIndex)
                    .ToList();

                foreach (var w in windowsToHide)
                {
                    if (mustManageTriggerVideo && w.SlideshowTriggerCount > 0)
                    {
                        // Schedule a placeholder block to run after ~1s without blocking the UI thread.
                        // This is fire-and-forget: any delayed work should be safe to run later and
                        // must not assume the window is still visible.
                        System.Threading.Tasks.Task.Run(async () =>
                        {
                            await System.Threading.Tasks.Task.Delay(300).ConfigureAwait(false);
                            Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
                            {
                                w.HideWindowForPages();
                            }));
                        });
                    }
                    else
                    {
                        w.HideWindowForPages();
                    }  
                }
            }

            // unminimize all windows on the new page, and show them in taskbar and alt-tab
            var windowsToReveal = Application.Current.Windows
                .OfType<MainWindow>()
                .Where(w => w.windowPageIndex == pageIndex)
                .OrderByDescending(w => w.ZIndexBeforePageSwap)
                .ToList();

            foreach (var w in windowsToReveal)
            {
                w.RevealWindowForPages(fromSlideshow);
            }

            var bottommostWindows = windowsToReveal
                .Where(w => w.Bottommost)
                .OrderBy(w => w.ZIndexBeforePageSwap)
                .ToList();
            if (bottommostWindows.Count > 0)
            {
                Application.Current.Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new Action(() =>
                    {
                        if (GetCurrentPageIndex() != pageIndex)
                            return;

                        foreach (var window in bottommostWindows.Where(w => w.IsVisible && w.Bottommost))
                            window.SendWindowToBack();
                    }));
            }

            // update current page index in settings
            SetCurrentPageIndex(pageIndex);

            MainWindow? newlyCreatedWindow = null;
            if (windowsToReveal.Count == 0)  // improve UX by ensuring a window is present (to receive hotkeys/commands)
            {
                newlyCreatedWindow = new MainWindow("");
                newlyCreatedWindow.Show();
                newlyCreatedWindow.Activate();
                newlyCreatedWindow.Focus();
                newlyCreatedWindow.Message($"Created new Cloudless window since page was empty");
            }

            if (currentPageIndex != pageIndex && !WorkspaceLoadInProgress &&
                !Cloudless.Properties.Settings.Default.DisablePageTurnNumeralOverlay)
                PageIndexToastOverlay.Show(pageIndex);
        }

        public void SwapPageWithPage(int p1, int p2)
        {
            if (p1 < 1 || p1 > 20 || p2 < 1 || p2 > 20)
            {
                Message($"Invalid page index: {p1} or {p2}. Must be from 1 to 20.");
                return;
            }
            if (p1 == p2)
            {
                Message($"Cannot swap page {p1} with itself.");
                return;
            }

            StopSlideshow();

            var p1Windows = Application.Current.Windows
                .OfType<MainWindow>()
                .Where(w => w.windowPageIndex == p1)
                .ToList();

            var p2Windows = Application.Current.Windows
                .OfType<MainWindow>()
                .Where(w => w.windowPageIndex == p2)
                .ToList();

            foreach (var w in p1Windows)
            {
                w.SendWindowToPage(p2, skipHide: GetCurrentPageIndex() != p1, fromSwap: true);  // skip hiding if they are already hidden (i.e. not in current page)
            }
            foreach (var w in p2Windows)
            {
                w.SendWindowToPage(p1, skipHide: GetCurrentPageIndex() != p2, fromSwap: true);
            }

            List<MainWindow> windowsToNowReveal;
            if (GetCurrentPageIndex() == p1)
            {
                windowsToNowReveal = p2Windows;
            }
            else if (GetCurrentPageIndex() == p2)
            {
                windowsToNowReveal = p1Windows;
            }
            else
                return;

            foreach (var w in windowsToNowReveal)  // revealing windows from the page that was just swapped with the current page, if any.
            {
                w.RevealWindowForPages();
            }
        }

        public void ClearPage(int pageIndex)
        {
            if (pageIndex < 1 || pageIndex > 20)
            {
                Message($"Invalid page index: {pageIndex}. Must be from 1 to 20.");
                return;
            }

            int currentPageIndex = GetCurrentPageIndex();
            StopSlideshow();

            var windowsToClose = Application.Current.Windows
                .OfType<MainWindow>()
                .Where(w => w.windowPageIndex == pageIndex)
                .ToList();
            foreach (var w in windowsToClose)
            {
                w.Close();
            }

            string clearMessage = windowsToClose.Count switch
            {
                0 => $"Page {pageIndex} was already empty.",
                1 => $"Cleared page {pageIndex} (1 window).",
                _ => $"Cleared page {pageIndex} ({windowsToClose.Count} windows)."
            };

            if (currentPageIndex == pageIndex)
            {
                var freshWindow = new MainWindow("");
                freshWindow.Show();
                freshWindow.Activate();
                freshWindow.Focus();
                freshWindow.Message($"{clearMessage} Opened a new window.");
            }
            else
            {
                MainWindow? notificationWindow = Application.Current.Windows
                    .OfType<MainWindow>()
                    .FirstOrDefault(w => w.IsVisible && w.windowPageIndex == currentPageIndex);
                notificationWindow?.Message(clearMessage);
            }
        }

        public List<int> GetNonemptyPages()
        {
            var pages = Application.Current.Windows
                .OfType<MainWindow>()
                .Where(w => !string.IsNullOrEmpty(w.currentlyDisplayedImagePath))
                .Select(w => w.windowPageIndex)
                .Distinct()
                .Order()
                .ToList();

            return pages;
        }

        /// <summary>
        /// Get pages that are inactive (either no windows on the page, or all windows have no media loaded).
        /// </summary>
        public List<int> GetInactivePages()
        {
            return GetInactivePages(GetNonemptyPages());
        }

        internal static List<int> GetInactivePages(IEnumerable<int> activePages, int maxPageIndex = 20)
        {
            if (maxPageIndex <= 0)
                return new List<int>();

            var activePageSet = new HashSet<int>(activePages);
            return Enumerable.Range(1, maxPageIndex)
                .Where(page => !activePageSet.Contains(page))
                .ToList();
        }

        public void BringActivePagesTogether()
        {
            var activePages = GetNonemptyPages();  // already ordered
            if (activePages.Count == 0)
            {
                Message("No active pages to bring together.");
                return;
            }
            
            for (int i = 1; i <= 20; i++)
            {
                if (activePages.Count == 0)
                    break;
                int nextActivePage = activePages.First();
                activePages.RemoveAt(0);

                if (nextActivePage != i)
                {
                    SwapPageWithPage(nextActivePage, i);
                }
            }
        }

        /// <summary>
        /// Resolve special page tokens to actual page numbers.
        /// Tokens: "na" (next active), "pa" (previous active), "ni" (next inactive), "pi" (previous inactive)
        /// Returns null if the token is not recognized or no such page exists.
        /// </summary>
        public int? ResolveSpecialPageToken(string token)
        {
            int currentPageIndex = GetCurrentPageIndex();
            IEnumerable<int> pages = token switch
            {
                "na" or "pa" => GetNonemptyPages(),
                "ni" or "pi" => GetInactivePages(),
                _ => Array.Empty<int>()
            };

            return ResolveSpecialPageToken(token, currentPageIndex, pages);
        }

        internal static int? ResolveSpecialPageToken(string token, int currentPageIndex, IEnumerable<int> candidatePages)
        {
            var pages = candidatePages.Distinct().Order().ToList();
            if (pages.Count == 0)
                return null;

            return token switch
            {
                "na" or "ni" => pages.Where(page => page > currentPageIndex).Select(page => (int?)page).FirstOrDefault() ?? pages[0],
                "pa" or "pi" => pages.Where(page => page < currentPageIndex).Select(page => (int?)page).LastOrDefault() ?? pages[^1],
                _ => null
            };
        }

        public void FlattenPages(int targetPage = 1)
        {
            StopSlideshow();

            var windows = Application.Current.Windows
                .OfType<MainWindow>()
                .Where(w => !string.IsNullOrEmpty(w.currentlyDisplayedImagePath) && w.windowPageIndex != targetPage)
                .ToList();
            foreach (var w in windows)
            {
                w.SendWindowToPage(targetPage, skipHide: true, fromFlatten: true);
            }

            if (GetCurrentPageIndex() != 1)
                SwapViewToPage(1);
            else
            {
                var windowsToReveal = Application.Current.Windows
                    .OfType<MainWindow>()
                    .Where(w => w.windowPageIndex == 1)
                    .OrderByDescending(w => w.ZIndexBeforePageSwap)
                    .ToList();

                foreach (var w in windowsToReveal)
                {
                    w.RevealWindowForPages();
                }
            }
        }

        public void ListWorkspacesContainingPath(string path)
        {
            bool searchDirectory = Directory.Exists(path);
            if (!searchDirectory && !File.Exists(path))
            {
                Message($"File not found: {path}");
                return;
            }

            if (!searchDirectory)
            {
                var ext = Path.GetExtension(path)?.TrimStart('.') ?? "";
                var ft = FileTypeManager.GetFileTypeByExtension(ext);
                if (ft == null)
                {
                    Message($"Unsupported file type: .{ext}");
                    return;
                }
            }

            string normalizedPath = Path.GetFullPath(path);
            if (searchDirectory)
                normalizedPath = Path.TrimEndingDirectorySeparator(normalizedPath);

            // Search workspaces
            var matches = new List<string>();
            try
            {
                if (Directory.Exists(workspaceFilesPath))
                {
                    foreach (var file in Directory.GetFiles(workspaceFilesPath, "*.cloudless"))
                    {
                        string json = File.ReadAllText(file);
                        var ws = JsonSerializer.Deserialize<CloudlessWorkspace>(json);
                        if (ws == null) continue;

                        foreach (var w in ws.CloudlessWindows)
                        {
                            if (string.IsNullOrEmpty(w.ImagePath)) continue;
                            string imgPath = w.ImagePath;
                            if (!Path.IsPathRooted(imgPath))
                                imgPath = Path.GetFullPath(imgPath, workspaceFilesPath);
                            string normalizedImagePath = Path.GetFullPath(imgPath);
                            bool pathMatches = searchDirectory
                                ? string.Equals(
                                    Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(normalizedImagePath) ?? string.Empty),
                                    normalizedPath,
                                    StringComparison.OrdinalIgnoreCase)
                                : string.Equals(normalizedImagePath, normalizedPath, StringComparison.OrdinalIgnoreCase);
                            if (pathMatches)
                            {
                                matches.Add(Path.GetFileNameWithoutExtension(file));
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Message($"Failed searching workspaces: {ex.Message}");
                return;
            }

            if (matches.Count == 0)
            {
                Message(searchDirectory
                    ? $"No workspaces contain media from directory: {path}"
                    : $"No workspaces contain file: {path}");
            }
            else
            {
                Message(searchDirectory
                    ? $"Listing workspaces containing media from '{path}'"
                    : $"Listing workspaces containing {path}");
                foreach (var name in matches)
                    Message($"Workspace: {name}");
            }
        }

        public void StopSlideshow()
        {
            if (SlideshowManager.IsRunning)
            {
                SlideshowManager.Stop();
                Message("Slideshow stopped.");  // TODO maybe show on all windows on current page? I think I have existing method for this
            }
        }
    }

    public class CloudlessWorkspace
    {
        public int SchemaVersion { get; set; } = 8;
        public List<CloudlessWindowState> CloudlessWindows { get; set; } = new();
        public string? WorkspaceName { get; set; }
        public int CurrentPageIndex { get; set; } = 1;
        public string? AutoSlideshowCommand { get; set; }
        public bool LayoutLocked { get; set; }
    }

    public class CloudlessWindowState
    {
        public CloudlessWindowState Clone() => (CloudlessWindowState)MemberwiseClone();

        public string ImagePath { get; set; } = "";

        // Window placement
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }

        // Image view state
        public string DisplayMode { get; set; } = "";  // TODO convert this to an enum, here and elsewhere.
        public double Zoom { get; set; }
        public double PanX { get; set; }
        public double PanY { get; set; }
        public double RenderWidth { get; set; }  // width of image rendering including "beyond what is visible in the window". Useful for cropping.
        public double RenderHeight { get; set; }  // similar to above

        // Optional video loop bounds in milliseconds. Null indicates no custom bound saved in workspace.
        public double? LoopStartMs { get; set; }
        public double? LoopEndMs { get; set; }
        public VideoLoopMode? LoopMode { get; set; }
        // Optional video flag time (milliseconds)
        public double? FlagMs { get; set; }

        public int? SlideshowTriggerCount { get; set; }
        // Whether this window is a member of a per-page video sync group
        public bool? IsSynced { get; set; }

        public bool? IsMuted { get; set; }
        public double? Volume { get; set; }

        // Optional but useful
        public bool IsMaximized { get; set; }
        public bool IsMinimized { get; set; }
        public bool Topmost { get; set; }
        public bool Bottommost { get; set; }
        public int ZOrder { get; set; }  // relative order among Cloudless windows

        // Monitor information for restoring to correct screen when maximized
        public double? MonitorLeft { get; set; }
        public double? MonitorTop { get; set; }
        public double? MonitorWidth { get; set; }
        public double? MonitorHeight { get; set; }

        public string CloudlessAppVersion { get; set; } = "";

        public int PageIndex { get; set; } = 1;
        public bool WindowWasMinimizedPriorToHidingForPage { get; set; } = false;
        public bool WindowWasMaximizedPriorToHidingForPage { get; set; } = false;
    }

    internal static class NativeMethods
    {
        public const int GW_HWNDNEXT = 2;

        [DllImport("user32.dll")]
        public static extern IntPtr GetTopWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetWindow(IntPtr hWnd, int uCmd);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    }
}
