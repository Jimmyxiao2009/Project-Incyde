using System;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Incyde.Services.Online
{
    public class QQMusicService
    {
        private const string SearchApi = "https://u.y.qq.com/cgi-bin/musicu.fcg";

        // 单例、长生命周期 HttpClient：避免每次封面匹配新建 WinRT HttpClient（过滤器链/socket churn）。
        private static readonly HttpClient _http = new HttpClient();

        public async Task<OnlineMatchResult> SearchAsync(string title, string artist)
        {
            var query = string.IsNullOrEmpty(artist) ? title : $"{title} {artist}";
            var data = "{\"search\":{\"method\":\"DoSearchForQQMusicDesktop\",\"module\":\"music.search.SearchCgiService\",\"param\":{\"query\":\"" +
                       query.Replace("\"", "\\\"") +
                       "\",\"num_per_page\":1,\"page_num\":1}}}";
            var url = $"{SearchApi}?data={Uri.EscapeDataString(data)}";

            try
            {
                var response = await _http.GetStringAsync(new Uri(url));
                return ParseSearchResult(response);
            }
            catch
            {
                return null;
            }
        }

        private OnlineMatchResult ParseSearchResult(string json)
        {
            try
            {
                var root = JsonObject.Parse(json);
                var list = root.GetNamedObject("search")
                    .GetNamedObject("data")
                    .GetNamedObject("body")
                    .GetNamedObject("song")
                    .GetNamedArray("list");
                if (list.Count == 0) return null;

                var first = list[0].GetObject();
                var singerArr = first.GetNamedArray("singer");
                var artistName = singerArr.Count > 0
                    ? singerArr[0].GetObject().GetNamedString("name") : "";
                var album = first.GetNamedObject("album");
                var albumMid = album.GetNamedString("mid");
                string coverUrl = null;
                if (!string.IsNullOrEmpty(albumMid))
                    coverUrl = $"https://y.gtimg.cn/music/photo_new/T002R300x300M000{albumMid}.jpg";

                return new OnlineMatchResult
                {
                    Title = first.GetNamedString("title"),
                    Artist = artistName,
                    Album = album.GetNamedString("name"),
                    CoverUrl = coverUrl,
                    Source = "QQMusic"
                };
            }
            catch
            {
                return null;
            }
        }
    }
}
