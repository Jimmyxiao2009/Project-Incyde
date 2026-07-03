using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Storage;
using Windows.UI.Xaml.Media.Imaging;

namespace Incyde.Models
{
    public class AudioFolder : LibraryItem
    {
        public override LibraryItemKind Kind => LibraryItemKind.Folder;
        public override string IconGlyph => "\xE8B7";

        public StorageFolder Folder { get; set; }
        public string FolderPath { get; set; }
        public List<AudioFile> Files { get; set; } = new List<AudioFile>();

        public AudioFile FirstFile => Files.FirstOrDefault();
        public int TrackCount => Files.Count;

        public TimeSpan TotalDuration
        {
            get
            {
                var ticks = Files.Sum(f => f.Duration.Ticks);
                return TimeSpan.FromTicks(ticks);
            }
        }

        public override string Subtitle
        {
            get
            {
                var dur = TotalDuration;
                var durText = dur.TotalHours >= 1
                    ? dur.ToString(@"h\:mm\:ss")
                    : dur.ToString(@"m\:ss");
                return $"{TrackCount} 首 · {durText}";
            }
        }

        public override BitmapImage CoverImage
        {
            get { return FirstFile?.CoverImage; }
            set { }
        }

        /// <summary>
        /// 订阅首曲的属性变更，使文件夹缩略图在首曲封面加载后自动刷新，无需整列重建。
        /// 在 Files 填充完成后调用一次。首曲与本文件夹生命周期一致，无需退订。
        /// </summary>
        public void AttachFirstFileNotifications()
        {
            var first = FirstFile;
            if (first != null)
                first.PropertyChanged += OnFirstFileChanged;
        }

        private void OnFirstFileChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "CoverImage")
                RaisePropertyChanged(nameof(CoverImage));
            else if (e.PropertyName == "Duration")
                RaisePropertyChanged(nameof(Subtitle));
        }
    }
}
