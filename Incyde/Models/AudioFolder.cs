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
    }
}
