using System;
using System.Windows;
using System.Windows.Threading;

namespace Cloudless
{
    public partial class App : Application
    {
        internal static bool SuppressStartupForUiTests { get; set; }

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

            // Apply theme globally once on startup. Windows will apply their per-window theme later.
            var theme = Cloudless.Properties.Settings.Default["Theme"] as string;
            ThemeManager.ApplyThemeGlobalResources(theme);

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
            InputDisplayManager.Shutdown();

            // Dispose tray first to avoid tray callbacks during shutdown
            _trayIconService?.Dispose();
            _trayIconService = null;
            // Stop IPC server and unsubscribe event handlers
            SingleInstanceIpc.MessageReceived -= OnIpcMessageReceived;
            SingleInstanceIpc.StopServer();
            _mutex?.ReleaseMutex();
            _mutex?.Dispose();
            _mutex = null;

            base.OnExit(e);

            // Force process exit to ensure the debugger detaches/ends the session.
            // This is a safety measure: if a background thread/task remains it will be terminated here.
            Environment.Exit(0);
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
                    if (Application.Current?.MainWindow == null)
                    {
                        Application.Current.MainWindow = win;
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