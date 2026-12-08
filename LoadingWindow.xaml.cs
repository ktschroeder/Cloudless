using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;

namespace Cloudless
{
    internal sealed record LoadingStatus(string Title, string Detail, bool ProvideVlcDetail = false);

    public partial class LoadingWindow : Window
    {
        private string _detailMessage = string.Empty;
        private bool _showVlcDetail;
        private DispatcherTimer? _vlcCheck;

        public LoadingWindow()
        {
            InitializeComponent();
            SecondaryWindowOpacity.Apply(this);
        }

        private void On_Close(object sender, CancelEventArgs e)
        {
            _vlcCheck?.Stop();
        }

        /// <summary>
        /// Set the loading window message. If provideVlcDetail is true and VLC is not initialized,
        /// initialization details are appended until the plugin is ready.
        /// </summary>
        public void SetMessage(string title = "Loading...", string detail = "", bool provideVlcDetail = false)
        {
            try
            {
                if (!string.IsNullOrEmpty(title))
                    TitleTextBlock.Text = title;

                _detailMessage = detail;
                _showVlcDetail = provideVlcDetail && !PluginInitializationState.IsVlcInitialized;

                // If requested, show VLC detail message while plugin is initializing
                if (_showVlcDetail)
                {
                    if (_vlcCheck == null)
                    {
                        _vlcCheck = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                        _vlcCheck.Tick += (_, _) => RefreshDetailMessage();
                    }
                    _vlcCheck.Start();
                }
                else
                {
                    _vlcCheck?.Stop();
                    _vlcCheck = null;
                }

                RefreshDetailMessage();

                // Re-center window after content/layout changes so it remains centered on screen
                this.Dispatcher.BeginInvoke((Action)(() =>
                {
                    try
                    {
                        this.UpdateLayout();
                        var wa = SystemParameters.WorkArea;
                        double left = (wa.Width - this.ActualWidth) / 2 + wa.Left;
                        double top = (wa.Height - this.ActualHeight) / 2 + wa.Top;
                        if (!double.IsNaN(left) && !double.IsNaN(top))
                        {
                            this.Left = left;
                            this.Top = top;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed to center LoadingWindow: {ex}");
                    }
                }), DispatcherPriority.Render);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"LoadingWindow.SetMessage failed: {ex}");
            }
        }

        private void RefreshDetailMessage()
        {
            if (_showVlcDetail && PluginInitializationState.IsVlcInitialized)
            {
                _showVlcDetail = false;
                _vlcCheck?.Stop();
                _vlcCheck = null;
            }

            string detail = _detailMessage;
            if (_showVlcDetail)
            {
                const string vlcDetail = "Initializing VLC plugin...\nThis can take several seconds.\nIt only needs to be done once, until Cloudless is shutdown.";
                detail = string.IsNullOrEmpty(detail) ? vlcDetail : $"{detail}\n\n{vlcDetail}";
            }

            DetailMessage.Text = detail;
            DetailMessage.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
