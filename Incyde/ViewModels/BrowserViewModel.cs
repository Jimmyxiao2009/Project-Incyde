using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Incyde.Helpers;
using Incyde.Models;
using Incyde.Services.Online;

namespace Incyde.ViewModels
{
    public class BrowserViewModel : ViewModelBase
    {
        private Library _currentLibrary;
        private AudioFolder _currentFolder;
        private bool _isInFolder;
        private bool _isMultiSelect;
        private string _searchQuery;
        private bool _isSearching;
        private bool _isFetchingCovers;

        public ObservableCollection<LibraryItem> Items { get; } = new ObservableCollection<LibraryItem>();
        public ObservableCollection<Library> Libraries { get; } = new ObservableCollection<Library>();

        public Library CurrentLibrary
        {
            get => _currentLibrary;
            set => Set(ref _currentLibrary, value);
        }

        public bool IsInFolder
        {
            get => _isInFolder;
            set => Set(ref _isInFolder, value);
        }

        public Visibility BackButtonVisibility =>
            _isInFolder ? Visibility.Visible : Visibility.Collapsed;

        public Visibility HamburgerVisibility =>
            !_isInFolder ? Visibility.Visible : Visibility.Collapsed;

        public string Title => _isInFolder ? _currentFolder?.Name : _currentLibrary?.Name ?? "律栖";

        public Visibility IsEmpty =>
            Items.Count == 0 && !_isInFolder && !_isSearching ? Visibility.Visible : Visibility.Collapsed;

        public bool IsMultiSelect
        {
            get => _isMultiSelect;
            set
            {
                Set(ref _isMultiSelect, value);
                RaisePropertyChanged(nameof(MultiSelectBarVisibility));
                RaisePropertyChanged(nameof(NormalHeaderVisibility));
            }
        }

        public Visibility MultiSelectBarVisibility =>
            _isMultiSelect ? Visibility.Visible : Visibility.Collapsed;

        public Visibility NormalHeaderVisibility =>
            _isMultiSelect || _isSearching ? Visibility.Collapsed : Visibility.Visible;

        public bool IsSearching
        {
            get => _isSearching;
            set
            {
                Set(ref _isSearching, value);
                RaisePropertyChanged(nameof(SearchBoxVisibility));
                RaisePropertyChanged(nameof(NormalHeaderVisibility));
            }
        }

        public Visibility SearchBoxVisibility =>
            _isSearching ? Visibility.Visible : Visibility.Collapsed;

        public string SearchQuery
        {
            get => _searchQuery;
            set
            {
                Set(ref _searchQuery, value);
                ApplySearch();
            }
        }

        public ICommand AddLibraryCommand { get; }
        public ICommand ItemTappedCommand { get; }
        public ICommand GoBackCommand { get; }
        public ICommand EnterMultiSelectCommand { get; }
        public ICommand ExitMultiSelectCommand { get; }
        public ICommand ToggleSearchCommand { get; }

        public BrowserViewModel()
        {
            AddLibraryCommand = new RelayCommand(async () => await AddLibraryAsync());
            ItemTappedCommand = new RelayCommand<LibraryItem>(OnItemTapped);
            GoBackCommand = new RelayCommand(GoBack, () => IsInFolder);
            EnterMultiSelectCommand = new RelayCommand(() => IsMultiSelect = true);
            ExitMultiSelectCommand = new RelayCommand(() => IsMultiSelect = false);
            ToggleSearchCommand = new RelayCommand(() =>
            {
                if (IsSearching)
                {
                    IsSearching = false;
                    SearchQuery = null;
                    RefreshItems();
                }
                else
                {
                    IsSearching = true;
                }
            });

            foreach (var lib in App.Library.Libraries)
                Libraries.Add(lib);

            if (Libraries.Count > 0)
                NavigateToLibrary(Libraries[0]);

            App.Library.LibrariesChanged += OnLibrariesChanged;
            App.Library.MetadataLoaded += OnMetadataLoaded;
            App.Library.MetadataProgress += OnMetadataProgress;
        }

        private void OnLibrariesChanged(object sender, System.EventArgs e)
        {
            System.Diagnostics.Debug.WriteLine($"[Browser] OnLibrariesChanged: {App.Library.Libraries.Count} libraries");
            Libraries.Clear();
            foreach (var lib in App.Library.Libraries)
                Libraries.Add(lib);
            if (Libraries.Count > 0 && CurrentLibrary == null)
                NavigateToLibrary(Libraries[0]);
            else if (CurrentLibrary != null)
                RefreshItems();
        }

        private void OnMetadataLoaded(object sender, System.EventArgs e)
        {
            System.Diagnostics.Debug.WriteLine("[Browser] OnMetadataLoaded");
            ProgressText = null;
            if (CurrentLibrary != null)
                RefreshItems();
            FetchMissingCovers();
        }

        private void OnMetadataProgress(object sender, Incyde.Services.LibraryService.MetadataProgressEventArgs e)
        {
            // 更新进度文本
            ProgressText = $"正在加载 ({e.Completed}/{e.Total})";

            // 逐批刷新列表，让用户看到逐步变化的曲目信息
            if (CurrentLibrary != null)
                RefreshItems();

            System.Diagnostics.Debug.WriteLine($"[Browser] Metadata progress: {e.Completed}/{e.Total}");
        }

        private string _statusText;
        public string StatusText
        {
            get => _statusText;
            set
            {
                Set(ref _statusText, value);
                RaisePropertyChanged(nameof(StatusTextVisibility));
            }
        }

        public Visibility StatusTextVisibility =>
            !string.IsNullOrEmpty(_statusText) && string.IsNullOrEmpty(_progressText)
                ? Visibility.Visible : Visibility.Collapsed;

        private string _progressText;
        public string ProgressText
        {
            get => _progressText;
            set
            {
                Set(ref _progressText, value);
                RaisePropertyChanged(nameof(ProgressTextVisibility));
                RaisePropertyChanged(nameof(StatusTextVisibility));
            }
        }

        public Visibility ProgressTextVisibility =>
            !string.IsNullOrEmpty(_progressText)
                ? Visibility.Visible : Visibility.Collapsed;

        public async void FetchMissingCovers()
        {
            if (_isFetchingCovers || CurrentLibrary == null) return;
            _isFetchingCovers = true;
            var allFiles = new System.Collections.Generic.List<AudioFile>();
            foreach (var folder in CurrentLibrary.Folders)
                allFiles.AddRange(folder.Files.Where(f => f.CoverImage == null));
            allFiles.AddRange(CurrentLibrary.RootFiles.Where(f => f.CoverImage == null));

            System.Diagnostics.Debug.WriteLine($"[FetchCovers] Start: {allFiles.Count} files without cover");

            if (allFiles.Count == 0)
            {
                _isFetchingCovers = false;
                return;
            }

            // 二次尝试从缓存加载——避免因启动时序问题导致的缓存未命中
            var dispatcher = Windows.ApplicationModel.Core.CoreApplication.MainView.CoreWindow.Dispatcher;
            var retryLoaded = await TryLoadMissingFromCacheAsync(allFiles, dispatcher);
            allFiles.RemoveAll(f => f.CoverImage != null);

            if (allFiles.Count == 0)
            {
                System.Diagnostics.Debug.WriteLine("[FetchCovers] All covers loaded from cache retry");
                _isFetchingCovers = false;
                if (retryLoaded)
                    RefreshItems();
                return;
            }

            var totalCount = allFiles.Count;
            StatusText = $"正在获取封面 (0/{totalCount})...";

            var completedCount = 0;
            var anyLoaded = false;
            var http = new Windows.Web.Http.HttpClient();
            var semaphore = new SemaphoreSlim(App.MaxConcurrentRequests);
            var tasks = new System.Collections.Generic.List<Task>();

            foreach (var file in allFiles)
            {
                tasks.Add(Task.Run(async () =>
                {
                    await semaphore.WaitAsync();
                    try
                    {
                        var title = file.Title ?? file.Name;
                        var artist = file.Artist ?? "";
                        string coverUrl = null;

                        var qqService = new QQMusicService();
                        var netEaseService = new NetEaseService();

                        System.Diagnostics.Debug.WriteLine($"[FetchCovers] Searching: {title} - {artist}");

                        var neResult = await netEaseService.SearchAsync(title, artist);
                        if (neResult?.CoverUrl != null)
                            coverUrl = neResult.CoverUrl;

                        if (coverUrl == null)
                        {
                            var qqResult = await qqService.SearchAsync(title, artist);
                            if (qqResult?.CoverUrl != null)
                                coverUrl = qqResult.CoverUrl;
                        }

                        if (coverUrl == null)
                        {
                            System.Diagnostics.Debug.WriteLine($"[FetchCovers] No cover URL found for: {title}");
                            return;
                        }

                        System.Diagnostics.Debug.WriteLine($"[FetchCovers] Downloading: {coverUrl}");

                        var response = await http.GetAsync(new System.Uri(coverUrl));
                        if (!response.IsSuccessStatusCode) return;

                        var buffer = await response.Content.ReadAsBufferAsync();
                        if (buffer.Length == 0) return;

                        var bytes = new byte[buffer.Length];
                        using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(buffer))
                        {
                            reader.ReadBytes(bytes);
                        }

                        await App.CoverArt.SaveCoverToIncydeAsync(file, bytes);

                        var bmp = new Windows.UI.Xaml.Media.Imaging.BitmapImage();
                        using (var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream())
                        {
                            await stream.WriteAsync(buffer);
                            stream.Seek(0);
                            await bmp.SetSourceAsync(stream);
                        }

                        await dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
                        {
                            file.CoverImage = bmp;
                        });

                        anyLoaded = true;
                    }
                    catch (System.Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[FetchCovers] ERROR: {ex.GetType().Name}: {ex.Message}");
                    }
                    finally
                    {
                        semaphore.Release();
                        var done = System.Threading.Interlocked.Increment(ref completedCount);
                        var status = $"正在获取封面 ({done}/{totalCount})...";
                        var _ = dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
                        {
                            StatusText = status;
                        });
                    }
                }));
            }

            await Task.WhenAll(tasks);

            System.Diagnostics.Debug.WriteLine($"[FetchCovers] Done. anyLoaded={anyLoaded}");
            StatusText = null;
            _isFetchingCovers = false;
            if (anyLoaded)
                RefreshItems();
        }

        /// <summary>
        /// 二次尝试从 .incyde 缓存加载缺失的封面，作为启动时 GetLocalCoverAsync 的补偿
        /// </summary>
        private async Task<bool> TryLoadMissingFromCacheAsync(
            System.Collections.Generic.List<AudioFile> files,
            Windows.UI.Core.CoreDispatcher dispatcher)
        {
            var anyLoaded = false;
            foreach (var file in files)
            {
                if (file.CoverImage != null) continue;
                try
                {
                    var cachedFile = await App.Cache.GetCachedCoverFileAsync(file);
                    if (cachedFile == null) continue;

                    var stream = await cachedFile.OpenReadAsync();
                    var bmp = new Windows.UI.Xaml.Media.Imaging.BitmapImage();
                    bmp.DecodePixelWidth = 200;
                    await bmp.SetSourceAsync(stream);

                    await dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
                    {
                        file.CoverImage = bmp;
                        file.CoverSource = Models.CoverSource.Cached;
                    });
                    anyLoaded = true;
                    System.Diagnostics.Debug.WriteLine($"[FetchCovers] Retry cache hit: {file.Name}");
                }
                catch (System.Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[FetchCovers] Retry cache error for {file.Name}: {ex.Message}");
                }
            }
            return anyLoaded;
        }

        public async Task AddLibraryAsync()
        {
            var picker = new FolderPicker();
            picker.SuggestedStartLocation = PickerLocationId.MusicLibrary;
            picker.FileTypeFilter.Add("*");

            var folder = await picker.PickSingleFolderAsync();
            if (folder == null) return;

            var library = await App.Library.AddLibraryAsync(folder);
            Libraries.Add(library);
            NavigateToLibrary(library);
        }

        public void NavigateToLibrary(Library library)
        {
            CurrentLibrary = library;
            IsInFolder = false;
            RefreshItems();
        }

        private void OnItemTapped(LibraryItem item)
        {
            if (item is AudioFolder folder)
            {
                _currentFolder = folder;
                IsInFolder = true;
                RefreshItems();
            }
            else if (item is AudioFile file)
            {
                if (_isInFolder && _currentFolder != null)
                {
                    var index = _currentFolder.Files.IndexOf(file);
                    _ = App.Playback.PlayQueueAsync(_currentFolder.Files, index);
                }
                else
                {
                    _ = App.Playback.PlayAsync(file);
                }
            }
        }

        private void GoBack()
        {
            IsInFolder = false;
            _currentFolder = null;
            RefreshItems();
        }

        public event System.EventHandler ItemsRefreshed;

        private void RefreshItems()
        {
            Items.Clear();
            if (CurrentLibrary == null) return;

            if (IsInFolder && _currentFolder != null)
            {
                foreach (var file in _currentFolder.Files)
                    Items.Add(file);
            }
            else
            {
                var browseItems = App.Library.GetBrowseItems(CurrentLibrary);
                foreach (var item in browseItems)
                    Items.Add(item);
            }

            RaisePropertyChanged(nameof(Title));
            RaisePropertyChanged(nameof(IsEmpty));
            RaisePropertyChanged(nameof(BackButtonVisibility));
            ItemsRefreshed?.Invoke(this, System.EventArgs.Empty);
        }

        private void ApplySearch()
        {
            if (string.IsNullOrWhiteSpace(_searchQuery))
            {
                RefreshItems();
                return;
            }

            var query = _searchQuery.ToLowerInvariant();
            Items.Clear();

            if (CurrentLibrary == null) return;

            foreach (var folder in CurrentLibrary.Folders)
            {
                if (folder.Name != null && folder.Name.ToLowerInvariant().Contains(query))
                    Items.Add(folder);

                foreach (var file in folder.Files)
                {
                    if (MatchesSearch(file, query))
                        Items.Add(file);
                }
            }

            foreach (var file in CurrentLibrary.RootFiles)
            {
                if (MatchesSearch(file, query))
                    Items.Add(file);
            }

            RaisePropertyChanged(nameof(IsEmpty));
            ItemsRefreshed?.Invoke(this, EventArgs.Empty);
        }

        private static bool MatchesSearch(AudioFile file, string query)
        {
            if (file.Name != null && file.Name.ToLowerInvariant().Contains(query)) return true;
            if (file.Title != null && file.Title.ToLowerInvariant().Contains(query)) return true;
            if (file.Artist != null && file.Artist.ToLowerInvariant().Contains(query)) return true;
            if (file.Album != null && file.Album.ToLowerInvariant().Contains(query)) return true;
            return false;
        }

        public async System.Threading.Tasks.Task PlaySelectedAsync(System.Collections.Generic.List<AudioFile> selected)
        {
            if (selected.Count > 0)
                await App.Playback.PlayQueueAsync(selected, 0);
            IsMultiSelect = false;
        }

        public async System.Threading.Tasks.Task AddSelectedToPlaylistAsync(
            System.Collections.Generic.List<AudioFile> selected, Playlist playlist)
        {
            await App.Playlists.AddTracksAsync(playlist, selected);
            IsMultiSelect = false;
        }
    }
}
