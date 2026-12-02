using Cloudless.PluginBase;
using System.Windows;

namespace Cloudless
{
    public partial class MainWindow : Window
    {
        private IVideoPlayer? _bufferingVideoPlayer;

        private void SetVideoBufferingPlayer(IVideoPlayer? player)
        {
            if (_bufferingVideoPlayer == player)
                return;

            if (_bufferingVideoPlayer != null)
                _bufferingVideoPlayer.BufferingChanged -= VideoPlayer_BufferingChanged;

            _bufferingVideoPlayer = player;
            VideoBufferingOverlay.Visibility = Visibility.Collapsed;

            if (_bufferingVideoPlayer != null)
                _bufferingVideoPlayer.BufferingChanged += VideoPlayer_BufferingChanged;
        }

        private void VideoPlayer_BufferingChanged(object? sender, VideoBufferingChangedEventArgs e)
        {
            if (sender is not IVideoPlayer player)
                return;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ReferenceEquals(_bufferingVideoPlayer, player))
                    VideoBufferingOverlay.Visibility = e.IsBuffering ? Visibility.Visible : Visibility.Collapsed;
            }));
        }
    }
}
