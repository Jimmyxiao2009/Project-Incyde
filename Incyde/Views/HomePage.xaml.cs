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
            ViewModel.Refresh();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            ViewModel.Detach();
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
            var mainPage = (Window.Current.Content as Frame)?.Content as MainPage;
            mainPage?.ToggleNavPane();
        }
    }
}
