using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Incyde.Helpers;
using Incyde.Models;
using Incyde.Services.Online;

namespace Incyde.Services
{
    /// <summary>
    /// 流缓存服务：在线曲目播放时顺手把音频字节落盘，重播时直接读本地（省流量、可离线）。
    /// 与显式的 DownloadService 互补——这里是自动、临时、带容量上限的缓存，并非用户主动下载。
    /// 文件名为 {id}@{音质}{扩展名}：把音质纳入键，避免改了音质后仍命中旧音质的缓存文件；
    /// 超出容量上限时按创建时间淘汰最旧文件（永不淘汰刚写入或正在播放的那首）。
    /// </summary>
    public class StreamCacheService
    {
        private const string FolderName = "streamcache";
        // 容量上限 ~1024 MB，超出后按 DateCreated 由旧到新删除直到回落。
        private const long MaxBytes = 1024L * 1024L * 1024L;

        private static readonly string[] AudioExts = { ".mp3", ".flac", ".m4a", ".aac" };

        // 单例、长生命周期 HttpClient：避免每首歌新建/释放 HttpClient 造成 socket 在 TIME_WAIT 堆积（端口耗尽）。
        // 故意不 Dispose（随进程存活）。
        private static readonly HttpClient _http = new HttpClient();

        // 复合键 "id@音质" -> 本地完整路径。音质入键，改音质后不会命中旧文件。
        private readonly Dictionary<string, string> _index = new Dictionary<string, string>();
        // 正在下载中的复合键，避免对同一(曲目,音质)并发重复抓取。
        private readonly HashSet<string> _inProgress = new HashSet<string>();
        // 守护 _index / _inProgress / _inited / _nowPlayingId——CacheAsync 由后台任务并发触发，集合本身非线程安全。
        private readonly object _sync = new object();
        private bool _inited;

        // 当前正在播放的在线曲 id（由 App 的取址解析器在每次起播时写入）。
        // 容量淘汰时除“刚写入的那首”外，也绝不淘汰它，避免删掉正被 MediaPlayer 打开的源。
        private long _nowPlayingId;

        public long NowPlayingId
        {
            get { lock (_sync) { return _nowPlayingId; } }
            set { lock (_sync) { _nowPlayingId = value; } }
        }

        /// <summary>当前在线音质（取自 NeteaseApiClient.PlayLevel），清洗为文件名安全的小写字母数字。</summary>
        private static string CurrentLevel()
        {
            var lvl = NeteaseApiClient.PlayLevel;
            if (string.IsNullOrEmpty(lvl)) return "std";
            var chars = lvl.ToLowerInvariant().Where(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')).ToArray();
            return chars.Length > 0 ? new string(chars) : "std";
        }

        private static string KeyOf(long id, string level)
        {
            return id.ToString() + "@" + level;
        }

        private async Task<StorageFolder> GetFolderAsync()
        {
            return await ApplicationData.Current.LocalFolder.CreateFolderAsync(
                FolderName, CreationCollisionOption.OpenIfExists);
        }

        /// <summary>
        /// 建文件夹、清掉上次残留的 .tmp、按最终音频文件名(={id}@{音质})建索引。可重复调用（幂等）。
        /// 仅在枚举成功后才置 _inited，失败留待下次重试且不清空已有索引。
        /// </summary>
        public async Task InitAsync()
        {
            if (_inited) return;
            try
            {
                var folder = await GetFolderAsync();
                var files = await folder.GetFilesAsync();
                var map = new Dictionary<string, string>();
                foreach (var f in files)
                {
                    // 上次进程被杀残留的临时文件：删掉，绝不当成有效缓存（否则会播半截文件）。
                    if (f.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    {
                        try { await f.DeleteAsync(); } catch { }
                        continue;
                    }
                    if (!IsAudioExt(f.Name)) continue;
                    var stem = System.IO.Path.GetFileNameWithoutExtension(f.Name);
                    // 仅识别带音质的新格式 "{id}@{音质}"。旧格式纯 "{id}" 不入索引，
                    // 让它按未知音质重新缓存（旧文件随容量淘汰自然清理）。
                    int at = stem.IndexOf('@');
                    if (at <= 0 || at >= stem.Length - 1) continue;
                    long id;
                    if (!long.TryParse(stem.Substring(0, at), out id)) continue;
                    map[stem] = f.Path;
                }
                lock (_sync)
                {
                    _index.Clear();
                    foreach (var kv in map) _index[kv.Key] = kv.Value;
                    _inited = true;
                }
            }
            catch
            {
                // 枚举失败：不置 _inited，下次 InitAsync 可重试。
            }
        }

        /// <summary>命中（当前音质）返回本地路径，否则 null。未初始化直接返回 null。</summary>
        public string TryGetPath(long onlineId)
        {
            var key = KeyOf(onlineId, CurrentLevel());
            lock (_sync)
            {
                if (!_inited) return null;
                string path;
                return _index.TryGetValue(key, out path) ? path : null;
            }
        }

        /// <summary>当前缓存目录下所有最终音频文件大小之和（字节）。</summary>
        public async Task<long> GetCacheSizeBytesAsync()
        {
            long total = 0;
            try
            {
                var folder = await GetFolderAsync();
                var files = await folder.GetFilesAsync();
                foreach (var f in files)
                {
                    if (!IsAudioExt(f.Name)) continue;
                    var props = await f.GetBasicPropertiesAsync();
                    total += (long)props.Size;
                }
            }
            catch { }
            return total;
        }

        /// <summary>清空缓存：删除目录下全部文件并清空索引。</summary>
        public async Task ClearAsync()
        {
            try
            {
                var folder = await GetFolderAsync();
                var files = await folder.GetFilesAsync();
                foreach (var f in files)
                {
                    try { await f.DeleteAsync(); } catch { }
                }
            }
            catch { }
            lock (_sync) { _index.Clear(); }
        }

        /// <summary>
        /// 把在线曲目的音频字节缓存到本地。已缓存(同音质)/正在下载则快速返回，不重复抓取。
        /// 流式写入临时文件（不把整首歌读进单个 byte[]，避免无损大文件撑爆手机端内存），
        /// 先校验文件头确实像音频（拦截 302 跳到的报错/验证页），再原子改名为最终文件。
        /// </summary>
        public async Task<bool> CacheAsync(AudioFile track, string url)
        {
            if (track == null || !track.IsOnline || track.OnlineId <= 0 || string.IsNullOrEmpty(url))
                return false;

            long id = track.OnlineId;
            string level = CurrentLevel();
            string key = KeyOf(id, level);
            string tmpName = key + ".tmp";

            // 原子判定并占位：已缓存→成功；已在下载→false（调用方稍后命中索引）；否则登记 in-progress。
            lock (_sync)
            {
                if (_index.ContainsKey(key)) return true;
                if (!_inProgress.Add(key)) return false;
            }
            try
            {
                string ext = AudioUrlHelper.GuessExt(url);
                var folder = await GetFolderAsync();
                var tmp = await folder.CreateFileAsync(tmpName, CreationCollisionOption.ReplaceExisting);

                // 1) 流式下载到临时文件，先验头再续写，避免整文件入内存
                long total = 0;
                bool ok = false;
                using (var resp = await _http.GetAsync(new Uri(url), HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    using (var src = await resp.Content.ReadAsStreamAsync())
                    using (var dst = await tmp.OpenStreamForWriteAsync())
                    {
                        var head = new byte[16];
                        int headLen = 0;
                        while (headLen < head.Length)
                        {
                            int r = await src.ReadAsync(head, headLen, head.Length - headLen);
                            if (r <= 0) break;
                            headLen += r;
                        }
                        if (LooksLikeAudio(head, headLen))
                        {
                            await dst.WriteAsync(head, 0, headLen);
                            total = headLen;
                            var buf = new byte[81920];
                            int read;
                            while ((read = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                            {
                                await dst.WriteAsync(buf, 0, read);
                                total += read;
                            }
                            ok = total >= 1024; // 太小，多半是错误页/空响应
                        }
                    }
                }

                if (!ok)
                {
                    try { await tmp.DeleteAsync(); } catch { }
                    return false;
                }

                // 2) 原子改名为最终文件名 {id}@{音质}{ext}
                string finalName = key + ext;
                await tmp.RenameAsync(finalName, NameCollisionOption.ReplaceExisting);
                string finalPath = System.IO.Path.Combine(folder.Path, finalName);

                lock (_sync) { _index[key] = finalPath; }

                // 3) 容量上限：淘汰最旧文件，但绝不淘汰刚写入或正在播放的那首。
                await EnforceCapAsync(folder, id);

                return true;
            }
            catch
            {
                // 失败时清掉可能残留的临时文件，不污染缓存目录。
                try
                {
                    var folder = await GetFolderAsync();
                    var leftover = await folder.TryGetItemAsync(tmpName);
                    if (leftover != null) await leftover.DeleteAsync();
                }
                catch { }
                return false;
            }
            finally
            {
                lock (_sync) { _inProgress.Remove(key); }
            }
        }

        /// <summary>
        /// 总量超上限时按 DateCreated 由旧到新删除最终音频文件并同步索引，直到回落。
        /// 跳过 .tmp、pinnedId（刚写入的那首）与 NowPlayingId（正在播放的那首），
        /// 且只在索引项确指向被删文件时才移除，避免误删正在播放的源。
        /// </summary>
        private async Task EnforceCapAsync(StorageFolder folder, long pinnedId)
        {
            try
            {
                long nowPlaying = NowPlayingId;
                var files = (await folder.GetFilesAsync()).ToList();

                long total = 0;
                var infos = new List<FileInfo>();
                foreach (var f in files)
                {
                    if (!IsAudioExt(f.Name)) continue; // 跳过 .tmp 等非最终文件
                    var props = await f.GetBasicPropertiesAsync();
                    long size = (long)props.Size;
                    total += size;
                    var stem = System.IO.Path.GetFileNameWithoutExtension(f.Name);
                    int at = stem.IndexOf('@');
                    long fid = 0;
                    string composite = stem;
                    if (at > 0) long.TryParse(stem.Substring(0, at), out fid);
                    infos.Add(new FileInfo { File = f, Size = size, Created = f.DateCreated, Id = fid, Key = composite });
                }

                if (total <= MaxBytes) return;

                foreach (var info in infos.OrderBy(i => i.Created))
                {
                    if (total <= MaxBytes) break;
                    if (info.Id == pinnedId || (info.Id != 0 && info.Id == nowPlaying)) continue; // 不淘汰刚写入/正在播放的
                    try
                    {
                        await info.File.DeleteAsync();
                        total -= info.Size;
                        lock (_sync)
                        {
                            string p;
                            if (_index.TryGetValue(info.Key, out p) &&
                                string.Equals(p, info.File.Path, StringComparison.OrdinalIgnoreCase))
                                _index.Remove(info.Key);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private sealed class FileInfo
        {
            public StorageFile File;
            public long Size;
            public DateTimeOffset Created;
            public long Id;
            public string Key;
        }

        /// <summary>
        /// 文件头是否像音频：按常见格式的 magic bytes 判定，拦截 HTML/JSON 报错页与损坏字节，
        /// 避免把过期链接跳转后的非音频响应当成有效缓存。
        /// </summary>
        private static bool LooksLikeAudio(byte[] b, int len)
        {
            if (b == null || len < 4) return false;
            if (b[0] == (byte)'<') return false;            // HTML/XML 错误页
            if (b[0] == (byte)'{' || b[0] == (byte)'[') return false; // JSON 报错体
            // ID3v2 标签头（绝大多数带标签的 mp3）
            if (b[0] == (byte)'I' && b[1] == (byte)'D' && b[2] == (byte)'3') return true;
            // MPEG 帧同步（无标签 mp3 / ADTS aac：0xFF 0xEx~0xFx）
            if (b[0] == 0xFF && (b[1] & 0xE0) == 0xE0) return true;
            // FLAC
            if (b[0] == (byte)'f' && b[1] == (byte)'L' && b[2] == (byte)'a' && b[3] == (byte)'C') return true;
            // OGG
            if (b[0] == (byte)'O' && b[1] == (byte)'g' && b[2] == (byte)'g' && b[3] == (byte)'S') return true;
            // WAV (RIFF)
            if (b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F') return true;
            // MP4/M4A（'ftyp' 位于偏移 4）
            if (len >= 8 && b[4] == (byte)'f' && b[5] == (byte)'t' && b[6] == (byte)'y' && b[7] == (byte)'p') return true;
            return false;
        }

        private static bool IsAudioExt(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var e in AudioExts)
                if (name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
