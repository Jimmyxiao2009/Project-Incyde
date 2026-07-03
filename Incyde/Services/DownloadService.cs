using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Incyde.Helpers;
using Incyde.Models;

namespace Incyde.Services
{
    public class DownloadRecord
    {
        public long Id { get; set; }
        public string File { get; set; }     // 文件名（位于 Downloads 文件夹）
        public string Title { get; set; }
        public string Artist { get; set; }
        public string Album { get; set; }
        public string Cover { get; set; }
        public double DurMs { get; set; }
    }

    /// <summary>已同步到本地的歌单（用于增量同步：只下新增曲目，不重复下载）。绑定到 UI，故用属性。</summary>
    public class LocalPlaylistRecord
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public string Cover { get; set; }
        public int TrackCount { get; set; }
    }

    public class DownloadProgress
    {
        public int Done { get; set; }
        public int Total { get; set; }
        public int Failed { get; set; }
        public string Title { get; set; } = "";
    }

    /// <summary>
    /// 下载服务：把在线曲目流式下载到应用本地 Downloads 文件夹（免清单权限、免弹窗、可本地播放）。
    /// 按 OnlineId 全局去重；支持整张歌单下载与本地歌单增量同步（歌单更新只补缺失曲目）。
    /// 下载后的曲目以本地文件播放（IsOnline=false，FilePath 指向本地）。
    /// </summary>
    public class DownloadService
    {
        private const string RecordsFile = "downloads.json";
        private const string PlaylistsFile = "downloaded_playlists.json";

        // 单例、长生命周期 HttpClient：整张歌单下载会循环调用 DownloadSongAsync，
        // 每首新建/释放 HttpClient 会把 socket 留在 TIME_WAIT 里，几十首后即端口耗尽。
        // 故意不 Dispose（随进程存活）。
        private static readonly HttpClient _http = new HttpClient();

        private readonly Dictionary<long, DownloadRecord> _records = new Dictionary<long, DownloadRecord>();
        private readonly Dictionary<long, LocalPlaylistRecord> _playlists = new Dictionary<long, LocalPlaylistRecord>();
        private readonly SemaphoreSlim _saveLock = new SemaphoreSlim(1, 1);

        public event EventHandler Changed;

        public int Count { get { return _records.Count; } }
        public bool IsDownloaded(long onlineId)
        {
            DownloadRecord rec;
            return _records.TryGetValue(onlineId, out rec) && RecordFileExists(rec);
        }

        /// <summary>
        /// 已下载且文件确实在盘上则返回可直接播放的本地 URI（ms-appdata），否则 null。
        /// 必须校验文件存在：记录可能因清理应用数据/系统回收/RemoveAsync 中途失败而与磁盘脱节，
        /// 此时返回 null 让取址解析器回退到流缓存/在线现取，避免播放静默失败且永不回退。
        /// </summary>
        public string GetLocalPlayUri(long onlineId)
        {
            DownloadRecord rec;
            if (_records.TryGetValue(onlineId, out rec) && !string.IsNullOrEmpty(rec.File))
            {
                if (RecordFileExists(rec))
                    return "ms-appdata:///local/Downloads/" + rec.File;
            }
            return null;
        }

        private static string GetRecordPath(DownloadRecord rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.File)) return null;
            return System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "Downloads", rec.File);
        }

        private static bool RecordFileExists(DownloadRecord rec)
        {
            var path = GetRecordPath(rec);
            return !string.IsNullOrEmpty(path) && System.IO.File.Exists(path);
        }

        public List<LocalPlaylistRecord> GetSyncedPlaylists()
        {
            return new List<LocalPlaylistRecord>(_playlists.Values);
        }

        private async Task<StorageFolder> GetFolderAsync()
        {
            return await ApplicationData.Current.LocalFolder.CreateFolderAsync(
                "Downloads", CreationCollisionOption.OpenIfExists);
        }

        public async Task LoadAsync()
        {
            await LoadRecordsAsync();
            await LoadPlaylistsAsync();
        }

        // ---- 已下载曲目 ----

        public async Task<List<AudioFile>> GetDownloadedSongsAsync()
        {
            var folder = await GetFolderAsync();
            var list = new List<AudioFile>();
            var missing = new List<long>();
            foreach (var rec in _records.Values)
            {
                if (!RecordFileExists(rec))
                {
                    missing.Add(rec.Id);
                    continue;
                }

                var af = new AudioFile
                {
                    IsOnline = false,
                    OnlineId = rec.Id,
                    Name = rec.Title,
                    FilePath = folder.Path + "\\" + rec.File,
                    CoverUrl = rec.Cover
                };
                af.Title = rec.Title;
                af.Artist = rec.Artist;
                af.Album = rec.Album;
                af.Duration = TimeSpan.FromMilliseconds(rec.DurMs);
                af.IsFav = App.Favorites != null && App.Favorites.IsFavorite(af);
                list.Add(af);
            }
            if (missing.Count > 0)
            {
                foreach (var id in missing)
                    _records.Remove(id);
                await SaveRecordsAsync();
                Changed?.Invoke(this, EventArgs.Empty);
            }
            return list;
        }

        /// <summary>下载单曲（已下载则直接成功）。progress 报告 0..1。</summary>
        public async Task<bool> DownloadSongAsync(AudioFile song, IProgress<double> progress)
        {
            if (song == null || song.OnlineId <= 0) return false;
            DownloadRecord existing;
            if (_records.TryGetValue(song.OnlineId, out existing))
            {
                if (RecordFileExists(existing)) return true;
                _records.Remove(song.OnlineId);
                await SaveRecordsAsync();
                Changed?.Invoke(this, EventArgs.Empty);
            }

            string url = await App.Netease.ResolvePlayUrlAsync(song.OnlineId);
            if (string.IsNullOrEmpty(url)) return false;

            string fileName = song.OnlineId + AudioUrlHelper.GuessExt(url);
            var folder = await GetFolderAsync();
            StorageFile file;
            try
            {
                file = await folder.CreateFileAsync(fileName, CreationCollisionOption.ReplaceExisting);
            }
            catch { return false; }

            try
            {
                using (var fs = await file.OpenStreamForWriteAsync())
                {
                    var resp = await _http.GetAsync(new Uri(url), HttpCompletionOption.ResponseHeadersRead);
                    resp.EnsureSuccessStatusCode();
                    long total = resp.Content.Headers.ContentLength.HasValue
                        ? resp.Content.Headers.ContentLength.Value : -1;
                    using (var src = await resp.Content.ReadAsStreamAsync())
                    {
                        byte[] buf = new byte[81920];
                        long done = 0;
                        int read;
                        while ((read = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                        {
                            await fs.WriteAsync(buf, 0, read);
                            done += read;
                            if (total > 0 && progress != null)
                                progress.Report((double)done / total);
                        }
                    }
                }
            }
            catch
            {
                try { await file.DeleteAsync(); } catch { }
                return false;
            }

            _records[song.OnlineId] = new DownloadRecord
            {
                Id = song.OnlineId,
                File = fileName,
                Title = song.Title ?? song.Name,
                Artist = song.Artist,
                Album = song.Album,
                Cover = song.CoverUrl,
                DurMs = song.Duration.TotalMilliseconds
            };
            await SaveRecordsAsync();
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        public async Task RemoveAsync(long onlineId)
        {
            DownloadRecord rec;
            if (!_records.TryGetValue(onlineId, out rec)) return;
            try
            {
                var folder = await GetFolderAsync();
                var item = await folder.TryGetItemAsync(rec.File);
                if (item != null) await item.DeleteAsync();
            }
            catch { }
            _records.Remove(onlineId);
            await SaveRecordsAsync();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        // ---- 整张歌单下载 / 增量同步 ----

        /// <summary>
        /// 下载/同步整张歌单：拉取当前全部 trackIds，只下载本地还没有的曲目（去重），
        /// 并记录该歌单用于以后再次同步。歌单更新后再调一次即可只补新增。
        /// </summary>
        public async Task DownloadPlaylistAsync(long playlistId, IProgress<DownloadProgress> progress)
        {
            var detail = await App.Netease.GetPlaylistAsync(playlistId, 0);
            if (detail == null || detail.Info == null) return;

            _playlists[playlistId] = new LocalPlaylistRecord
            {
                Id = playlistId,
                Name = detail.Info.Name,
                Cover = detail.Info.CoverUrl,
                TrackCount = detail.TrackIds.Count
            };
            await SavePlaylistsAsync();
            Changed?.Invoke(this, EventArgs.Empty);

            var missing = new List<long>();
            foreach (var id in detail.TrackIds)
                if (!_records.ContainsKey(id)) missing.Add(id);

            int total = missing.Count;
            if (progress != null) progress.Report(new DownloadProgress { Done = 0, Total = total });
            if (total == 0) return;

            // 批量取元数据（封面/标题/歌手），再逐首下载
            var details = await App.Netease.GetSongDetailAsync(missing);
            var map = new Dictionary<long, AudioFile>();
            foreach (var d in details) map[d.OnlineId] = d;

            int done = 0;
            int failed = 0;
            foreach (var id in missing)
            {
                AudioFile song;
                if (!map.TryGetValue(id, out song))
                {
                    // 拿不到元数据（song_detail 受限时）也按 id 兜底下载，保证不静默跳过；
                    // 但不再伪造 “网易云歌曲 N” 标题（避免下载失败时留下垃圾元数据，且若真下成会以空标题记录）。
                    song = new AudioFile { IsOnline = true, OnlineId = id };
                }
                if (progress != null)
                    progress.Report(new DownloadProgress { Done = done, Total = total, Failed = failed, Title = song.Title });
                bool ok = await DownloadSongAsync(song, null);
                done++;
                if (!ok) failed++;
                if (progress != null)
                    progress.Report(new DownloadProgress { Done = done, Total = total, Failed = failed, Title = song.Title });
            }
        }

        /// <summary>同步即再下一次（只补缺失）。</summary>
        public Task SyncPlaylistAsync(long playlistId, IProgress<DownloadProgress> progress)
        {
            return DownloadPlaylistAsync(playlistId, progress);
        }

        public async Task RemoveSyncedPlaylistAsync(long playlistId)
        {
            if (!_playlists.ContainsKey(playlistId)) return;
            _playlists.Remove(playlistId);
            await SavePlaylistsAsync();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        // ---- 持久化 ----

        private async Task LoadRecordsAsync()
        {
            try
            {
                var local = ApplicationData.Current.LocalFolder;
                var item = await local.TryGetItemAsync(RecordsFile);
                if (!(item is StorageFile file)) return;
                var json = await FileIO.ReadTextAsync(file);
                if (string.IsNullOrEmpty(json)) return;
                var arr = JsonArray.Parse(json);
                _records.Clear();
                foreach (var it in arr)
                {
                    var o = it.GetObject();
                    long id = (long)o.GetNamedNumber("id", 0);
                    if (id <= 0) continue;
                    _records[id] = new DownloadRecord
                    {
                        Id = id,
                        File = o.GetNamedString("file", ""),
                        Title = o.GetNamedString("title", ""),
                        Artist = o.GetNamedString("artist", ""),
                        Album = o.GetNamedString("album", ""),
                        Cover = o.GetNamedString("cover", ""),
                        DurMs = o.GetNamedNumber("dur", 0)
                    };
                }
            }
            catch { }
        }

        private async Task SaveRecordsAsync()
        {
            await _saveLock.WaitAsync();
            try
            {
                var local = ApplicationData.Current.LocalFolder;
                var file = await local.CreateFileAsync(RecordsFile, CreationCollisionOption.ReplaceExisting);
                var arr = new JsonArray();
                foreach (var r in _records.Values)
                {
                    var o = new JsonObject();
                    o["id"] = JsonValue.CreateNumberValue(r.Id);
                    o["file"] = JsonValue.CreateStringValue(r.File ?? "");
                    o["title"] = JsonValue.CreateStringValue(r.Title ?? "");
                    o["artist"] = JsonValue.CreateStringValue(r.Artist ?? "");
                    o["album"] = JsonValue.CreateStringValue(r.Album ?? "");
                    o["cover"] = JsonValue.CreateStringValue(r.Cover ?? "");
                    o["dur"] = JsonValue.CreateNumberValue(r.DurMs);
                    arr.Add(o);
                }
                await FileIO.WriteTextAsync(file, arr.Stringify());
            }
            catch { }
            finally { _saveLock.Release(); }
        }

        private async Task LoadPlaylistsAsync()
        {
            try
            {
                var local = ApplicationData.Current.LocalFolder;
                var item = await local.TryGetItemAsync(PlaylistsFile);
                if (!(item is StorageFile file)) return;
                var json = await FileIO.ReadTextAsync(file);
                if (string.IsNullOrEmpty(json)) return;
                var arr = JsonArray.Parse(json);
                _playlists.Clear();
                foreach (var it in arr)
                {
                    var o = it.GetObject();
                    long id = (long)o.GetNamedNumber("id", 0);
                    if (id <= 0) continue;
                    _playlists[id] = new LocalPlaylistRecord
                    {
                        Id = id,
                        Name = o.GetNamedString("name", ""),
                        Cover = o.GetNamedString("cover", ""),
                        TrackCount = (int)o.GetNamedNumber("trackCount", 0)
                    };
                }
            }
            catch { }
        }

        private async Task SavePlaylistsAsync()
        {
            await _saveLock.WaitAsync();
            try
            {
                var local = ApplicationData.Current.LocalFolder;
                var file = await local.CreateFileAsync(PlaylistsFile, CreationCollisionOption.ReplaceExisting);
                var arr = new JsonArray();
                foreach (var p in _playlists.Values)
                {
                    var o = new JsonObject();
                    o["id"] = JsonValue.CreateNumberValue(p.Id);
                    o["name"] = JsonValue.CreateStringValue(p.Name ?? "");
                    o["cover"] = JsonValue.CreateStringValue(p.Cover ?? "");
                    o["trackCount"] = JsonValue.CreateNumberValue(p.TrackCount);
                    arr.Add(o);
                }
                await FileIO.WriteTextAsync(file, arr.Stringify());
            }
            catch { }
            finally { _saveLock.Release(); }
        }
    }
}
