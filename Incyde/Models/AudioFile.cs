using System;
using Windows.Storage;
using Windows.UI.Xaml.Media.Imaging;

namespace Incyde.Models
{
    public class AudioFile : LibraryItem
    {
        public override LibraryItemKind Kind => LibraryItemKind.File;
        public override string IconGlyph => "\xE8D6";
        public override Windows.UI.Xaml.Visibility FavButtonVisibility => Windows.UI.Xaml.Visibility.Visible;

        public StorageFile File { get; set; }
        public string FilePath { get; set; } = "";
        public string[] Artists { get; set; }
        public int TrackNumber { get; set; }
        public CoverSource CoverSource { get; set; }

        // ---- 在线曲目（网易云）----
        // IsOnline 为 true 时 File 为空，播放地址需用 OnlineId 现取（地址有时效）。
        public bool IsOnline { get; set; }
        public long OnlineId { get; set; }
        /// <summary>在线封面 URL（http/https），列表项直接绑定到 Image.Source。</summary>
        public string CoverUrl { get; set; } = "";

        private bool _isFav;
        /// <summary>是否已收藏。变更时通知 FavGlyph，列表心形原地翻转（实心/空心）。</summary>
        public bool IsFav
        {
            get { return _isFav; }
            set { if (SetField(ref _isFav, value)) RaisePropertyChanged(nameof(FavGlyph)); }
        }

        /// <summary>收藏按钮图标：已收藏实心(EB52)，否则空心(EB51)。模板直接绑定，免转换器。</summary>
        public string FavGlyph { get { return _isFav ? "\xEB52" : "\xEB51"; } }

        private string _title = "";
        private string _artist = "";
        private string _album = "";
        private TimeSpan _duration;
        private BitmapImage _coverImage;

        // 这些字段在扫描后由后台线程异步填充（元数据/封面），
        // 必须触发通知，列表项才能原地刷新，而不靠整列重建。
        public string Title
        {
            get { return _title; }
            set { if (SetField(ref _title, value)) RaisePropertyChanged(nameof(DisplayName)); }
        }

        public string Artist
        {
            get { return _artist; }
            set { if (SetField(ref _artist, value)) RaisePropertyChanged(nameof(Subtitle)); }
        }

        public string Album
        {
            get { return _album; }
            set { SetField(ref _album, value); }
        }

        public TimeSpan Duration
        {
            get { return _duration; }
            set { if (SetField(ref _duration, value)) RaisePropertyChanged(nameof(Subtitle)); }
        }

        public override BitmapImage CoverImage
        {
            get { return _coverImage; }
            set { SetField(ref _coverImage, value); }
        }

        public override string DisplayName => !string.IsNullOrEmpty(Title) ? Title : Name;

        public override string Subtitle
        {
            get
            {
                var durText = Duration.TotalHours >= 1
                    ? Duration.ToString(@"h\:mm\:ss")
                    : Duration.ToString(@"m\:ss");
                if (!string.IsNullOrEmpty(Artist))
                    return $"{Artist} · {durText}";
                return durText;
            }
        }
    }

    public enum CoverSource
    {
        None,
        Embedded,
        LocalFile,
        Cached,
        Online
    }

    /// <summary>
    /// 最近播放条目——轻量级记录，持久化到 recent.json
    /// </summary>
    public class RecentTrackEntry
    {
        public string FilePath { get; set; } = "";
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Album { get; set; } = "";
        public DateTime LastPlayed { get; set; } = DateTime.Now;

        /// <summary>
        /// 最近播放时间的相对描述，用于 UI 显示
        /// </summary>
        public string LastPlayedRelative
        {
            get
            {
                var ago = DateTime.Now - LastPlayed;
                if (ago.TotalMinutes < 1) return "刚刚";
                if (ago.TotalHours < 1) return $"{(int)ago.TotalMinutes}分钟前";
                if (ago.TotalDays < 1) return $"{(int)ago.TotalHours}小时前";
                if (ago.TotalDays < 7) return $"{(int)ago.TotalDays}天前";
                return LastPlayed.ToString("MM/dd");
            }
        }
    }
}
