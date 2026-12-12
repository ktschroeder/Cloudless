using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Cloudless
{
    public static class ThumbnailService
    {
        private static readonly string cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cloudless", "thumbnails");
        private static readonly SemaphoreSlim concurrency = new SemaphoreSlim(2);

        static ThumbnailService()
        {
            Directory.CreateDirectory(cacheDir);
        }

        public static async Task<BitmapSource?> GetThumbnailAsync(string filePath, int maxWidth, int maxHeight)
        {
            if (string.IsNullOrEmpty(filePath)) return null;

            try
            {
                var fi = new FileInfo(filePath);
                if (!fi.Exists) return null;

                string key = filePath.ToLowerInvariant() + "|" + fi.LastWriteTimeUtc.Ticks + $"|{maxWidth}x{maxHeight}";
                string hash;
                using (var sha = SHA1.Create())
                {
                    var data = Encoding.UTF8.GetBytes(key);
                    hash = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
                }

                string outPath = Path.Combine(cacheDir, hash + ".png");
                if (File.Exists(outPath))
                {
                    BitmapSource? cached = await LoadFrozenThumbnailAsync(outPath).ConfigureAwait(false);
                    if (cached != null)
                        return cached;

                    File.Delete(outPath);
                }

                await concurrency.WaitAsync().ConfigureAwait(false);
                try
                {
                    if (File.Exists(outPath))
                    {
                        BitmapSource? cached = await LoadFrozenThumbnailAsync(outPath).ConfigureAwait(false);
                        if (cached != null)
                            return cached;

                        File.Delete(outPath);
                    }

                    // Try shell extractor
                    bool ok = await Task.Run(() => ShellThumbnailExtractor.TrySaveShellThumbnail(filePath, outPath, maxWidth, maxHeight)).ConfigureAwait(false);
                    if (!ok)
                        return null;

                    return await LoadFrozenThumbnailAsync(outPath).ConfigureAwait(false);
                }
                finally
                {
                    concurrency.Release();
                }
            }
            catch
            {
                return null;
            }
        }

        private static Task<BitmapSource?> LoadFrozenThumbnailAsync(string path) => Task.Run<BitmapSource?>(() =>
        {
            try
            {
                var bitmap = new BitmapImage();
                using var stream = File.OpenRead(path);
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch
            {
                return null;
            }
        });
    }
}
