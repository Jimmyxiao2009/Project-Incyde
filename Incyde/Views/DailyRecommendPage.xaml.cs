using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Incyde.Models;

namespace Incyde.Views
{
    /// <summary>每日推荐（需登录）：列出网易云日推歌曲，点即播，支持多选与逐曲收藏/下载。</summary>
    public sealed partial class DailyRecommendPage : Page
    {
        private readonly ObservableCollection<AudioFile> _songs = new ObservableCollection<AudioFile>();
        private bool _multi;

        public DailyRecommendPage()
        {
            this.InitializeComponent();
            SongList.ItemsSource = _songs;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if ((e.Parameter as string) == "embedded")
                HamburgerButton.Visibility = Visibility.Collapsed; // 内嵌进"发现"聚合页时隐藏自身汉堡
            await LoadAsync();
        }

        private async Task LoadAsync()
        {
            if (!App.Netease.IsLoggedIn)
            {
                LoginPanel.Visibility = Visibility.Visible;
                SetStatus(null);
                return;
            }
            LoginPanel.Visibility = Visibility.Collapsed;
            SetStatus("加载每日推荐…");
            _songs.Clear();
            try
            {
                var songs = await App.Netease.GetDailyRecommendSongsAsync();
                foreach (var s in songs) _songs.Add(s);
                SetStatus(_songs.Count == 0 ? "暂无推荐（明天再来，或先听点歌让算法了解你）" : null);
            }
            catch (Exception ex)
            {
                SetStatus("加载失败：" + ex.Message);
            }
        }

        private async void OnItemClick(object sender, ItemClickEventArgs e)
        {
            var track = e.ClickedItem as AudioFile;
            if (track == null) return;
            int index = _songs.IndexOf(track);
            if (index < 0) index = 0;
            await App.Playback.PlayQueueAsync(new List<AudioFile>(_songs), index);
        }

        private async void OnPlayAllClick(object sender, RoutedEventArgs e)
        {
            if (_songs.Count == 0) return;
            await App.Playback.PlayQueueAsync(new List<AudioFile>(_songs), 0);
        }

        private async void OnFavClick(object sender, RoutedEventArgs e)
        {
            var song = (sender as FrameworkElement)?.DataContext as AudioFile;
            if (song == null) return;
            song.IsFav = await App.Favorites.ToggleAsync(song);
        }

        private async void OnRowDownloadClick(object sender, RoutedEventArgs e)
        {
            var song = (sender as FrameworkElement)?.DataContext as AudioFile;
            if (song == null) return;
            SetStatus("下载：" + song.Title);
            bool ok = await App.Downloads.DownloadSongAsync(song, null);
            SetStatus(ok ? "已下载：" + song.Title : "下载失败：" + song.Title);
        }

        private void OnGoLoginClick(object sender, RoutedEventArgs e)
        {
            MainPage.NavigateContent(typeof(LoginPage));
        }

        // ---- 多选 ----

        private void OnToggleMultiSelect(object sender, RoutedEventArgs e)
        {
            SetMultiSelect(!_multi);
        }

        private void OnExitMultiSelectClick(object sender, RoutedEventArgs e)
        {
            SetMultiSelect(false);
        }

        private void SetMultiSelect(bool on)
        {
            _multi = on;
            SongList.SelectionMode = on ? ListViewSelectionMode.Multiple : ListViewSelectionMode.None;
            SongList.IsItemClickEnabled = !on;
            MultiSelectBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnSelectAllClick(object sender, RoutedEventArgs e)
        {
            SongList.SelectAll();
        }

        private List<AudioFile> GetSelected()
        {
            var list = new List<AudioFile>();
            foreach (var o in SongList.SelectedItems)
            {
                var af = o as AudioFile;
                if (af != null) list.Add(af);
            }
            return list;
        }

        private async void OnPlaySelectedClick(object sender, RoutedEventArgs e)
        {
            var sel = GetSelected();
            if (sel.Count == 0) return;
            SetMultiSelect(false);
            await App.Playback.PlayQueueAsync(sel, 0);
        }

        private async void OnFavSelectedClick(object sender, RoutedEventArgs e)
        {
            var sel = GetSelected();
            foreach (var s in sel)
            {
                await App.Favorites.AddAsync(s);
                s.IsFav = true;
            }
            SetMultiSelect(false);
        }

        private async void OnDownloadSelectedClick(object sender, RoutedEventArgs e)
        {
            var sel = GetSelected();
            if (sel.Count == 0) return;
            SetMultiSelect(false);
            int done = 0;
            foreach (var s in sel)
            {
                SetStatus("下载所选 " + done + "/" + sel.Count + "  " + s.Title);
                await App.Downloads.DownloadSongAsync(s, null);
                done++;
            }
            SetStatus("下载完成（" + done + "首）");
        }

        private void SetStatus(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                StatusText.Visibility = Visibility.Collapsed;
            }
            else
            {
                StatusText.Text = text;
                StatusText.Visibility = Visibility.Visible;
            }
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }
    }
}
