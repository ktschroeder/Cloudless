using System.Windows.Media;

namespace Cloudless.PluginBase
{
    /// <summary>
    /// Optional typed contract for plugins that provide video playback UI.
    /// Host can cast the returned UIElement to this to control playback.
    /// </summary>
    public interface IVideoPlayer
    {
        /// <summary>
        /// Event fired when video playback time changes. Provides the current time in milliseconds.
        /// Useful for updating progress indicators smoothly.
        /// </summary>
        event EventHandler<VideoTimeChangedEventArgs>? TimeChanged;
        event EventHandler<VideoBufferingChangedEventArgs>? BufferingChanged;

        Task Play(Uri uri, Task? postPlayTask = null);
        void TogglePause(bool? setTo = null);
        void Stop();
        /// <summary>
        /// Replace the current media source without starting playback.
        /// </summary>
        void SetMedia(Uri uri);
        Task<(int, int)?> GetDimensions();
        void Dispose();
        void Restart();
        TimeSpan GetDuration();
        /// <summary>
        /// Get the current playback position.
        /// </summary>
        TimeSpan GetPosition();

        /// <summary>
        /// Seek to the specified position (clamped by host if necessary).
        /// </summary>
        void SeekTo(TimeSpan position);
        /// <summary>
        /// Set a loop range for playback. If start or end is null, the media start/end will be used.
        /// </summary>
        void SetLoopRange(TimeSpan? start, TimeSpan? end);
        /// <summary>
        /// Seek forward by a finer granularity, such as by a single frame.
        /// </summary>
        void SeekFineForward();
        /// <summary>
        /// Seek backward by a finer granularity, such as by a single frame.
        /// </summary>
        void SeekFineBackward();

        void Mute();

        void Unmute();

        bool IsMuted();
        bool IsPaused();

        /// <summary>
        /// Check if the current video has audio tracks available.
        /// Returns true if at least one audio track exists, false otherwise.
        /// </summary>
        bool HasAudio();

        IReadOnlyList<MediaTrackInfo> GetAudioTracks();
        IReadOnlyList<MediaTrackInfo> GetSubtitleTracks();
        int GetCurrentAudioTrackId();
        int GetCurrentSubtitleTrackId();
        bool SetAudioTrack(int trackId);
        bool SetSubtitleTrack(int trackId);
        long GetAudioDelay();
        long GetSubtitleDelay();
        bool SetAudioDelay(long delayMicroseconds);
        bool SetSubtitleDelay(long delayMicroseconds);

        double GetPlaybackSpeed();
        bool SetPlaybackSpeed(double speed);

        void SetVolume(double volume);
        double GetVolume();

        
        void SetVideoZoom(double scale, double centerX, double centerY, bool constrainPan);

        void PanVideoBy(double deltaX, double deltaY, bool constrainToBounds);

        void SetVideoCropMode(bool enabled);

        double GetVideoZoom();

        (double, double) GetVideoPan();

        void ResetVideoPanZoom();
        void SetAutoRestartAllowed(bool allowed);
        void SetStopAtEnd(bool enabled, TimeSpan? start, TimeSpan? end);
        TimeSpan? GetCustomEnd();
    }

    public sealed record MediaTrackInfo(int Id, string Name);

    public sealed class VideoBufferingChangedEventArgs : EventArgs
    {
        public VideoBufferingChangedEventArgs(bool isBuffering) => IsBuffering = isBuffering;

        public bool IsBuffering { get; }
    }

    /// <summary>
    /// Event args for video time changed events
    /// </summary>
    public class VideoTimeChangedEventArgs : EventArgs
    {
        public long TimeMilliseconds { get; set; }
    }

}
