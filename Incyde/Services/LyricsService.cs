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
        private static readonly HttpClient Http = new HttpClient();

        public async Task<List<LyricLine>> LoadLrcAsync(AudioFile audioFile)
        {
            var local = await TryLoadLocalAsync(audioFile);
            if (local != null && local.Count > 0) return local;

            var online = await TryFetchOnlineAsync(audioFile);
            return online;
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
                var searchResp = await Http.PostAsync(new Uri("https://music.163.com/api/search/get"), content);
                var searchJson = await searchResp.Content.ReadAsStringAsync();
                var root = JsonObject.Parse(searchJson);
                var songs = root.GetNamedObject("result").GetNamedArray("songs");
                if (songs.Count == 0) return null;

                var songId = (long)songs[0].GetObject().GetNamedNumber("id");
                var lrcResp = await Http.GetStringAsync(
                    new Uri($"https://music.163.com/api/song/lyric?id={songId}&lv=1"));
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
                var searchJson = await Http.GetStringAsync(new Uri(url));
                var root = JsonObject.Parse(searchJson);
                var songs = root.GetNamedObject("data").GetNamedObject("song").GetNamedArray("list");
                if (songs.Count == 0) return null;

                var songmid = songs[0].GetObject().GetNamedString("songmid");
                var lrcUrl = $"https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid={songmid}&format=json&nobase64=1";
                var request = new Windows.Web.Http.HttpRequestMessage(Windows.Web.Http.HttpMethod.Get, new Uri(lrcUrl));
                request.Headers.Add("Referer", "https://y.qq.com/");
                var lrcResp = await Http.SendRequestAsync(request);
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
                var file = await parent.CreateFileAsync(lrcName, CreationCollisionOption.FailIfExists);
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
            for (int i = lyrics.Count - 1; i >= 0; i--)
            {
                if (position >= lyrics[i].Time)
                    return i;
            }
            return -1;
        }
    }

    public class LyricLine
    {
        public TimeSpan Time { get; set; }
        public string Text { get; set; }
    }
}
