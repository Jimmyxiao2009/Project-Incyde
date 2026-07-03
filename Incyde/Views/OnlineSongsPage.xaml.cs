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
    /// <summary>
    /// 通用在线歌曲集合页：服务歌手热门单曲、专辑曲目与相似歌曲。
    /// 导航参数形如 "artist:123"、"album:456" 或 "simi:789"。
    /// </summary>
    public sealed partial class OnlineSongsPage : Page
    {
        private readonly ObservableCollection<AudioFile> _tracks = new ObservableCollection<AudioFile>();
        private bool _multi;
        private bool _busy;
        private string _artistDesc;
        private string _artistName;

        public OnlineSongsPage()
        {
            this.InitializeComponent();
            TrackList.ItemsSource = _tracks;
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
                () => SetStatus("无法播放（可能需登录/会员）：" + title, 0));
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            var param = e.Parameter as string;
            if (string.IsNullOrEmpty(param)) return;

            long id;
            if (param.StartsWith("artist:") && long.TryParse(param.Substring(7), out id))
                await LoadArtistAsync(id);
            else if (param.StartsWith("album:") && long.TryParse(param.Substring(6), out id))
                await LoadAlbumAsync(id);
            else if (param.StartsWith("simi:") && long.TryParse(param.Substring(5), out id))
                await LoadSimilarAsync(id);
        }

        private async Task LoadArtistAsync(long id)
        {
            SetStatus("加载中…", -1);
            try
            {
                var detail = await App.Netease.GetArtistAsync(id);
                var name = detail.Info != null ? detail.Info.Name : "歌手";
                _artistName = name;
                TitleText.Text = name;
                NameText.Text = name;
                MetaText.Text = "热门单曲 " + detail.HotSongs.Count + " 首";
                if (detail.Info != null && !string.IsNullOrEmpty(detail.Info.PicUrl))
                    TrySetCover(detail.Info.PicUrl);
                Fill(detail.HotSongs);
                HideStatus();
                try
                {
                    var desc = await App.Netease.GetArtistDescAsync(id);
                    SetArtistDesc(desc);
                }
                catch { SetArtistDesc(null); }
            }
            catch (Exception ex) { SetStatus("加载失败：" + ex.Message, 0); }
        }

        private void SetArtistDesc(string desc)
        {
            _artistDesc = desc;
            InfoButton.Visibility = string.IsNullOrEmpty(desc)
                ? Visibility.Collapsed : Visibility.Visible;
        }

        private async Task LoadSimilarAsync(long id)
        {
            SetStatus("加载中…", -1);
            try
            {
                var songs = await App.Netease.GetSimilarSongsAsync(id);
                TitleText.Text = "相似歌曲";
                NameText.Text = "相似歌曲";
                MetaText.Text = "共 " + songs.Count + " 首";
                Fill(songs);
                HideStatus();
            }
            catch (Exception ex) { SetStatus("加载失败：" + ex.Message, 0); }
        }

        private async void OnArtistDescClick(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_artistDesc)) return;
            var dialog = new ContentDialog
            {
                Title = string.IsNullOrEmpty(_artistName) ? "歌手简介" : _artistName,
                CloseButtonText = "关闭",
                Content = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = new TextBlock
                    {
                        Text = _artistDesc,
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            };
            await dialog.ShowAsync();
        }

        private async Task LoadAlbumAsync(long id)
        {
            SetStatus("加载中…", -1);
            try
            {
                var detail = await App.Netease.GetAlbumAsync(id);
                var name = detail.Info != null ? detail.Info.Name : "专辑";
                TitleText.Text = name;
                NameText.Text = name;
                MetaText.Text = detail.Info != null ? detail.Info.Subtitle : "";
                if (detail.Info != null && !string.IsNullOrEmpty(detail.Info.PicUrl))
                    TrySetCover(detail.Info.PicUrl);
                Fill(detail.Songs);
                HideStatus();
            }
            catch (Exception ex) { SetStatus("加载失败：" + ex.Message, 0); }
        }

        private void Fill(List<AudioFile> songs)
        {
            _tracks.Clear();
            foreach (var s in songs) _tracks.Add(s);
        }

        private void TrySetCover(string url)
        {
            try { CoverImage.Source = new Windows.UI.Xaml.Media.Imaging.BitmapImage(new Uri(url)); }
            catch { }
        }

        private async void OnItemClick(object sender, ItemClickEventArgs e)
        {
            var track = e.ClickedItem as AudioFile;
            if (track == null) return;
            int index = _tracks.IndexOf(track);
            if (index < 0) index = 0;
            await App.Playback.PlayQueueAsync(new List<AudioFile>(_tracks), index);
        }

        private async void OnPlayAllClick(object sender, RoutedEventArgs e)
        {
            if (_tracks.Count == 0) return;
            await App.Playback.PlayQueueAsync(new List<AudioFile>(_tracks), 0);
        }

        private async void OnDownloadAllClick(object sender, RoutedEventArgs e)
        {
            if (_busy || _tracks.Count == 0) return;
            _busy = true;
            int total = _tracks.Count, done = 0, failed = 0;
            try
            {
                foreach (var s in new List<AudioFile>(_tracks))
                {
                    SetStatus("下载 " + done + "/" + total + "  " + s.Title, (double)done / total * 100);
                    bool ok = await App.Downloads.DownloadSongAsync(s, null);
                    done++;
                    if (!ok) failed++;
                }
                SetStatus(failed > 0
                    ? "完成 " + (done - failed) + " 首，失败 " + failed + " 首（可能需登录/会员）"
                    : "下载完成（" + done + "首）", 100);
            }
            catch (Exception ex) { SetStatus("下载失败：" + ex.Message, 0); }
            finally { _busy = false; }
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
            SetStatus("下载：" + song.Title, -1);
            bool ok = await App.Downloads.DownloadSongAsync(song, null);
            SetStatus(ok ? "已下载：" + song.Title : "下载失败：" + song.Title, ok ? 100 : 0);
        }

        // ---- 多选 ----

        private void OnToggleMultiSelect(object sender, RoutedEventArgs e) { SetMultiSelect(!_multi); }
        private void OnExitMultiSelectClick(object sender, RoutedEventArgs e) { SetMultiSelect(false); }

        private void SetMultiSelect(bool on)
        {
            _multi = on;
            TrackList.SelectionMode = on ? ListViewSelectionMode.Multiple : ListViewSelectionMode.None;
            TrackList.IsItemClickEnabled = !on;
            MultiSelectBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on) StatusPanel.Visibility = Visibility.Collapsed;
        }

        private void OnSelectAllClick(object sender, RoutedEventArgs e) { TrackList.SelectAll(); }

        private List<AudioFile> GetSelected()
        {
            var list = new List<AudioFile>();
            foreach (var o in TrackList.SelectedItems)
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
                SetStatus("下载所选 " + done + "/" + sel.Count + "  " + s.Title, sel.Count > 0 ? (double)done / sel.Count * 100 : 0);
                bool ok = await App.Downloads.DownloadSongAsync(s, null);
                done++;
                if (!ok) failed++;
            }
            SetStatus(failed > 0
                ? "完成 " + (done - failed) + " 首，失败 " + failed + " 首（可能需登录/会员）"
                : "下载完成（" + done + "首）", 100);
        }

        private void SetStatus(string text, double percent)
        {
            StatusPanel.Visibility = Visibility.Visible;
            StatusText.Text = text;
            if (percent < 0) StatusBar.IsIndeterminate = true;
            else { StatusBar.IsIndeterminate = false; StatusBar.Value = percent; }
        }

        private void HideStatus()
        {
            StatusPanel.Visibility = Visibility.Collapsed;
            StatusBar.IsIndeterminate = false;
        }

        private void OnBackClick(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack) Frame.GoBack();
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }
    }
}
