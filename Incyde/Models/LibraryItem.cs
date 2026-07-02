using Windows.UI.Xaml.Media.Imaging;

namespace Incyde.Models
{
    public enum LibraryItemKind
    {
        Folder,
        File
    }

    public abstract class LibraryItem
    {
        public string Name { get; set; } = "";
        public virtual string DisplayName => Name;
        public abstract LibraryItemKind Kind { get; }
        public abstract string IconGlyph { get; }
        public abstract string Subtitle { get; }
        public abstract BitmapImage CoverImage { get; set; }
    }
}
