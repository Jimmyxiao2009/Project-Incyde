using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Incyde.Models;

namespace Incyde.Views
{
    /// <summary>
    /// 网易云在线搜索：支持 单曲 / 歌单 / 歌手 / 专辑 四类。
    /// 单曲点即播、可收藏/下载/多选；歌单/歌手/专辑点击进入对应详情页。
    /// </summary>
    public sealed partial class OnlineSearchPage : Page
    {
        // 分组结果：单曲时显示「本地」+「在线」，其它类型显示单一分组
        private readonly ObservableCollection<SearchGroup> _groups = new ObservableCollection<SearchGroup>();
        private int _type = 1;          // 1单曲 1000歌单 100歌手 10专辑
        private string _lastKeyword = "";
        private bool _searching;
        private bool _multi;

        public OnlineSearchPage()
        {
            this.InitializeComponent();
            ResultsSource.Source = _groups;
            ResultsList.ItemsSource = ResultsSource.View;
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

        private void OnTypeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TypeCombo == null) return; // 初始化期防御
            switch (TypeCombo.SelectedIndex)
            {
                case 1: _type = 1000; break;
                case 2: _type = 100; break;
                case 3: _type = 10; break;
                default: _type = 1; break;
            }
            // 多选只对单曲有意义
            if (_type != 1 && _multi) SetMultiSelect(false);
            if (!string.IsNullOrEmpty(_lastKeyword))
            {
                var ignored = DoSearchAsync(_lastKeyword);
            }
        }

        private async void OnQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            var keyword = sender.Text != null ? sender.Text.Trim() : "";
            if (string.IsNullOrEmpty(keyword)) return;
            _lastKeyword = keyword;
            await DoSearchAsync(keyword);
        }

        private async Task DoSearchAsync(string keyword)
        {
            if (_searching) return;
            _searching = true;
            _groups.Clear();
            SetStatus("搜索中…");
            try
            {
                if (_type == 1)
                {
                    // 本地搜索同步完成，先于在线 await 显示「本地」分组
                    var local = App.Library.SearchLocal(keyword);
                    if (local != null && local.Count > 0)
                    {
                        var localGroup = new SearchGroup("本地");
                        foreach (var s in local) localGroup.Add(s);
                        _groups.Add(localGroup);
                    }

                    var online = await App.Netease.SearchSongsAsync(keyword, 30);
                    if (online != null && online.Count > 0)
                    {
                        var onlineGroup = new SearchGroup("在线（网易云）");
                        foreach (var s in online) onlineGroup.Add(s);
                        _groups.Add(onlineGroup);
                    }
                }
                else if (_type == 1000)
                {
                    var pls = await App.Netease.SearchPlaylistsAsync(keyword, 30);
                    var g = new SearchGroup("歌单");
                    foreach (var p in pls) g.Add(p);
                    if (g.Count > 0) _groups.Add(g);
                }
                else if (_type == 100)
                {
                    var ars = await App.Netease.SearchArtistsAsync(keyword, 30);
                    var g = new SearchGroup("歌手");
                    foreach (var a in ars) g.Add(a);
                    if (g.Count > 0) _groups.Add(g);
                }
                else if (_type == 10)
                {
                    var als = await App.Netease.SearchAlbumsAsync(keyword, 30);
                    var g = new SearchGroup("专辑");
                    foreach (var a in als) g.Add(a);
                    if (g.Count > 0) _groups.Add(g);
                }

                int total = 0;
                foreach (var grp in _groups) total += grp.Count;
                SetStatus(total == 0 ? "没有找到相关内容" : null);
            }
            catch (Exception ex)
            {
                SetStatus("搜索失败：" + ex.Message);
            }
            finally
            {
                _searching = false;
            }
        }

        private void SetStatus(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                StatusText.Text = "";
                StatusText.Visibility = Visibility.Collapsed;
            }
            else
            {
                StatusText.Text = text;
                StatusText.Visibility = Visibility.Visible;
            }
        }

        private async void OnItemClick(object sender, ItemClickEventArgs e)
        {
            var item = e.ClickedItem;
            if (item is AudioFile track)
            {
                // 跨「本地」+「在线」所有分组拼成一个播放队列
                var songs = new List<AudioFile>();
                foreach (var grp in _groups)
                {
                    foreach (var o in grp)
                    {
                        var af = o as AudioFile;
                        if (af != null) songs.Add(af);
                    }
                }
                int idx = songs.IndexOf(track);
                if (idx < 0) idx = 0;
                await App.Playback.PlayQueueAsync(songs, idx);
            }
            else if (item is OnlinePlaylist pl)
            {
                Frame.Navigate(typeof(OnlinePlaylistDetailPage), pl.Id);
            }
            else if (item is OnlineArtist ar)
            {
                Frame.Navigate(typeof(OnlineSongsPage), "artist:" + ar.Id);
            }
            else if (item is OnlineAlbum al)
            {
                Frame.Navigate(typeof(OnlineSongsPage), "album:" + al.Id);
            }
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

        // ---- 多选（仅单曲）----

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
            ResultsList.SelectionMode = on ? ListViewSelectionMode.Multiple : ListViewSelectionMode.None;
            ResultsList.IsItemClickEnabled = !on;
            MultiSelectBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnSelectAllClick(object sender, RoutedEventArgs e)
        {
            ResultsList.SelectAll();
        }

        private List<AudioFile> GetSelected()
        {
            var list = new List<AudioFile>();
            foreach (var o in ResultsList.SelectedItems)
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

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }
    }

    /// <summary>
    /// 分组结果容器：分组标题 + 该组条目集合（供 CollectionViewSource 分组绑定）。
    /// </summary>
    public class SearchGroup : System.Collections.ObjectModel.ObservableCollection<object>
    {
        public string Title { get; private set; }
        public SearchGroup(string title) { Title = title; }
    }
}
