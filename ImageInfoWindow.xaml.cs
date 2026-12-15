using Cloudless.PluginBase;
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Cloudless
{
    public partial class ImageInfoWindow : Window
    {
        private string _imagePath;
        private readonly string _originalCopyButtonText;
        private CancellationTokenSource? _copyAnimationCancellationTokenSource;
        private MainWindow _mw;

        public ImageInfoWindow(string imagePath, MainWindow mainWindow)
        {
            InitializeComponent();
            SecondaryWindowOpacity.Apply(this);
            _imagePath = imagePath;
            _originalCopyButtonText = CopyButton.Content.ToString() ?? "";
            _mw = mainWindow;
            LoadImageInfo();  // TODO consider async here. Can invoke from main window after creation.
        }
        private void Window_MouseDown(object sender, MouseButtonEventArgs e) { WindowHelper.HandleMouseDown(this, e); }
        private void Window_KeyDown(object sender, KeyEventArgs e) { WindowHelper.HandleKeyDown(this, e); }
        private void Close_Click(object sender, RoutedEventArgs e) { WindowHelper.Close_Click(this, e); }

        private async void LoadImageInfo()
        {
            if (string.IsNullOrEmpty(_imagePath))
                return;

            // Set file info
            var fileInfo = new FileInfo(_imagePath);
            FilenameText.Text = $"{Path.GetFileName(_imagePath)}";
            PathText.Text = $"{_imagePath}";
            SizeText.Text = $"{fileInfo.Length / 1024.0:0.##} KB";

            try
            {
                string ext = Path.GetExtension(_imagePath)?.ToLowerInvariant() ?? "";
                bool isVideo = ext == ".webm" || ext == ".mkv" || ext == ".mp4" || ext == ".avi" || ext == ".mov";
                if (isVideo)
                {
                    var vp = _mw.VideoHost.Content as IVideoPlayer;
                    if (vp != null)
                    {
                        TimeSpan duration = vp.GetDuration();
                        var dims = await vp.GetDimensions();
                        if (dims != null)
                        {
                            int dimX = dims.Value.Item1;
                            int dimY = dims.Value.Item2;
                            DimensionsText.Text = $"{dimX} x {dimY}";
                        }
                        DurationText.Text = $"{duration}";
                    }
                }
                else
                {
                    var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(_imagePath);
                    bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    DimensionsText.Text = $"{bitmap.PixelWidth} x {bitmap.PixelHeight}";
                    DurationText.Text = $"N/A";
                }
            }
            catch (Exception e)
            {
                if (Owner is MainWindow mainWindow)
                    mainWindow.Message($"Error while getting image info: {e.Message}");
            }
            
            FormatText.Text = $"{fileInfo.Extension.ToUpperInvariant().TrimStart('.')}";

            var lastModTime = File.GetLastWriteTime(_imagePath);
            LastModifiedText.Text = $"{lastModTime.ToString()}";
        }

        private async void CopyPath_Click(object sender, RoutedEventArgs e)
        {
            // Cancel any previous timer if the button is clicked again quickly
            _copyAnimationCancellationTokenSource?.Cancel();
            _copyAnimationCancellationTokenSource = new CancellationTokenSource();

            // Copy the path to the clipboard
            Clipboard.SetText(_imagePath);

            // Get the button and change its text
            Button? button = sender as Button;
            if (button != null)
            {
                button.Content = "Copied!";

                try
                {
                    // Wait for 1 second or until the cancellation is requested
                    await Task.Delay(1000, _copyAnimationCancellationTokenSource.Token);

                    // Restore the original text
                    button.Content = _originalCopyButtonText;
                }
                catch (TaskCanceledException)
                {
                    // Task was canceled, so just return and don't change the text back
                }
            }
        }

        private void Reveal_Click(object sender, RoutedEventArgs e)
        {
            if (Owner is MainWindow mainWindow)
                mainWindow.RevealImageInExplorer(_imagePath);
        }
    }
}
