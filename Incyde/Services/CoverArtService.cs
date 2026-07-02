using System;
using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.ApplicationModel.Core;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using Windows.UI.Core;
using Windows.UI.Xaml.Media.Imaging;
using Windows.Web.Http;
using Incyde.Models;
using Incyde.Services.Online;

namespace Incyde.Services
{
    public class CoverArtService
    {
        private static readonly string[] CoverFileNames = { "cover", "folder", "album", "front" };
        private static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".bmp" };

        private readonly CacheService _cache;
        private readonly NetEaseService _netEase = new NetEaseService();
        private readonly QQMusicService _qqMusic = new QQMusicService();
        private static readonly HttpClient Http = new HttpClient();

        public CoverArtService(CacheService cache)
        {
            _cache = cache;
        }

        /// <summary>
        /// 仅从本地来源加载封面，不触发网络请求。
        /// 优先级：内嵌缩略图 → .incyde 缓存 → 目录封面文件
        /// </summary>
        public async Task<BitmapImage> GetLocalCoverAsync(AudioFile audioFile)
        {
            // 1) 文件内嵌缩略图（最优先）
            var embedded = await TryGetEmbeddedAsync(audioFile);
            if (embedded != null)
            {
                audioFile.CoverSource = CoverSource.Embedded;
                Debug.WriteLine($"[CoverArt] Embedded cover found for: {audioFile.Name}");
                return embedded;
            }

            // 2) .incyde 缓存（之前从网络下载或缩略图保存的）
            var cached = await TryLoadFromIncydeCacheAsync(audioFile);
            if (cached != null)
            {
                audioFile.CoverSource = CoverSource.Cached;
                Debug.WriteLine($"[CoverArt] Cache hit for: {audioFile.Name}");
                return cached;
            }

            // 3) 目录内封面文件（cover.jpg / folder.jpg 等）
            var local = await TryGetLocalFileAsync(audioFile);
            if (local != null)
            {
                audioFile.CoverSource = CoverSource.LocalFile;
                Debug.WriteLine($"[CoverArt] Local file cover for: {audioFile.Name}");
                return local;
            }

            audioFile.CoverSource = CoverSource.None;
            Debug.WriteLine($"[CoverArt] No local cover for: {audioFile.Name}");
            return null;
        }

        /// <summary>
        /// 完整的封面获取流程：本地 → 网络
        /// </summary>
        public async Task<BitmapImage> GetCoverAsync(AudioFile audioFile)
        {
            var local = await GetLocalCoverAsync(audioFile);
            if (local != null) return local;

            var online = await TryGetOnlineAsync(audioFile);
            if (online != null)
            {
                audioFile.CoverSource = CoverSource.Online;
                return online;
            }

            audioFile.CoverSource = CoverSource.None;
            return null;
        }

        public async Task<BitmapImage> GetFolderCoverAsync(AudioFolder folder)
        {
            if (folder.FirstFile == null) return null;
            return await GetCoverAsync(folder.FirstFile);
        }

        /// <summary>
        /// 尝试从文件内嵌元数据获取缩略图。
        /// 排除尺寸过小的回退图标（< 64px 视为非实际封面）。
        /// </summary>
        private async Task<BitmapImage> TryGetEmbeddedAsync(AudioFile audioFile)
        {
            try
            {
                var thumbnail = await audioFile.File.GetThumbnailAsync(
                    ThumbnailMode.MusicView, 200, ThumbnailOptions.UseCurrentScale);

                if (thumbnail != null && thumbnail.Size > 0 &&
                    thumbnail.Type == ThumbnailType.Image &&
                    thumbnail.OriginalWidth >= 48 &&
                    thumbnail.OriginalHeight >= 48)
                {
                    return await CreateBitmapOnUIThreadAsync(thumbnail);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CoverArt] Embedded thumbnail error: {ex.Message}");
            }
            return null;
        }

        /// <summary>
        /// 尝试从目录封面文件加载（cover.jpg / folder.jpg / album.jpg / front.jpg）
        /// </summary>
        private async Task<BitmapImage> TryGetLocalFileAsync(AudioFile audioFile)
        {
            try
            {
                var parent = await audioFile.File.GetParentAsync();
                if (parent == null) return null;

                foreach (var name in CoverFileNames)
                {
                    foreach (var ext in ImageExtensions)
                    {
                        var item = await parent.TryGetItemAsync(name + ext);
                        if (item is StorageFile coverFile)
                        {
                            var stream = await coverFile.OpenReadAsync();
                            return await CreateBitmapOnUIThreadAsync(stream);
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// 从 .incyde 缓存加载封面图。
        /// 搜索路径：
        ///   1) .incyde/covers/{name}_cover.jpg     (新版，由 SaveCoverToIncydeAsync 保存)
        ///   2) .incyde/{name}_cover.jpg            (旧版，由 CacheService.SaveThumbnailAsync 保存)
        /// </summary>
        private async Task<BitmapImage> TryLoadFromIncydeCacheAsync(AudioFile audioFile)
        {
            try
            {
                var parent = await audioFile.File.GetParentAsync();
                if (parent == null) return null;

                var cacheName = System.IO.Path.GetFileNameWithoutExtension(audioFile.File.Name) + "_cover.jpg";

                // 检查 .incyde 文件夹是否存在
                var incydeItem = await parent.TryGetItemAsync(".incyde");
                if (!(incydeItem is StorageFolder incydeFolder)) return null;

                // 1) 新版路径: .incyde/covers/{name}_cover.jpg
                var coversItem = await incydeFolder.TryGetItemAsync("covers");
                if (coversItem is StorageFolder coversFolder)
                {
                    var coverItem = await coversFolder.TryGetItemAsync(cacheName);
                    if (coverItem is StorageFile coverFile)
                    {
                        Debug.WriteLine($"[CoverArt] Cache loaded from .incyde/covers/ for: {audioFile.Name}");
                        return await LoadBitmapFromFileAsync(coverFile);
                    }
                }

                // 2) 旧版路径: .incyde/{name}_cover.jpg (直接放在 .incyde 根目录)
                var legacyItem = await incydeFolder.TryGetItemAsync(cacheName);
                if (legacyItem is StorageFile legacyFile)
                {
                    Debug.WriteLine($"[CoverArt] Cache loaded from .incyde root for: {audioFile.Name}");
                    return await LoadBitmapFromFileAsync(legacyFile);
                }

                Debug.WriteLine($"[CoverArt] Cache miss for: {audioFile.Name} (looked for {cacheName})");
                return null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CoverArt] Cache load error: {ex.Message}");
                return null;
            }
        }

        private async Task<BitmapImage> LoadBitmapFromFileAsync(StorageFile file)
        {
            var stream = await file.OpenReadAsync();
            return await CreateBitmapOnUIThreadAsync(stream);
        }

        private async Task<BitmapImage> CreateBitmapOnUIThreadAsync(IRandomAccessStream stream)
        {
            var tcs = new TaskCompletionSource<BitmapImage>();
            var dispatcher = CoreApplication.MainView.CoreWindow.Dispatcher;
            var ignored = dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () =>
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.DecodePixelWidth = 200;
                    await bmp.SetSourceAsync(stream);
                    tcs.SetResult(bmp);
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            });
            return await tcs.Task;
        }

        /// <summary>
        /// 从网络获取封面，并将其缓存到 .incyde/covers/。
        /// </summary>
        private async Task<BitmapImage> TryGetOnlineAsync(AudioFile audioFile)
        {
            try
            {
                var title = audioFile.Title ?? audioFile.Name;
                var artist = audioFile.Artist ?? "";

                string coverUrl = null;

                var netEaseResult = await _netEase.SearchAsync(title, artist);
                if (netEaseResult?.CoverUrl != null)
                    coverUrl = netEaseResult.CoverUrl;

                if (coverUrl == null)
                {
                    var qqResult = await _qqMusic.SearchAsync(title, artist);
                    if (qqResult?.CoverUrl != null)
                        coverUrl = qqResult.CoverUrl;
                }

                if (coverUrl == null) return null;

                Debug.WriteLine($"[CoverArt] Downloading cover: {coverUrl}");

                var response = await Http.GetAsync(new Uri(coverUrl));
                if (!response.IsSuccessStatusCode) return null;
                var buffer = await response.Content.ReadAsBufferAsync();
                if (buffer.Length == 0) return null;

                var bytes = new byte[buffer.Length];
                using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(buffer))
                {
                    reader.ReadBytes(bytes);
                }

                // 保存到缓存并返回 BitmapImage
                await SaveCoverToIncydeAsync(audioFile, bytes);
                return await CreateBitmapFromBytesAsync(bytes);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CoverArt] Online fetch error: {ex.Message}");
                return null;
            }
        }

        private async Task<BitmapImage> CreateBitmapFromBytesAsync(byte[] data)
        {
            var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(data.AsBuffer());
            stream.Seek(0);
            return await CreateBitmapOnUIThreadAsync(stream);
        }

        /// <summary>
        /// 将封面保存到 .incyde/covers/{原始文件名}_cover.jpg
        /// </summary>
        public async Task SaveCoverToIncydeAsync(AudioFile audioFile, byte[] data)
        {
            try
            {
                var parent = await audioFile.File.GetParentAsync();
                if (parent == null) return;

                var incydeFolder = await parent.CreateFolderAsync(".incyde", CreationCollisionOption.OpenIfExists);
                var coversFolder = await incydeFolder.CreateFolderAsync("covers", CreationCollisionOption.OpenIfExists);
                var cacheName = System.IO.Path.GetFileNameWithoutExtension(audioFile.File.Name) + "_cover.jpg";
                var file = await coversFolder.CreateFileAsync(cacheName, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteBytesAsync(file, data);
                Debug.WriteLine($"[CoverArt] Saved to cache: .incyde/covers/{cacheName}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CoverArt] Save cache error: {ex.Message}");
            }
        }
    }
}
