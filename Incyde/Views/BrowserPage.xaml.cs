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
            ViewModel.PropertyChanged += (s, e) => Bindings.Update();
            ViewModel.ItemsRefreshed += (s, e) => UpdateListView();
            UpdateListView();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is Library lib)
                ViewModel.NavigateToLibrary(lib);
        }

        private void UpdateListView()
        {
            ItemListView.ItemsSource = new List<LibraryItem>(ViewModel.Items);
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            // 在父级 MainPage 中切换导航面板
            var mainPage = (Window.Current.Content as Frame)?.Content as MainPage;
            mainPage?.ToggleNavPane();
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
