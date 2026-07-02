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
            App.Library.MetadataLoaded += OnMetadataLoaded;
            App.Playlists.Loaded += OnPlaylistsLoaded;
            App.Playback.TrackChanged += OnTrackChanged;
        }

        private void OnMetadataLoaded(object sender, System.EventArgs e) => Refresh();
        private void OnPlaylistsLoaded(object sender, System.EventArgs e) => Refresh();
        private void OnTrackChanged(object sender, AudioFile track) => Refresh();

        /// <summary>
        /// 解除对全局服务事件的订阅，避免页面离开后泄漏。
        /// </summary>
        public void Detach()
        {
            App.Library.MetadataLoaded -= OnMetadataLoaded;
            App.Playlists.Loaded -= OnPlaylistsLoaded;
            App.Playback.TrackChanged -= OnTrackChanged;
        }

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
