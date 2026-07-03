using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Incyde.Models;
using Incyde.Services;

namespace Incyde.Views
{
    /// <summary>网易云歌单详情：封面头 + 播放全部 + 下载/同步整单 + 逐曲收藏/下载。</summary>
    public sealed partial class OnlinePlaylistDetailPage : Page
    {
        private readonly ObservableCollection<AudioFile> _tracks = new ObservableCollection<AudioFile>();
        private long _playlistId;
        private bool _busy;
        private bool _subscribed;

        public OnlinePlaylistDetailPage()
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
            if (e.Parameter is long)
                _playlistId = (long)e.Parameter;
            await LoadAsync();
        }

        private async Task LoadAsync()
        {
            if (_playlistId <= 0) return;
            SetStatus("加载歌单…", -1);
            try
            {
                var detail = await App.Netease.GetPlaylistAsync(_playlistId, 300);
                if (detail.Info != null)
                {
                    TitleText.Text = detail.Info.Name;
                    NameText.Text = detail.Info.Name;
                    MetaText.Text = detail.Info.Subtitle;
                    DescText.Text = detail.Info.Description ?? "";
                    if (!string.IsNullOrEmpty(detail.Info.CoverUrl))
                    {
                        try { CoverImage.Source = new Windows.UI.Xaml.Media.Imaging.BitmapImage(new Uri(detail.Info.CoverUrl)); }
                        catch { }
                    }
                    // 用服务端真实收藏态初始化按钮，避免首次点击方向相反
                    _subscribed = detail.Info.Subscribed;
                    UpdateSubscribeUi();
                }
                _tracks.Clear();
                foreach (var t in detail.Tracks)
                    _tracks.Add(t);
                HideStatus();
            }
            catch (Exception ex)
            {
                SetStatus("加载失败：" + ex.Message, 0);
            }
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
            if (_busy) return;
            _busy = true;
            SetStatus("准备下载…", 0);
            if (!App.Netease.IsLoggedIn)
                SetStatus("未登录：部分版权/VIP 曲目可能下载失败", 0);
            int total = 0, failed = 0;
            var progress = new Progress<DownloadProgress>(p =>
            {
                total = p.Total;
                failed = p.Failed;
                if (p.Total <= 0) { SetStatus("没有需要下载的新曲目", 100); return; }
                double pct = p.Total > 0 ? (double)p.Done / p.Total * 100 : 0;
                SetStatus("下载中 " + p.Done + "/" + p.Total + (string.IsNullOrEmpty(p.Title) ? "" : "  " + p.Title), pct);
            });
            try
            {
                await App.Downloads.DownloadPlaylistAsync(_playlistId, progress);
                if (total <= 0)
                    SetStatus("没有需要下载的新曲目", 100);
                else if (failed > 0)
                    SetStatus("完成 " + (total - failed) + " 首，失败 " + failed + " 首（可能需登录/会员）", 100);
                else
                    SetStatus("下载/同步完成（" + total + " 首）", 100);
            }
            catch (Exception ex)
            {
                SetStatus("下载失败：" + ex.Message, 0);
            }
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

        // ---- 登录态守卫 ----

        /// <summary>需登录的操作前调用：未登录则提示并返回 false。</summary>
        private bool RequireLogin()
        {
            if (App.Netease != null && App.Netease.IsLoggedIn) return true;
            SetStatus("请先登录网易云账号", 0);
            return false;
        }

        /// <summary>确保 App.CurrentAccount 已就绪（首次为空时拉取登录态）。</summary>
        private async Task<NeteaseAccount> EnsureAccountAsync()
        {
            var acc = App.CurrentAccount;
            if (acc == null)
            {
                acc = await App.Netease.GetLoginStatusAsync();
                App.CurrentAccount = acc;
            }
            return acc;
        }

        // ---- 收藏/取消收藏该歌单 ----

        private async void OnSubscribeClick(object sender, RoutedEventArgs e)
        {
            if (_playlistId <= 0) return;
            if (!RequireLogin()) return;
            try
            {
                bool target = !_subscribed;
                bool ok = await App.Netease.SubscribePlaylistAsync(_playlistId, target);
                if (ok)
                {
                    _subscribed = target;
                    UpdateSubscribeUi();
                    SetStatus(_subscribed ? "已收藏" : "已取消收藏", 100);
                }
                else
                {
                    SetStatus("操作失败", 0);
                }
            }
            catch (Exception ex)
            {
                SetStatus("操作失败：" + ex.Message, 0);
            }
        }

        private void UpdateSubscribeUi()
        {
            // 已收藏实心星(E735)，否则空心星(E734)
            SubscribeIcon.Glyph = _subscribed ? "\xE735" : "\xE734";
            SubscribeText.Text = _subscribed ? "已收藏" : "收藏";
        }

        // ---- 添加所选到我的云歌单 ----

        private async void OnAddSelectedToPlaylistClick(object sender, RoutedEventArgs e)
        {
            if (!RequireLogin()) return;
            var sel = GetSelected();
            var ids = OnlineIdsOf(sel);
            if (ids.Count == 0)
            {
                SetStatus("没有可添加的在线曲目", 0);
                return;
            }
            try
            {
                var acc = await EnsureAccountAsync();
                if (acc == null) { SetStatus("无法获取账号信息", 0); return; }

                var mine = await App.Netease.GetUserPlaylistsAsync(acc.Uid);
                if (mine == null || mine.Count == 0)
                {
                    SetStatus("没有可用的云歌单", 0);
                    return;
                }

                var picked = await PickPlaylistAsync(mine);
                if (picked == null) return;

                bool ok = await App.Netease.AddTracksToPlaylistAsync(picked.Id, ids);
                SetStatus(ok ? "已添加 " + ids.Count + " 首" : "添加失败", ok ? 100 : 0);
                if (ok) SetMultiSelect(false);
            }
            catch (Exception ex)
            {
                SetStatus("添加失败：" + ex.Message, 0);
            }
        }

        /// <summary>弹出歌单选择对话框，返回所选歌单（取消返回 null）。</summary>
        private async Task<OnlinePlaylist> PickPlaylistAsync(List<OnlinePlaylist> playlists)
        {
            var list = new ListView
            {
                ItemsSource = playlists,
                SelectionMode = ListViewSelectionMode.None,
                IsItemClickEnabled = true,
                DisplayMemberPath = "Name"
            };
            var dialog = new ContentDialog
            {
                Title = "添加到云歌单",
                Content = list,
                CloseButtonText = "取消"
            };
            OnlinePlaylist chosen = null;
            list.ItemClick += (s, args) =>
            {
                chosen = args.ClickedItem as OnlinePlaylist;
                dialog.Hide();
            };
            await dialog.ShowAsync();
            return chosen;
        }

        // ---- 从本歌单移除所选（尽力而为，仅本人歌单可成功）----

        private async void OnRemoveSelectedClick(object sender, RoutedEventArgs e)
        {
            if (_playlistId <= 0) return;
            if (!RequireLogin()) return;
            var sel = GetSelected();
            var ids = OnlineIdsOf(sel);
            if (ids.Count == 0)
            {
                SetStatus("没有可移除的在线曲目", 0);
                return;
            }
            try
            {
                bool ok = await App.Netease.RemoveTracksFromPlaylistAsync(_playlistId, ids);
                if (ok)
                {
                    foreach (var s in sel)
                        _tracks.Remove(s);
                    SetMultiSelect(false);
                    SetStatus("已移除 " + ids.Count + " 首", 100);
                }
                else
                {
                    SetStatus("移除失败（可能非本人歌单）", 0);
                }
            }
            catch (Exception ex)
            {
                SetStatus("移除失败：" + ex.Message, 0);
            }
        }

        /// <summary>取所选曲目中 OnlineId>0 的在线 id 列表。</summary>
        private List<long> OnlineIdsOf(List<AudioFile> songs)
        {
            var ids = new List<long>();
            foreach (var s in songs)
                if (s != null && s.OnlineId > 0)
                    ids.Add(s.OnlineId);
            return ids;
        }

        private void SetStatus(string text, double percent)
        {
            StatusPanel.Visibility = Visibility.Visible;
            StatusText.Text = text;
            if (percent < 0)
                StatusBar.IsIndeterminate = true;
            else
            {
                StatusBar.IsIndeterminate = false;
                StatusBar.Value = percent;
            }
        }

        private void HideStatus()
        {
            StatusPanel.Visibility = Visibility.Collapsed;
            StatusBar.IsIndeterminate = false;
        }

        // ---- 多选 ----

        private bool _multi;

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
            TrackList.SelectionMode = on ? ListViewSelectionMode.Multiple : ListViewSelectionMode.None;
            TrackList.IsItemClickEnabled = !on;
            MultiSelectBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnSelectAllClick(object sender, RoutedEventArgs e)
        {
            TrackList.SelectAll();
        }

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
