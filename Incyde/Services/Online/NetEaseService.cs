using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Incyde.Services.Online
{
    public class NetEaseService
    {
        private const string SearchApi = "https://music.163.com/api/search/get";
        private const string DetailApi = "https://music.163.com/api/song/detail";

        // 单例、长生命周期 HttpClient：封面/搜索回退每次匹配都调用，逐次新建会反复构建 WinRT 过滤器链并占用 socket。
        private static readonly HttpClient _http = new HttpClient();

        public async Task<OnlineMatchResult> SearchAsync(string title, string artist)
        {
            var query = string.IsNullOrEmpty(artist) ? title : $"{title} {artist}";

            try
            {
                var content = new HttpFormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string, string>("s", query),
                    new KeyValuePair<string, string>("type", "1"),
                    new KeyValuePair<string, string>("limit", "5"),
                });

                var response = await _http.PostAsync(new Uri(SearchApi), content);
                var json = await response.Content.ReadAsStringAsync();
                return await ParseSearchResultAsync(json);
            }
            catch
            {
                return null;
            }
        }

        private async Task<OnlineMatchResult> ParseSearchResultAsync(string json)
        {
            try
            {
                var root = JsonObject.Parse(json);
                var songs = root.GetNamedObject("result").GetNamedArray("songs");
                if (songs.Count == 0) return null;

                var first = songs[0].GetObject();
                var songId = (long)first.GetNamedNumber("id");
                var album = first.GetNamedObject("album");

                var result = new OnlineMatchResult
                {
                    Title = first.GetNamedString("name"),
                    Artist = first.GetNamedArray("artists")[0].GetObject().GetNamedString("name"),
                    Album = album.GetNamedString("name"),
                    Source = "NetEase"
                };

                var coverUrl = await GetCoverUrlAsync(songId);
                result.CoverUrl = coverUrl;
                return result;
            }
            catch
            {
                return null;
            }
        }

        private async Task<string> GetCoverUrlAsync(long songId)
        {
            try
            {
                var url = $"{DetailApi}?id={songId}&ids=%5B{songId}%5D";
                var json = await _http.GetStringAsync(new Uri(url));
                var root = JsonObject.Parse(json);
                var songs = root.GetNamedArray("songs");
                if (songs.Count == 0) return null;
                var album = songs[0].GetObject().GetNamedObject("album");
                if (album.ContainsKey("picUrl"))
                    return album.GetNamedString("picUrl");
            }
            catch { }
            return null;
        }
    }
}
