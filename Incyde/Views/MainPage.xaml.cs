using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Core;
using Incyde.ViewModels;

namespace Incyde.Views
{
    public sealed partial class MainPage : Page
    {
        public PlayerViewModel PlayerVM => App.Player;

        public string AccountName =>
            App.CurrentAccount != null && !string.IsNullOrEmpty(App.CurrentAccount.Nickname)
                ? App.CurrentAccount.Nickname : "未登录";

        public string PlayPauseIcon => PlayerVM.IsPlaying ? "\xE769" : "\xE768";
        public string PlayModeIcon => PlayerVM.PlayModeGlyph;
        public double MiniPlayerProgress => PlayerVM.Progress * 100;

        // 对 CurrentTrack 子属性使用 null 安全取值，避免 x:Bind 编译代码在属性链中抛出 NullReference
        public string CurrentTrackTitle => PlayerVM.CurrentTrack?.Title ?? PlayerVM.CurrentTrack?.Name ?? "";
        public string CurrentTrackArtist => PlayerVM.CurrentTrack?.Artist ?? "";

        public Visibility MiniPlayerVisibility =>
            PlayerVM.CurrentTrack != null && !IsOnPlayerPage
                ? Visibility.Visible : Visibility.Collapsed;

        private bool IsOnPlayerPage =>
            ContentFrame.CurrentSourcePageType == typeof(PlayerPage);

        public Frame NavigationFrame => ContentFrame;

        public MainPage()
        {
            this.InitializeComponent();
            ContentFrame.Navigate(typeof(HomePage));
            ContentFrame.Navigated += (s, e) => Bindings.Update();
            PlayerVM.PropertyChanged += (s, e) => Bindings.Update();

            SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
        }

        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            if (NavSplitView.IsPaneOpen)
            {
                NavSplitView.IsPaneOpen = false;
                e.Handled = true;
                return;
            }
            if (ContentFrame.CanGoBack)
            {
                ContentFrame.GoBack();
                e.Handled = true;
            }
        }

        public void ToggleNavPane()
        {
            NavSplitView.IsPaneOpen = !NavSplitView.IsPaneOpen;
        }

        /// <summary>
        /// 从任意子页面切换侧边栏。封装各页 OnHamburgerClick 里重复的
        /// “拿到根 Frame 上的 MainPage 再 ToggleNavPane” 模板，避免 ~20 处副本各自维护。
        /// </summary>
        public static void ToggleNav()
        {
            var mainPage = (Window.Current.Content as Frame)?.Content as MainPage;
            mainPage?.ToggleNavPane();
        }

        /// <summary>
        /// 从任意子页（含被聚合页内嵌在 Pivot 小 Frame 里的子页）把主内容区导航到某页。
        /// 详情/登录等需占满全屏、要配合系统返回键的页，应走主 ContentFrame 而非内嵌小 Frame。
        /// </summary>
        public static void NavigateContent(Type page, object parameter = null)
        {
            var mainPage = (Window.Current.Content as Frame)?.Content as MainPage;
            if (mainPage == null) return;
            if (parameter == null) mainPage.ContentFrame.Navigate(page);
            else mainPage.ContentFrame.Navigate(page, parameter);
        }

        private void OnNavHome(object sender, RoutedEventArgs e)
        {
            NavSplitView.IsPaneOpen = false;
            ContentFrame.Navigate(typeof(HomePage));
        }

        private void OnNavLibrary(object sender, RoutedEventArgs e)
        {
            NavSplitView.IsPaneOpen = false;
            ContentFrame.Navigate(typeof(LibraryManagePage));
        }

        private void OnNavPlaylists(object sender, RoutedEventArgs e)
        {
            NavSplitView.IsPaneOpen = false;
            ContentFrame.Navigate(typeof(PlaylistHubPage));
        }

        private void OnNavOnline(object sender, RoutedEventArgs e)
        {
            NavSplitView.IsPaneOpen = false;
            ContentFrame.Navigate(typeof(OnlineSearchPage));
        }

        private void OnNavDiscover(object sender, RoutedEventArgs e)
        {
            NavSplitView.IsPaneOpen = false;
            ContentFrame.Navigate(typeof(DiscoverHubPage));
        }

        private void OnNavMine(object sender, RoutedEventArgs e)
        {
            NavSplitView.IsPaneOpen = false;
            ContentFrame.Navigate(typeof(MineHubPage));
        }

        private void OnNavSettings(object sender, RoutedEventArgs e)
        {
            NavSplitView.IsPaneOpen = false;
            ContentFrame.Navigate(typeof(SettingsPage));
        }

        private void OnMiniPlayerTapped(object sender, TappedRoutedEventArgs e)
        {
            ContentFrame.Navigate(typeof(PlayerPage));
        }

        private void OnControlTapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true;
        }
    }
}
