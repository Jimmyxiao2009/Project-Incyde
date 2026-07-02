using System.Collections.ObjectModel;
using System.Windows.Input;
using Incyde.Helpers;
using Incyde.Models;

namespace Incyde.ViewModels
{
    public class PlaylistViewModel : ViewModelBase
    {
        public ObservableCollection<Playlist> Playlists { get; } = new ObservableCollection<Playlist>();
        public ICommand CreateCommand { get; }
        public ICommand DeleteCommand { get; }

        public PlaylistViewModel()
        {
            CreateCommand = new RelayCommand<string>(async name =>
            {
                if (string.IsNullOrWhiteSpace(name)) return;
                var pl = await App.Playlists.CreateAsync(name);
                Playlists.Add(pl);
            });
            DeleteCommand = new RelayCommand<Playlist>(async pl =>
            {
                if (pl == null) return;
                await App.Playlists.DeleteAsync(pl);
                Playlists.Remove(pl);
            });

            foreach (var pl in App.Playlists.Playlists)
                Playlists.Add(pl);
        }
    }
}
