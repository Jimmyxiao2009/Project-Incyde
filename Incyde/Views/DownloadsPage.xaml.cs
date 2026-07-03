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
    /// <summary>下载页：已下载曲目（本地播放）+ 已同步歌单（可再同步只补新增）。</summary>
    public sealed partial class DownloadsPage : Page
    {
        private readonly ObservableCollection<AudioFile> _songs = new ObservableCollection<AudioFile>();
        private readonly ObservableCollection<LocalPlaylistRecord> _playlists = new ObservableCollection<LocalPlaylistRecord>();
        private bool _busy;

        public DownloadsPage()
        {
            this.InitializeComponent();
            SongList.ItemsSource = _songs;
            SyncedList.ItemsSource = _playlists;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if ((e.Parameter as string) == "embedded")
                HamburgerButton.Visibility = Visibility.Collapsed; // 内嵌进"我的"聚合页时隐藏自身汉堡
            App.Downloads.Changed += OnDownloadsChanged;
            await RefreshAsync();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            App.Downloads.Changed -= OnDownloadsChanged;
        }

        private async void OnDownloadsChanged(object sender, EventArgs e)
        {
            await RefreshAsync();
        }

        private bool _refreshing;
        private bool _pending;

        private async Task RefreshAsync()
        {
            // 下载中 Changed 会频繁触发；防重入并在结束时补刷一次，避免列表短暂重复/漏更新。
            if (_refreshing) { _pending = true; return; }
            _refreshing = true;
            try
            {
                do
                {
                    _pending = false;
                    var songs = await App.Downloads.GetDownloadedSongsAsync();
                    _songs.Clear();
                    foreach (var s in songs) _songs.Add(s);

                    _playlists.Clear();
                    foreach (var p in App.Downloads.GetSyncedPlaylists()) _playlists.Add(p);

                    PlaylistsPanel.Visibility = _playlists.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                    EmptyPanel.Visibility = _songs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                } while (_pending);
            }
            catch { }
            finally { _refreshing = false; }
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

        private async void OnDeleteClick(object sender, RoutedEventArgs e)
        {
            var song = (sender as FrameworkElement)?.DataContext as AudioFile;
            if (song == null) return;
            await App.Downloads.RemoveAsync(song.OnlineId);
        }

        private async void OnSyncClick(object sender, RoutedEventArgs e)
        {
            var pl = (sender as FrameworkElement)?.DataContext as LocalPlaylistRecord;
            if (pl == null || _busy) return;
            _busy = true;
            var progress = new Progress<DownloadProgress>(p =>
            {
                if (p.Total <= 0) { SetStatus("已是最新，无需下载", 100); return; }
                double pct = (double)p.Done / p.Total * 100;
                SetStatus("同步《" + pl.Name + "》 " + p.Done + "/" + p.Total, pct);
            });
            try
            {
                await App.Downloads.SyncPlaylistAsync(pl.Id, progress);
                SetStatus("同步完成：" + pl.Name, 100);
            }
            catch (Exception ex)
            {
                SetStatus("同步失败：" + ex.Message, 0);
            }
            finally { _busy = false; }
        }

        private async void OnRemovePlaylistClick(object sender, RoutedEventArgs e)
        {
            var pl = (sender as FrameworkElement)?.DataContext as LocalPlaylistRecord;
            if (pl == null) return;
            await App.Downloads.RemoveSyncedPlaylistAsync(pl.Id);
        }

        private void SetStatus(string text, double percent)
        {
            StatusPanel.Visibility = Visibility.Visible;
            StatusText.Text = text;
            if (percent < 0) StatusBar.IsIndeterminate = true;
            else { StatusBar.IsIndeterminate = false; StatusBar.Value = percent; }
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }

        // ---- 多选（镜像 OnlineSongsPage：已下载曲为本地文件，操作为 播放所选 / 删除所选）----

        private bool _multi;

        private void OnToggleMultiSelect(object sender, RoutedEventArgs e) { SetMultiSelect(!_multi); }
        private void OnExitMultiSelectClick(object sender, RoutedEventArgs e) { SetMultiSelect(false); }

        private void SetMultiSelect(bool on)
        {
            _multi = on;
            SongList.SelectionMode = on ? ListViewSelectionMode.Multiple : ListViewSelectionMode.None;
            SongList.IsItemClickEnabled = !on;
            MultiSelectBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on) StatusPanel.Visibility = Visibility.Collapsed;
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

        private async void OnDeleteSelectedClick(object sender, RoutedEventArgs e)
        {
            var sel = GetSelected();
            if (sel.Count == 0) return;
            SetMultiSelect(false);
            // RemoveAsync 会触发 Changed → RefreshAsync（已防重入）重绘列表
            foreach (var s in sel)
                await App.Downloads.RemoveAsync(s.OnlineId);
        }
    }
}
