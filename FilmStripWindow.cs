using System;
using System.Windows;
using System.Windows.Input;
using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Cloudless
{
    public class FilmStripWindow : Window
    {
        private FilmStripControl _control;

        public event Action<string, bool>? ThumbnailClicked;
        public event Action<IReadOnlyList<string>>? BulkTagEditRequested;
        public event Action<IReadOnlyList<string>, bool>? BulkBookmarkEditRequested;
        public event Func<IReadOnlyList<string>, Task>? OpenSelectedInNewWindowsRequested;
        public event Func<IReadOnlyList<string>, string, Task>? OpenSelectedOnPageRequested;
        public event Func<IReadOnlyList<string>, Task>? SendSelectedToFilmstripRequested;
        public event Action<string>? ImageDetailsRequested;

        public FilmStripWindow()
        {
            SecondaryWindowOpacity.Apply(this);
            Width = 800;
            Height = 160;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = System.Windows.Media.Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = false;
            ShowActivated = false;

            _control = new FilmStripControl();
            _control.ThumbnailClicked += (p, open) => ThumbnailClicked?.Invoke(p, open);
            _control.BulkTagEditRequested += files => BulkTagEditRequested?.Invoke(files);
            _control.BulkBookmarkEditRequested += (files, add) => BulkBookmarkEditRequested?.Invoke(files, add);
            _control.OpenSelectedInNewWindowsRequested += files => OpenSelectedInNewWindowsRequested?.Invoke(files) ?? Task.CompletedTask;
            _control.OpenSelectedOnPageRequested += (files, target) => OpenSelectedOnPageRequested?.Invoke(files, target) ?? Task.CompletedTask;
            _control.SendSelectedToFilmstripRequested += files => SendSelectedToFilmstripRequested?.Invoke(files) ?? Task.CompletedTask;
            _control.ImageDetailsRequested += path => ImageDetailsRequested?.Invoke(path);
            Content = _control;

            // Basic key handling to allow arrow keys to scroll
            this.PreviewKeyDown += FilmStripWindow_PreviewKeyDown;
            this.PreviewMouseWheel += FilmStripWindow_PreviewMouseWheel;
            this.SizeChanged += FilmStripWindow_SizeChanged;
        }

        private void FilmStripWindow_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_control.IsPointerOverOptions)
                _control.ScrollOptionsByOffset(-e.Delta * 0.25);
            else
                _control.ScrollByOffset(-e.Delta);
            e.Handled = true;
        }

        private async void FilmStripWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.A && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                _control.SelectAllItems();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Enter)
            {
                IReadOnlyList<string> selectedFiles = _control.SelectedFilePaths;
                if (Owner is MainWindow mainWindow && selectedFiles.Count > 0)
                {
                    if (_control.OpenSelectedFilesInNewWindows)
                    {
                        foreach (string filePath in selectedFiles)
                            await mainWindow.OpenMediaInNewWindowAsync(filePath);
                    }
                    else
                    {
                        await mainWindow.OpenSelectedFilesAsync(selectedFiles);
                    }
                }
                e.Handled = true;
                return;
            }

            if ((e.Key == Key.Left || e.Key == Key.Right || e.Key == Key.A || e.Key == Key.D) &&
                Owner is MainWindow owner && owner.ShouldNavigateFilmstripContents)
            {
                owner.External_KeyDown(sender, e);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Left) { _control.ScrollByOffset(-200); e.Handled = true; return; }
            else if (e.Key == Key.Right) { _control.ScrollByOffset(200); e.Handled = true; return; }
            else if (e.Key == Key.F && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) 
            {
                if (Owner is MainWindow m)
                {
                    m.ToggleFilmStrip();
                }
                e.Handled = true; 
                return; 
            }

            // else bubble key event up to owner
            if (Owner is MainWindow mw)
            {
                mw.External_KeyDown(sender, e);
            }
        }

        public System.Threading.Tasks.Task PopulateAsync(
            string[] files,
            int currentIndex,
            PreloadManager? preload,
            Func<string, bool>? isBookmarked = null,
            string? currentImagePath = null)
        {
            return _control.PopulateAsync(files, currentIndex, preload, isBookmarked, currentImagePath);
        }

        public void SetCurrentImagePath(string? path) => _control.SetCurrentImagePath(path);

        public void RefreshBookmarkIndicators(Func<string, bool> isBookmarked) => _control.RefreshBookmarkIndicators(isBookmarked);

        public void AlignToOwner(Window owner, double desiredHeight)
        {
            if (owner == null) return;

            this.Owner = owner;
            const double margin = 8.0;
            double targetWidth;
            double left;
            double top;
            if (owner.WindowState == WindowState.Maximized)
            {
                // When maximized, align to the monitor that contains the owner window
                IntPtr hwnd = new WindowInteropHelper(owner).Handle;
                var mi = GetMonitorWorkArea(hwnd);
                if (mi != null)
                {
                    targetWidth = Math.Max(200, (mi.Value.Right - mi.Value.Left) - margin * 2);
                    left = mi.Value.Left + margin;
                    top = mi.Value.Bottom - desiredHeight - margin;
                }
                else
                {
                    var wa = SystemParameters.WorkArea;
                    targetWidth = Math.Max(200, wa.Width - margin * 2);
                    left = wa.Left + margin;
                    top = wa.Bottom - desiredHeight - margin;
                }
            }
            else
            {
                targetWidth = Math.Max(200, owner.ActualWidth - margin * 2);
                left = owner.Left + margin;
                top = owner.Top + owner.ActualHeight - desiredHeight - margin;
            }

            this.Width = targetWidth;
            this.Left = left;
            this.Height = desiredHeight;
            if (top < 0) top = 0;
            this.Top = top;
        }

        public void AttachOwnerHandlers(Window owner)
        {
            if (owner == null) return;
            owner.LocationChanged += Owner_LocationOrSizeChanged;
            owner.SizeChanged += Owner_LocationOrSizeChanged;
            owner.StateChanged += Owner_StateChanged;
        }

        public void DetachOwnerHandlers(Window owner)
        {
            if (owner == null) return;
            owner.LocationChanged -= Owner_LocationOrSizeChanged;
            owner.SizeChanged -= Owner_LocationOrSizeChanged;
            owner.StateChanged -= Owner_StateChanged;
        }

        private void Owner_LocationOrSizeChanged(object? s, EventArgs e)
        {
            if (this.Owner != null)
            {
                AlignToOwner(this.Owner, this.Height);
                _control.AdjustThumbnailSizes();
            }
        }

        private void Owner_StateChanged(object? s, EventArgs e)
        {
            if (this.Owner == null) return;
            if (this.Owner.WindowState == WindowState.Minimized)
            {
                this.Hide();
                return;
            }

            // When owner is restored or maximized, realign and ensure visible
            AlignToOwner(this.Owner, this.Height);
            _control.AdjustThumbnailSizes();
            if (!this.IsVisible)
                this.Show();
        }

        private void FilmStripWindow_SizeChanged(object? sender, SizeChangedEventArgs e)
        {
            _control.AdjustThumbnailSizes();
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

        public bool CloseAfterSelect => _control.CloseAfterSelect;
        public bool OpenInNewWindow => _control.OpenInNewWindow;
    }
}
