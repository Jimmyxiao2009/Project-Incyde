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
            ContentFrame.Navigate(typeof(PlaylistListPage));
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
