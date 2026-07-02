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
    public sealed partial class PlaylistDetailPage : Page
    {
        public PlaylistDetailViewModel ViewModel { get; } = new PlaylistDetailViewModel();

        private bool _isEditing;
        private bool _isMultiSelect;

        public bool IsEditing => _isEditing;

        public Visibility MultiSelectVisibility =>
            _isMultiSelect ? Visibility.Visible : Visibility.Collapsed;

        public PlaylistDetailPage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is Playlist pl)
                ViewModel.Load(pl);
        }

        private void OnBackClick(object sender, RoutedEventArgs e)
        {
            if (_isEditing || _isMultiSelect)
            {
                ExitEditMode();
                return;
            }
            if (Frame.CanGoBack)
                Frame.GoBack();
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            var mainPage = (Window.Current.Content as Frame)?.Content as MainPage;
            mainPage?.ToggleNavPane();
        }

        private void OnPlayAllClick(object sender, RoutedEventArgs e)
        {
            ViewModel.PlayAllCommand.Execute(null);
        }

        private void OnTrackClick(object sender, ItemClickEventArgs e)
        {
            if (_isMultiSelect || _isEditing) return;
            if (e.ClickedItem is PlaylistTrack track)
                ViewModel.PlayTrackCommand.Execute(track);
        }

        private void OnEditClick(object sender, RoutedEventArgs e)
        {
            EnterEditMode();
        }

        private void OnMultiSelectClick(object sender, RoutedEventArgs e)
        {
            EnterMultiSelectMode();
        }

        private void OnItemHolding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started && !_isMultiSelect && !_isEditing)
                EnterMultiSelectMode();
        }

        private void OnDeleteSelectedClick(object sender, RoutedEventArgs e)
        {
            var selected = TrackListView.SelectedItems.OfType<PlaylistTrack>().ToList();
            foreach (var track in selected)
                ViewModel.RemoveTrackCommand.Execute(track);
            ExitEditMode();
        }

        private void OnDoneClick(object sender, RoutedEventArgs e)
        {
            if (_isEditing)
                SaveReorder();
            ExitEditMode();
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isMultiSelect)
                SelectionCountText.Text = $"已选 {TrackListView.SelectedItems.Count} 项";
        }

        private void EnterEditMode()
        {
            _isEditing = true;
            _isMultiSelect = false;
            TrackListView.SelectionMode = ListViewSelectionMode.None;
            TrackListView.IsItemClickEnabled = false;
            TrackListView.CanReorderItems = true;
            TrackListView.AllowDrop = true;

            NormalCommandBar.Visibility = Visibility.Collapsed;
            EditCommandBar.Visibility = Visibility.Visible;
            DeleteBtn.Visibility = Visibility.Collapsed;
            Bindings.Update();
        }

        private void EnterMultiSelectMode()
        {
            _isMultiSelect = true;
            _isEditing = false;
            TrackListView.SelectionMode = ListViewSelectionMode.Multiple;
            TrackListView.IsItemClickEnabled = false;
            TrackListView.CanReorderItems = false;
            TrackListView.AllowDrop = false;

            NormalCommandBar.Visibility = Visibility.Collapsed;
            EditCommandBar.Visibility = Visibility.Visible;
            DeleteBtn.Visibility = Visibility.Visible;
            Bindings.Update();
        }

        private void ExitEditMode()
        {
            _isEditing = false;
            _isMultiSelect = false;
            TrackListView.SelectionMode = ListViewSelectionMode.None;
            TrackListView.IsItemClickEnabled = true;
            TrackListView.CanReorderItems = false;
            TrackListView.AllowDrop = false;

            NormalCommandBar.Visibility = Visibility.Visible;
            EditCommandBar.Visibility = Visibility.Collapsed;
            Bindings.Update();
        }

        private async void SaveReorder()
        {
            var reordered = TrackListView.Items.OfType<PlaylistTrack>().ToList();
            ViewModel.Playlist.Tracks.Clear();
            ViewModel.Playlist.Tracks.AddRange(reordered);
            await App.Playlists.SaveReorderAsync(ViewModel.Playlist);
        }
    }
}
