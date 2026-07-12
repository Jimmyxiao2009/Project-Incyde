using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.Web.Http;
using Windows.Web.Http.Filters;
using Incyde.Models;

namespace Incyde.Services.Online
{
    /// <summary>
    /// 网易云在线接口客户端（weapi 加密，POST）。覆盖：搜索、取播放地址、歌曲详情、
    /// 歌单详情、推荐歌单、用户歌单、扫码登录与登录态、cookie 持久化。
    ///
    /// 要点（实测，见记忆 netease-api-progress）：
    ///   - 搜索匿名走 search/get（加密、稳定）；登录后可用 cloudsearch（信息更全）。
    ///   - 取地址 song/enhance/player/url(/v1)，匿名可拿到标准音质 url。
    ///   - 登录用扫码：unikey → 二维码 music.163.com/login?codekey=unikey → 轮询 client/login，
    ///     803 成功后 MUSIC_U 由 Set-Cookie 自动进 CookieManager，另存 LocalSettings 以便重启保持。
    ///   - weapi 的 csrf_token 取自 cookie __csrf（登录后非空）。
    ///   - 首页 GET 会因 Brotli 在老 WinRT 抛 E_FAIL，不能暖场；cookie 由各请求 Set-Cookie 自动累积。
    /// </summary>
    public class NeteaseApiClient
    {
        private const string Base = "https://music.163.com";
        private const string UserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/91.0.4472.124 Safari/537.36";

        private const string CookieMusicU = "MUSIC_U";
        private const string CookieCsrf = "__csrf";
        private const string SettingMusicU = "ntes_music_u";
        private const string SettingCsrf = "ntes_csrf";

        /// <summary>取播放地址音质：standard / exhigh(320k) / lossless / hires。匿名通常只给到 standard。</summary>
        public static string PlayLevel = "exhigh";

        // Filter 必须先于 Http 初始化（静态字段按文本顺序初始化）。
        private static readonly HttpBaseProtocolFilter Filter = CreateFilter();
        private static readonly HttpClient Http = new HttpClient(Filter);

        private static HttpBaseProtocolFilter CreateFilter()
        {
            var filter = new HttpBaseProtocolFilter();
            filter.AutomaticDecompression = true;
            var cm = filter.CookieManager;
            TrySetCookie(cm, "os", "pc");
            TrySetCookie(cm, "appver", "2.9.7");
            return filter;
        }

        private static void TrySetCookie(HttpCookieManager cm, string name, string value)
        {
            try
            {
                var cookie = new HttpCookie(name, "music.163.com", "/");
                cookie.Value = value;
                cm.SetCookie(cookie);
            }
            catch { /* 个别字段写 cookie 失败不致命 */ }
        }

        // ============ 请求底座 ============

        /// <summary>weapi 加密 POST，返回原始响应 JSON 文本。</summary>
        public async Task<string> PostWeapiAsync(string path, JsonObject body)
        {
            if (body == null) body = new JsonObject();

            string csrf = GetCookieValue(CookieCsrf) ?? "";
            if (!body.ContainsKey("csrf_token"))
                body["csrf_token"] = JsonValue.CreateStringValue(csrf);

            var enc = NeteaseCrypto.Weapi(body.Stringify());

            var form = new HttpFormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("params", enc["params"]),
                new KeyValuePair<string, string>("encSecKey", enc["encSecKey"])
            });

            var url = Base + "/weapi/" + path + "?csrf_token=" + csrf;
            var request = new HttpRequestMessage(HttpMethod.Post, new Uri(url));
            request.Content = form;
            request.Headers.TryAppendWithoutValidation("Referer", Base);
            request.Headers.TryAppendWithoutValidation("Origin", Base);
            request.Headers.TryAppendWithoutValidation("User-Agent", UserAgent);
            // Cookie（os/appver + 累积的 NMTID/MUSIC_U/__csrf）由 CookieManager 自动附带。

            var response = await Http.SendRequestAsync(request);
            return await response.Content.ReadAsStringAsync();
        }

        // ============ cookie / 登录态 ============

        public bool IsLoggedIn
        {
            get { return !string.IsNullOrEmpty(GetCookieValue(CookieMusicU)); }
        }

        public string GetCookieValue(string name)
        {
            try
            {
                var cookies = Filter.CookieManager.GetCookies(new Uri(Base));
                foreach (var c in cookies)
                    if (c.Name == name) return c.Value;
            }
            catch { }
            return null;
        }

        /// <summary>把当前 MUSIC_U / __csrf 存进 LocalSettings（登录成功后调用）。</summary>
        public void PersistLoginCookies()
        {
            try
            {
                var s = ApplicationData.Current.LocalSettings.Values;
                var u = GetCookieValue(CookieMusicU);
                var csrf = GetCookieValue(CookieCsrf);
                if (!string.IsNullOrEmpty(u)) s[SettingMusicU] = u;
                if (!string.IsNullOrEmpty(csrf)) s[SettingCsrf] = csrf;
            }
            catch { }
        }

        /// <summary>启动时把持久化的登录 cookie 写回 CookieManager。</summary>
        public void RestorePersistedCookies()
        {
            try
            {
                var s = ApplicationData.Current.LocalSettings.Values;
                var u = s[SettingMusicU] as string;
                var csrf = s[SettingCsrf] as string;
                if (!string.IsNullOrEmpty(u)) TrySetCookie(Filter.CookieManager, CookieMusicU, u);
                if (!string.IsNullOrEmpty(csrf)) TrySetCookie(Filter.CookieManager, CookieCsrf, csrf);
            }
            catch { }
        }

        public void Logout()
        {
            try
            {
                var s = ApplicationData.Current.LocalSettings.Values;
                s.Remove(SettingMusicU);
                s.Remove(SettingCsrf);
                try { Filter.CookieManager.DeleteCookie(new HttpCookie(CookieMusicU, "music.163.com", "/")); } catch { }
                try { Filter.CookieManager.DeleteCookie(new HttpCookie(CookieCsrf, "music.163.com", "/")); } catch { }
            }
            catch { }
        }

        // ============ 扫码登录 ============

        /// <summary>获取登录 unikey（二维码用），失败返回 null。</summary>
        public async Task<string> GetLoginQrKeyAsync()
        {
            try
            {
                var body = new JsonObject();
                body["type"] = JsonValue.CreateNumberValue(1);
                var raw = await PostWeapiAsync("login/qrcode/unikey", body);
                var root = JsonObject.Parse(raw);
                return Str(root, "unikey");
            }
            catch { return null; }
        }

        public string BuildQrCodeUrl(string unikey)
        {
            return "https://music.163.com/login?codekey=" + unikey;
        }

        /// <summary>轮询扫码状态：800过期 / 801等待扫码 / 802待确认 / 803成功。成功时持久化 cookie。</summary>
        public async Task<int> CheckQrLoginAsync(string unikey)
        {
            var body = new JsonObject();
            body["key"] = JsonValue.CreateStringValue(unikey ?? "");
            body["type"] = JsonValue.CreateNumberValue(1);
            var raw = await PostWeapiAsync("login/qrcode/client/login", body);
            var root = JsonObject.Parse(raw);
            int code = (int)Num(root, "code");
            if (code == 803)
                PersistLoginCookies();
            return code;
        }

        /// <summary>查询当前登录账号；未登录返回 null。</summary>
        public async Task<NeteaseAccount> GetLoginStatusAsync()
        {
            try
            {
                var raw = await PostWeapiAsync("w/nuser/account/get", new JsonObject());
                var root = JsonObject.Parse(raw);
                var profile = Obj(root, "profile");
                if (profile == null) return null;
                var acc = new NeteaseAccount
                {
                    Uid = Num(profile, "userId"),
                    Nickname = Str(profile, "nickname"),
                    AvatarUrl = Str(profile, "avatarUrl")
                };
                return acc.Uid > 0 ? acc : null;
            }
            catch { return null; }
        }

        // ============ 搜索 ============

        /// <summary>搜索单曲并解析成 AudioFile 列表（IsOnline=true）。登录后用 cloudsearch，否则 search/get。</summary>
        public async Task<List<AudioFile>> SearchSongsAsync(string keyword, int limit)
        {
            if (IsLoggedIn)
            {
                try
                {
                    var rawc = await SearchCloudAsync(keyword, limit);
                    var listc = ParseSongs(rawc);
                    if (listc.Count > 0) return listc;
                }
                catch { }
            }

            var raw = await SearchAsync(keyword, limit);
            var list = ParseSongs(raw);

            // search/get 常缺封面，用 song_detail 补全封面/专辑。
            // 只要有任意一首缺封面就补全（首条有封面但后续没有的情况也能覆盖）。
            bool anyMissingCover = false;
            foreach (var a in list)
                if (string.IsNullOrEmpty(a.CoverUrl)) { anyMissingCover = true; break; }
            if (list.Count > 0 && anyMissingCover)
                await EnrichCoversAsync(list);

            return list;
        }

        /// <summary>search/get（加密、匿名可用）。返回原始 JSON。</summary>
        public async Task<string> SearchAsync(string keyword, int limit)
        {
            var body = new JsonObject();
            body["s"] = JsonValue.CreateStringValue(keyword ?? "");
            body["type"] = JsonValue.CreateNumberValue(1);
            body["limit"] = JsonValue.CreateNumberValue(limit);
            body["offset"] = JsonValue.CreateNumberValue(0);
            return await PostWeapiAsync("search/get", body);
        }

        /// <summary>cloudsearch（信息最全，强风控，需登录态）。</summary>
        public async Task<string> SearchCloudAsync(string keyword, int limit)
        {
            var body = new JsonObject();
            body["s"] = JsonValue.CreateStringValue(keyword ?? "");
            body["type"] = JsonValue.CreateNumberValue(1);
            body["limit"] = JsonValue.CreateNumberValue(limit);
            body["offset"] = JsonValue.CreateNumberValue(0);
            body["total"] = JsonValue.CreateBooleanValue(true);
            return await PostWeapiAsync("cloudsearch/get/web", body);
        }

        private async Task EnrichCoversAsync(List<AudioFile> list)
        {
            try
            {
                var ids = new List<long>();
                foreach (var a in list) ids.Add(a.OnlineId);
                var detailed = await GetSongDetailAsync(ids);
                var map = new Dictionary<long, AudioFile>();
                foreach (var d in detailed) map[d.OnlineId] = d;
                foreach (var a in list)
                {
                    AudioFile d;
                    if (map.TryGetValue(a.OnlineId, out d))
                    {
                        if (string.IsNullOrEmpty(a.CoverUrl)) a.CoverUrl = d.CoverUrl;
                        if (string.IsNullOrEmpty(a.Album)) a.Album = d.Album;
                    }
                }
            }
            catch { }
        }

        // ============ 分类搜索（歌单/歌手/专辑）============

        /// <summary>按 type 搜索：1单曲 10专辑 100歌手 1000歌单。返回原始 JSON。</summary>
        public async Task<string> SearchByTypeRawAsync(string keyword, int type, int limit)
        {
            var body = new JsonObject();
            body["s"] = JsonValue.CreateStringValue(keyword ?? "");
            body["type"] = JsonValue.CreateNumberValue(type);
            body["limit"] = JsonValue.CreateNumberValue(limit);
            body["offset"] = JsonValue.CreateNumberValue(0);
            return await PostWeapiAsync("search/get", body);
        }

        public async Task<List<OnlinePlaylist>> SearchPlaylistsAsync(string keyword, int limit)
        {
            var list = new List<OnlinePlaylist>();
            try
            {
                var raw = await SearchByTypeRawAsync(keyword, 1000, limit);
                var arr = Arr(Obj(JsonObject.Parse(raw), "result"), "playlists");
                if (arr != null)
                    foreach (var item in arr)
                    {
                        var o = item.GetObject();
                        var p = new OnlinePlaylist
                        {
                            Id = Num(o, "id"),
                            Name = Str(o, "name"),
                            CoverUrl = Str(o, "coverImgUrl"),
                            TrackCount = (int)Num(o, "trackCount"),
                            PlayCount = Num(o, "playCount")
                        };
                        var creator = Obj(o, "creator");
                        if (creator != null) p.CreatorName = Str(creator, "nickname");
                        list.Add(p);
                    }
            }
            catch { }
            return list;
        }

        public async Task<List<OnlineArtist>> SearchArtistsAsync(string keyword, int limit)
        {
            var list = new List<OnlineArtist>();
            try
            {
                var raw = await SearchByTypeRawAsync(keyword, 100, limit);
                var arr = Arr(Obj(JsonObject.Parse(raw), "result"), "artists");
                if (arr != null)
                    foreach (var item in arr)
                    {
                        var o = item.GetObject();
                        var pic = Str(o, "picUrl");
                        if (string.IsNullOrEmpty(pic)) pic = Str(o, "img1v1Url");
                        list.Add(new OnlineArtist
                        {
                            Id = Num(o, "id"),
                            Name = Str(o, "name"),
                            PicUrl = pic,
                            AlbumCount = (int)Num(o, "albumSize"),
                            MusicCount = (int)Num(o, "musicSize")
                        });
                    }
            }
            catch { }
            return list;
        }

        public async Task<List<OnlineAlbum>> SearchAlbumsAsync(string keyword, int limit)
        {
            var list = new List<OnlineAlbum>();
            try
            {
                var raw = await SearchByTypeRawAsync(keyword, 10, limit);
                var arr = Arr(Obj(JsonObject.Parse(raw), "result"), "albums");
                if (arr != null)
                    foreach (var item in arr)
                    {
                        var o = item.GetObject();
                        var a = new OnlineAlbum
                        {
                            Id = Num(o, "id"),
                            Name = Str(o, "name"),
                            PicUrl = Str(o, "picUrl"),
                            Size = (int)Num(o, "size")
                        };
                        var artist = Obj(o, "artist");
                        if (artist != null) a.ArtistName = Str(artist, "name");
                        list.Add(a);
                    }
            }
            catch { }
            return list;
        }

        /// <summary>歌手详情：信息 + 热门单曲。</summary>
        public async Task<ArtistDetail> GetArtistAsync(long id)
        {
            var result = new ArtistDetail();
            try
            {
                var raw = await PostWeapiAsync("v1/artist/" + id, new JsonObject());
                var root = JsonObject.Parse(raw);
                var ar = Obj(root, "artist");
                if (ar != null)
                {
                    var pic = Str(ar, "picUrl");
                    if (string.IsNullOrEmpty(pic)) pic = Str(ar, "img1v1Url");
                    result.Info = new OnlineArtist
                    {
                        Id = id,
                        Name = Str(ar, "name"),
                        PicUrl = pic,
                        AlbumCount = (int)Num(ar, "albumSize"),
                        MusicCount = (int)Num(ar, "musicSize")
                    };
                }
                var songs = Arr(root, "hotSongs");
                if (songs != null)
                    foreach (var s in songs)
                    {
                        var af = BuildAudioFile(s.GetObject());
                        if (af != null) result.HotSongs.Add(af);
                    }
            }
            catch { }
            return result;
        }

        /// <summary>专辑详情：信息 + 曲目。</summary>
        public async Task<AlbumDetail> GetAlbumAsync(long id)
        {
            var result = new AlbumDetail();
            try
            {
                var raw = await PostWeapiAsync("v1/album/" + id, new JsonObject());
                var root = JsonObject.Parse(raw);
                var al = Obj(root, "album");
                if (al != null)
                {
                    result.Info = new OnlineAlbum
                    {
                        Id = id,
                        Name = Str(al, "name"),
                        PicUrl = Str(al, "picUrl"),
                        Size = (int)Num(al, "size")
                    };
                    var artist = Obj(al, "artist");
                    if (artist != null) result.Info.ArtistName = Str(artist, "name");
                }
                var songs = Arr(root, "songs");
                if (songs != null)
                    foreach (var s in songs)
                    {
                        var af = BuildAudioFile(s.GetObject());
                        if (af != null) result.Songs.Add(af);
                    }
            }
            catch { }
            return result;
        }

        // ============ 取播放地址 ============

        /// <summary>取某首歌的可播放地址（拿不到返回 null）。优先 v1（带音质），失败回退旧版。</summary>
        public async Task<string> ResolvePlayUrlAsync(long id)
        {
            try
            {
                var raw = await GetSongUrlV1Async(id, PlayLevel);
                var u = ExtractUrl(raw);
                if (!string.IsNullOrEmpty(u)) return u;
            }
            catch { }
            try
            {
                var raw = await GetSongUrlAsync(id, 320000);
                return ExtractUrl(raw);
            }
            catch { return null; }
        }

        public async Task<string> GetSongUrlV1Async(long id, string level)
        {
            var body = new JsonObject();
            body["ids"] = JsonValue.CreateStringValue("[" + id + "]");
            body["level"] = JsonValue.CreateStringValue(string.IsNullOrEmpty(level) ? "exhigh" : level);
            body["encodeType"] = JsonValue.CreateStringValue("flac");
            return await PostWeapiAsync("song/enhance/player/url/v1", body);
        }

        public async Task<string> GetSongUrlAsync(long id, int br)
        {
            var body = new JsonObject();
            body["ids"] = JsonValue.CreateStringValue("[" + id + "]");
            body["br"] = JsonValue.CreateNumberValue(br);
            return await PostWeapiAsync("song/enhance/player/url", body);
        }

        // ============ 歌曲详情 / 歌单 / 推荐 ============

        /// <summary>批量歌曲详情 → AudioFile 列表（含封面/专辑/时长）。自动分批（≤800）。</summary>
        public async Task<List<AudioFile>> GetSongDetailAsync(IList<long> ids)
        {
            var list = new List<AudioFile>();
            if (ids == null || ids.Count == 0) return list;

            for (int start = 0; start < ids.Count; start += 800)
            {
                int end = Math.Min(start + 800, ids.Count);
                var sb = new StringBuilder("[");
                for (int i = start; i < end; i++)
                {
                    if (i > start) sb.Append(",");
                    sb.Append("{\"id\":").Append(ids[i]).Append("}");
                }
                sb.Append("]");

                var body = new JsonObject();
                body["c"] = JsonValue.CreateStringValue(sb.ToString());
                var raw = await PostWeapiAsync("v3/song/detail", body);
                var root = JsonObject.Parse(raw);
                var songs = Arr(root, "songs");
                if (songs != null)
                    foreach (var s in songs)
                    {
                        var af = BuildAudioFile(s.GetObject());
                        if (af != null) list.Add(af);
                    }
            }
            return list;
        }

        /// <summary>歌单详情：元信息 + 全部 trackIds + 已解析的前 maxTracks 首（展示用）。</summary>
        public async Task<OnlinePlaylistDetail> GetPlaylistAsync(long id, int maxTracks)
        {
            var result = new OnlinePlaylistDetail();
            var body = new JsonObject();
            body["id"] = JsonValue.CreateNumberValue(id);
            body["n"] = JsonValue.CreateNumberValue(100000);
            body["s"] = JsonValue.CreateNumberValue(8);
            var raw = await PostWeapiAsync("v6/playlist/detail", body);
            var root = JsonObject.Parse(raw);
            var pl = Obj(root, "playlist");
            if (pl == null) return result;

            var info = new OnlinePlaylist
            {
                Id = id,
                Name = Str(pl, "name"),
                CoverUrl = Str(pl, "coverImgUrl"),
                Description = Str(pl, "description"),
                PlayCount = Num(pl, "playCount"),
                TrackCount = (int)Num(pl, "trackCount")
            };
            var creator = Obj(pl, "creator");
            if (creator != null) info.CreatorName = Str(creator, "nickname");
            info.Subscribed = pl.GetNamedBoolean("subscribed", false);
            result.Info = info;

            // 全部 trackIds（用于整单下载/同步）
            var tids = Arr(pl, "trackIds");
            if (tids != null)
                foreach (var t in tids)
                {
                    var tid = Num(t.GetObject(), "id");
                    if (tid > 0) result.TrackIds.Add(tid);
                }

            // 展示用曲目：先用内嵌 tracks[]
            var have = new HashSet<long>();
            var trackArr = Arr(pl, "tracks");
            if (trackArr != null)
                foreach (var t in trackArr)
                {
                    var af = BuildAudioFile(t.GetObject());
                    if (af != null && have.Add(af.OnlineId))
                    {
                        result.Tracks.Add(af);
                        if (result.Tracks.Count >= maxTracks) break;
                    }
                }

            // 不足则用 song_detail 按 trackIds 顺序补
            if (result.Tracks.Count < result.TrackIds.Count && result.Tracks.Count < maxTracks)
            {
                var toFetch = new List<long>();
                foreach (var tid in result.TrackIds)
                {
                    if (!have.Contains(tid))
                    {
                        toFetch.Add(tid);
                        if (result.Tracks.Count + toFetch.Count >= maxTracks) break;
                    }
                }
                if (toFetch.Count > 0)
                {
                    var more = await GetSongDetailAsync(toFetch);
                    foreach (var af in more)
                        if (have.Add(af.OnlineId)) result.Tracks.Add(af);
                }
            }

            return result;
        }

        /// <summary>推荐歌单（匿名可用），用于"发现"页。</summary>
        public async Task<List<OnlinePlaylist>> GetPersonalizedAsync(int limit)
        {
            var list = new List<OnlinePlaylist>();
            try
            {
                var body = new JsonObject();
                body["limit"] = JsonValue.CreateNumberValue(limit);
                body["total"] = JsonValue.CreateBooleanValue(true);
                body["n"] = JsonValue.CreateNumberValue(1000);
                var raw = await PostWeapiAsync("personalized/playlist", body);
                var root = JsonObject.Parse(raw);
                var arr = Arr(root, "result");
                if (arr != null)
                    foreach (var item in arr)
                    {
                        var o = item.GetObject();
                        list.Add(new OnlinePlaylist
                        {
                            Id = Num(o, "id"),
                            Name = Str(o, "name"),
                            CoverUrl = Str(o, "picUrl"),
                            PlayCount = Num(o, "playCount"),
                            TrackCount = (int)Num(o, "trackCount")
                        });
                    }
            }
            catch { }
            return list;
        }

        /// <summary>排行榜列表（匿名可用）。每个榜单本身就是一个歌单，点开走歌单详情。</summary>
        public async Task<List<OnlinePlaylist>> GetToplistsAsync()
        {
            var list = new List<OnlinePlaylist>();
            try
            {
                var raw = await PostWeapiAsync("toplist", new JsonObject());
                var root = JsonObject.Parse(raw);
                var arr = Arr(root, "list");
                if (arr != null)
                    foreach (var item in arr)
                    {
                        var o = item.GetObject();
                        var id = Num(o, "id");
                        if (id <= 0) continue;
                        list.Add(new OnlinePlaylist
                        {
                            Id = id,
                            Name = Str(o, "name"),
                            CoverUrl = Str(o, "coverImgUrl"),
                            PlayCount = Num(o, "playCount"),
                            TrackCount = (int)Num(o, "trackCount"),
                            Description = Str(o, "updateFrequency")
                        });
                    }
            }
            catch { }
            return list;
        }

        /// <summary>每日推荐歌曲（需登录）。返回 AudioFile 列表。</summary>
        public async Task<List<AudioFile>> GetDailyRecommendSongsAsync()
        {
            var list = new List<AudioFile>();
            try
            {
                var raw = await PostWeapiAsync("v3/discovery/recommend/songs", new JsonObject());
                var root = JsonObject.Parse(raw);
                var data = Obj(root, "data");
                if (data == null) return list;
                var arr = Arr(data, "dailySongs");
                if (arr != null)
                    foreach (var item in arr)
                    {
                        var af = BuildAudioFile(item.GetObject());
                        if (af != null) list.Add(af);
                    }
            }
            catch { }
            return list;
        }

        /// <summary>红心/取消红心（同步到"我喜欢的音乐"，需登录）。成功返回 true。</summary>
        public async Task<bool> LikeSongAsync(long id, bool like)
        {
            try
            {
                var body = new JsonObject();
                body["trackId"] = JsonValue.CreateNumberValue(id);
                body["like"] = JsonValue.CreateBooleanValue(like);
                body["alg"] = JsonValue.CreateStringValue("itembased");
                body["time"] = JsonValue.CreateNumberValue(25);
                var raw = await PostWeapiAsync("radio/like", body);
                var root = JsonObject.Parse(raw);
                return (int)Num(root, "code") == 200;
            }
            catch { return false; }
        }

        /// <summary>"我喜欢"的歌曲 id 列表（需登录），用于与本地收藏合并。</summary>
        public async Task<List<long>> GetLikedIdsAsync(long uid)
        {
            var ids = new List<long>();
            try
            {
                var body = new JsonObject();
                body["uid"] = JsonValue.CreateNumberValue(uid);
                var raw = await PostWeapiAsync("song/like/get", body);
                var root = JsonObject.Parse(raw);
                var arr = Arr(root, "ids");
                if (arr != null)
                    foreach (var v in arr)
                        if (v.ValueType == JsonValueType.Number) ids.Add((long)v.GetNumber());
            }
            catch { }
            return ids;
        }

        // 私人FM 候选端点：部分服务端把 personal_fm/get 下线（404 接口未找到），
        // 依次尝试，取第一个返回有效 data 的端点。
        // v1/radio/get 为当前服务端生效端点，放在首位避免每次白跑 404。
        private static readonly string[] FmCandidates = new[]
        {
            "v1/radio/get",
            "personal_fm/v1",
            "personal_fm/get",
            "radio/get",
        };

        /// <summary>私人FM一批歌曲（需登录）。每次返回几首，连续调用可累积。</summary>
        public async Task<List<AudioFile>> GetPersonalFmAsync()
        {
            var list = new List<AudioFile>();
            foreach (var candidate in FmCandidates)
            {
                try
                {
                    System.Diagnostics.Debug.WriteLine($"[Netease] GetPersonalFmAsync 尝试端点={candidate} IsLoggedIn={IsLoggedIn}");
                    var raw = await PostWeapiAsync(candidate, new JsonObject());
                    System.Diagnostics.Debug.WriteLine($"[Netease] GetPersonalFmAsync [{candidate}] raw len=" + (raw == null ? "null" : raw.Length.ToString())
                        + " head=" + (raw != null && raw.Length > 400 ? raw.Substring(0, 400) : raw ?? ""));
                    if (string.IsNullOrEmpty(raw) || raw.Contains("\"code\":404"))
                    {
                        System.Diagnostics.Debug.WriteLine($"[Netease] GetPersonalFmAsync [{candidate}] 跳过(空响应或404)");
                        continue;
                    }
                    var root = JsonObject.Parse(raw);
                    var arr = Arr(root, "data");
                    System.Diagnostics.Debug.WriteLine($"[Netease] GetPersonalFmAsync [{candidate}] data=" + (arr == null ? "null" : arr.Count.ToString()));
                    if (arr != null)
                    {
                        int ok = 0, nulled = 0;
                        foreach (var item in arr)
                        {
                            var af = BuildAudioFile(item.GetObject());
                            if (af != null) { list.Add(af); ok++; }
                            else nulled++;
                        }
                        System.Diagnostics.Debug.WriteLine($"[Netease] GetPersonalFmAsync [{candidate}] 解析 ok={ok} nulled={nulled}");
                        if (list.Count > 0) break; // 成功，停止尝试
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Netease] GetPersonalFmAsync [{candidate}] 异常: {ex.Message}");
                }
            }
            return list;
        }

        /// <summary>用户歌单（需登录 + uid）。</summary>
        public async Task<List<OnlinePlaylist>> GetUserPlaylistsAsync(long uid)
        {
            var list = new List<OnlinePlaylist>();
            try
            {
                var body = new JsonObject();
                body["uid"] = JsonValue.CreateNumberValue(uid);
                body["limit"] = JsonValue.CreateNumberValue(1000);
                body["offset"] = JsonValue.CreateNumberValue(0);
                body["includeVideo"] = JsonValue.CreateBooleanValue(true);
                var raw = await PostWeapiAsync("user/playlist", body);
                var root = JsonObject.Parse(raw);
                var arr = Arr(root, "playlist");
                if (arr != null)
                    foreach (var item in arr)
                    {
                        var o = item.GetObject();
                        var p = new OnlinePlaylist
                        {
                            Id = Num(o, "id"),
                            Name = Str(o, "name"),
                            CoverUrl = Str(o, "coverImgUrl"),
                            Description = Str(o, "description"),
                            TrackCount = (int)Num(o, "trackCount"),
                            PlayCount = Num(o, "playCount")
                        };
                        var creator = Obj(o, "creator");
                        if (creator != null) p.CreatorName = Str(creator, "nickname");
                        list.Add(p);
                    }
            }
            catch { }
            return list;
        }

        // ============ 评论 / 相似 / 歌手简介 ============

        /// <summary>歌曲评论（需登录）。先 hotComments 后 comments，最多 limit 条。</summary>
        public async Task<List<SongComment>> GetSongCommentsAsync(long songId, int limit)
        {
            var list = new List<SongComment>();
            if (!IsLoggedIn) return list;
            try
            {
                var body = new JsonObject();
                // rid 传原始数字 id（R_SO_4_ 前缀只在 URL 路径上），与官方一致。
                body["rid"] = JsonValue.CreateNumberValue(songId);
                body["offset"] = JsonValue.CreateNumberValue(0);
                body["limit"] = JsonValue.CreateNumberValue(limit);
                body["beforeTime"] = JsonValue.CreateNumberValue(0);
                var raw = await PostWeapiAsync("v1/resource/comments/R_SO_4_" + songId, body);
                var root = JsonObject.Parse(raw);

                AppendComments(Arr(root, "hotComments"), list, limit);
                AppendComments(Arr(root, "comments"), list, limit);
            }
            catch { }
            return list;
        }

        private static void AppendComments(JsonArray arr, List<SongComment> list, int limit)
        {
            if (arr == null) return;
            foreach (var item in arr)
            {
                if (list.Count >= limit) break;
                var o = item.GetObject();
                var c = new SongComment
                {
                    Content = Str(o, "content"),
                    LikedCount = Num(o, "likedCount"),
                    TimeText = FormatEpochMs(Num(o, "time"))
                };
                var user = Obj(o, "user");
                if (user != null)
                {
                    c.User = Str(user, "nickname");
                    c.AvatarUrl = Str(user, "avatarUrl");
                }
                list.Add(c);
            }
        }

        private static string FormatEpochMs(long ms)
        {
            try
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime.ToString("yyyy-MM-dd HH:mm");
            }
            catch { return ""; }
        }

        /// <summary>相似歌曲（需登录）。返回 AudioFile 列表。</summary>
        public async Task<List<AudioFile>> GetSimilarSongsAsync(long songId)
        {
            var list = new List<AudioFile>();
            if (!IsLoggedIn) return list;
            try
            {
                var body = new JsonObject();
                body["songid"] = JsonValue.CreateNumberValue(songId);
                body["limit"] = JsonValue.CreateNumberValue(50);
                body["offset"] = JsonValue.CreateNumberValue(0);
                var raw = await PostWeapiAsync("v1/discovery/simiSong", body);
                var root = JsonObject.Parse(raw);
                var songs = Arr(root, "songs");
                if (songs != null)
                    foreach (var s in songs)
                    {
                        var af = BuildAudioFile(s.GetObject());
                        if (af != null) list.Add(af);
                    }
            }
            catch { }
            return list;
        }

        /// <summary>歌手简介（需登录）。优先 briefDesc，否则拼接 introduction 各段。失败 null。</summary>
        public async Task<string> GetArtistDescAsync(long artistId)
        {
            if (!IsLoggedIn) return null;
            try
            {
                var body = new JsonObject();
                body["id"] = JsonValue.CreateNumberValue(artistId);
                var raw = await PostWeapiAsync("artist/introduction", body);
                var root = JsonObject.Parse(raw);

                var brief = Str(root, "briefDesc");
                if (!string.IsNullOrEmpty(brief)) return brief;

                var arr = Arr(root, "introduction");
                if (arr != null)
                {
                    var sb = new StringBuilder();
                    foreach (var item in arr)
                    {
                        var o = item.GetObject();
                        var title = Str(o, "ti");
                        if (string.IsNullOrEmpty(title)) title = Str(o, "title");
                        var txt = Str(o, "txt");
                        sb.Append(title).Append("\n").Append(txt).Append("\n\n");
                    }
                    return sb.ToString();
                }
                return null;
            }
            catch { return null; }
        }

        // ============ 歌单管理（写操作，需登录）============

        /// <summary>收藏/取消收藏歌单（需登录）。code==200 为成功。</summary>
        public async Task<bool> SubscribePlaylistAsync(long playlistId, bool subscribe)
        {
            if (!IsLoggedIn) return false;
            try
            {
                // 收藏与取消是两个不同的 URL 路径，而非 body 参数；body 只需 { id }。
                var body = new JsonObject();
                body["id"] = JsonValue.CreateNumberValue(playlistId);
                var raw = await PostWeapiAsync(subscribe ? "playlist/subscribe" : "playlist/unsubscribe", body);
                var root = JsonObject.Parse(raw);
                return (int)Num(root, "code") == 200;
            }
            catch { return false; }
        }

        /// <summary>新建歌单（需登录）。返回新歌单 id，失败 0。</summary>
        public async Task<long> CreatePlaylistAsync(string name)
        {
            if (!IsLoggedIn) return 0;
            try
            {
                var body = new JsonObject();
                body["name"] = JsonValue.CreateStringValue(name ?? "");
                body["privacy"] = JsonValue.CreateStringValue("0");
                body["type"] = JsonValue.CreateStringValue("NORMAL");
                var raw = await PostWeapiAsync("playlist/create", body);
                var root = JsonObject.Parse(raw);
                var pl = Obj(root, "playlist");
                if (pl != null)
                {
                    long pid = Num(pl, "id");
                    if (pid > 0) return pid;
                }
                return Num(root, "id");
            }
            catch { return 0; }
        }

        /// <summary>删除歌单（需登录）。code==200 为成功。</summary>
        public async Task<bool> DeletePlaylistAsync(long playlistId)
        {
            if (!IsLoggedIn) return false;
            try
            {
                var body = new JsonObject();
                body["ids"] = JsonValue.CreateStringValue("[" + playlistId + "]");
                var raw = await PostWeapiAsync("playlist/remove", body);
                var root = JsonObject.Parse(raw);
                return (int)Num(root, "code") == 200;
            }
            catch { return false; }
        }

        /// <summary>向歌单添加歌曲（需登录）。code==200 为成功。</summary>
        public async Task<bool> AddTracksToPlaylistAsync(long playlistId, IList<long> songIds)
        {
            return await ManipulateTracksAsync(playlistId, songIds, "add");
        }

        /// <summary>从歌单移除歌曲（需登录）。code==200 为成功。</summary>
        public async Task<bool> RemoveTracksFromPlaylistAsync(long playlistId, IList<long> songIds)
        {
            return await ManipulateTracksAsync(playlistId, songIds, "del");
        }

        private async Task<bool> ManipulateTracksAsync(long playlistId, IList<long> songIds, string op)
        {
            if (!IsLoggedIn) return false;
            try
            {
                var sb = new StringBuilder("[");
                if (songIds != null)
                    for (int i = 0; i < songIds.Count; i++)
                    {
                        if (i > 0) sb.Append(",");
                        sb.Append(songIds[i]);
                    }
                sb.Append("]");

                var body = new JsonObject();
                body["op"] = JsonValue.CreateStringValue(op);
                body["pid"] = JsonValue.CreateNumberValue(playlistId);
                body["trackIds"] = JsonValue.CreateStringValue(sb.ToString());
                body["imme"] = JsonValue.CreateStringValue("true");
                var raw = await PostWeapiAsync("playlist/manipulate/tracks", body);
                var root = JsonObject.Parse(raw);
                return (int)Num(root, "code") == 200;
            }
            catch { return false; }
        }

        // ============ 解析助手 ============

        private static List<AudioFile> ParseSongs(string raw)
        {
            var list = new List<AudioFile>();
            try
            {
                var root = JsonObject.Parse(raw);
                var result = Obj(root, "result");
                if (result == null) return list;
                var songs = Arr(result, "songs");
                if (songs == null) return list;
                foreach (var item in songs)
                {
                    var af = BuildAudioFile(item.GetObject());
                    if (af != null) list.Add(af);
                }
            }
            catch { }
            return list;
        }

        /// <summary>把一个歌曲 JSON 对象转成 AudioFile，兼容 ar/al/dt 与 artists/album/duration 两套字段。</summary>
        private static AudioFile BuildAudioFile(JsonObject o)
        {
            try
            {
                long id = Num(o, "id");
                if (id <= 0) return null;
                string name = Str(o, "name");

                string album = "";
                string cover = "";
                var al = Obj(o, "al");
                if (al == null) al = Obj(o, "album");
                if (al != null)
                {
                    album = Str(al, "name");
                    cover = Str(al, "picUrl");
                }

                long ms = Num(o, "dt");
                if (ms <= 0) ms = Num(o, "duration");

                var af = new AudioFile
                {
                    IsOnline = true,
                    OnlineId = id,
                    Name = name,
                    FilePath = "netease:" + id,
                    CoverUrl = cover
                };
                af.Title = name;
                af.Artist = JoinArtists(o);
                af.Album = album;
                af.Duration = TimeSpan.FromMilliseconds(ms);
                af.IsFav = App.Favorites != null && App.Favorites.IsFavorite(id);
                return af;
            }
            catch { return null; }
        }

        private static string JoinArtists(JsonObject o)
        {
            var ar = Arr(o, "ar");
            if (ar == null) ar = Arr(o, "artists");
            if (ar == null) return "";
            var names = new List<string>();
            foreach (var a in ar)
            {
                var n = Str(a.GetObject(), "name");
                if (!string.IsNullOrEmpty(n)) names.Add(n);
            }
            return string.Join("/", names);
        }

        private static string ExtractUrl(string raw)
        {
            try
            {
                var root = JsonObject.Parse(raw);
                var data = Arr(root, "data");
                if (data == null || data.Count == 0) return null;
                var d0 = data[0].GetObject();
                if (!d0.ContainsKey("url")) return null;
                var v = d0.GetNamedValue("url");
                if (v.ValueType == JsonValueType.Null) return null;
                return v.GetString();
            }
            catch { return null; }
        }

        // 安全取值：类型不符或缺失时返回默认值，绝不抛异常。
        private static string Str(JsonObject o, string key)
        {
            if (o != null && o.ContainsKey(key))
            {
                var v = o.GetNamedValue(key);
                if (v.ValueType == JsonValueType.String) return v.GetString();
            }
            return "";
        }

        private static long Num(JsonObject o, string key)
        {
            if (o != null && o.ContainsKey(key))
            {
                var v = o.GetNamedValue(key);
                if (v.ValueType == JsonValueType.Number) return (long)v.GetNumber();
            }
            return 0;
        }

        private static JsonArray Arr(JsonObject o, string key)
        {
            if (o != null && o.ContainsKey(key))
            {
                var v = o.GetNamedValue(key);
                if (v.ValueType == JsonValueType.Array) return v.GetArray();
            }
            return null;
        }

        private static JsonObject Obj(JsonObject o, string key)
        {
            if (o != null && o.ContainsKey(key))
            {
                var v = o.GetNamedValue(key);
                if (v.ValueType == JsonValueType.Object) return v.GetObject();
            }
            return null;
        }

        // ============ 连接自检（设置页测试按钮用）============

        public async Task<string> DiagnoseAsync()
        {
            var sb = new StringBuilder();
            sb.Append(IsLoggedIn ? "登录态：已登录\n" : "登录态：未登录(匿名)\n");

            List<AudioFile> songs;
            try
            {
                songs = await SearchSongsAsync("周杰伦", 5);
            }
            catch (Exception ex)
            {
                return sb.ToString() + "✗ 搜索失败：" + ex.GetType().Name + " - " + ex.Message;
            }

            if (songs.Count == 0)
                return sb.ToString() + "△ 搜索 0 结果";

            sb.Append("① 搜索：✓ " + songs.Count + "首 例:" + songs[0].Title + "-" + songs[0].Artist + "\n");

            string url;
            try { url = await ResolvePlayUrlAsync(songs[0].OnlineId); }
            catch (Exception ex) { return sb.ToString() + "② 取地址异常：" + ex.Message; }

            sb.Append(string.IsNullOrEmpty(url)
                ? "② 播放地址：△ 拿不到（可能需登录/VIP）"
                : "② 播放地址：✓ " + (url.Length > 50 ? url.Substring(0, 50) : url));
            return sb.ToString();
        }
    }

    /// <summary>单条歌曲评论（GetSongCommentsAsync 返回）。</summary>
    public class SongComment
    {
        public string User;
        public string AvatarUrl;
        public string Content;
        public long LikedCount;
        public string TimeText;
    }
}
