using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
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

        // 单例、长生命周期 HttpClient：每次换歌下载封面都调用，逐次新建会反复构建 WinRT 过滤器链并占用 socket。
        private static readonly HttpClient _http = new HttpClient();

        private readonly CacheService _cache;
        private readonly NetEaseService _netEase = new NetEaseService();
        private readonly QQMusicService _qqMusic = new QQMusicService();

        private readonly object _coverLock = new object();
        private readonly HashSet<AudioFile> _loadingCovers = new HashSet<AudioFile>();

        // 在线封面节流：快速滚动时避免一次性并发几十个搜索请求拖垮手机端。
        private readonly SemaphoreSlim _onlineGate = new SemaphoreSlim(App.MaxConcurrentRequests);
        // 已知“线上也搜不到封面”的负缓存（按 FilePath），避免每次滚回都重复联网搜。
        private readonly HashSet<string> _onlineMisses = new HashSet<string>();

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
        /// 按需为单个列表项加载本地封面（仅本地，不联网），赋值后触发原地刷新。
        /// 供列表可见项实现时调用（见 BrowserPage.OnContainerContentChanging）及播放当前曲时调用。
        /// 去重集合避免同一文件并发重复加载；加锁以保证 UI 与后台线程都可安全调用。
        /// </summary>
        public async Task EnsureLocalCoverAsync(LibraryItem item)
        {
            if (item == null) return;

            var file = item as AudioFile;
            if (file == null)
            {
                var folder = item as AudioFolder;
                if (folder != null) file = folder.FirstFile;
            }
            if (file == null || file.CoverImage != null) return;

            bool added;
            lock (_coverLock) { added = _loadingCovers.Add(file); }
            if (!added) return;

            try
            {
                var cover = await GetLocalCoverAsync(file);
                if (cover != null)
                    file.CoverImage = cover;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CoverArt] EnsureLocalCover error: {ex.Message}");
            }
            finally
            {
                lock (_coverLock) { _loadingCovers.Remove(file); }
            }
        }

        /// <summary>
        /// 按需为单个列表项加载封面：先本地（便宜、不联网），本地没有再联网搜一次（网易云→QQ）。
        /// 线上结果会落盘 .incyde/covers，下次走本地命中；线上也搜不到的记入负缓存，不再重复联网。
        /// 供列表可见项（BrowserPage.OnContainerContentChanging）与播放当前曲时调用。
        /// </summary>
        public async Task EnsureCoverAsync(LibraryItem item)
        {
            if (item == null) return;
            var file = item as AudioFile;
            if (file == null)
            {
                var folder = item as AudioFolder;
                if (folder != null) file = folder.FirstFile;
            }
            if (file == null || file.CoverImage != null) return;

            // 1) 本地优先
            await EnsureLocalCoverAsync(item);
            if (file.CoverImage != null) return;

            // 在线曲目自带 CoverUrl，封面由模板直接用 URL 显示，这里不重复抓
            if (file.IsOnline) return;

            var key = file.FilePath;
            if (string.IsNullOrEmpty(key)) return;

            // 2) 负缓存 + 去重：已知搜不到或正在搜则不再发起
            lock (_coverLock)
            {
                if (_onlineMisses.Contains(key)) return;
                if (!_loadingCovers.Add(file)) return;
            }

            await _onlineGate.WaitAsync();
            try
            {
                if (file.CoverImage != null) return; // 期间可能已被本地补上
                var online = await TryGetOnlineAsync(file);
                if (online != null)
                {
                    file.CoverImage = online;
                    file.CoverSource = CoverSource.Online;
                }
                else
                {
                    lock (_coverLock) { _onlineMisses.Add(key); }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CoverArt] EnsureCover online error: {ex.Message}");
            }
            finally
            {
                _onlineGate.Release();
                lock (_coverLock) { _loadingCovers.Remove(file); }
            }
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

                // 不满足封面条件（过小/非图像），释放未使用的缩略图
                thumbnail?.Dispose();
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
                finally
                {
                    // SetSourceAsync 完成时图像已解码，可安全释放流。
                    // 所有封面加载路径（内嵌缩略图/封面文件/内存流）都汇入此处，集中释放句柄。
                    stream.Dispose();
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

                // 网易云优先；其封面为空或“返回了但下载不下来（404/被墙）”时再退 QQ。
                // 之前只在网易云 URL 为 null 时才试 QQ，导致一个失效的网易云 URL 把可用的 QQ 封面挡掉。
                var neResult = await _netEase.SearchAsync(title, artist);
                var bmp = await TryDownloadCoverAsync(audioFile, neResult?.CoverUrl);
                if (bmp != null) return bmp;

                var qqResult = await _qqMusic.SearchAsync(title, artist);
                bmp = await TryDownloadCoverAsync(audioFile, qqResult?.CoverUrl);
                if (bmp != null) return bmp;

                return null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CoverArt] Online fetch error: {ex.Message}");
                return null;
            }
        }

        /// <summary>下载指定封面地址、落盘缓存并返回位图；地址为空或下载失败返回 null（供逐个候选回退）。</summary>
        private async Task<BitmapImage> TryDownloadCoverAsync(AudioFile audioFile, string coverUrl)
        {
            if (string.IsNullOrEmpty(coverUrl)) return null;
            try
            {
                Debug.WriteLine($"[CoverArt] Downloading cover: {coverUrl}");
                var response = await _http.GetAsync(new Uri(coverUrl));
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
                Debug.WriteLine($"[CoverArt] cover download failed: {ex.Message}");
                return null;
            }
        }

        public async Task<BitmapImage> CreateBitmapFromBytesAsync(byte[] data)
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
