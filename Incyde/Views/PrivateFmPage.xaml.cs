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
    /// <summary>私人FM（需登录）：累积几批 FM 歌曲，点即播，"换一批"重取。</summary>
    public sealed partial class PrivateFmPage : Page
    {
        private readonly ObservableCollection<AudioFile> _songs = new ObservableCollection<AudioFile>();
        private bool _multi;
        private bool _loading;

        public PrivateFmPage()
        {
            this.InitializeComponent();
            SongList.ItemsSource = _songs;
            this.Loaded += (s, e) =>
            {
                // 先减后加，保证只订阅一次：UWP 的 Loaded 不保证与 Unloaded 严格配对
                // （缓存页/可视树重挂载会再次触发 Loaded），重复 += 会让“无法播放”提示弹多次。
                App.Playback.TrackUnplayable -= OnTrackUnplayable;
                App.Playback.TrackUnplayable += OnTrackUnplayable;
            };
            this.Unloaded += (s, e) => App.Playback.TrackUnplayable -= OnTrackUnplayable;
        }

        // 在线曲目整队都无法播放时（版权/VIP/需登录）由 PlaybackService 触发；事件在后台线程，需切回 UI 线程更新状态。
        private async void OnTrackUnplayable(object sender, AudioFile track)
        {
            var title = track != null ? (track.Title ?? track.Name) : "";
            await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal,
                () => SetStatus("无法播放（可能需登录/会员）：" + title));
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
            if (_loading) return;
            _loading = true;
            LoginPanel.Visibility = Visibility.Collapsed;
            SetStatus("正在生成私人FM…");
            _songs.Clear();
            try
            {
                // FM 每次只给几首，连取几批累积成一个可播列表
                var seen = new HashSet<long>();
                for (int round = 0; round < 4 && _songs.Count < 16; round++)
                {
                    var batch = await App.Netease.GetPersonalFmAsync();
                    if (batch.Count == 0) break;
                    foreach (var s in batch)
                        if (seen.Add(s.OnlineId)) _songs.Add(s);
                }
                SetStatus(_songs.Count == 0 ? "暂时取不到FM（稍后再试）" : null);
            }
            catch (Exception ex)
            {
                SetStatus("加载失败：" + ex.Message);
            }
            finally
            {
                _loading = false;
            }
        }

        private async void OnRefreshClick(object sender, RoutedEventArgs e)
        {
            await LoadAsync();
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

        private void OnToggleMultiSelect(object sender, RoutedEventArgs e) { SetMultiSelect(!_multi); }
        private void OnExitMultiSelectClick(object sender, RoutedEventArgs e) { SetMultiSelect(false); }

        private void SetMultiSelect(bool on)
        {
            _multi = on;
            SongList.SelectionMode = on ? ListViewSelectionMode.Multiple : ListViewSelectionMode.None;
            SongList.IsItemClickEnabled = !on;
            MultiSelectBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnSelectAllClick(object sender, RoutedEventArgs e) { SongList.SelectAll(); }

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
            int done = 0, failed = 0;
            foreach (var s in sel)
            {
                SetStatus("下载所选 " + done + "/" + sel.Count + "  " + s.Title);
                bool ok = await App.Downloads.DownloadSongAsync(s, null);
                done++;
                if (!ok) failed++;
            }
            SetStatus(failed > 0
                ? "完成 " + (done - failed) + " 首，失败 " + failed + " 首（可能需登录/会员）"
                : "下载完成（" + done + "首）");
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
