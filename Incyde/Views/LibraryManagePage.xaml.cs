using System;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Incyde.Models;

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
            if (lib == null) return;

            await App.Library.ScanLibraryAsync(lib);
            await App.Library.LoadMetadataAsync(lib);
        }

        private void OnRemoveClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var lib = btn?.Tag as Library;
            if (lib == null) return;

            App.Library.RemoveLibrary(lib);
            Libraries.Remove(lib);
        }
    }
}
