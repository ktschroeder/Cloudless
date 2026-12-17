using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Cloudless
{
    public partial class App : Application
    {
        internal static bool SuppressStartupForUiTests { get; set; }

        static App()
        {
            EventManager.RegisterClassHandler(
                typeof(FrameworkElement),
                Keyboard.PreviewGotKeyboardFocusEvent,
                new KeyboardFocusChangedEventHandler(RemoveFocusVisual),
                handledEventsToo: true);
        }

        private static void RemoveFocusVisual(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (e.NewFocus is FrameworkElement element)
                element.FocusVisualStyle = null;
        }

        private const string MutexName = "Cloudless.SingleInstance";
        private Mutex? _mutex;
        private TrayIconService? _trayIconService;

        protected override void OnStartup(StartupEventArgs e)
        {
            if (SuppressStartupForUiTests)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                return;
            }

            // Prevent WPF from shutting down when the last window closes so tray/background stays alive
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            bool isFirstInstance;
            _mutex = new Mutex(true, MutexName, out isFirstInstance);

            string? filePath = e.Args.FirstOrDefault();

            if (!isFirstInstance)
            {
                SingleInstanceIpc.SendMessageToPrimary(filePath ?? "");

                // must kill this instance, or else we generate extra background processes in some flows
                Shutdown();   // or Environment.Exit(0)
                return;
            }

            SingleInstanceIpc.StartServer();
            SingleInstanceIpc.MessageReceived += OnIpcMessageReceived;

            _trayIconService = new TrayIconService();
            _trayIconService.Start();

            base.OnStartup(e);

            Resources[SystemParameters.MenuPopupAnimationKey] = System.Windows.Controls.Primitives.PopupAnimation.None;

            // Apply theme globally once on startup. Windows will apply their per-window theme later.
            var theme = Cloudless.Properties.Settings.Default["Theme"] as string;
            ThemeManager.ApplyThemeGlobalResources(theme ?? "Light");
            MouseModeRadialManager.Initialize(Dispatcher);

            // Initialize TagManager (loads tags from disk)
            TagManager.Instance.Load();

            _ = InitializePluginsAsync();

            bool startInBackground = e.Args.Contains("--background");

            if (!startInBackground)
            {
                var mainWindow = new MainWindow(filePath, startUp: true);
                MainWindow = mainWindow;
                mainWindow.Show();
            }
        }

        private static async Task InitializePluginsAsync()
        {
            try
            {
                await PluginManager.InitializePluginsAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"Error preparing plugins: {ex}");
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                InputDisplayManager.Shutdown();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"Failed to shut down input display manager: {ex}");
            }

            // Dispose tray first to avoid tray callbacks during shutdown.
            try
            {
                _trayIconService?.Dispose();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"Failed to dispose tray icon service: {ex}");
            }
            finally
            {
                _trayIconService = null;
            }

            try
            {
                MouseModeRadialManager.Shutdown();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"Failed to shut down radial selector manager: {ex}");
            }

            try
            {
                SingleInstanceIpc.MessageReceived -= OnIpcMessageReceived;
                SingleInstanceIpc.StopServer();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"Failed to stop single-instance IPC: {ex}");
            }
            finally
            {
                try
                {
                    _mutex?.ReleaseMutex();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.WriteLine($"Failed to release single-instance mutex: {ex}");
                }

                _mutex?.Dispose();
                _mutex = null;
            }

            try
            {
                base.OnExit(e);
            }
            finally
            {
                // Force process exit to ensure the debugger detaches/ends the session.
                Environment.Exit(0);
            }
        }

        private void OnIpcMessageReceived(string message)
        {
            // Marshal back to UI thread asynchronously to avoid blocking the pipe thread
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var win = new MainWindow(message);

                    // If there is no designated application MainWindow, prefer to set it so activation
                    // and focus behavior match the tray-created fast-path.
                    if (Application.Current is { MainWindow: null } app)
                    {
                        app.MainWindow = win;
                    }

                    win.Show();
                    win.Activate();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error: Failed to open file from IPC:\n{ex.Message}");  // rare MessageBox allowance
                }
            }), DispatcherPriority.Normal);
        }
    }
}