using System;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Incyde.Views
{
    /// <summary>
    /// "我的"聚合页：用 Pivot 合并 收藏 / 下载。整页缓存，子页只创建一次（事件订阅不累积）。
    /// 子页传入参数 "embedded"，由子页隐藏自己的汉堡按钮。
    /// </summary>
    public sealed partial class MineHubPage : Page
    {
        public MineHubPage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            NavigateCurrent();
        }

        private void OnPivotChanged(object sender, SelectionChangedEventArgs e)
        {
            NavigateCurrent();
        }

        private void NavigateCurrent()
        {
            switch (HubPivot.SelectedIndex)
            {
                case 0: EnsureNavigated(FavoritesFrame, typeof(FavoritesPage)); break;
                case 1: EnsureNavigated(DownloadsFrame, typeof(DownloadsPage)); break;
            }
        }

        private static void EnsureNavigated(Frame frame, Type page)
        {
            if (frame.Content == null || frame.Content.GetType() != page)
                frame.Navigate(page, "embedded");
        }

        private void OnHamburgerClick(object sender, Windows.UI.Xaml.RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }
    }
}
