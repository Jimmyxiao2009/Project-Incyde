using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Incyde.Services;
using Incyde.Services.Online;

namespace Incyde.Views
{
    /// <summary>单曲评论页：根据传入的 songId 拉取热门评论并列出。</summary>
    public sealed partial class CommentsPage : Page
    {
        private readonly ObservableCollection<SongComment> _comments = new ObservableCollection<SongComment>();

        public CommentsPage()
        {
            this.InitializeComponent();
            CommentList.ItemsSource = _comments;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            long songId = e.Parameter is long ? (long)e.Parameter : 0;
            await LoadAsync(songId);
        }

        private async Task LoadAsync(long songId)
        {
            SetStatus("加载中…");
            _comments.Clear();
            try
            {
                var comments = await App.Netease.GetSongCommentsAsync(songId, 50);
                foreach (var c in comments) _comments.Add(c);
                SetStatus(_comments.Count == 0 ? "暂无评论" : null);
            }
            catch (Exception ex)
            {
                SetStatus("加载失败：" + ex.Message);
            }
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

        private void OnBackClick(object sender, RoutedEventArgs e)
        {
            if (Frame != null && Frame.CanGoBack) Frame.GoBack();
        }
    }
}
