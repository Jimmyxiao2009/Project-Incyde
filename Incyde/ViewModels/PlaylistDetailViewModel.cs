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
                var files = await ResolveTracksAsync();
                if (files.Count > 0)
                    await App.Playback.PlayQueueAsync(files, 0);
            });
            PlayTrackCommand = new RelayCommand<PlaylistTrack>(async track =>
            {
                if (track == null || _playlist == null) return;
                var index = _playlist.Tracks.IndexOf(track);
                var files = await ResolveTracksAsync();
                if (files.Count > 0 && index >= 0 && index < files.Count)
                    await App.Playback.PlayQueueAsync(files, index);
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

        private async System.Threading.Tasks.Task<List<AudioFile>> ResolveTracksAsync()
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
