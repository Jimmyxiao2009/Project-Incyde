using System;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Incyde.Models;
using Incyde.ViewModels;

namespace Incyde.Views
{
    public sealed partial class PlaylistListPage : Page
    {
        public PlaylistViewModel ViewModel { get; } = new PlaylistViewModel();

        public Visibility EmptyVisibility =>
            ViewModel.Playlists.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        public PlaylistListPage()
        {
            this.InitializeComponent();
            ViewModel.Playlists.CollectionChanged += (s, e) => Bindings.Update();
        }

        private void OnBackClick(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack)
                Frame.GoBack();
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            var mainPage = (Window.Current.Content as Frame)?.Content as MainPage;
            mainPage?.ToggleNavPane();
        }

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

        private void OnPlaylistClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is Playlist pl)
                Frame.Navigate(typeof(PlaylistDetailPage), pl);
        }

        private void OnDeleteClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var pl = btn?.Tag as Playlist;
            if (pl != null)
                ViewModel.DeleteCommand.Execute(pl);
        }
    }
}
