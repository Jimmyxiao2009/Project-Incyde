using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Incyde.Models;

namespace Incyde.Views
{
    /// <summary>发现页：登录后先列用户歌单，再列推荐歌单（匿名也可用）。点歌单进详情。</summary>
    public sealed partial class DiscoverPage : Page
    {
        private readonly ObservableCollection<OnlinePlaylist> _items = new ObservableCollection<OnlinePlaylist>();
        private bool _loaded;

        public DiscoverPage()
        {
            this.InitializeComponent();
            PlaylistGrid.ItemsSource = _items;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if ((e.Parameter as string) == "embedded")
                HamburgerButton.Visibility = Visibility.Collapsed; // 内嵌进"发现"聚合页时隐藏自身汉堡
            if (!_loaded)
            {
                _loaded = true;
                await LoadAsync();
            }
        }

        private async Task LoadAsync()
        {
            SetStatus("加载中…");
            _items.Clear();
            try
            {
                // 登录后先放用户自己的歌单
                if (App.Netease.IsLoggedIn)
                {
                    try
                    {
                        var acc = App.CurrentAccount ?? await App.Netease.GetLoginStatusAsync();
                        App.CurrentAccount = acc;
                        if (acc != null)
                        {
                            var mine = await App.Netease.GetUserPlaylistsAsync(acc.Uid);
                            foreach (var p in mine) _items.Add(p);
                        }
                    }
                    catch { }
                }

                // 排行榜（匿名可用）
                try
                {
                    var tops = await App.Netease.GetToplistsAsync();
                    foreach (var p in tops) _items.Add(p);
                }
                catch { }

                var rec = await App.Netease.GetPersonalizedAsync(30);
                foreach (var p in rec) _items.Add(p);

                SetStatus(_items.Count == 0 ? "暂时没有内容（可联网后刷新）" : null);
            }
            catch (Exception ex)
            {
                SetStatus("加载失败：" + ex.Message);
            }
        }

        private void OnItemClick(object sender, ItemClickEventArgs e)
        {
            var pl = e.ClickedItem as OnlinePlaylist;
            if (pl == null || pl.Id <= 0) return;
            // 走主内容区导航：内嵌时 this.Frame 是 Pivot 内的小 Frame，详情页需占满全屏并配合返回键
            MainPage.NavigateContent(typeof(OnlinePlaylistDetailPage), pl.Id);
        }

        private async void OnRefreshClick(object sender, RoutedEventArgs e)
        {
            await LoadAsync();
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
