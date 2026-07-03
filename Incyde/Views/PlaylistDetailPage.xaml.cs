using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;
using Incyde.Models;
using Incyde.ViewModels;

namespace Incyde.Views
{
    public sealed partial class PlaylistDetailPage : Page
    {
        public PlaylistDetailViewModel ViewModel { get; } = new PlaylistDetailViewModel();

        private bool _isEditing;
        private bool _isMultiSelect;

        public bool IsEditing => _isEditing;

        public Visibility MultiSelectVisibility =>
            _isMultiSelect ? Visibility.Visible : Visibility.Collapsed;

        public PlaylistDetailPage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is Playlist pl)
                ViewModel.Load(pl);
        }

        private void OnBackClick(object sender, RoutedEventArgs e)
        {
            if (_isEditing || _isMultiSelect)
            {
                ExitEditMode();
                return;
            }
            if (Frame.CanGoBack)
                Frame.GoBack();
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }

        private void OnPlayAllClick(object sender, RoutedEventArgs e)
        {
            ViewModel.PlayAllCommand.Execute(null);
        }

        private void OnTrackClick(object sender, ItemClickEventArgs e)
        {
            if (_isMultiSelect || _isEditing) return;
            if (e.ClickedItem is PlaylistTrack track)
                ViewModel.PlayTrackCommand.Execute(track);
        }

        private void OnEditClick(object sender, RoutedEventArgs e)
        {
            EnterEditMode();
        }

        private void OnMultiSelectClick(object sender, RoutedEventArgs e)
        {
            EnterMultiSelectMode();
        }

        private void OnItemHolding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started && !_isMultiSelect && !_isEditing)
                EnterMultiSelectMode();
        }

        private void OnDeleteSelectedClick(object sender, RoutedEventArgs e)
        {
            var selected = TrackListView.SelectedItems.OfType<PlaylistTrack>().ToList();
            foreach (var track in selected)
                ViewModel.RemoveTrackCommand.Execute(track);
            ExitEditMode();
        }

        private void OnDoneClick(object sender, RoutedEventArgs e)
        {
            if (_isEditing)
                SaveReorder();
            ExitEditMode();
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isMultiSelect)
                SelectionCountText.Text = $"已选 {TrackListView.SelectedItems.Count} 项";
        }

        private void EnterEditMode()
        {
            _isEditing = true;
            _isMultiSelect = false;
            TrackListView.SelectionMode = ListViewSelectionMode.None;
            TrackListView.IsItemClickEnabled = false;
            TrackListView.CanReorderItems = true;
            TrackListView.AllowDrop = true;

            NormalCommandBar.Visibility = Visibility.Collapsed;
            EditCommandBar.Visibility = Visibility.Visible;
            DeleteBtn.Visibility = Visibility.Collapsed;
            Bindings.Update();
        }

        private void EnterMultiSelectMode()
        {
            _isMultiSelect = true;
            _isEditing = false;
            TrackListView.SelectionMode = ListViewSelectionMode.Multiple;
            TrackListView.IsItemClickEnabled = false;
            TrackListView.CanReorderItems = false;
            TrackListView.AllowDrop = false;

            NormalCommandBar.Visibility = Visibility.Collapsed;
            EditCommandBar.Visibility = Visibility.Visible;
            DeleteBtn.Visibility = Visibility.Visible;
            Bindings.Update();
        }

        private void ExitEditMode()
        {
            _isEditing = false;
            _isMultiSelect = false;
            TrackListView.SelectionMode = ListViewSelectionMode.None;
            TrackListView.IsItemClickEnabled = true;
            TrackListView.CanReorderItems = false;
            TrackListView.AllowDrop = false;

            NormalCommandBar.Visibility = Visibility.Visible;
            EditCommandBar.Visibility = Visibility.Collapsed;
            Bindings.Update();
        }

        private async void SaveReorder()
        {
            var reordered = TrackListView.Items.OfType<PlaylistTrack>().ToList();
            ViewModel.Playlist.Tracks.Clear();
            ViewModel.Playlist.Tracks.AddRange(reordered);
            await App.Playlists.SaveReorderAsync(ViewModel.Playlist);
        }

        private async System.Threading.Tasks.Task ShowMessageAsync(string title, string content)
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = content,
                CloseButtonText = "确定"
            };
            await dialog.ShowAsync();
        }

        private void SetStatus(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                StatusText.Text = "";
                StatusBar.Visibility = Visibility.Collapsed;
            }
            else
            {
                StatusText.Text = text;
                StatusBar.Visibility = Visibility.Visible;
            }
        }

        private async void OnUploadToNeteaseClick(object sender, RoutedEventArgs e)
        {
            if (App.Netease == null || !App.Netease.IsLoggedIn)
            {
                await ShowMessageAsync("请先登录网易云", "上传歌单需要先登录网易云账号。");
                return;
            }

            // 防御：ViewModel / Tracks 可能为空。
            var vm = ViewModel;
            var tracks = vm != null && vm.Tracks != null
                ? vm.Tracks.ToList()
                : new List<PlaylistTrack>();
            var playlistName = vm != null ? (vm.Name ?? "") : "";

            if (tracks.Count == 0)
            {
                await ShowMessageAsync("无法上传", "当前歌单没有可上传的歌曲。");
                return;
            }

            var confirm = new ContentDialog
            {
                Title = "上传到网易云",
                Content = "将本地歌单「" + playlistName + "」上传到网易云？将按歌名匹配在线歌曲。",
                PrimaryButtonText = "上传",
                CloseButtonText = "取消"
            };
            if (await confirm.ShowAsync() != ContentDialogResult.Primary)
                return;

            UploadBtn.IsEnabled = false;
            try
            {
                SetStatus("正在创建云歌单…");
                long pid = await App.Netease.CreatePlaylistAsync(playlistName);
                if (pid <= 0)
                {
                    SetStatus(null);
                    await ShowMessageAsync("上传失败", "创建云歌单失败。");
                    return;
                }

                int total = tracks.Count;
                int matched = 0;
                int unmatched = 0;
                var ids = new List<long>();

                for (int i = 0; i < total; i++)
                {
                    var track = tracks[i];
                    SetStatus("匹配中 " + (i + 1) + "/" + total);

                    var title = track != null ? (track.Title ?? "") : "";
                    var artist = track != null ? (track.Artist ?? "") : "";
                    var query = title + (string.IsNullOrEmpty(artist) ? "" : " " + artist);

                    if (string.IsNullOrEmpty(query.Trim()))
                    {
                        unmatched++;
                        continue;
                    }

                    var hits = await App.Netease.SearchSongsAsync(query, 1);
                    if (hits != null && hits.Count > 0 && hits[0] != null && hits[0].OnlineId > 0)
                    {
                        ids.Add(hits[0].OnlineId);
                        matched++;
                    }
                    else
                    {
                        unmatched++;
                    }
                }

                if (ids.Count > 0)
                {
                    SetStatus("正在添加到云歌单…");
                    await App.Netease.AddTracksToPlaylistAsync(pid, ids);
                }
                else
                {
                    // 一首都没匹配上：删掉刚建的空歌单，别留孤儿空单。
                    await App.Netease.DeletePlaylistAsync(pid);
                }

                SetStatus(null);
                await ShowMessageAsync(
                    "上传完成",
                    "上传完成：匹配 " + matched + "/" + total + " 首，未匹配 " + unmatched + " 首。");
            }
            finally
            {
                SetStatus(null);
                UploadBtn.IsEnabled = true;
            }
        }
    }
}
