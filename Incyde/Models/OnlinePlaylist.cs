namespace Incyde.Models
{
    /// <summary>网易云在线歌单（用于发现/推荐网格、用户歌单列表的展示）。</summary>
    public class OnlinePlaylist
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string CoverUrl { get; set; } = "";
        public string Description { get; set; } = "";
        public string CreatorName { get; set; } = "";
        public long PlayCount { get; set; }
        public int TrackCount { get; set; }
        /// <summary>当前登录用户是否已收藏该歌单（由歌单详情接口填充）。</summary>
        public bool Subscribed { get; set; }

        /// <summary>播放量友好显示：12.3万 / 1.2亿。</summary>
        public string PlayCountText
        {
            get
            {
                if (PlayCount <= 0) return "";
                if (PlayCount >= 100000000) return (PlayCount / 100000000.0).ToString("0.#") + "亿";
                if (PlayCount >= 10000) return (PlayCount / 10000.0).ToString("0.#") + "万";
                return PlayCount.ToString();
            }
        }

        /// <summary>与 AudioFile 统一，便于搜索结果共用列表模板。</summary>
        public string DisplayName { get { return Name; } }

        public string Subtitle
        {
            get
            {
                var pc = PlayCountText;
                if (!string.IsNullOrEmpty(pc) && TrackCount > 0)
                    return TrackCount + "首 · " + pc + "播放";
                if (TrackCount > 0) return TrackCount + "首";
                if (!string.IsNullOrEmpty(pc)) return pc + "播放";
                return CreatorName ?? "";
            }
        }
    }

    /// <summary>网易云歌手（搜索结果 / 歌手页）。</summary>
    public class OnlineArtist
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string PicUrl { get; set; } = "";
        public int AlbumCount { get; set; }
        public int MusicCount { get; set; }

        public string CoverUrl { get { return PicUrl; } }
        public string DisplayName { get { return Name; } }
        public string Subtitle
        {
            get
            {
                if (MusicCount > 0 && AlbumCount > 0) return "单曲 " + MusicCount + " · 专辑 " + AlbumCount;
                if (MusicCount > 0) return "单曲 " + MusicCount;
                if (AlbumCount > 0) return "专辑 " + AlbumCount;
                return "歌手";
            }
        }
    }

    /// <summary>网易云专辑（搜索结果 / 专辑页）。</summary>
    public class OnlineAlbum
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string PicUrl { get; set; } = "";
        public string ArtistName { get; set; } = "";
        public int Size { get; set; }
        public string PublishTime { get; set; } = "";

        public string CoverUrl { get { return PicUrl; } }
        public string DisplayName { get { return Name; } }
        public string Subtitle
        {
            get
            {
                var s = ArtistName ?? "";
                if (Size > 0) s = string.IsNullOrEmpty(s) ? Size + "首" : s + " · " + Size + "首";
                return s;
            }
        }
    }

    public class ArtistDetail
    {
        public OnlineArtist Info { get; set; }
        public System.Collections.Generic.List<AudioFile> HotSongs { get; set; }
            = new System.Collections.Generic.List<AudioFile>();
    }

    public class AlbumDetail
    {
        public OnlineAlbum Info { get; set; }
        public System.Collections.Generic.List<AudioFile> Songs { get; set; }
            = new System.Collections.Generic.List<AudioFile>();
    }

    /// <summary>已登录的网易云账号信息。</summary>
    public class NeteaseAccount
    {
        public long Uid { get; set; }
        public string Nickname { get; set; } = "";
        public string AvatarUrl { get; set; } = "";
    }

    /// <summary>歌单详情结果：元信息 + 已解析曲目（用于展示）+ 全部曲目 id（用于整单下载/同步）。</summary>
    public class OnlinePlaylistDetail
    {
        public OnlinePlaylist Info { get; set; }
        public System.Collections.Generic.List<AudioFile> Tracks { get; set; }
            = new System.Collections.Generic.List<AudioFile>();
        public System.Collections.Generic.List<long> TrackIds { get; set; }
            = new System.Collections.Generic.List<long>();
    }
}
