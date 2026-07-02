using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Incyde.Models;
using Incyde.Services;
using Incyde.ViewModels;

namespace Incyde.Views
{
    public sealed partial class PlayerPage : Page
    {
        public PlayerViewModel ViewModel => App.Player;

        public string PlayPauseGlyph => ViewModel.IsPlaying ? "\xE769" : "\xE768";
        public string PlayModeGlyph => ViewModel.PlayModeGlyph;
        public double ProgressPercent => ViewModel.Progress * 100;
        public string CurrentLyricText =>
            ViewModel.Lyrics != null && ViewModel.CurrentLyricIndex >= 0
                ? ViewModel.Lyrics.ElementAtOrDefault(ViewModel.CurrentLyricIndex)?.Text ?? ""
                : "";

        public Visibility SleepTimerVisibility =>
            ViewModel.IsSleepTimerActive ? Visibility.Visible : Visibility.Collapsed;

        public string SleepTimerDisplayText =>
            ViewModel.SleepTimerText != null ? $"定时关闭: {ViewModel.SleepTimerText}" : "";

        public Visibility LyricPreviewVisibility =>
            _showLyrics ? Visibility.Collapsed : Visibility.Visible;

        private bool _isSeeking;
        private bool _showLyrics;

        private static readonly System.Net.Http.HttpClient SharedHttp = new System.Net.Http.HttpClient();

        public PlayerPage()
        {
            this.InitializeComponent();
            ViewModel.PropertyChanged += (s, e) =>
            {
                Bindings.Update();
                if (e.PropertyName == nameof(ViewModel.CurrentLyricIndex) && _showLyrics)
                    ScrollToCurrentLyric();
            };
        }

        private void OnSliderChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_isSeeking) return;
            var diff = Math.Abs(e.NewValue - ProgressPercent);
            if (diff > 1.0)
            {
                _isSeeking = true;
                ViewModel.SeekCommand.Execute(e.NewValue / 100.0);
                _isSeeking = false;
            }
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

        private void OnSleepTimerClick(object sender, RoutedEventArgs e)
        {
            SleepTimerOverlay.Visibility = Visibility.Visible;
        }

        private void OnOverlayTapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            SleepTimerOverlay.Visibility = Visibility.Collapsed;
        }

        private void SetTimerAndClose(int minutes)
        {
            ViewModel.SetSleepTimerCommand.Execute(minutes);
            SleepTimerOverlay.Visibility = Visibility.Collapsed;
        }

        private void OnTimer15Click(object sender, RoutedEventArgs e) => SetTimerAndClose(15);
        private void OnTimer30Click(object sender, RoutedEventArgs e) => SetTimerAndClose(30);
        private void OnTimer45Click(object sender, RoutedEventArgs e) => SetTimerAndClose(45);
        private void OnTimer60Click(object sender, RoutedEventArgs e) => SetTimerAndClose(60);

        private void OnCustomTimerClick(object sender, RoutedEventArgs e)
        {
            int minutes;
            if (int.TryParse(CustomMinutesBox.Text, out minutes) && minutes > 0)
                SetTimerAndClose(minutes);
        }

        private void OnCancelTimerClick(object sender, RoutedEventArgs e)
        {
            ViewModel.CancelSleepTimerCommand.Execute(null);
            SleepTimerOverlay.Visibility = Visibility.Collapsed;
        }

        private void OnQueueClick(object sender, RoutedEventArgs e)
        {
            var queue = App.Playback.Queue;
            QueueListView.ItemsSource = queue;
            QueueCountRun.Text = $"({queue.Count})";
            QueueOverlay.Visibility = Visibility.Visible;
        }

        private void OnQueueOverlayTapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            QueueOverlay.Visibility = Visibility.Collapsed;
        }

        private void OnQueueItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is AudioFile file)
            {
                var index = App.Playback.Queue.IndexOf(file);
                if (index >= 0)
                    _ = App.Playback.PlayQueueAsync(App.Playback.Queue, index);
            }
            QueueOverlay.Visibility = Visibility.Collapsed;
        }

        private async void OnSaveQueueAsPlaylist(object sender, RoutedEventArgs e)
        {
            var queue = App.Playback.Queue;
            if (queue.Count == 0) return;

            QueueOverlay.Visibility = Visibility.Collapsed;

            var dialog = new ContentDialog
            {
                Title = "存为播放列表",
                PrimaryButtonText = "保存",
                CloseButtonText = "取消"
            };
            var nameBox = new TextBox { PlaceholderText = "播放列表名称" };
            dialog.Content = nameBox;
            var result = await dialog.ShowAsync();

            if (result == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
            {
                var playlist = await App.Playlists.CreateAsync(nameBox.Text);
                var audioFiles = queue.ToList();
                await App.Playlists.AddTracksAsync(playlist, audioFiles);
            }
        }

        private async void OnAddToPlaylistClick(object sender, RoutedEventArgs e)
        {
            if (ViewModel.CurrentTrack == null) return;

            var playlists = App.Playlists.Playlists;
            var items = playlists.Select(p => p.Name).ToList();
            items.Add("+ 新建播放列表");

            var dialog = new ContentDialog
            {
                Title = "添加到播放列表",
                CloseButtonText = "取消"
            };

            int selectedIndex = -1;
            var listView = new ListView
            {
                ItemsSource = items,
                SelectionMode = ListViewSelectionMode.Single
            };
            listView.ItemClick += (s, args) =>
            {
                selectedIndex = items.IndexOf(args.ClickedItem as string);
                dialog.Hide();
            };
            listView.IsItemClickEnabled = true;
            dialog.Content = listView;
            await dialog.ShowAsync();

            if (selectedIndex < 0) return;

            if (selectedIndex == playlists.Count)
            {
                var nameDialog = new ContentDialog
                {
                    Title = "新建播放列表",
                    PrimaryButtonText = "创建",
                    CloseButtonText = "取消"
                };
                var nameBox = new TextBox { PlaceholderText = "播放列表名称" };
                nameDialog.Content = nameBox;
                var result = await nameDialog.ShowAsync();
                if (result == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
                {
                    var newPl = await App.Playlists.CreateAsync(nameBox.Text);
                    await App.Playlists.AddTrackAsync(newPl, ViewModel.CurrentTrack);
                }
            }
            else
            {
                await App.Playlists.AddTrackAsync(playlists[selectedIndex], ViewModel.CurrentTrack);
            }
        }

        private void OnCoverAreaTapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            _showLyrics = !_showLyrics;
            if (_showLyrics)
            {
                CoverView.Visibility = Visibility.Collapsed;
                LyricsView.Visibility = Visibility.Visible;
                ScrollToCurrentLyric();
            }
            else
            {
                CoverView.Visibility = Visibility.Visible;
                LyricsView.Visibility = Visibility.Collapsed;
            }
            Bindings.Update();
        }

        private void OnLyricLineClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is Services.LyricLine line && ViewModel.Lyrics != null)
            {
                var index = ViewModel.Lyrics.IndexOf(line);
                if (index >= 0)
                {
                    var ratio = line.Time.TotalSeconds / ViewModel.Duration.TotalSeconds;
                    ViewModel.SeekCommand.Execute(ratio);
                }
            }
        }

        private void ScrollToCurrentLyric()
        {
            if (ViewModel.Lyrics == null || ViewModel.CurrentLyricIndex < 0) return;
            var item = ViewModel.Lyrics.ElementAtOrDefault(ViewModel.CurrentLyricIndex);
            if (item != null)
                LyricsView.ScrollIntoView(item, ScrollIntoViewAlignment.Leading);
        }

        private async void OnSwitchSourceClick(object sender, RoutedEventArgs e)
        {
            if (ViewModel.CurrentTrack == null) return;

            var sources = new List<string> { "网易云音乐", "QQ音乐", "MusicBrainz" };
            var dialog = new ContentDialog
            {
                Title = "切换来源",
                CloseButtonText = "取消"
            };

            int selectedIndex = -1;
            var listView = new ListView { ItemsSource = sources, IsItemClickEnabled = true };
            listView.ItemClick += (s, args) =>
            {
                selectedIndex = sources.IndexOf(args.ClickedItem as string);
                dialog.Hide();
            };
            dialog.Content = listView;
            await dialog.ShowAsync();

            if (selectedIndex < 0) return;

            var track = ViewModel.CurrentTrack;
            var title = track.Title ?? track.Name;
            var artist = track.Artist ?? "";
            Services.Online.OnlineMatchResult result = null;

            switch (selectedIndex)
            {
                case 0:
                    result = await new Services.Online.NetEaseService().SearchAsync(title, artist);
                    break;
                case 1:
                    result = await new Services.Online.QQMusicService().SearchAsync(title, artist);
                    break;
                case 2:
                    result = await new Services.Online.MusicBrainzService().SearchAsync(title, artist);
                    break;
            }

            if (result != null)
            {
                if (!string.IsNullOrEmpty(result.Title)) track.Title = result.Title;
                if (!string.IsNullOrEmpty(result.Artist)) track.Artist = result.Artist;
                if (!string.IsNullOrEmpty(result.Album)) track.Album = result.Album;

                if (!string.IsNullOrEmpty(result.CoverUrl))
                {
                    try
                    {
                        var bytes = await SharedHttp.GetByteArrayAsync(new Uri(result.CoverUrl));
                        if (bytes != null && bytes.Length > 0)
                        {
                            var bmp = new Windows.UI.Xaml.Media.Imaging.BitmapImage();
                            using (var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream())
                            {
                                await stream.WriteAsync(bytes.AsBuffer());
                                stream.Seek(0);
                                await bmp.SetSourceAsync(stream);
                            }
                            track.CoverImage = bmp;
                        }
                    }
                    catch { }
                }

                ViewModel.NotifyPropertyChanged(nameof(ViewModel.Cover));
                ViewModel.NotifyPropertyChanged(nameof(ViewModel.CurrentTrack));
                Bindings.Update();
            }
        }
    }
}
