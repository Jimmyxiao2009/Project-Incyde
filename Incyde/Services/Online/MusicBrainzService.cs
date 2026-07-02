using System;
using System.Net.Http;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace Incyde.Services.Online
{
    public class MusicBrainzService
    {
        private const string SearchApi = "https://musicbrainz.org/ws/2/recording";
        private readonly HttpClient _http;

        public MusicBrainzService()
        {
            _http = new HttpClient();
            _http.DefaultRequestHeaders.Add("User-Agent", "Incyde/1.0 (music-player)");
        }

        public async Task<OnlineMatchResult> SearchAsync(string title, string artist)
        {
            var query = string.IsNullOrEmpty(artist)
                ? $"recording:\"{title}\""
                : $"recording:\"{title}\" AND artist:\"{artist}\"";

            var url = $"{SearchApi}?query={Uri.EscapeDataString(query)}&fmt=json&limit=5";

            try
            {
                var json = await _http.GetStringAsync(new Uri(url));
                return ParseSearchResult(json);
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
                var recordings = root.GetNamedArray("recordings");
                if (recordings.Count == 0) return null;

                var first = recordings[0].GetObject();
                var artistCredit = first.GetNamedArray("artist-credit");
                var artistName = artistCredit.Count > 0
                    ? artistCredit[0].GetObject().GetNamedString("name")
                    : "";

                return new OnlineMatchResult
                {
                    Title = first.GetNamedString("title"),
                    Artist = artistName,
                    Source = "MusicBrainz"
                };
            }
            catch
            {
                return null;
            }
        }
    }

    public class OnlineMatchResult
    {
        public string Title { get; set; }
        public string Artist { get; set; }
        public string Album { get; set; }
        public string CoverUrl { get; set; }
        public string Source { get; set; }
    }
}
