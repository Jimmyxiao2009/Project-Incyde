using System.Collections.ObjectModel;
using System.Linq;
using Incyde.Models;

namespace Incyde.ViewModels
{
    public class HomeViewModel : ViewModelBase
    {
        public ObservableCollection<Playlist> Playlists { get; } = new ObservableCollection<Playlist>();
        public ObservableCollection<AudioFile> RecentTracks { get; } = new ObservableCollection<AudioFile>();
        public ObservableCollection<RecentTrackEntry> RecentEntries { get; } = new ObservableCollection<RecentTrackEntry>();

        public HomeViewModel()
        {
            Refresh();
            // 订阅移至 Subscribe()/Unsubscribe()，由页面在导航时成对调用，避免旧 ViewModel 泄漏。
        }

        private bool _subscribed;

        public void Subscribe()
        {
            if (_subscribed) return;
            _subscribed = true;
            App.Library.MetadataLoaded += OnShouldRefresh;
            App.Playlists.Loaded += OnShouldRefresh;
            App.Playback.TrackChanged += OnTrackChanged;
        }

        public void Unsubscribe()
        {
            if (!_subscribed) return;
            _subscribed = false;
            App.Library.MetadataLoaded -= OnShouldRefresh;
            App.Playlists.Loaded -= OnShouldRefresh;
            App.Playback.TrackChanged -= OnTrackChanged;
        }

        // 这些事件可能在后台线程触发（元数据加载、MediaEnded 自动切歌），
        // 而 Refresh 改的是绑定到 UI 的 ObservableCollection，必须封送到 UI 线程，
        // 否则抛 RPC_E_WRONG_THREAD（0x8001010E）。
        private void OnShouldRefresh(object sender, System.EventArgs e) => RunOnUI(Refresh);
        private void OnTrackChanged(object sender, AudioFile track) => RunOnUI(Refresh);

        public void Refresh()
        {
            Playlists.Clear();
            foreach (var pl in App.Playlists.Playlists)
                Playlists.Add(pl);

            // 最近播放：从持久化的 RecentTracks 列表加载
            RecentEntries.Clear();
            foreach (var entry in App.Playback.RecentTracks.Take(10))
                RecentEntries.Add(entry);

            // 同时也尝试恢复 AudioFile 引用（用于封面显示）
            RecentTracks.Clear();
            foreach (var entry in App.Playback.RecentTracks.Take(10))
            {
                if (!string.IsNullOrEmpty(entry.FilePath))
                {
                    try
                    {
                        // 尝试从库中匹配 AudioFile 以获得封面
                        var matched = FindAudioFile(entry.FilePath);
                        if (matched != null)
                            RecentTracks.Add(matched);
                    }
                    catch { }
                }
            }
        }

        public AudioFile FindAudioFile(string filePath)
        {
            foreach (var lib in App.Library.Libraries)
            {
                foreach (var folder in lib.Folders)
                {
                    var found = folder.Files.FirstOrDefault(f =>
                        f.FilePath != null && f.FilePath.Equals(filePath, System.StringComparison.OrdinalIgnoreCase));
                    if (found != null) return found;
                }
                var rootFound = lib.RootFiles.FirstOrDefault(f =>
                    f.FilePath != null && f.FilePath.Equals(filePath, System.StringComparison.OrdinalIgnoreCase));
                if (rootFound != null) return rootFound;
            }
            return null;
        }
    }
}
