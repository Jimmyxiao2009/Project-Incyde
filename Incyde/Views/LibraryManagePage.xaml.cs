using System;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Incyde.Models;
using Incyde.ViewModels;

namespace Incyde.Views
{
    public sealed partial class LibraryManagePage : Page
    {
        public ObservableCollection<Library> Libraries { get; } = new ObservableCollection<Library>();

        public LibraryManagePage()
        {
            this.InitializeComponent();
            foreach (var lib in App.Library.Libraries)
                Libraries.Add(lib);
            // 统一本地与下载：把"下载"作为一个虚拟库入口，点击进入曲库浏览已下载曲目
            Libraries.Add(new Library
            {
                Name = "下载",
                RootPath = "已下载的歌曲",
                AccessToken = BrowserViewModel.DownloadsToken
            });
        }

        private void OnBackClick(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack)
                Frame.GoBack();
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }

        private async void OnAddLibraryClick(object sender, RoutedEventArgs e)
        {
            var picker = new FolderPicker();
            picker.SuggestedStartLocation = PickerLocationId.MusicLibrary;
            picker.FileTypeFilter.Add("*");
            var folder = await picker.PickSingleFolderAsync();
            if (folder == null) return;

            var library = await App.Library.AddLibraryAsync(folder);
            Libraries.Add(library);
        }

        private void OnBrowseAllClick(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(BrowserPage));
        }

        private void OnLibraryClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is Library lib)
                Frame.Navigate(typeof(BrowserPage), lib);
        }

        private async void OnRescanClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var lib = btn?.Tag as Library;
            // "下载"是虚拟库，没有真实文件夹/token，不支持重新扫描或移除
            if (lib == null || lib.AccessToken == BrowserViewModel.DownloadsToken) return;

            await App.Library.ScanLibraryAsync(lib);
            await App.Library.LoadMetadataAsync(lib);
        }

        private void OnRemoveClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var lib = btn?.Tag as Library;
            // "下载"是虚拟库，没有真实文件夹/token，不支持重新扫描或移除
            if (lib == null || lib.AccessToken == BrowserViewModel.DownloadsToken) return;

            App.Library.RemoveLibrary(lib);
            Libraries.Remove(lib);
        }
    }
}
