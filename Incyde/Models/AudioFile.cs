using System;
using Windows.Storage;
using Windows.UI.Xaml.Media.Imaging;

namespace Incyde.Models
{
    public class AudioFile : LibraryItem
    {
        public override LibraryItemKind Kind => LibraryItemKind.File;
        public override string IconGlyph => "\xE8D6";

        public StorageFile File { get; set; }
        public string FilePath { get; set; } = "";
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Album { get; set; } = "";
        public string[] Artists { get; set; }
        public int TrackNumber { get; set; }
        public TimeSpan Duration { get; set; }
        public override BitmapImage CoverImage { get; set; }
        public CoverSource CoverSource { get; set; }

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
