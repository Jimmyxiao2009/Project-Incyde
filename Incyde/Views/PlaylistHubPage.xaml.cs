using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Incyde.Models;
using Incyde.ViewModels;

namespace Incyde.Views
{
    /// <summary>歌单中心：合并本地歌单（本地 Tab）与网易云"我的"歌单（在线 Tab）。</summary>
    public sealed partial class PlaylistHubPage : Page
    {
        public PlaylistViewModel ViewModel { get; } = new PlaylistViewModel();

        public Visibility LocalEmptyVisibility =>
            ViewModel.Playlists.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        private readonly ObservableCollection<OnlinePlaylist> _onlineItems = new ObservableCollection<OnlinePlaylist>();
        private bool _onlineLoaded;
        private int _lastDeleteTick;

        public PlaylistHubPage()
        {
            this.InitializeComponent();
            ViewModel.Playlists.CollectionChanged += (s, e) => Bindings.Update();
            OnlineGrid.ItemsSource = _onlineItems;
        }

        // ===== Shared =====

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }

        private async void OnPivotSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Lazy-load the online tab the first time it becomes selected.
            if (HubPivot != null && HubPivot.SelectedIndex == 1 && !_onlineLoaded)
            {
                _onlineLoaded = true;
                await LoadOnlineAsync();
            }
        }

        // ===== Local tab =====

        private async void OnCreateClick(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog
            {
                Title = "新建播放列表",
                PrimaryButtonText = "创建",
                CloseButtonText = "取消"
            };
            var nameBox = new TextBox { PlaceholderText = "名称" };
            dialog.Content = nameBox;
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
            {
                ViewModel.CreateCommand.Execute(nameBox.Text);
            }
        }

        private void OnLocalPlaylistClick(object sender, ItemClickEventArgs e)
        {
            var pl = e.ClickedItem as Playlist;
            if (pl != null)
                Frame.Navigate(typeof(PlaylistDetailPage), pl);
        }

        private void OnDeleteLocalClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var pl = btn?.Tag as Playlist;
            if (pl != null)
                ViewModel.DeleteCommand.Execute(pl);
        }

        // ===== Online tab =====

        private async Task LoadOnlineAsync()
        {
            _onlineItems.Clear();

            if (App.Netease == null || !App.Netease.IsLoggedIn)
            {
                SetStatus(null);
                if (LoginPanel != null) LoginPanel.Visibility = Visibility.Visible;
                return;
            }
            if (LoginPanel != null) LoginPanel.Visibility = Visibility.Collapsed;

            SetStatus("加载中…");
            try
            {
                var acc = App.CurrentAccount ?? await App.Netease.GetLoginStatusAsync();
                App.CurrentAccount = acc;
                if (acc == null)
                {
                    SetStatus(null);
                    if (LoginPanel != null) LoginPanel.Visibility = Visibility.Visible;
                    return;
                }

                var mine = await App.Netease.GetUserPlaylistsAsync(acc.Uid);
                if (mine != null)
                {
                    foreach (var p in mine)
                        _onlineItems.Add(p);
                }

                SetStatus(_onlineItems.Count == 0 ? "暂时没有歌单" : null);
            }
            catch (Exception ex)
            {
                SetStatus("加载失败：" + ex.Message);
            }
        }

        private void OnOnlineItemClick(object sender, ItemClickEventArgs e)
        {
            // 刚点过删除按钮(600ms 内)就别把这次点击当成进入详情，避免删除后误导航。
            // 用时间窗口而非粘滞布尔，避免标志被置位却无 ItemClick 消费、吞掉下一次正常点击。
            if (Environment.TickCount - _lastDeleteTick < 600) return;
            var pl = e.ClickedItem as OnlinePlaylist;
            if (pl == null || pl.Id <= 0) return;
            Frame.Navigate(typeof(OnlinePlaylistDetailPage), pl.Id);
        }

        private async void OnCreateOnlineClick(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog
            {
                Title = "新建云歌单",
                PrimaryButtonText = "创建",
                CloseButtonText = "取消"
            };
            var nameBox = new TextBox { PlaceholderText = "歌单名称" };
            dialog.Content = nameBox;
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(nameBox.Text))
                return;

            long pid = await App.Netease.CreatePlaylistAsync(nameBox.Text);
            if (pid > 0)
            {
                _onlineLoaded = true;
                await LoadOnlineAsync();
            }
            else
            {
                SetStatus("创建失败");
            }
        }

        private async void OnDeleteOnlineClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var pl = btn?.Tag as OnlinePlaylist;
            if (pl == null || pl.Id <= 0) return;
            // 记录删除点击时刻；若 ItemClick 也冒泡上来，会在 600ms 窗口内被忽略。
            _lastDeleteTick = Environment.TickCount;

            var dialog = new ContentDialog
            {
                Title = "删除歌单",
                Content = "删除歌单「" + pl.Name + "」？",
                PrimaryButtonText = "删除",
                CloseButtonText = "取消"
            };
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary) return;

            bool ok = await App.Netease.DeletePlaylistAsync(pl.Id);
            if (ok)
                _onlineItems.Remove(pl);
            else
                SetStatus("删除失败");
        }

        private async void OnRefreshOnlineClick(object sender, RoutedEventArgs e)
        {
            _onlineLoaded = true;
            await LoadOnlineAsync();
        }

        private void OnGoLoginClick(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(LoginPage));
        }

        private void SetStatus(string text)
        {
            if (StatusText == null) return;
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
    }
}
