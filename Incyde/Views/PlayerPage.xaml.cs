using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Media;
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

        private static readonly double[] SpeedRates = { 1.0, 1.25, 1.5, 2.0 };
        private int _lyricOffsetMs;
        private DataTransferManager _dataTransferManager;

        public PlayerPage()
        {
            this.InitializeComponent();
        }

        // App.Player 是常驻单例。订阅必须随页面导航成对解除，
        // 否则每次进出播放页都会泄漏一个 PlayerPage，且在播放时（位置每秒变 ~4 次）
        // 持续执行 Bindings.Update，越积越多。
        private void OnViewModelPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            Bindings.Update();
            if (e.PropertyName == nameof(ViewModel.CurrentLyricIndex) && _showLyrics)
            {
                ScrollToCurrentLyric();
                UpdateWordHighlight();
            }
            if (e.PropertyName == nameof(ViewModel.Position) && _showLyrics)
                UpdateWordHighlight();
            if (e.PropertyName == nameof(ViewModel.CurrentTrack))
            {
                UpdateFavButton();
                UpdateOnlineButtons();
                // 切歌后 VM 已按新曲载入其偏移，页面镜像与标签必须跟着重读，否则显示旧值且下次 +/- 会基于错值。
                _lyricOffsetMs = ViewModel.LyricOffsetMs;
                UpdateLyricOffsetText();
            }
        }

        private void UpdateOnlineButtons()
        {
            var track = ViewModel.CurrentTrack;
            bool online = track != null && track.IsOnline && track.OnlineId > 0;
            var vis = online ? Visibility.Visible : Visibility.Collapsed;
            CommentsButton.Visibility = vis;
            SimilarButton.Visibility = vis;
        }

        private void UpdateFavButton()
        {
            var track = ViewModel.CurrentTrack;
            bool fav = track != null && App.Favorites.IsFavorite(track); // 在线/本地均可收藏
            FavButton.Content = fav ? "\xEB52" : "\xEB51";
        }

        private async void OnFavoriteClick(object sender, RoutedEventArgs e)
        {
            var track = ViewModel.CurrentTrack;
            if (track == null) return;
            track.IsFav = await App.Favorites.ToggleAsync(track);
            UpdateFavButton();
        }

        private async void OnDownloadCurrentClick(object sender, RoutedEventArgs e)
        {
            var track = ViewModel.CurrentTrack;
            if (track == null || !track.IsOnline) return;
            await App.Downloads.DownloadSongAsync(track, null);
        }

        protected override void OnNavigatedTo(Windows.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;

            // Volume slider reflects persisted volume (0..1 -> 0..100).
            VolumeSlider.Value = App.Playback.Volume * 100.0;
            UpdateSpeedButton();
            _lyricOffsetMs = ViewModel.LyricOffsetMs;
            UpdateLyricOffsetText();

            // Share UI registration is per-view; register on navigate-in, unregister on out.
            _dataTransferManager = DataTransferManager.GetForCurrentView();
            _dataTransferManager.DataRequested += OnDataRequested;

            Bindings.Update();
            UpdateFavButton();
            UpdateOnlineButtons();
        }

        protected override void OnNavigatedFrom(Windows.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            if (_dataTransferManager != null)
            {
                _dataTransferManager.DataRequested -= OnDataRequested;
                _dataTransferManager = null;
            }
        }

        // ---- Volume ----
        private void OnVolumeChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            App.Playback.Volume = e.NewValue / 100.0;
        }

        // ---- Playback speed (cycles through preset rates) ----
        private void OnSpeedClick(object sender, RoutedEventArgs e)
        {
            double current = App.Playback.PlaybackRate;
            int idx = Array.IndexOf(SpeedRates, current);
            int next = (idx + 1) % SpeedRates.Length;
            App.Playback.PlaybackRate = SpeedRates[next];
            UpdateSpeedButton();
        }

        private void UpdateSpeedButton()
        {
            double rate = App.Playback.PlaybackRate;
            SpeedButton.Content = rate.ToString("0.0#") + "x";
        }

        // ---- Share ----
        private void OnShareClick(object sender, RoutedEventArgs e)
        {
            if (ViewModel.CurrentTrack == null) return;
            DataTransferManager.ShowShareUI();
        }

        private void OnDataRequested(DataTransferManager sender, DataRequestedEventArgs args)
        {
            var track = ViewModel.CurrentTrack;
            if (track == null)
            {
                args.Request.FailWithDisplayText("没有正在播放的歌曲");
                return;
            }

            var title = track.Title ?? track.Name ?? "歌曲";
            var artist = track.Artist ?? "";
            var request = args.Request;
            request.Data.Properties.Title = title;

            var text = string.IsNullOrEmpty(artist) ? title : (title + " - " + artist);
            if (track.IsOnline && track.OnlineId > 0)
                text += "\nhttps://music.163.com/song?id=" + track.OnlineId;

            request.Data.Properties.Description = text;
            request.Data.SetText(text);
        }

        // ---- Comments / Similar (online only) ----
        private void OnCommentsClick(object sender, RoutedEventArgs e)
        {
            var track = ViewModel.CurrentTrack;
            if (track == null || !track.IsOnline || track.OnlineId <= 0) return;
            Frame.Navigate(typeof(CommentsPage), track.OnlineId);
        }

        private void OnSimilarClick(object sender, RoutedEventArgs e)
        {
            var track = ViewModel.CurrentTrack;
            if (track == null || !track.IsOnline || track.OnlineId <= 0) return;
            Frame.Navigate(typeof(OnlineSongsPage), "simi:" + track.OnlineId);
        }

        // ---- Lyric offset ----
        private void OnLyricOffsetMinusClick(object sender, RoutedEventArgs e)
        {
            ViewModel.AdjustLyricOffset(-200);
            _lyricOffsetMs = ViewModel.LyricOffsetMs; // 以 VM 为唯一真值，避免镜像漂移
            UpdateLyricOffsetText();
        }

        private void OnLyricOffsetPlusClick(object sender, RoutedEventArgs e)
        {
            ViewModel.AdjustLyricOffset(200);
            _lyricOffsetMs = ViewModel.LyricOffsetMs;
            UpdateLyricOffsetText();
        }

        private void UpdateLyricOffsetText()
        {
            LyricOffsetText.Text = (_lyricOffsetMs > 0 ? "+" : "") + _lyricOffsetMs + "ms";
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
            MainPage.ToggleNav();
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
                LyricOffsetPanel.Visibility = Visibility.Visible;
                ScrollToCurrentLyric();
                UpdateWordHighlight();
            }
            else
            {
                CoverView.Visibility = Visibility.Visible;
                LyricsView.Visibility = Visibility.Collapsed;
                LyricOffsetPanel.Visibility = Visibility.Collapsed;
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

        // Tracks the lyric line whose TextBlock we replaced with per-word <Run> inlines,
        // so we can restore plain single-color text when the current line moves on.
        private Services.LyricLine _wordHighlightLine;
        // 上次应用的“已唱词数”边界；未变则跳过重建（Position 每秒约 4 次，省分配与重排）。
        private int _lastWordBoundary = -1;
        // 画刷只建一次，避免每个 tick 都 new SolidColorBrush。
        private Brush _sungBrush;
        private Brush _unsungBrush;

        private void EnsureLyricBrushes()
        {
            if (_sungBrush != null && _unsungBrush != null) return;
            object accent;
            if (Application.Current.Resources.TryGetValue("SystemControlForegroundAccentBrush", out accent) && accent is Brush)
                _sungBrush = (Brush)accent;
            else
                _sungBrush = new SolidColorBrush(Colors.DeepSkyBlue);
            _unsungBrush = new SolidColorBrush(Colors.Gray);
        }

        // Word-by-word highlight for the CURRENT lyric line.
        // 仅当“已唱词数”边界变化时才重建当前行的 Inlines；其它行靠 x:Bind(OneWay) 自行渲染，
        // 容器被回收复用到别的行时 OneWay 会重置 Text、自动清掉残留的多色 Run。
        private void UpdateWordHighlight()
        {
            if (!_showLyrics) return;
            var lyrics = ViewModel.Lyrics;

            // 当前行变了：把上一行恢复成纯文本（若其容器仍在），并清空边界缓存。
            if (_wordHighlightLine != null &&
                (lyrics == null || ViewModel.CurrentLyricIndex < 0 ||
                 lyrics.ElementAtOrDefault(ViewModel.CurrentLyricIndex) != _wordHighlightLine))
            {
                RestorePlainLine(_wordHighlightLine);
                _wordHighlightLine = null;
                _lastWordBoundary = -1;
            }

            if (lyrics == null) return;
            int idx = ViewModel.CurrentLyricIndex;
            if (idx < 0 || idx >= lyrics.Count) return;

            var line = lyrics[idx];
            if (line == null || !line.HasWords || line.Words == null || line.Words.Count == 0)
                return;

            // 已唱词数（词按时间升序）。边界没动就什么都不做。
            var pos = ViewModel.Position;
            int boundary = 0;
            for (int i = 0; i < line.Words.Count; i++)
                if (line.Words[i] != null && line.Words[i].Start <= pos) boundary++;
            if (line == _wordHighlightLine && boundary == _lastWordBoundary)
                return;

            var tb = GetLyricTextBlock(line);
            if (tb == null) return; // 容器尚未实现，下个 tick 再试

            EnsureLyricBrushes();
            tb.Inlines.Clear();
            for (int i = 0; i < line.Words.Count; i++)
            {
                var w = line.Words[i];
                if (w == null) continue;
                var run = new Run { Text = w.Text ?? "" };
                run.Foreground = (i < boundary) ? _sungBrush : _unsungBrush;
                tb.Inlines.Add(run);
            }
            _wordHighlightLine = line;
            _lastWordBoundary = boundary;
        }

        private void RestorePlainLine(Services.LyricLine line)
        {
            var tb = GetLyricTextBlock(line);
            if (tb == null) return;
            tb.Inlines.Clear();
            tb.Text = line.Text ?? "";
        }

        private TextBlock GetLyricTextBlock(Services.LyricLine line)
        {
            var container = LyricsView.ContainerFromItem(line) as ListViewItem;
            if (container == null) return null;
            return FindChildTextBlock(container);
        }

        private static TextBlock FindChildTextBlock(DependencyObject parent)
        {
            int count = Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
                var tb = child as TextBlock;
                if (tb != null) return tb;
                var nested = FindChildTextBlock(child);
                if (nested != null) return nested;
            }
            return null;
        }

        private void ScrollToCurrentLyric()
        {
            var lyrics = ViewModel.Lyrics;
            if (lyrics == null) return;

            int idx = ViewModel.CurrentLyricIndex;
            // 高亮当前行（放大+提亮），其余行暗淡。此方法只在 UI 线程调用，故直接改属性安全。
            for (int i = 0; i < lyrics.Count; i++)
                lyrics[i].IsCurrent = (i == idx);

            if (idx < 0) return;
            var item = lyrics.ElementAtOrDefault(idx);
            if (item != null)
                LyricsView.ScrollIntoView(item, ScrollIntoViewAlignment.Leading);
        }

        // 点歌词空白区域：退回封面（不跳时间）。点具体歌词行由 OnLyricLineClick 处理（跳转）。
        // 必须 Handled，否则点击会冒泡到 CoverPanel.Tapped 又把歌词页重新打开。
        private void OnLyricsBackgroundTapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            if (!_showLyrics) return;
            _showLyrics = false;
            CoverView.Visibility = Visibility.Visible;
            LyricsView.Visibility = Visibility.Collapsed;
            LyricOffsetPanel.Visibility = Visibility.Collapsed;
            Bindings.Update();
            e.Handled = true;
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
                        var http = new System.Net.Http.HttpClient();
                        var bytes = await http.GetByteArrayAsync(new Uri(result.CoverUrl));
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
