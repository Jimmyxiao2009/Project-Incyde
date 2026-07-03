using System;
using System.Collections.Generic;
using System.Windows.Input;
using Windows.Media.Playback;
using Windows.UI.Xaml.Media.Imaging;
using Incyde.Helpers;
using Incyde.Models;
using Incyde.Services;

namespace Incyde.ViewModels
{
    public class PlayerViewModel : ViewModelBase
    {
        private AudioFile _currentTrack;
        private TimeSpan _position;
        private TimeSpan _duration;
        private bool _isPlaying;
        private PlayMode _playMode;
        private List<LyricLine> _lyrics;
        private int _currentLyricIndex = -1;
        private int _lyricOffsetMs;

        public AudioFile CurrentTrack
        {
            get => _currentTrack;
            set => Set(ref _currentTrack, value);
        }

        public TimeSpan Position
        {
            get => _position;
            set => Set(ref _position, value);
        }

        public TimeSpan Duration
        {
            get => _duration;
            set => Set(ref _duration, value);
        }

        public bool IsPlaying
        {
            get => _isPlaying;
            set => Set(ref _isPlaying, value);
        }

        public PlayMode PlayMode
        {
            get => _playMode;
            set => Set(ref _playMode, value);
        }

        public List<LyricLine> Lyrics
        {
            get => _lyrics;
            set => Set(ref _lyrics, value);
        }

        public int CurrentLyricIndex
        {
            get => _currentLyricIndex;
            set => Set(ref _currentLyricIndex, value);
        }

        public string PositionText => FormatTime(Position);
        public string DurationText => FormatTime(Duration);
        public double Progress => Duration.TotalSeconds > 0 ? Position.TotalSeconds / Duration.TotalSeconds : 0;

        public string PlayModeGlyph
        {
            get
            {
                switch (_playMode)
                {
                    case PlayMode.RepeatAll: return "\xE8EE";
                    case PlayMode.RepeatOne: return "\xE8ED";
                    case PlayMode.Shuffle: return "\xE8B1";
                    default: return "\xE8EE";
                }
            }
        }

        private static readonly BitmapImage DefaultCover =
            new BitmapImage(new Uri("ms-appx:///Assets/DefaultCover.png"));

        public BitmapImage Cover =>
            _currentTrack?.CoverImage ?? DefaultCover;

        public ICommand PlayPauseCommand { get; }
        public ICommand NextCommand { get; }
        public ICommand PreviousCommand { get; }
        public ICommand CyclePlayModeCommand { get; }
        public ICommand SeekCommand { get; }
        public ICommand SetSleepTimerCommand { get; }
        public ICommand CancelSleepTimerCommand { get; }

        private bool _isSleepTimerActive;
        public bool IsSleepTimerActive
        {
            get => _isSleepTimerActive;
            set => Set(ref _isSleepTimerActive, value);
        }

        private string _sleepTimerText;
        public string SleepTimerText
        {
            get => _sleepTimerText;
            set => Set(ref _sleepTimerText, value);
        }

        private readonly LyricsService _lyricsService = new LyricsService();

        public PlayerViewModel()
        {
            PlayPauseCommand = new RelayCommand(() => App.Playback.TogglePlayPause());
            NextCommand = new RelayCommand(async () => await App.Playback.Next());
            PreviousCommand = new RelayCommand(async () => await App.Playback.Previous());
            CyclePlayModeCommand = new RelayCommand(() =>
            {
                App.Playback.CyclePlayMode();
            });
            SeekCommand = new RelayCommand<double>(ratio =>
            {
                var target = TimeSpan.FromSeconds(ratio * Duration.TotalSeconds);
                App.Playback.Seek(target);
            });
            SetSleepTimerCommand = new RelayCommand<int>(minutes =>
            {
                App.Playback.SetSleepTimer(TimeSpan.FromMinutes(minutes));
                IsSleepTimerActive = true;
            });
            CancelSleepTimerCommand = new RelayCommand(() =>
            {
                App.Playback.CancelSleepTimer();
                IsSleepTimerActive = false;
                SleepTimerText = null;
            });

            App.Playback.TrackChanged += OnTrackChanged;
            App.Playback.StateChanged += OnStateChanged;
            App.Playback.PositionChanged += OnPositionChanged;
            App.Playback.PlayModeChanged += OnPlayModeChanged;
            App.Playback.SleepTimerTriggered += OnSleepTimerTriggered;
            App.Playback.SleepTimerTick += OnSleepTimerTick;

            _playMode = App.Playback.Mode;

            if (App.Playback.CurrentTrack != null)
            {
                _currentTrack = App.Playback.CurrentTrack;
                _duration = App.Playback.Duration;
                _position = App.Playback.Position;
                _isPlaying = App.Playback.State == MediaPlaybackState.Playing;
            }
        }

        private async void OnTrackChanged(object sender, AudioFile track)
        {
            // 此方法在启动恢复播放状态时也会触发；async void 里未捕获的异常可能直接终止进程，
            // 因此整体兜底，任何子步骤出错都不许让 App 闪退。
            try
            {
                CurrentTrack = track;
                _lyricOffsetMs = track != null ? _lyricsService.GetLyricOffsetMs(track) : 0;
                Duration = App.Playback.Duration;
                RaisePropertyChanged(nameof(Cover));
                RaisePropertyChanged(nameof(DurationText));

                // 封面已改为按需加载：正在播放的曲目可能从未在列表中显示过，
                // 主动确保其封面已加载，否则播放页/迷你播放器会一直显示默认封面。
                if (track != null && track.IsOnline && track.CoverImage == null
                    && !string.IsNullOrEmpty(track.CoverUrl))
                {
                    // 在线封面：必须在 UI 线程创建 BitmapImage
                    RunOnUI(() =>
                    {
                        try
                        {
                            track.CoverImage = new BitmapImage(new Uri(track.CoverUrl));
                            if (CurrentTrack == track) RaisePropertyChanged(nameof(Cover));
                        }
                        catch { }
                    });
                }
                else if (track != null && track.CoverImage == null)
                {
                    await App.CoverArt.EnsureLocalCoverAsync(track);
                    if (CurrentTrack == track) // 防止期间已切歌，用旧封面覆盖
                        RaisePropertyChanged(nameof(Cover));
                }

                // 歌词异步加载：快速切歌时旧曲的加载可能晚于新曲完成，
                // 必须确认仍是当前曲再赋值，否则旧歌词会盖到新歌上。
                var lyrics = await _lyricsService.LoadLrcAsync(track);
                if (CurrentTrack == track)
                {
                    Lyrics = lyrics;
                    CurrentLyricIndex = -1;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Player] OnTrackChanged error: {ex}");
            }
        }

        private void OnStateChanged(object sender, MediaPlaybackState state)
        {
            IsPlaying = state == MediaPlaybackState.Playing;
            if (state == MediaPlaybackState.Playing)
                Duration = App.Playback.Duration;
        }

        private void OnPositionChanged(object sender, TimeSpan position)
        {
            Position = position;
            RaisePropertyChanged(nameof(PositionText));
            RaisePropertyChanged(nameof(Progress));

            if (Lyrics != null)
                CurrentLyricIndex = _lyricsService.GetCurrentLineIndex(Lyrics, position, _lyricOffsetMs);
        }

        private void OnPlayModeChanged(object sender, PlayMode mode)
        {
            PlayMode = mode;
            RaisePropertyChanged(nameof(PlayModeGlyph));
        }

        private void OnSleepTimerTriggered(object sender, EventArgs e)
        {
            IsSleepTimerActive = false;
            SleepTimerText = null;
        }

        private void OnSleepTimerTick(object sender, EventArgs e)
        {
            var remaining = App.Playback.SleepTimerRemaining;
            if (remaining <= TimeSpan.Zero)
            {
                IsSleepTimerActive = false;
                SleepTimerText = null;
            }
            else
            {
                SleepTimerText = remaining.ToString(@"mm\:ss");
            }
        }

        /// <summary>
        /// 在恢复播放状态后调用，同步 ViewModel 状态
        /// </summary>
        public void RefreshFromPlayback()
        {
            if (App.Playback.CurrentTrack != null)
            {
                _currentTrack = App.Playback.CurrentTrack;
                _duration = App.Playback.Duration;
                _position = App.Playback.Position;
                _playMode = App.Playback.Mode;
                RaisePropertyChanged(nameof(CurrentTrack));
                RaisePropertyChanged(nameof(Duration));
                RaisePropertyChanged(nameof(Position));
                RaisePropertyChanged(nameof(PlayMode));
                RaisePropertyChanged(nameof(Cover));
                RaisePropertyChanged(nameof(DurationText));
                RaisePropertyChanged(nameof(PositionText));
                RaisePropertyChanged(nameof(PlayModeGlyph));
            }
        }

        public void NotifyPropertyChanged(string name) => RaisePropertyChanged(name);

        /// <summary>当前曲目的歌词时间轴偏移（毫秒），用于播放页显示。</summary>
        public int LyricOffsetMs => _lyricOffsetMs;

        /// <summary>调整当前曲目的歌词时间轴偏移并持久化，立即重算当前行。</summary>
        public void AdjustLyricOffset(int deltaMs)
        {
            _lyricOffsetMs += deltaMs;
            var track = CurrentTrack;
            if (track != null) _lyricsService.SetLyricOffsetMs(track, _lyricOffsetMs);
            if (Lyrics != null)
                CurrentLyricIndex = _lyricsService.GetCurrentLineIndex(Lyrics, Position, _lyricOffsetMs);
        }

        private static string FormatTime(TimeSpan t) =>
            t.Hours > 0 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }
}
