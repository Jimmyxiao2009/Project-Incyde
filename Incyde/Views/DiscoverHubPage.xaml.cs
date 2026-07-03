using System;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Incyde.Views
{
    /// <summary>
    /// "发现"聚合页：用 Pivot 把 发现 / 每日推荐 / 私人FM 三页合并，按选中懒加载内嵌子页。
    /// NavigationCacheMode=Required：整页缓存，子页只创建一次，避免重复订阅服务事件 / 重复联网。
    /// 子页传入参数 "embedded"，由子页隐藏自己的汉堡按钮（汉堡由本聚合页统一提供）。
    /// </summary>
    public sealed partial class DiscoverHubPage : Page
    {
        public DiscoverHubPage()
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
                case 0: EnsureNavigated(DiscoverFrame, typeof(DiscoverPage)); break;
                case 1: EnsureNavigated(DailyFrame, typeof(DailyRecommendPage)); break;
                case 2: EnsureNavigated(FmFrame, typeof(PrivateFmPage)); break;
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
