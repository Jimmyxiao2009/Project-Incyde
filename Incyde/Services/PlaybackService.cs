using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;
using Incyde.Models;

namespace Incyde.Services
{
    public class PlaybackService
    {
        private const string StateKey = "PlaybackState";
        private const string RecentFileName = "recent.json";
        private const int MaxRecentTracks = 50;

        private readonly MediaPlayer _player;
        private readonly SystemMediaTransportControls _smtc;
        private readonly Random _random = new Random();
        private Timer _sleepTimer;
        private DateTime _sleepTimerExpiry;
        private Timer _sleepTickTimer;

        /// <summary>
        /// 恢复会话时待应用的播放进度；在曲目实际打开后 seek 到此位置，然后清空。
        /// </summary>
        private TimeSpan? _pendingResumePosition;

        /// <summary>
        /// 待恢复进度所属的曲目，仅当播放该曲目时才应用 _pendingResumePosition。
        /// </summary>
        private AudioFile _pendingResumeTrack;

        public List<AudioFile> Queue { get; private set; } = new List<AudioFile>();
        public int QueueIndex { get; private set; } = -1;
        public PlayMode Mode { get; private set; } = PlayMode.Sequential;
        public AudioFile CurrentTrack { get; private set; }
        public MediaPlaybackState State => _player.PlaybackSession.PlaybackState;
        public TimeSpan Position => _player.PlaybackSession.Position;
        public TimeSpan Duration => _player.PlaybackSession.NaturalDuration;

        /// <summary>
        /// 持久化的最近播放列表，独立于当前队列，跨会话保留。
        /// </summary>
        public List<RecentTrackEntry> RecentTracks { get; private set; } = new List<RecentTrackEntry>();

        public event EventHandler<AudioFile> TrackChanged;
        public event EventHandler<MediaPlaybackState> StateChanged;
        public event EventHandler<TimeSpan> PositionChanged;
        public event EventHandler<PlayMode> PlayModeChanged;
        public event EventHandler SleepTimerTriggered;
        public event EventHandler SleepTimerTick;

        public bool IsSleepTimerActive => _sleepTimer != null;
        public TimeSpan SleepTimerRemaining =>
            _sleepTimer != null ? (_sleepTimerExpiry > DateTime.Now ? _sleepTimerExpiry - DateTime.Now : TimeSpan.Zero) : TimeSpan.Zero;

        public PlaybackService()
        {
            _player = new MediaPlayer();
            _player.AutoPlay = false;
            _player.AudioCategory = MediaPlayerAudioCategory.Media;
            _player.PlaybackSession.PlaybackStateChanged += OnStateChanged;
            _player.PlaybackSession.PositionChanged += OnPositionChanged;
            _player.MediaEnded += OnMediaEnded;
            _player.MediaOpened += OnMediaOpened;

            _smtc = _player.SystemMediaTransportControls;
            _smtc.IsEnabled = true;
            _smtc.IsPlayEnabled = true;
            _smtc.IsPauseEnabled = true;
            _smtc.IsNextEnabled = true;
            _smtc.IsPreviousEnabled = true;
            _smtc.ButtonPressed += OnSmtcButtonPressed;
        }

        public async Task PlayAsync(AudioFile track)
        {
            Queue = new List<AudioFile> { track };
            QueueIndex = 0;
            await PlayCurrentAsync();
        }

        public async Task PlayQueueAsync(List<AudioFile> tracks, int startIndex)
        {
            if (tracks == null || tracks.Count == 0) return;
            Queue = new List<AudioFile>(tracks);
            QueueIndex = Math.Max(0, Math.Min(startIndex, tracks.Count - 1));
            await PlayCurrentAsync();
        }

        public async Task Next()
        {
            if (Queue.Count == 0) return;

            if (Mode == PlayMode.Shuffle)
            {
                QueueIndex = NextShuffleIndex();
            }
            else
            {
                QueueIndex++;
                if (QueueIndex >= Queue.Count)
                {
                    if (Mode == PlayMode.RepeatAll)
                        QueueIndex = 0;
                    else
                    {
                        QueueIndex = Queue.Count - 1;
                        Pause();
                        return;
                    }
                }
            }
            await PlayCurrentAsync();
        }

        public async Task Previous()
        {
            if (Queue.Count == 0) return;

            if (Position.TotalSeconds > 3)
            {
                Seek(TimeSpan.Zero);
                return;
            }

            if (Mode == PlayMode.Shuffle)
            {
                QueueIndex = NextShuffleIndex();
            }
            else
            {
                QueueIndex--;
                if (QueueIndex < 0)
                {
                    if (Mode == PlayMode.RepeatAll)
                        QueueIndex = Queue.Count - 1;
                    else
                    {
                        QueueIndex = 0;
                        Seek(TimeSpan.Zero);
                        return;
                    }
                }
            }
            await PlayCurrentAsync();
        }

        /// <summary>
        /// 随机模式下选取下一首索引，避免与当前曲目立即重复。
        /// </summary>
        private int NextShuffleIndex()
        {
            if (Queue.Count <= 1) return 0;

            int newIndex;
            do
            {
                newIndex = _random.Next(Queue.Count);
            }
            while (newIndex == QueueIndex);
            return newIndex;
        }

        public void SetPlayMode(PlayMode mode)
        {
            Mode = mode;
            PlayModeChanged?.Invoke(this, mode);
        }

        public void CyclePlayMode()
        {
            var next = (int)Mode + 1;
            if (next > (int)PlayMode.Shuffle) next = 0;
            SetPlayMode((PlayMode)next);
        }

        public void Pause() => _player.Pause();
        public void Resume() => _player.Play();
        public void Seek(TimeSpan position) => _player.PlaybackSession.Position = position;

        public void TogglePlayPause()
        {
            if (State == MediaPlaybackState.Playing)
                Pause();
            else
                Resume();
        }

        public void SetSleepTimer(TimeSpan duration)
        {
            _sleepTimer?.Dispose();
            _sleepTickTimer?.Dispose();
            _sleepTimerExpiry = DateTime.Now + duration;

            _sleepTimer = new Timer(_ =>
            {
                Pause();
                _sleepTimer = null;
                _sleepTickTimer?.Dispose();
                _sleepTickTimer = null;
                SleepTimerTriggered?.Invoke(this, EventArgs.Empty);
            }, null, duration, Timeout.InfiniteTimeSpan);

            _sleepTickTimer = new Timer(_ =>
            {
                SleepTimerTick?.Invoke(this, EventArgs.Empty);
            }, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }

        public void CancelSleepTimer()
        {
            _sleepTimer?.Dispose();
            _sleepTimer = null;
            _sleepTickTimer?.Dispose();
            _sleepTickTimer = null;
            SleepTimerTick?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// 保存播放状态到 LocalSettings，最近播放列表到 local 文件（fire-and-forget 包装）
        /// </summary>
        public async void SaveState()
        {
            await SaveStateAsync();
        }

        /// <summary>
        /// 保存播放状态到 LocalSettings，最近播放列表到 local 文件。
        /// 返回可等待的 Task，供挂起 deferral 等待写入完成。
        /// </summary>
        public async Task SaveStateAsync()
        {
            try
            {
                var settings = ApplicationData.Current.LocalSettings;
                var state = new JsonObject();

                // 当前队列（文件路径列表）
                var queueArr = new JsonArray();
                foreach (var t in Queue)
                {
                    if (t?.File != null)
                        queueArr.Add(JsonValue.CreateStringValue(t.File.Path));
                }
                state["queue"] = queueArr;
                state["queueIndex"] = JsonValue.CreateNumberValue(QueueIndex);
                state["mode"] = JsonValue.CreateNumberValue((int)Mode);

                if (CurrentTrack?.File != null)
                {
                    state["currentTrack"] = JsonValue.CreateStringValue(CurrentTrack.File.Path);
                    state["position"] = JsonValue.CreateNumberValue(Position.TotalSeconds);
                }

                settings.Values[StateKey] = state.Stringify();

                // 保存最近播放列表
                await SaveRecentTracksAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Playback] SaveState error: {ex.Message}");
            }
        }

        /// <summary>
        /// 恢复播放状态和最近播放列表。在库加载完成后调用。
        /// 返回 true 表示有可恢复的队列
        /// </summary>
        public async Task<bool> RestoreStateAsync()
        {
            try
            {
                // 1) 加载最近播放列表（不依赖文件可达性）
                await LoadRecentTracksAsync();

                // 2) 恢复队列
                var settings = ApplicationData.Current.LocalSettings;
                var raw = settings.Values[StateKey] as string;
                if (string.IsNullOrEmpty(raw)) return false;

                var state = JsonObject.Parse(raw);
                var queueArr = state.GetNamedArray("queue");
                var restoredQueue = new List<AudioFile>();
                foreach (var item in queueArr)
                {
                    var path = item.GetString();
                    if (string.IsNullOrEmpty(path)) continue;
                    try
                    {
                        var file = await StorageFile.GetFileFromPathAsync(path);
                        if (file != null)
                        {
                            restoredQueue.Add(new AudioFile
                            {
                                Name = file.DisplayName,
                                File = file,
                                FilePath = file.Path
                            });
                        }
                    }
                    catch
                    {
                        // 文件已移动或删除，跳过
                        System.Diagnostics.Debug.WriteLine($"[Playback] Restore: file not found: {path}");
                    }
                }

                if (restoredQueue.Count > 0)
                {
                    Queue = restoredQueue;
                    QueueIndex = (int)state.GetNamedNumber("queueIndex");
                    if (QueueIndex >= Queue.Count) QueueIndex = 0;

                    Mode = (PlayMode)(int)state.GetNamedNumber("mode");

                    // 尝试恢复当前曲目
                    if (state.ContainsKey("currentTrack"))
                    {
                        var currentPath = state.GetNamedString("currentTrack");
                        var matched = Queue.FindIndex(f =>
                            f.FilePath != null && f.FilePath.Equals(currentPath, StringComparison.OrdinalIgnoreCase));
                        if (matched >= 0)
                            QueueIndex = matched;
                    }

                    // 设置 CurrentTrack 但不自动播放
                    if (QueueIndex >= 0 && QueueIndex < Queue.Count)
                    {
                        CurrentTrack = Queue[QueueIndex];

                        // 尝试恢复进度：记录待应用的位置，在用户点击播放、曲目打开后 seek
                        if (state.ContainsKey("position"))
                        {
                            var savedPos = TimeSpan.FromSeconds(state.GetNamedNumber("position"));
                            if (savedPos > TimeSpan.Zero)
                            {
                                _pendingResumePosition = savedPos;
                                _pendingResumeTrack = CurrentTrack;
                            }
                        }
                    }

                    TrackChanged?.Invoke(this, CurrentTrack);
                    PlayModeChanged?.Invoke(this, Mode);
                    System.Diagnostics.Debug.WriteLine($"[Playback] RestoreState: {Queue.Count} tracks restored");
                    return true;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Playback] RestoreState error: {ex.Message}");
            }
            return false;
        }

        /// <summary>
        /// 将当前播放曲目加入最近播放列表（去重，保留最新的播放时间）
        /// </summary>
        private void AddToRecentTracks(AudioFile track)
        {
            if (track?.File == null) return;

            var existing = RecentTracks.FirstOrDefault(r =>
                r.FilePath != null && r.FilePath.Equals(track.File.Path, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                existing.LastPlayed = DateTime.Now;
                existing.Title = track.Title ?? track.Name;
                existing.Artist = track.Artist;
                existing.Album = track.Album;
                // 移到最前
                RecentTracks.Remove(existing);
                RecentTracks.Insert(0, existing);
            }
            else
            {
                RecentTracks.Insert(0, new RecentTrackEntry
                {
                    FilePath = track.File.Path,
                    Title = track.Title ?? track.Name,
                    Artist = track.Artist,
                    Album = track.Album,
                    LastPlayed = DateTime.Now
                });

                if (RecentTracks.Count > MaxRecentTracks)
                    RecentTracks.RemoveAt(RecentTracks.Count - 1);
            }
        }

        private async Task SaveRecentTracksAsync()
        {
            var local = ApplicationData.Current.LocalFolder;
            var file = await local.CreateFileAsync(RecentFileName, CreationCollisionOption.ReplaceExisting);

            var arr = new JsonArray();
            foreach (var r in RecentTracks)
            {
                var obj = new JsonObject();
                obj["filePath"] = JsonValue.CreateStringValue(r.FilePath ?? "");
                obj["title"] = JsonValue.CreateStringValue(r.Title ?? "");
                obj["artist"] = JsonValue.CreateStringValue(r.Artist ?? "");
                obj["album"] = JsonValue.CreateStringValue(r.Album ?? "");
                obj["lastPlayed"] = JsonValue.CreateStringValue(r.LastPlayed.ToString("o"));
                arr.Add(obj);
            }
            var json = arr.Stringify();
            await FileIO.WriteTextAsync(file, json);
        }

        private async Task LoadRecentTracksAsync()
        {
            try
            {
                var local = ApplicationData.Current.LocalFolder;
                var file = await local.GetFileAsync(RecentFileName);
                var json = await FileIO.ReadTextAsync(file);
                if (string.IsNullOrEmpty(json))
                {
                    RecentTracks = new List<RecentTrackEntry>();
                    return;
                }
                var arr = JsonArray.Parse(json);

                RecentTracks.Clear();
                foreach (var item in arr)
                {
                    var obj = item.GetObject();
                    RecentTracks.Add(new RecentTrackEntry
                    {
                        FilePath = obj.GetNamedString("filePath"),
                        Title = obj.GetNamedString("title"),
                        Artist = obj.GetNamedString("artist"),
                        Album = obj.GetNamedString("album"),
                        LastPlayed = DateTime.Parse(obj.GetNamedString("lastPlayed"))
                    });
                }

                // 按最近播放时间倒序
                RecentTracks = RecentTracks.OrderByDescending(r => r.LastPlayed).ToList();
            }
            catch
            {
                RecentTracks = new List<RecentTrackEntry>();
            }
        }

        private async Task PlayCurrentAsync()
        {
            if (QueueIndex < 0 || QueueIndex >= Queue.Count) return;
            var track = Queue[QueueIndex];
            CurrentTrack = track;

            // 仅当播放的正是待恢复的曲目时保留进度，否则放弃恢复位置
            if (_pendingResumeTrack != null && !ReferenceEquals(track, _pendingResumeTrack))
            {
                _pendingResumePosition = null;
                _pendingResumeTrack = null;
            }

            var source = MediaSource.CreateFromStorageFile(track.File);
            _player.Source = source;
            _player.Play();

            // 记录到最近播放
            AddToRecentTracks(track);

            await UpdateSmtcDisplayAsync(track);
            TrackChanged?.Invoke(this, track);
        }

        private async Task UpdateSmtcDisplayAsync(AudioFile track)
        {
            var updater = _smtc.DisplayUpdater;
            updater.Type = MediaPlaybackType.Music;
            updater.MusicProperties.Title = track.Title ?? track.Name;
            updater.MusicProperties.Artist = track.Artist ?? "";
            updater.MusicProperties.AlbumTitle = track.Album ?? "";

            if (track.File != null)
            {
                var thumbnail = await track.File.GetThumbnailAsync(
                    Windows.Storage.FileProperties.ThumbnailMode.MusicView, 300);
                if (thumbnail != null)
                    updater.Thumbnail = RandomAccessStreamReference.CreateFromStream(thumbnail);
            }

            updater.Update();
        }

        private void OnStateChanged(MediaPlaybackSession sender, object args)
        {
            StateChanged?.Invoke(this, sender.PlaybackState);
        }

        private void OnPositionChanged(MediaPlaybackSession sender, object args)
        {
            PositionChanged?.Invoke(this, sender.Position);
        }

        private void OnMediaOpened(MediaPlayer sender, object args)
        {
            // 媒体已打开，可应用恢复进度
            if (_pendingResumePosition.HasValue &&
                _pendingResumeTrack != null &&
                ReferenceEquals(CurrentTrack, _pendingResumeTrack))
            {
                var target = _pendingResumePosition.Value;
                _pendingResumePosition = null;
                _pendingResumeTrack = null;

                try
                {
                    var session = sender.PlaybackSession;
                    if (session != null && session.CanSeek)
                    {
                        if (target > session.NaturalDuration)
                            target = session.NaturalDuration;
                        session.Position = target;
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Playback] Resume seek error: {ex.Message}");
                }
            }
        }

        private async void OnMediaEnded(MediaPlayer sender, object args)
        {
            if (Mode == PlayMode.RepeatOne)
            {
                Seek(TimeSpan.Zero);
                Resume();
            }
            else
            {
                await Next();
            }
        }

        private void OnSmtcButtonPressed(SystemMediaTransportControls sender,
            SystemMediaTransportControlsButtonPressedEventArgs args)
        {
            switch (args.Button)
            {
                case SystemMediaTransportControlsButton.Play:
                    Resume();
                    break;
                case SystemMediaTransportControlsButton.Pause:
                    Pause();
                    break;
                case SystemMediaTransportControlsButton.Next:
                    var _ = Next();
                    break;
                case SystemMediaTransportControlsButton.Previous:
                    var __ = Previous();
                    break;
            }
        }
    }
}
