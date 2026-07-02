using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Incyde.Models;

namespace Incyde.Services
{
    public class PlaylistService
    {
        private const string PlaylistFolder = "playlists";
        private List<Playlist> _playlists = new List<Playlist>();

        public IReadOnlyList<Playlist> Playlists => _playlists;
        public event EventHandler Loaded;

        public async Task LoadAsync()
        {
            _playlists.Clear();
            var local = ApplicationData.Current.LocalFolder;
            var folder = await local.CreateFolderAsync(PlaylistFolder, CreationCollisionOption.OpenIfExists);
            var files = await folder.GetFilesAsync();

            foreach (var file in files)
            {
                if (!file.FileType.Equals(".json", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var json = await FileIO.ReadTextAsync(file);
                    var playlist = DeserializePlaylist(json);
                    if (playlist != null)
                        _playlists.Add(playlist);
                }
                catch { }
            }

            _playlists = _playlists.OrderBy(p => p.CreatedAt).ToList();
            Loaded?.Invoke(this, EventArgs.Empty);
        }

        public async Task<Playlist> CreateAsync(string name)
        {
            var playlist = new Playlist { Name = name };
            _playlists.Add(playlist);
            await SavePlaylistAsync(playlist);
            return playlist;
        }

        public async Task RenameAsync(Playlist playlist, string newName)
        {
            playlist.Name = newName;
            await SavePlaylistAsync(playlist);
        }

        public async Task DeleteAsync(Playlist playlist)
        {
            _playlists.Remove(playlist);
            var local = ApplicationData.Current.LocalFolder;
            var folder = await local.CreateFolderAsync(PlaylistFolder, CreationCollisionOption.OpenIfExists);
            var item = await folder.TryGetItemAsync(playlist.Id + ".json");
            if (item != null)
                await item.DeleteAsync();
        }

        public async Task SaveReorderAsync(Playlist playlist)
        {
            await SavePlaylistAsync(playlist);
        }

        public async Task AddTrackAsync(Playlist playlist, AudioFile file)
        {
            var track = new PlaylistTrack
            {
                FilePath = file.FilePath,
                Title = file.Title ?? file.Name,
                Artist = file.Artist,
                Album = file.Album
            };
            playlist.Tracks.Add(track);
            await SavePlaylistAsync(playlist);
        }

        public async Task AddTracksAsync(Playlist playlist, IEnumerable<AudioFile> files)
        {
            foreach (var file in files)
            {
                playlist.Tracks.Add(new PlaylistTrack
                {
                    FilePath = file.FilePath,
                    Title = file.Title ?? file.Name,
                    Artist = file.Artist,
                    Album = file.Album
                });
            }
            await SavePlaylistAsync(playlist);
        }

        public async Task RemoveTrackAsync(Playlist playlist, int index)
        {
            if (index >= 0 && index < playlist.Tracks.Count)
            {
                playlist.Tracks.RemoveAt(index);
                await SavePlaylistAsync(playlist);
            }
        }

        private async Task SavePlaylistAsync(Playlist playlist)
        {
            var local = ApplicationData.Current.LocalFolder;
            var folder = await local.CreateFolderAsync(PlaylistFolder, CreationCollisionOption.OpenIfExists);
            var file = await folder.CreateFileAsync(playlist.Id + ".json", CreationCollisionOption.ReplaceExisting);
            var json = SerializePlaylist(playlist);
            await FileIO.WriteTextAsync(file, json);
        }

        private string SerializePlaylist(Playlist playlist)
        {
            var obj = new JsonObject();
            obj["id"] = JsonValue.CreateStringValue(playlist.Id);
            obj["name"] = JsonValue.CreateStringValue(playlist.Name ?? "");
            obj["createdAt"] = JsonValue.CreateStringValue(playlist.CreatedAt.ToString("o"));

            var tracks = new JsonArray();
            foreach (var t in playlist.Tracks)
            {
                var to = new JsonObject();
                to["filePath"] = JsonValue.CreateStringValue(t.FilePath ?? "");
                to["title"] = JsonValue.CreateStringValue(t.Title ?? "");
                to["artist"] = JsonValue.CreateStringValue(t.Artist ?? "");
                to["album"] = JsonValue.CreateStringValue(t.Album ?? "");
                tracks.Add(to);
            }
            obj["tracks"] = tracks;
            return obj.Stringify();
        }

        private Playlist DeserializePlaylist(string json)
        {
            var obj = JsonObject.Parse(json);
            var playlist = new Playlist
            {
                Id = obj.GetNamedString("id"),
                Name = obj.GetNamedString("name"),
                CreatedAt = DateTime.Parse(obj.GetNamedString("createdAt"))
            };

            var tracks = obj.GetNamedArray("tracks");
            foreach (var item in tracks)
            {
                var to = item.GetObject();
                playlist.Tracks.Add(new PlaylistTrack
                {
                    FilePath = to.GetNamedString("filePath"),
                    Title = to.GetNamedString("title"),
                    Artist = to.GetNamedString("artist"),
                    Album = to.GetNamedString("album")
                });
            }
            return playlist;
        }
    }
}
