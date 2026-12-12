using System.Windows;
using System.Windows.Threading;

namespace Cloudless;

internal static class MouseModeRadialManager
{
    private static Dispatcher? _dispatcher;
    private static MouseModeRadialWindow? _preparedWindow;
    private static MouseModeRadialWindow? _activeWindow;
    private static MainWindow? _activeOwner;
    private static bool _isShuttingDown;

    internal static void Initialize(Dispatcher dispatcher)
    {
        dispatcher.VerifyAccess();
        if (_isShuttingDown)
            return;

        _dispatcher = dispatcher;
        EnsurePreparedWindow();
    }

    internal static bool IsActiveFor(MainWindow owner)
    {
        VerifyAccess();
        return ReferenceEquals(_activeOwner, owner) && _activeWindow != null;
    }

    internal static void UpdateCurrentMode(CloudlessMouseMode currentMode)
    {
        VerifyAccess();
        _preparedWindow?.SetCurrentMode(currentMode);
        _activeWindow?.SetCurrentMode(currentMode);
    }

    internal static void Show(MainWindow owner, Point anchorScreenPosition, Point cursorScreenPosition, CloudlessMouseMode currentMode)
    {
        VerifyAccess();
        if (_isShuttingDown)
            return;

        if (_activeWindow != null)
            CloseActiveWindow(restoreCursor: true);

        EnsurePreparedWindow();
        MouseModeRadialWindow radialWindow = _preparedWindow!;
        _preparedWindow = null;
        _activeWindow = radialWindow;
        _activeOwner = owner;

        try
        {
            radialWindow.ShowAt(owner, anchorScreenPosition, currentMode);
            radialWindow.UpdateHighlight(cursorScreenPosition);
        }
        catch
        {
            _activeWindow = null;
            _activeOwner = null;
            radialWindow.Close();
            throw;
        }
    }

    internal static void UpdateHighlight(MainWindow owner, Point cursorScreenPosition)
    {
        VerifyAccess();
        if (ReferenceEquals(_activeOwner, owner))
            _activeWindow?.UpdateHighlight(cursorScreenPosition);
    }

    internal static CloudlessMouseMode? GetModeAtScreenPosition(MainWindow owner, Point screenPosition)
    {
        VerifyAccess();
        return ReferenceEquals(_activeOwner, owner)
            ? _activeWindow?.GetModeAtScreenPosition(screenPosition)
            : null;
    }

    internal static bool Close(MainWindow owner)
    {
        VerifyAccess();
        if (!ReferenceEquals(_activeOwner, owner) || _activeWindow == null)
            return false;

        CloseActiveWindow(restoreCursor: false);
        return true;
    }

    internal static void Shutdown()
    {
        if (_dispatcher != null)
            _dispatcher.VerifyAccess();
        if (_dispatcher == null && _preparedWindow == null && _activeWindow == null)
            return;
        if (_isShuttingDown)
            return;

        _isShuttingDown = true;
        MouseModeRadialWindow? activeWindow = _activeWindow;
        MouseModeRadialWindow? preparedWindow = _preparedWindow;
        _activeWindow = null;
        _preparedWindow = null;
        _activeOwner = null;
        try
        {
            try
            {
                activeWindow?.Close();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"[MouseRadial] failed to close active window during shutdown: {ex}");
            }

            if (!ReferenceEquals(activeWindow, preparedWindow))
            {
                try
                {
                    preparedWindow?.Close();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.WriteLine($"[MouseRadial] failed to close prepared window during shutdown: {ex}");
                }
            }
        }
        finally
        {
            _dispatcher = null;
        }
    }

    private static void CloseActiveWindow(bool restoreCursor)
    {
        MouseModeRadialWindow? radialWindow = _activeWindow;
        MainWindow? owner = _activeOwner;
        _activeWindow = null;
        _activeOwner = null;
        radialWindow?.Close();
        if (restoreCursor && owner?.IsLoaded == true)
            owner.ApplyGlobalMouseModeCursor(GlobalMouseModeManager.CurrentMode);
    }

    private static void EnsurePreparedWindow()
    {
        if (_isShuttingDown || IsApplicationShuttingDown)
            return;

        if (_preparedWindow != null || _activeWindow != null)
            return;

        MouseModeRadialWindow radialWindow = new();
        radialWindow.Closed += (_, _) => OnWindowClosed(radialWindow);
        _preparedWindow = radialWindow;
        radialWindow.Hide();
    }

    private static void OnWindowClosed(MouseModeRadialWindow radialWindow)
    {
        MainWindow? closedOwner = null;
        if (ReferenceEquals(_activeWindow, radialWindow))
        {
            closedOwner = _activeOwner;
            _activeWindow = null;
            _activeOwner = null;
        }

        if (ReferenceEquals(_preparedWindow, radialWindow))
            _preparedWindow = null;

        if (_isShuttingDown || IsApplicationShuttingDown)
            return;

        if (closedOwner?.IsLoaded == true)
            closedOwner.ApplyGlobalMouseModeCursor(GlobalMouseModeManager.CurrentMode);
        EnsurePreparedWindow();
    }

    private static bool IsApplicationShuttingDown =>
        Application.Current?.Dispatcher.HasShutdownStarted == true ||
        Application.Current?.Dispatcher.HasShutdownFinished == true;

    private static void VerifyAccess()
    {
        (_dispatcher ?? Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher).VerifyAccess();
    }
}
