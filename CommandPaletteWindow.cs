using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;

namespace Cloudless
{
    public class CommandPaletteWindow : Window
    {
        public CommandPaletteControl? Control { get; set; }
        private Window? _ownerWindow;
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private bool _ownerHandlersAttached;
        private bool _wasVisibleBeforeOwnerMinimize;

        public CommandPaletteWindow(MainWindow mw)
        {
            SecondaryWindowOpacity.Apply(this);
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = System.Windows.Media.Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = false; // keep non-topmost so it does not interfere with main window hotkeys
            ShowActivated = false;
            this.SizeToContent = SizeToContent.WidthAndHeight;

            Control = new CommandPaletteControl(mw);
            this.Content = Control;

            // Apply WS_EX_TOOLWINDOW extended style to hide from alt-tab switcher
            this.SourceInitialized += CommandPaletteWindow_SourceInitialized;
        }

        private void CommandPaletteWindow_SourceInitialized(object? sender, EventArgs e)
        {
            if (PresentationSource.FromVisual(this) is HwndSource hwndSource)
            {
                IntPtr hwnd = hwndSource.Handle;
                int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW);
            }
        }

        public void AlignToOwner(Window owner, double desiredLeftOffset = -3, double desiredBottomOffset = -3, double? contentHeight = null)
        {
            if (owner == null) return;

            if (!ReferenceEquals(_ownerWindow, owner))
            {
                _ownerWindow = owner;
                Owner = owner;
                SetBinding(TopmostProperty, new Binding(nameof(Topmost)) { Source = owner });
            }
            
            const double margin = 1.0; // inner margin around film strip; palette will use desired offsets

            double heightToUse = contentHeight ?? this.ActualHeight;
            if (owner.WindowState == WindowState.Maximized)
            {
                IntPtr hwnd = new WindowInteropHelper(owner).Handle;
                var mi = GetMonitorWorkArea(hwnd);
                if (mi != null)
                {
                    double left = mi.Value.Left + desiredLeftOffset;
                    double top = mi.Value.Bottom - heightToUse - desiredBottomOffset;
                    this.Left = left;
                    this.Top = top;
                }
                else
                {
                    var wa = SystemParameters.WorkArea;
                    this.Left = wa.Left + desiredLeftOffset;
                    double top = wa.Bottom - heightToUse - desiredBottomOffset;
                    this.Top = top;
                }
            }
            else
            {
                this.Left = owner.Left + desiredLeftOffset;
                double top = owner.Top + owner.ActualHeight - heightToUse - desiredBottomOffset;
                this.Top = top;
            }
        }

        public void AttachOwnerHandlers(Window owner)
        {
            if (owner == null || _ownerHandlersAttached) return;
            owner.LocationChanged += Owner_LocationOrSizeChanged;
            owner.SizeChanged += Owner_LocationOrSizeChanged;
            owner.StateChanged += Owner_StateChanged;
            Closed += CommandPaletteWindow_Closed;
            _ownerHandlersAttached = true;
        }
        public void DetachOwnerHandlers(Window owner)
        {
            if (owner == null || !_ownerHandlersAttached) return;
            owner.LocationChanged -= Owner_LocationOrSizeChanged;
            owner.SizeChanged -= Owner_LocationOrSizeChanged;
            owner.StateChanged -= Owner_StateChanged;
            _ownerHandlersAttached = false;
        }

        private void CommandPaletteWindow_Closed(object? sender, EventArgs e)
        {
            if (_ownerWindow != null)
                DetachOwnerHandlers(_ownerWindow);
        }

        private void Owner_LocationOrSizeChanged(object? s, EventArgs e)
        {
            if (_ownerWindow != null)
            {
                AlignToOwner(_ownerWindow);
            }
        }

        public void ShowAndFocus(UIElement focusTarget, Window owner)
        {
            // Measure content so we can position before showing to avoid flicker
            double desiredHeight = this.ActualHeight;
            if (this.Content is FrameworkElement fe)
            {
                fe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var ds = fe.DesiredSize;
                if (!double.IsNaN(ds.Height) && ds.Height > 0)
                    desiredHeight = ds.Height;
            }

            AlignToOwner(owner, -3, -3, desiredHeight);
            if (!this.IsVisible)
                this.Show();

            focusTarget.Focus();
        }

        private void Owner_StateChanged(object? s, EventArgs e)
        {
            if (_ownerWindow == null) return;
            if (_ownerWindow.WindowState == WindowState.Minimized)
            {
                _wasVisibleBeforeOwnerMinimize = IsVisible;
                Hide();
                return;
            }

            AlignToOwner(_ownerWindow);
            if (_wasVisibleBeforeOwnerMinimize)
            {
                _wasVisibleBeforeOwnerMinimize = false;
                Show();
            }
        }

        private static RECT? GetMonitorWorkArea(IntPtr hwnd)
        {
            IntPtr mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            if (mon == IntPtr.Zero) return null;
            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf<MONITORINFO>();
            if (GetMonitorInfo(mon, ref mi))
            {
                return mi.rcWork;
            }
            return null;
        }

        private const int MONITOR_DEFAULTTONEAREST = 2;

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    }
}
