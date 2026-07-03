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
    public sealed partial class BrowserPage : Page
    {
        public BrowserViewModel ViewModel { get; } = new BrowserViewModel();

        public BrowserPage()
        {
            this.InitializeComponent();
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            // 直接绑定到 ObservableCollection：集合增删自动增量更新，
            // 列表项实现 INotifyPropertyChanged，封面/元数据就绪原地刷新。
            // 不再每次刷新都 new 一个 List 重赋 ItemsSource、重建整列、重置滚动与多选。
            ItemListView.ItemsSource = ViewModel.Items;
        }

        private void OnViewModelPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            Bindings.Update();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            ViewModel.Subscribe();
            if (e.Parameter is Library lib)
                ViewModel.NavigateToLibrary(lib);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            ViewModel.Unsubscribe();
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }

        private void OnBackClick(object sender, RoutedEventArgs e)
        {
            if (ViewModel.IsInFolder)
                ViewModel.GoBackCommand.Execute(null);
            else if (Frame.CanGoBack)
                Frame.GoBack();
        }

        private void OnItemClick(object sender, ItemClickEventArgs e)
        {
            if (ViewModel.IsMultiSelect) return;
            if (e.ClickedItem is LibraryItem item)
                ViewModel.ItemTappedCommand.Execute(item);
        }

        // 列表项进入视野时按需加载本地封面；滚出视野的项不再触发加载。
        // 这样内存只随实际查看的项增长，而非启动就给整库解码常驻。
        private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.InRecycleQueue) return;
            var item = args.Item as LibraryItem;
            if (item != null && item.CoverImage == null)
            {
                // 本地优先，本地没有再联网搜一次（带负缓存与节流），让缺封面的本地曲也能自动补全
                var ignored = App.CoverArt.EnsureCoverAsync(item);
            }
            // 进入视野时同步红心状态（本地/在线曲均可收藏）
            var af = args.Item as AudioFile;
            if (af != null)
                af.IsFav = App.Favorites.IsFavorite(af);
        }

        private void OnItemHolding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started && !ViewModel.IsMultiSelect)
            {
                ViewModel.IsMultiSelect = true;
                ItemListView.SelectionMode = ListViewSelectionMode.Multiple;
                ItemListView.IsItemClickEnabled = false;
            }
        }

        private void OnExitMultiSelect(object sender, RoutedEventArgs e)
        {
            ViewModel.IsMultiSelect = false;
            ItemListView.SelectionMode = ListViewSelectionMode.None;
            ItemListView.IsItemClickEnabled = true;
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ViewModel.IsMultiSelect)
                SelectionCountText.Text = $"已选 {ItemListView.SelectedItems.Count} 项";
        }

        private void OnSelectAll(object sender, RoutedEventArgs e)
        {
            ItemListView.SelectAll();
        }

        private void OnPlaySelected(object sender, RoutedEventArgs e)
        {
            var selected = GetSelectedFiles();
            _ = ViewModel.PlaySelectedAsync(selected);
            ItemListView.SelectionMode = ListViewSelectionMode.None;
            ItemListView.IsItemClickEnabled = true;
        }

        private async void OnAddSelectedToPlaylist(object sender, RoutedEventArgs e)
        {
            var selected = GetSelectedFiles();
            if (selected.Count == 0) return;

            var playlists = App.Playlists.Playlists;
            var items = playlists.Select(p => p.Name).ToList();
            items.Add("+ 新建播放列表");

            var dialog = new ContentDialog
            {
                Title = "添加到播放列表",
                CloseButtonText = "取消"
            };
            int selectedIndex = -1;
            var listView = new ListView { ItemsSource = items, IsItemClickEnabled = true };
            listView.ItemClick += (s, args) =>
            {
                selectedIndex = items.IndexOf(args.ClickedItem as string);
                dialog.Hide();
            };
            dialog.Content = listView;
            await dialog.ShowAsync();

            if (selectedIndex >= 0)
            {
                if (selectedIndex == playlists.Count)
                {
                    var nameDialog = new ContentDialog
                    {
                        Title = "新建播放列表",
                        PrimaryButtonText = "创建",
                        CloseButtonText = "取消"
                    };
                    var nameBox = new TextBox { PlaceholderText = "名称" };
                    nameDialog.Content = nameBox;
                    var result = await nameDialog.ShowAsync();
                    if (result == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
                    {
                        var newPl = await App.Playlists.CreateAsync(nameBox.Text);
                        await ViewModel.AddSelectedToPlaylistAsync(selected, newPl);
                    }
                }
                else
                {
                    await ViewModel.AddSelectedToPlaylistAsync(selected, playlists[selectedIndex]);
                }
            }

            ItemListView.SelectionMode = ListViewSelectionMode.None;
            ItemListView.IsItemClickEnabled = true;
        }

        private void OnSearchClick(object sender, RoutedEventArgs e)
        {
            ViewModel.ToggleSearchCommand.Execute(null);
            if (ViewModel.IsSearching)
                SearchBox.Focus(FocusState.Programmatic);
        }

        private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
                ViewModel.SearchQuery = sender.Text;
        }

        // 列表内每行的收藏(红心)按钮：本地/在线曲均可收藏。Button 自身吞掉点击，不会触发整行播放。
        private async void OnFavClick(object sender, RoutedEventArgs e)
        {
            var song = (sender as FrameworkElement)?.DataContext as AudioFile;
            if (song == null) return;
            song.IsFav = await App.Favorites.ToggleAsync(song);
        }

        private List<AudioFile> GetSelectedFiles()
        {
            var result = new List<AudioFile>();
            foreach (var item in ItemListView.SelectedItems)
            {
                if (item is AudioFile file)
                    result.Add(file);
                else if (item is AudioFolder folder)
                    result.AddRange(folder.Files);
            }
            return result;
        }
    }
}
