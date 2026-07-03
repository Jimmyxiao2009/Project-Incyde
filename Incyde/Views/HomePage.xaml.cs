using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Incyde.Models;
using Incyde.ViewModels;

namespace Incyde.Views
{
    public sealed partial class HomePage : Page
    {
        public HomeViewModel ViewModel { get; } = new HomeViewModel();

        public HomePage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            ViewModel.Subscribe();
            ViewModel.Refresh();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            ViewModel.Unsubscribe();
        }

        private void OnPlaylistClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is Playlist pl)
                Frame.Navigate(typeof(PlaylistDetailPage), pl);
        }

        private void OnRecentEntryClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is RecentTrackEntry entry && !string.IsNullOrEmpty(entry.FilePath))
            {
                if (entry.FilePath.StartsWith("netease:", System.StringComparison.OrdinalIgnoreCase))
                {
                    long id;
                    if (long.TryParse(entry.FilePath.Substring("netease:".Length), out id) && id > 0)
                    {
                        var online = new AudioFile
                        {
                            IsOnline = true,
                            OnlineId = id,
                            FilePath = entry.FilePath,
                            Name = entry.Title
                        };
                        online.Title = entry.Title;
                        online.Artist = entry.Artist;
                        online.Album = entry.Album;
                        online.IsFav = App.Favorites != null && App.Favorites.IsFavorite(id);
                        _ = App.Playback.PlayAsync(online);
                    }
                    return;
                }

                // 在库中查找已有的 AudioFile 引用
                var audioFile = ViewModel.FindAudioFile(entry.FilePath);
                if (audioFile != null)
                {
                    _ = App.Playback.PlayAsync(audioFile);
                }
            }
        }

        private void OnAllMediaClick(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(BrowserPage));
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }
    }
}
