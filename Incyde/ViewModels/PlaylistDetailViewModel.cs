using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Incyde.Helpers;
using Incyde.Models;

namespace Incyde.ViewModels
{
    public class PlaylistDetailViewModel : ViewModelBase
    {
        private Playlist _playlist;

        public Playlist Playlist
        {
            get => _playlist;
            set => Set(ref _playlist, value);
        }

        public string Name => _playlist?.Name ?? "";
        public ObservableCollection<PlaylistTrack> Tracks { get; } = new ObservableCollection<PlaylistTrack>();

        public ICommand RemoveTrackCommand { get; }
        public ICommand PlayAllCommand { get; }
        public ICommand PlayTrackCommand { get; }

        public PlaylistDetailViewModel()
        {
            RemoveTrackCommand = new RelayCommand<PlaylistTrack>(async track =>
            {
                if (track == null || _playlist == null) return;
                var index = _playlist.Tracks.IndexOf(track);
                await App.Playlists.RemoveTrackAsync(_playlist, index);
                Tracks.Remove(track);
            });
            PlayAllCommand = new RelayCommand(async () =>
            {
                if (_playlist == null || _playlist.Tracks.Count == 0) return;
                var files = ResolveTracks();
                if (files.Count > 0)
                    await App.Playback.PlayQueueAsync(files, 0);
            });
            PlayTrackCommand = new RelayCommand<PlaylistTrack>(async track =>
            {
                if (track == null || _playlist == null) return;
                var files = ResolveTracks();
                if (files.Count == 0) return;
                // 用解析后列表中的真实下标定位被点曲目；若前面有曲目解析失败被丢弃，
                // 直接用原始 Tracks 下标会错位，导致播错歌。
                var startIndex = files.FindIndex(f =>
                    string.Equals(f.FilePath, track.FilePath, System.StringComparison.OrdinalIgnoreCase));
                if (startIndex < 0) startIndex = 0;
                await App.Playback.PlayQueueAsync(files, startIndex);
            });
        }

        public void Load(Playlist playlist)
        {
            Playlist = playlist;
            Tracks.Clear();
            if (playlist != null)
            {
                foreach (var t in playlist.Tracks)
                    Tracks.Add(t);
            }
            RaisePropertyChanged(nameof(Name));
        }

        private List<AudioFile> ResolveTracks()
        {
            var result = new List<AudioFile>();
            foreach (var track in _playlist.Tracks)
            {
                foreach (var lib in App.Library.Libraries)
                {
                    foreach (var folder in lib.Folders)
                    {
                        var match = folder.Files.FirstOrDefault(f => f.FilePath == track.FilePath);
                        if (match != null)
                        {
                            result.Add(match);
                            goto next;
                        }
                    }
                    var rootMatch = lib.RootFiles.FirstOrDefault(f => f.FilePath == track.FilePath);
                    if (rootMatch != null)
                    {
                        result.Add(rootMatch);
                        goto next;
                    }
                }
                next:;
            }
            return result;
        }
    }
}
