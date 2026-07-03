using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.Web.Http;
using Incyde.Models;

namespace Incyde.Services
{
    public class LyricsService
    {
        private static readonly Regex TimeTag = new Regex(@"\[(\d{2}):(\d{2})[.:](\d{2,3})\]");

        // 单例、长生命周期 HttpClient：歌词/封面/搜索每首换歌都调用，逐次新建会反复构建 WinRT 过滤器链并占用 socket。
        // 复用同一实例（与 NeteaseApiClient.Http 同样的做法）。
        private static readonly HttpClient _http = new HttpClient();

        private const string NeteaseUserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/91.0.4472.124 Safari/537.36";

        /// <summary>
        /// 带 User-Agent + Referer 的 GET，返回响应文本。
        /// 老的 music.163.com/api/... 裸接口缺这两个头时更易返回 {"code":-460,"msg":"网络太拥挤"}，
        /// 补上可显著降低 460 概率（最低成本缓解，不引入 weapi 重构）。
        /// </summary>
        private static async Task<string> GetWithHeadersAsync(string url)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url));
            request.Headers.TryAppendWithoutValidation("User-Agent", NeteaseUserAgent);
            request.Headers.TryAppendWithoutValidation("Referer", "https://music.163.com");
            var resp = await _http.SendRequestAsync(request);
            return await resp.Content.ReadAsStringAsync();
        }

        public async Task<List<LyricLine>> LoadLrcAsync(AudioFile audioFile)
        {
            var local = await TryLoadLocalAsync(audioFile);
            if (local != null && local.Count > 0) return local;

            // 在线曲目：用网易云歌曲 id 直接取歌词最准（不靠标题/歌手搜索匹配）
            if (audioFile != null && audioFile.IsOnline && audioFile.OnlineId > 0)
            {
                var byId = await TryNetEaseLyricByIdAsync(audioFile.OnlineId);
                if (byId != null && byId.Count > 0) return byId;
            }

            var online = await TryFetchOnlineAsync(audioFile);
            return online;
        }

        private async Task<List<LyricLine>> TryNetEaseLyricByIdAsync(long id)
        {
            try
            {
                var resp = await GetWithHeadersAsync(
                    "https://music.163.com/api/song/lyric?id=" + id + "&lv=1&tv=1");
                var root = JsonObject.Parse(resp);
                if (!root.ContainsKey("lrc")) return null;
                var lrcText = root.GetNamedObject("lrc").GetNamedString("lyric");

                // 优先尝试逐字歌词（yrc）；任何异常都退回行级歌词
                var lines = await TryNetEaseYrcByIdAsync(_http, id);
                if (lines == null || lines.Count == 0)
                    lines = ParseLrc(lrcText);

                // 合并翻译歌词（双语显示）；失败不影响原词
                try
                {
                    if (root.ContainsKey("tlyric"))
                    {
                        var tl = root.GetNamedObject("tlyric");
                        if (tl.ContainsKey("lyric"))
                        {
                            var tv = tl.GetNamedValue("lyric");
                            if (tv.ValueType == JsonValueType.String)
                            {
                                var tText = tv.GetString();
                                if (!string.IsNullOrEmpty(tText))
                                    MergeTranslation(lines, ParseLrc(tText));
                            }
                        }
                    }
                }
                catch { }

                return lines;
            }
            catch { return null; }
        }

        /// <summary>
        /// 取网易云逐字歌词（yrc）并解析为带 Words 的行列表。
        /// yrc 缺失或解析失败时返回 null，调用方退回行级歌词。
        /// </summary>
        private async Task<List<LyricLine>> TryNetEaseYrcByIdAsync(HttpClient http, long id)
        {
            try
            {
                var resp = await GetWithHeadersAsync(
                    "https://music.163.com/api/song/lyric/v1?id=" + id +
                    "&cp=false&lv=0&kv=0&tv=0&yv=1&ytv=0&yrc=1");
                var root = JsonObject.Parse(resp);
                if (!root.ContainsKey("yrc")) return null;

                var yrcObj = root.GetNamedObject("yrc");
                if (!yrcObj.ContainsKey("lyric")) return null;
                var yv = yrcObj.GetNamedValue("lyric");
                if (yv.ValueType != JsonValueType.String) return null;
                var yrcText = yv.GetString();
                if (string.IsNullOrEmpty(yrcText)) return null;

                return ParseYrc(yrcText);
            }
            catch { return null; }
        }

        // 行头：[lineStartMs,lineDurMs]
        private static readonly Regex YrcLineHead = new Regex(@"^\[(\d+),(\d+)\]");
        // 字段段：(wStartMs,wDurMs,0)word —— word 非贪婪取到“下一个时间标签或行尾”，
        // 这样词内若含 '(' （英文/罗马音歌词常见，如 "na (na)"）不会被截断丢字。
        private static readonly Regex YrcWord = new Regex(@"\((\d+),(\d+),\d+\)(.*?)(?=\(\d+,\d+,\d+\)|$)");

        /// <summary>
        /// 解析 YRC 逐字歌词。每行形如
        /// [start,dur](s,d,0)字(s,d,0)字...
        /// 解析失败时返回 null，调用方退回行级歌词。
        /// </summary>
        public List<LyricLine> ParseYrc(string yrcContent)
        {
            try
            {
                var lines = new List<LyricLine>();

                foreach (var rawLine in yrcContent.Split('\n'))
                {
                    var line = rawLine.Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    // 跳过元信息行（如 {"t":0,"c":[...]}），仅处理 [start,dur] 开头的行
                    var head = YrcLineHead.Match(line);
                    if (!head.Success) continue;

                    var lineStart = long.Parse(head.Groups[1].Value);

                    var words = new List<LyricWord>();
                    var sb = new System.Text.StringBuilder();
                    foreach (Match wm in YrcWord.Matches(line))
                    {
                        var s = long.Parse(wm.Groups[1].Value);
                        var d = long.Parse(wm.Groups[2].Value);
                        var w = wm.Groups[3].Value;
                        words.Add(new LyricWord
                        {
                            Text = w,
                            Start = TimeSpan.FromMilliseconds(s),
                            Duration = TimeSpan.FromMilliseconds(d)
                        });
                        sb.Append(w);
                    }

                    if (words.Count == 0) continue;

                    lines.Add(new LyricLine
                    {
                        Time = TimeSpan.FromMilliseconds(lineStart),
                        Text = sb.ToString(),
                        Words = words
                    });
                }

                if (lines.Count == 0) return null;
                return lines.OrderBy(l => l.Time).ToList();
            }
            catch { return null; }
        }

        private static void MergeTranslation(List<LyricLine> orig, List<LyricLine> trans)
        {
            if (orig == null || trans == null) return;

            // 网易云 lrc 与 tlyric 通常逐行对齐：行数相同时直接按下标合并，最稳。
            if (orig.Count == trans.Count)
            {
                for (int i = 0; i < orig.Count; i++)
                {
                    if (!string.IsNullOrEmpty(trans[i].Text))
                        orig[i].Text = orig[i].Text + "\n" + trans[i].Text;
                }
                return;
            }

            // 行数不同：按“时间最接近”而非“窗口内第一个”匹配，避免相邻时间戳错配。
            foreach (var t in trans)
            {
                if (string.IsNullOrEmpty(t.Text)) continue;
                int best = -1;
                double bestDelta = double.MaxValue;
                for (int i = 0; i < orig.Count; i++)
                {
                    double delta = System.Math.Abs((orig[i].Time - t.Time).TotalMilliseconds);
                    if (delta < bestDelta)
                    {
                        bestDelta = delta;
                        best = i;
                    }
                }
                if (best >= 0 && bestDelta <= 60)
                    orig[best].Text = orig[best].Text + "\n" + t.Text;
            }
        }

        private async Task<List<LyricLine>> TryLoadLocalAsync(AudioFile audioFile)
        {
            try
            {
                var parent = await audioFile.File.GetParentAsync();
                if (parent == null) return null;

                var lrcName = System.IO.Path.GetFileNameWithoutExtension(audioFile.File.Name) + ".lrc";
                var item = await parent.TryGetItemAsync(lrcName);
                if (!(item is StorageFile lrcFile)) return null;

                var text = await FileIO.ReadTextAsync(lrcFile);
                return ParseLrc(text);
            }
            catch { return null; }
        }

        private async Task<List<LyricLine>> TryFetchOnlineAsync(AudioFile audioFile)
        {
            var title = audioFile.Title ?? audioFile.Name;
            var artist = audioFile.Artist ?? "";

            var lrc = await TryNetEaseLyricsAsync(title, artist);
            if (lrc != null && lrc.Count > 0)
            {
                await SaveLrcCacheAsync(audioFile, lrc);
                return lrc;
            }

            lrc = await TryQQMusicLyricsAsync(title, artist);
            if (lrc != null && lrc.Count > 0)
            {
                await SaveLrcCacheAsync(audioFile, lrc);
                return lrc;
            }

            return null;
        }

        private async Task<List<LyricLine>> TryNetEaseLyricsAsync(string title, string artist)
        {
            try
            {
                var query = string.IsNullOrEmpty(artist) ? title : $"{title} {artist}";
                var content = new HttpFormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string, string>("s", query),
                    new KeyValuePair<string, string>("type", "1"),
                    new KeyValuePair<string, string>("limit", "1"),
                });
                var searchResp = await _http.PostAsync(new Uri("https://music.163.com/api/search/get"), content);
                var searchJson = await searchResp.Content.ReadAsStringAsync();
                var root = JsonObject.Parse(searchJson);
                var songs = root.GetNamedObject("result").GetNamedArray("songs");
                if (songs.Count == 0) return null;

                var songId = (long)songs[0].GetObject().GetNamedNumber("id");
                var lrcResp = await GetWithHeadersAsync(
                    $"https://music.163.com/api/song/lyric?id={songId}&lv=1");
                var lrcRoot = JsonObject.Parse(lrcResp);
                if (!lrcRoot.ContainsKey("lrc")) return null;
                var lrcText = lrcRoot.GetNamedObject("lrc").GetNamedString("lyric");
                return ParseLrc(lrcText);
            }
            catch { return null; }
        }

        private async Task<List<LyricLine>> TryQQMusicLyricsAsync(string title, string artist)
        {
            try
            {
                var query = string.IsNullOrEmpty(artist) ? title : $"{title} {artist}";
                var url = $"https://c.y.qq.com/soso/fcgi-bin/client_search_cp?w={Uri.EscapeDataString(query)}&format=json&p=1&n=1";
                var searchJson = await _http.GetStringAsync(new Uri(url));
                var root = JsonObject.Parse(searchJson);
                var songs = root.GetNamedObject("data").GetNamedObject("song").GetNamedArray("list");
                if (songs.Count == 0) return null;

                var songmid = songs[0].GetObject().GetNamedString("songmid");
                var lrcUrl = $"https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid={songmid}&format=json&nobase64=1";
                var request = new Windows.Web.Http.HttpRequestMessage(Windows.Web.Http.HttpMethod.Get, new Uri(lrcUrl));
                request.Headers.Add("Referer", "https://y.qq.com/");
                var lrcResp = await _http.SendRequestAsync(request);
                var lrcJson = await lrcResp.Content.ReadAsStringAsync();
                var lrcRoot = JsonObject.Parse(lrcJson);
                if (!lrcRoot.ContainsKey("lyric")) return null;
                var lrcText = lrcRoot.GetNamedString("lyric");
                return ParseLrc(lrcText);
            }
            catch { return null; }
        }

        private async Task SaveLrcCacheAsync(AudioFile audioFile, List<LyricLine> lyrics)
        {
            try
            {
                var parent = await audioFile.File.GetParentAsync();
                if (parent == null) return;
                var lrcName = System.IO.Path.GetFileNameWithoutExtension(audioFile.File.Name) + ".lrc";
                // ReplaceExisting：到这一步说明本地无可用 .lrc（TryLoadLocalAsync 命中非空会直接返回，
                // 根本不会联网），故残留的空/旧/错 .lrc 应被刚抓到的正确歌词覆盖并落盘缓存，
                // 否则用 FailIfExists 会因旧文件存在而抛错（被吞），导致每次播放都重新联网取词。
                var file = await parent.CreateFileAsync(lrcName, CreationCollisionOption.ReplaceExisting);
                var lines = lyrics.OrderBy(l => l.Time)
                    .Select(l => $"[{l.Time.Minutes:D2}:{l.Time.Seconds:D2}.{l.Time.Milliseconds / 10:D2}]{l.Text}");
                await FileIO.WriteLinesAsync(file, lines);
            }
            catch { }
        }

        public List<LyricLine> ParseLrc(string lrcContent)
        {
            var lines = new List<LyricLine>();

            foreach (var rawLine in lrcContent.Split('\n'))
            {
                var line = rawLine.Trim();
                if (string.IsNullOrEmpty(line)) continue;

                var matches = TimeTag.Matches(line);
                if (matches.Count == 0) continue;

                var text = TimeTag.Replace(line, "").Trim();
                foreach (Match match in matches)
                {
                    var minutes = int.Parse(match.Groups[1].Value);
                    var seconds = int.Parse(match.Groups[2].Value);
                    var msStr = match.Groups[3].Value;
                    var ms = int.Parse(msStr.Length == 2 ? msStr + "0" : msStr);

                    lines.Add(new LyricLine
                    {
                        Time = new TimeSpan(0, 0, minutes, seconds, ms),
                        Text = text
                    });
                }
            }

            return lines.OrderBy(l => l.Time).ToList();
        }

        public int GetCurrentLineIndex(List<LyricLine> lyrics, TimeSpan position)
        {
            return GetCurrentLineIndex(lyrics, position, 0);
        }

        public int GetCurrentLineIndex(List<LyricLine> lyrics, TimeSpan position, int offsetMs)
        {
            var pos = position + TimeSpan.FromMilliseconds(offsetMs);
            for (int i = lyrics.Count - 1; i >= 0; i--)
            {
                if (pos >= lyrics[i].Time)
                    return i;
            }
            return -1;
        }

        // ---- 每首歌词偏移持久化（LocalSettings）----

        private static string OffsetKey(AudioFile f)
        {
            if (f == null) return null;
            if (f.IsOnline)
                return "lyricoffset:netease:" + f.OnlineId;
            var path = f.FilePath;
            if (string.IsNullOrEmpty(path)) return null;
            return "lyricoffset:" + path;
        }

        public int GetLyricOffsetMs(AudioFile f)
        {
            try
            {
                var key = OffsetKey(f);
                if (key == null) return 0;
                var settings = ApplicationData.Current.LocalSettings;
                object v;
                if (settings.Values.TryGetValue(key, out v) && v is int)
                    return (int)v;
                return 0;
            }
            catch { return 0; }
        }

        public void SetLyricOffsetMs(AudioFile f, int ms)
        {
            try
            {
                var key = OffsetKey(f);
                if (key == null) return;
                ApplicationData.Current.LocalSettings.Values[key] = ms;
            }
            catch { }
        }
    }

    public class LyricWord
    {
        public string Text;
        public TimeSpan Start;
        public TimeSpan Duration;
    }

    public class LyricLine : System.ComponentModel.INotifyPropertyChanged
    {
        public TimeSpan Time { get; set; }
        public string Text { get; set; }

        /// <summary>逐字时间轴；为 null 时表示该行无逐字信息（普通行级歌词）。</summary>
        public List<LyricWord> Words { get; set; }

        /// <summary>是否包含逐字时间轴。</summary>
        public bool HasWords { get { return Words != null && Words.Count > 0; } }

        private bool _isCurrent;
        /// <summary>是否为当前播放行；绑定到字号/透明度以高亮。仅在 UI 线程更新（见 PlayerPage.ScrollToCurrentLyric）。</summary>
        public bool IsCurrent
        {
            get { return _isCurrent; }
            set
            {
                if (_isCurrent == value) return;
                _isCurrent = value;
                var handler = PropertyChanged;
                if (handler != null)
                    handler(this, new System.ComponentModel.PropertyChangedEventArgs("IsCurrent"));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
    }
}
