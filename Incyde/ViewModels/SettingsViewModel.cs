using System;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Input;
using Incyde.Helpers;
using Incyde.Models;

namespace Incyde.ViewModels
{
    public class SettingsViewModel : ViewModelBase
    {
        private string _selectedTheme;
        private int _maxConcurrentRequests;

        public ObservableCollection<Library> Libraries { get; } = new ObservableCollection<Library>();

        public string SelectedTheme
        {
            get { return _selectedTheme; }
            set
            {
                Set(ref _selectedTheme, value);
                App.SetTheme(value);
                RaisePropertyChanged(nameof(ThemeNote));
            }
        }

        public string ThemeNote => SelectedTheme == "System"
            ? "跟随系统设置，重启后生效"
            : "重启应用后生效";

        public int MaxConcurrentRequests
        {
            get { return _maxConcurrentRequests; }
            set
            {
                Set(ref _maxConcurrentRequests, value);
                App.SetMaxConcurrentRequests(value);
            }
        }

        public ICommand AddLibraryCommand { get; }
        public ICommand RemoveLibraryCommand { get; }
        public ICommand RescanLibraryCommand { get; }

        public SettingsViewModel()
        {
            _selectedTheme = App.GetThemeSetting();
            _maxConcurrentRequests = App.MaxConcurrentRequests;

            foreach (var lib in App.Library.Libraries)
                Libraries.Add(lib);

            AddLibraryCommand = new RelayCommand(async () => await AddLibraryAsync());
            RemoveLibraryCommand = new RelayCommand<Library>(RemoveLibrary);
            RescanLibraryCommand = new RelayCommand<Library>(async lib => await RescanLibraryAsync(lib));
        }

        private async System.Threading.Tasks.Task AddLibraryAsync()
        {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.MusicLibrary;
            picker.FileTypeFilter.Add("*");

            var folder = await picker.PickSingleFolderAsync();
            if (folder == null) return;

            var library = await App.Library.AddLibraryAsync(folder);
            Libraries.Add(library);
        }

        private void RemoveLibrary(Library library)
        {
            if (library == null) return;
            App.Library.RemoveLibrary(library);
            Libraries.Remove(library);
        }

        private async System.Threading.Tasks.Task RescanLibraryAsync(Library library)
        {
            if (library == null) return;
            await App.Library.ScanLibraryAsync(library);
            await App.Library.LoadMetadataAsync(library);
        }
    }
}
