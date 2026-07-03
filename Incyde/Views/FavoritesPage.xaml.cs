using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Incyde.Models;

namespace Incyde.Views
{
    /// <summary>我的收藏：列出本地收藏曲目，点即播（整列入队），逐曲下载/取消收藏。</summary>
    public sealed partial class FavoritesPage : Page
    {
        private readonly ObservableCollection<AudioFile> _items = new ObservableCollection<AudioFile>();

        public FavoritesPage()
        {
            this.InitializeComponent();
            ItemList.ItemsSource = _items;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if ((e.Parameter as string) == "embedded")
                HamburgerButton.Visibility = Visibility.Collapsed; // 内嵌进"我的"聚合页时隐藏自身汉堡
            App.Favorites.Changed += OnFavoritesChanged;
            Refresh();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            App.Favorites.Changed -= OnFavoritesChanged;
        }

        private void OnFavoritesChanged(object sender, EventArgs e)
        {
            Refresh();
        }

        private void Refresh()
        {
            _items.Clear();
            foreach (var f in App.Favorites.Favorites)
                _items.Add(f);
            EmptyPanel.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void OnItemClick(object sender, ItemClickEventArgs e)
        {
            var track = e.ClickedItem as AudioFile;
            if (track == null) return;
            int index = _items.IndexOf(track);
            if (index < 0) index = 0;
            await App.Playback.PlayQueueAsync(new List<AudioFile>(_items), index);
        }

        private async void OnPlayAllClick(object sender, RoutedEventArgs e)
        {
            if (_items.Count == 0) return;
            await App.Playback.PlayQueueAsync(new List<AudioFile>(_items), 0);
        }

        private async void OnRowDownloadClick(object sender, RoutedEventArgs e)
        {
            var song = (sender as FrameworkElement)?.DataContext as AudioFile;
            if (song == null) return;
            await App.Downloads.DownloadSongAsync(song, null);
        }

        private async void OnRemoveClick(object sender, RoutedEventArgs e)
        {
            var song = (sender as FrameworkElement)?.DataContext as AudioFile;
            if (song == null) return;
            await App.Favorites.RemoveAsync(song);
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }
    }
}
