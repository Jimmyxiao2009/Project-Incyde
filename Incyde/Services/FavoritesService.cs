using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Incyde.Models;

namespace Incyde.Services
{
    /// <summary>
    /// 本地收藏（喜欢的歌）。在线曲目按 OnlineId 去重，本地曲目按 FilePath 去重；
    /// 持久化到 favorites.json（新增 isOnline/path 字段，旧档无该字段时按“有正 id 即在线”解析，向后兼容）。
    /// 登录态下在线曲目的红心会尽量同步到网易云“我喜欢”（best-effort）。
    /// </summary>
    public class FavoritesService
    {
        private const string FileName = "favorites.json";

        public List<AudioFile> Favorites { get; private set; } = new List<AudioFile>();
        private readonly HashSet<long> _ids = new HashSet<long>();
        private readonly HashSet<string> _paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public event EventHandler Changed;

        /// <summary>在线曲目是否已收藏（按 OnlineId）。保留旧签名，供网易云/播放页等按 id 查询。</summary>
        public bool IsFavorite(long onlineId)
        {
            return _ids.Contains(onlineId);
        }

        /// <summary>任意曲目是否已收藏：在线按 OnlineId，本地按 FilePath。</summary>
        public bool IsFavorite(AudioFile song)
        {
            if (song == null) return false;
            if (song.IsOnline) return song.OnlineId > 0 && _ids.Contains(song.OnlineId);
            return !string.IsNullOrEmpty(song.FilePath) && _paths.Contains(song.FilePath);
        }

        public async Task LoadAsync()
        {
            try
            {
                var local = ApplicationData.Current.LocalFolder;
                var item = await local.TryGetItemAsync(FileName);
                if (!(item is StorageFile file)) return;
                var json = await FileIO.ReadTextAsync(file);
                if (string.IsNullOrEmpty(json)) return;

                var arr = JsonArray.Parse(json);
                Favorites.Clear();
                _ids.Clear();
                _paths.Clear();
                foreach (var it in arr)
                {
                    var o = it.GetObject();
                    long id = (long)o.GetNamedNumber("id", 0);
                    // 旧档没有 isOnline 字段：按是否有正 id 推断为在线（保持向后兼容）
                    bool isOnline = o.GetNamedBoolean("isOnline", id > 0);
                    string path = o.GetNamedString("path", "");

                    AudioFile af;
                    if (isOnline)
                    {
                        if (id <= 0 || _ids.Contains(id)) continue;
                        af = new AudioFile
                        {
                            IsOnline = true,
                            OnlineId = id,
                            Name = o.GetNamedString("title", ""),
                            FilePath = "netease:" + id,
                            CoverUrl = o.GetNamedString("cover", "")
                        };
                        _ids.Add(id);
                    }
                    else
                    {
                        if (string.IsNullOrEmpty(path) || _paths.Contains(path)) continue;
                        af = new AudioFile
                        {
                            IsOnline = false,
                            OnlineId = id,
                            Name = o.GetNamedString("title", ""),
                            FilePath = path,
                            CoverUrl = o.GetNamedString("cover", "")
                        };
                        _paths.Add(path);
                    }
                    af.Title = o.GetNamedString("title", "");
                    af.Artist = o.GetNamedString("artist", "");
                    af.Album = o.GetNamedString("album", "");
                    af.Duration = TimeSpan.FromMilliseconds(o.GetNamedNumber("dur", 0));
                    af.IsFav = true;
                    Favorites.Add(af);
                }
            }
            catch { }
        }

        /// <summary>切换收藏；返回切换后是否为已收藏。在线/本地均可。</summary>
        public async Task<bool> ToggleAsync(AudioFile song)
        {
            if (song == null) return false;
            bool isOnline = song.IsOnline && song.OnlineId > 0;
            bool isLocal = !song.IsOnline && !string.IsNullOrEmpty(song.FilePath);
            if (!isOnline && !isLocal) return false;

            bool already = isOnline ? _ids.Contains(song.OnlineId) : _paths.Contains(song.FilePath);
            bool nowFav;
            if (already) { RemoveInternal(song); nowFav = false; }
            else { AddInternal(song); nowFav = true; }

            await SaveAsync();
            Changed?.Invoke(this, EventArgs.Empty);
            if (isOnline) SyncCloudLike(song.OnlineId, nowFav);   // 云端“我喜欢”只同步在线曲
            return nowFav;
        }

        public async Task AddAsync(AudioFile song)
        {
            if (song == null) return;
            bool isOnline = song.IsOnline && song.OnlineId > 0;
            bool isLocal = !song.IsOnline && !string.IsNullOrEmpty(song.FilePath);
            if (!isOnline && !isLocal) return;
            if (isOnline && _ids.Contains(song.OnlineId)) return;
            if (isLocal && _paths.Contains(song.FilePath)) return;
            AddInternal(song);
            await SaveAsync();
            Changed?.Invoke(this, EventArgs.Empty);
            if (isOnline) SyncCloudLike(song.OnlineId, true);
        }

        /// <summary>登录态下把红心同步到网易云"我喜欢"（best-effort，不阻塞、失败忽略）。</summary>
        private void SyncCloudLike(long onlineId, bool like)
        {
            try
            {
                if (App.Netease != null && App.Netease.IsLoggedIn)
                {
                    var ignored = App.Netease.LikeSongAsync(onlineId, like);
                }
            }
            catch { }
        }

        /// <summary>按在线 id 取消收藏（兼容旧调用）。</summary>
        public async Task RemoveAsync(long onlineId)
        {
            if (!_ids.Contains(onlineId)) return;
            RemoveInternal(new AudioFile { IsOnline = true, OnlineId = onlineId });
            await SaveAsync();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>取消收藏任意曲目（在线/本地）。</summary>
        public async Task RemoveAsync(AudioFile song)
        {
            if (song == null) return;
            bool present = song.IsOnline
                ? _ids.Contains(song.OnlineId)
                : (!string.IsNullOrEmpty(song.FilePath) && _paths.Contains(song.FilePath));
            if (!present) return;
            RemoveInternal(song);
            await SaveAsync();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void AddInternal(AudioFile song)
        {
            // 复制一份，避免与播放队列共享引用导致意外。
            // 本地曲保留真实 FilePath（播放走本地懒加载）；在线曲用 netease: 哨兵（播放走在线取址）。
            var copy = new AudioFile
            {
                IsOnline = song.IsOnline,
                OnlineId = song.OnlineId,
                Name = song.Name,
                FilePath = song.IsOnline ? "netease:" + song.OnlineId : song.FilePath,
                CoverUrl = song.CoverUrl
            };
            copy.Title = song.Title;
            copy.Artist = song.Artist;
            copy.Album = song.Album;
            copy.Duration = song.Duration;
            copy.IsFav = true;
            Favorites.Insert(0, copy);
            if (song.IsOnline) _ids.Add(song.OnlineId);
            else _paths.Add(song.FilePath);
        }

        private void RemoveInternal(AudioFile song)
        {
            if (song.IsOnline)
            {
                _ids.Remove(song.OnlineId);
                for (int i = Favorites.Count - 1; i >= 0; i--)
                    if (Favorites[i].IsOnline && Favorites[i].OnlineId == song.OnlineId)
                        Favorites.RemoveAt(i);
            }
            else
            {
                if (!string.IsNullOrEmpty(song.FilePath)) _paths.Remove(song.FilePath);
                for (int i = Favorites.Count - 1; i >= 0; i--)
                    if (!Favorites[i].IsOnline &&
                        string.Equals(Favorites[i].FilePath, song.FilePath, StringComparison.OrdinalIgnoreCase))
                        Favorites.RemoveAt(i);
            }
        }

        private async Task SaveAsync()
        {
            try
            {
                var local = ApplicationData.Current.LocalFolder;
                var file = await local.CreateFileAsync(FileName, CreationCollisionOption.ReplaceExisting);
                var arr = new JsonArray();
                foreach (var f in Favorites)
                {
                    var o = new JsonObject();
                    o["id"] = JsonValue.CreateNumberValue(f.OnlineId);
                    o["isOnline"] = JsonValue.CreateBooleanValue(f.IsOnline);
                    o["path"] = JsonValue.CreateStringValue(f.IsOnline ? "" : (f.FilePath ?? ""));
                    o["title"] = JsonValue.CreateStringValue(f.Title ?? "");
                    o["artist"] = JsonValue.CreateStringValue(f.Artist ?? "");
                    o["album"] = JsonValue.CreateStringValue(f.Album ?? "");
                    o["cover"] = JsonValue.CreateStringValue(f.CoverUrl ?? "");
                    o["dur"] = JsonValue.CreateNumberValue(f.Duration.TotalMilliseconds);
                    arr.Add(o);
                }
                await FileIO.WriteTextAsync(file, arr.Stringify());
            }
            catch { }
        }
    }
}
