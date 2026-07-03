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
        private const string VolumeKey = "Volume";
        private const int MaxRecentTracks = 50;

        private readonly MediaPlayer _player;
        private readonly SystemMediaTransportControls _smtc;
        private readonly Random _random = new Random();
        private readonly object _randomLock = new object();
        private Timer _sleepTimer;
        private DateTime _sleepTimerExpiry;
        private Timer _sleepTickTimer;
        private int _consecutiveFailures;
        private MediaSource _currentSource;
        private double _volume = 1.0;
        private double _playbackRate = 1.0;
        private TimeSpan? _restoredPosition;
        private string _restoredPositionKey;

        public List<AudioFile> Queue { get; private set; } = new List<AudioFile>();
        public int QueueIndex { get; private set; } = -1;
        public PlayMode Mode { get; private set; } = PlayMode.Sequential;
        public AudioFile CurrentTrack { get; private set; }

        /// <summary>
        /// 在线曲目播放地址解析器：传入曲目，返回可播放的 http(s) 地址（拿不到返回 null）。
        /// 由 App 注入，绑定到网易云服务。网易云地址有时效，故每次播放都现取。
        /// </summary>
        public Func<AudioFile, Task<string>> OnlineUrlResolver { get; set; }
        public MediaPlaybackState State => _player.PlaybackSession.PlaybackState;
        public TimeSpan Position => _player.PlaybackSession.Position;
        public TimeSpan Duration => _player.PlaybackSession.NaturalDuration;

        /// <summary>
        /// 音量 [0.0, 1.0]，跨会话持久化到 LocalSettings。
        /// </summary>
        public double Volume
        {
            get { return _volume; }
            set
            {
                var clamped = value < 0.0 ? 0.0 : (value > 1.0 ? 1.0 : value);
                _volume = clamped;
                if (_player != null)
                    _player.Volume = clamped;
                ApplicationData.Current.LocalSettings.Values[VolumeKey] = clamped;
            }
        }

        /// <summary>
        /// 播放速率 [0.5, 3.0]，仅内存保留（不跨会话），换歌时重新应用。
        /// </summary>
        public double PlaybackRate
        {
            get { return _playbackRate; }
            set
            {
                var clamped = value < 0.5 ? 0.5 : (value > 3.0 ? 3.0 : value);
                _playbackRate = clamped;
                if (_player != null && _player.PlaybackSession != null)
                    _player.PlaybackSession.PlaybackRate = clamped;
            }
        }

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

        /// <summary>
        /// 在线曲目拿不到播放地址（版权/VIP/需登录/网络）被跳过时触发，参数为该曲目。
        /// 当整个队列都无法播放时一定会触发，供 UI 提示用户（如「无法播放，可能需登录/会员」）。
        /// </summary>
        public event EventHandler<AudioFile> TrackUnplayable;

        public bool IsSleepTimerActive => _sleepTimer != null;
        public TimeSpan SleepTimerRemaining =>
            _sleepTimer != null ? (_sleepTimerExpiry > DateTime.Now ? _sleepTimerExpiry - DateTime.Now : TimeSpan.Zero) : TimeSpan.Zero;

        public PlaybackService()
        {
            // 读取持久化的音量（默认 1.0）
            var savedVolume = ApplicationData.Current.LocalSettings.Values[VolumeKey];
            if (savedVolume is double)
            {
                var v = (double)savedVolume;
                _volume = v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
            }

            _player = new MediaPlayer();
            _player.AutoPlay = false;
            _player.AudioCategory = MediaPlayerAudioCategory.Media;
            _player.Volume = _volume;
            _player.PlaybackSession.PlaybackStateChanged += OnStateChanged;
            _player.PlaybackSession.PositionChanged += OnPositionChanged;
            _player.MediaEnded += OnMediaEnded;
            _player.MediaFailed += OnMediaFailed;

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
        /// 洗牌模式下挑下一首的下标。两处职责：
        /// ① 线程安全——单 Random 被 UI(按钮)、MediaEnded(后台)、SMTC(后台) 并发调用，
        ///    System.Random 非线程安全，并发会损坏内部状态导致之后恒返回 0（卡在第 0 首），故加锁。
        /// ② 多于一首时避免立刻重复当前曲；仅一首时返回 0（只有它可放）。
        /// </summary>
        private int NextShuffleIndex()
        {
            int count = Queue.Count;
            if (count <= 1) return 0;
            lock (_randomLock)
            {
                int idx;
                do { idx = _random.Next(count); } while (idx == QueueIndex);
                return idx;
            }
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
        public void Resume()
        {
            if (_player.Source == null && CurrentTrack != null)
            {
                RunGuarded(PlayCurrentAsync);
                return;
            }
            _player.Play();
        }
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
        /// 保存播放状态到 LocalSettings，最近播放列表到 local 文件。
        /// 返回 Task，以便挂起时可 await 至写入完成再放行 deferral。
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
                    var item = CreateTrackState(t);
                    if (item != null)
                        queueArr.Add(item);
                }
                state["queue"] = queueArr;
                state["queueIndex"] = JsonValue.CreateNumberValue(QueueIndex);
                state["mode"] = JsonValue.CreateNumberValue((int)Mode);

                if (CurrentTrack != null)
                {
                    var key = GetTrackKey(CurrentTrack);
                    if (!string.IsNullOrEmpty(key))
                        state["currentTrack"] = JsonValue.CreateStringValue(key);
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

        private static JsonObject CreateTrackState(AudioFile track)
        {
            if (track == null) return null;

            var obj = new JsonObject();
            obj["title"] = JsonValue.CreateStringValue(track.Title ?? track.Name ?? "");
            obj["name"] = JsonValue.CreateStringValue(track.Name ?? "");
            obj["artist"] = JsonValue.CreateStringValue(track.Artist ?? "");
            obj["album"] = JsonValue.CreateStringValue(track.Album ?? "");
            obj["cover"] = JsonValue.CreateStringValue(track.CoverUrl ?? "");
            obj["dur"] = JsonValue.CreateNumberValue(track.Duration.TotalMilliseconds);

            if (track.IsOnline && track.OnlineId > 0)
            {
                obj["isOnline"] = JsonValue.CreateBooleanValue(true);
                obj["id"] = JsonValue.CreateNumberValue(track.OnlineId);
                return obj;
            }

            var path = track.File != null ? track.File.Path : track.FilePath;
            if (string.IsNullOrEmpty(path) || path.StartsWith("netease:", StringComparison.OrdinalIgnoreCase))
                return null;

            obj["isOnline"] = JsonValue.CreateBooleanValue(false);
            obj["path"] = JsonValue.CreateStringValue(path);
            return obj;
        }

        private async Task<AudioFile> RestoreTrackAsync(IJsonValue item)
        {
            if (item == null) return null;

            if (item.ValueType == JsonValueType.String)
                return await RestoreLocalTrackAsync(item.GetString(), null);

            if (item.ValueType != JsonValueType.Object)
                return null;

            var obj = item.GetObject();
            var isOnline = obj.GetNamedBoolean("isOnline", false);
            if (isOnline)
            {
                var id = (long)obj.GetNamedNumber("id", 0);
                if (id <= 0) return null;
                var title = GetJsonString(obj, "title");
                var af = new AudioFile
                {
                    IsOnline = true,
                    OnlineId = id,
                    Name = string.IsNullOrEmpty(title) ? GetJsonString(obj, "name") : title,
                    FilePath = "netease:" + id,
                    CoverUrl = GetJsonString(obj, "cover")
                };
                af.Title = title;
                af.Artist = GetJsonString(obj, "artist");
                af.Album = GetJsonString(obj, "album");
                af.Duration = TimeSpan.FromMilliseconds(obj.GetNamedNumber("dur", 0));
                af.IsFav = App.Favorites != null && App.Favorites.IsFavorite(id);
                return af;
            }

            return await RestoreLocalTrackAsync(GetJsonString(obj, "path"), obj);
        }

        private async Task<AudioFile> RestoreLocalTrackAsync(string path, JsonObject metadata)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                if (file == null) return null;

                var title = metadata != null ? GetJsonString(metadata, "title") : "";
                var af = new AudioFile
                {
                    Name = string.IsNullOrEmpty(title) ? file.DisplayName : title,
                    File = file,
                    FilePath = file.Path,
                    CoverUrl = metadata != null ? GetJsonString(metadata, "cover") : ""
                };
                if (metadata != null)
                {
                    af.Title = title;
                    af.Artist = GetJsonString(metadata, "artist");
                    af.Album = GetJsonString(metadata, "album");
                    af.Duration = TimeSpan.FromMilliseconds(metadata.GetNamedNumber("dur", 0));
                    af.IsFav = App.Favorites != null && App.Favorites.IsFavorite(af);
                }
                return af;
            }
            catch
            {
                // 文件已移动或删除，跳过
                System.Diagnostics.Debug.WriteLine($"[Playback] Restore: file not found: {path}");
                return null;
            }
        }

        private static string GetTrackKey(AudioFile track)
        {
            if (track == null) return null;
            if (track.IsOnline && track.OnlineId > 0)
                return "netease:" + track.OnlineId;
            if (track.File != null && !string.IsNullOrEmpty(track.File.Path))
                return track.File.Path;
            return track.FilePath;
        }

        private static string GetJsonString(JsonObject obj, string key)
        {
            if (obj == null || !obj.ContainsKey(key)) return "";
            var value = obj.GetNamedValue(key);
            return value.ValueType == JsonValueType.String ? value.GetString() : "";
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
                    var restored = await RestoreTrackAsync(item);
                    if (restored != null)
                        restoredQueue.Add(restored);
                }

                if (restoredQueue.Count > 0)
                {
                    Queue = restoredQueue;
                    QueueIndex = (int)state.GetNamedNumber("queueIndex");
                    if (QueueIndex < 0) QueueIndex = 0;
                    if (QueueIndex >= Queue.Count) QueueIndex = 0;

                    var savedMode = (PlayMode)(int)state.GetNamedNumber("mode");
                    Mode = Enum.IsDefined(typeof(PlayMode), savedMode) ? savedMode : PlayMode.Sequential;

                    // 尝试恢复当前曲目
                    string currentKey = null;
                    if (state.ContainsKey("currentTrack"))
                    {
                        currentKey = state.GetNamedString("currentTrack");
                        var matched = Queue.FindIndex(f =>
                            string.Equals(GetTrackKey(f), currentKey, StringComparison.OrdinalIgnoreCase));
                        if (matched >= 0)
                            QueueIndex = matched;
                    }

                    // 设置 CurrentTrack 但不自动播放
                    if (QueueIndex >= 0 && QueueIndex < Queue.Count)
                    {
                        CurrentTrack = Queue[QueueIndex];

                        // 尝试恢复进度
                        if (state.ContainsKey("position"))
                        {
                            var savedPos = TimeSpan.FromSeconds(state.GetNamedNumber("position"));
                            if (savedPos > TimeSpan.Zero)
                            {
                                _restoredPosition = savedPos;
                                _restoredPositionKey = currentKey ?? GetTrackKey(CurrentTrack);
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
            var key = GetTrackKey(track);
            if (string.IsNullOrEmpty(key)) return;

            var existing = RecentTracks.FirstOrDefault(r =>
                r.FilePath != null && r.FilePath.Equals(key, StringComparison.OrdinalIgnoreCase));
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
                    FilePath = key,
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
            TimeSpan? startPosition = null;
            var trackKey = GetTrackKey(track);
            if (_restoredPosition.HasValue &&
                string.Equals(_restoredPositionKey, trackKey, StringComparison.OrdinalIgnoreCase))
            {
                startPosition = _restoredPosition;
                _restoredPosition = null;
                _restoredPositionKey = null;
            }

            MediaSource source;
            if (track.IsOnline)
            {
                // 在线曲目：现取播放地址（地址有时效，不能缓存）
                string url = null;
                if (OnlineUrlResolver != null)
                {
                    try { url = await OnlineUrlResolver(track); }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Playback] 取在线地址失败: {ex.Message}");
                    }
                }

                if (string.IsNullOrEmpty(url))
                {
                    // 拿不到地址（需登录/版权/网络）——跳过本首，避免卡死
                    _consecutiveFailures++;
                    if (Queue.Count == 0 || _consecutiveFailures >= Queue.Count)
                    {
                        _consecutiveFailures = 0;
                        Pause();
                        // 整个队列都无法播放：通知 UI，避免用户点歌后“什么都没发生”
                        TrackUnplayable?.Invoke(this, track);
                        return;
                    }
                    await Next();
                    return;
                }

                source = MediaSource.CreateFromUri(new Uri(url));
            }
            else
            {
                // 本地曲目：File 未加载时按路径懒加载（下载曲/恢复队列走这里）。
                if (track.File == null
                    && !string.IsNullOrEmpty(track.FilePath)
                    && !track.FilePath.StartsWith("netease:"))
                {
                    try { track.File = await StorageFile.GetFileFromPathAsync(track.FilePath); }
                    catch { }
                }
                if (track.File == null) return;
                source = MediaSource.CreateFromStorageFile(track.File);
            }

            _player.Source = source;
            // 释放上一首的 MediaSource（原生资源），避免随换歌不断累积
            _currentSource?.Dispose();
            _currentSource = source;

            // 换歌后重新应用音量与播放速率，确保设置跨曲目/会话保持
            _player.Volume = _volume;
            if (_player.PlaybackSession != null)
                _player.PlaybackSession.PlaybackRate = _playbackRate;
            if (startPosition.HasValue && _player.PlaybackSession != null)
                _player.PlaybackSession.Position = startPosition.Value;

            _player.Play();

            // 记录到最近播放（在线曲目 File 为空，AddToRecentTracks 内部会跳过）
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
            // 成功进入播放即清零连续失败计数（用于 MediaFailed 死循环保护）
            if (sender.PlaybackState == MediaPlaybackState.Playing)
                _consecutiveFailures = 0;
            StateChanged?.Invoke(this, sender.PlaybackState);
        }

        private void OnPositionChanged(MediaPlaybackSession sender, object args)
        {
            PositionChanged?.Invoke(this, sender.Position);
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

        /// <summary>
        /// 当前曲目打开/解码失败（文件被移动、损坏或格式不支持）时触发。
        /// 自动跳到下一首；当整个队列都打不开时停止，避免无限重试。
        /// </summary>
        private async void OnMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            System.Diagnostics.Debug.WriteLine(
                $"[Playback] MediaFailed: {args.Error} - {args.ErrorMessage} (track: {CurrentTrack?.Name})");

            _consecutiveFailures++;

            // 队列为空，或已连续失败覆盖整个队列长度 → 停止
            if (Queue.Count == 0 || _consecutiveFailures >= Queue.Count)
            {
                _consecutiveFailures = 0;
                Pause();
                return;
            }

            await Next();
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
                    RunGuarded(Next);
                    break;
                case SystemMediaTransportControlsButton.Previous:
                    RunGuarded(Previous);
                    break;
            }
        }

        /// <summary>
        /// SMTC/锁屏按钮回调在后台线程触发，Next()/Previous() 内部会做网络（解析下一首在线地址）。
        /// 直接丢弃返回的 Task 会让异常变成未观察的后台任务异常，按键静默失效。
        /// 这里用 async void（事件入口可接受）保证异常被观察并记录。
        /// </summary>
        private async void RunGuarded(Func<Task> op)
        {
            try { await op(); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Playback] SMTC button op failed: {ex.Message}");
            }
        }
    }
}
