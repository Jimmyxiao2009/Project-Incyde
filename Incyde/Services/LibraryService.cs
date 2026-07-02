using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Incyde.Models;

namespace Incyde.Services
{
    public class LibraryService
    {
        private static readonly string[] SupportedExtensions =
            { ".mp3", ".flac", ".aac", ".m4a", ".wav", ".wma", ".ogg" };

        private const string LibraryTokensKey = "LibraryTokens";

        private readonly MetadataService _metadata;
        private readonly CoverArtService _coverArt;

        public List<Library> Libraries { get; } = new List<Library>();

        public event EventHandler LibrariesChanged;
        public event EventHandler MetadataLoaded;

        /// <summary>
        /// 元数据加载进度。参数为 (completed, total)
        /// </summary>
        public event EventHandler<MetadataProgressEventArgs> MetadataProgress;

        public class MetadataProgressEventArgs : EventArgs
        {
            public int Completed { get; set; }
            public int Total { get; set; }
        }

        public LibraryService(MetadataService metadata, CoverArtService coverArt)
        {
            _metadata = metadata;
            _coverArt = coverArt;
        }

        public async Task LoadSavedLibrariesAsync()
        {
            var settings = ApplicationData.Current.LocalSettings;
            var tokensRaw = settings.Values[LibraryTokensKey] as string;
            if (string.IsNullOrEmpty(tokensRaw)) return;

            var tokens = tokensRaw.Split('|');
            foreach (var token in tokens)
            {
                if (string.IsNullOrEmpty(token)) continue;
                if (!StorageApplicationPermissions.FutureAccessList.ContainsItem(token)) continue;

                try
                {
                    var folder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(token);
                    var library = new Library
                    {
                        Name = folder.DisplayName,
                        RootPath = folder.Path,
                        RootFolder = folder,
                        AccessToken = token
                    };
                    await ScanLibraryAsync(library);
                    Libraries.Add(library);
                }
                catch { }
            }

            LibrariesChanged?.Invoke(this, EventArgs.Empty);

            foreach (var library in Libraries)
                await LoadMetadataAsync(library);
        }

        public async Task<Library> AddLibraryAsync(StorageFolder rootFolder)
        {
            var token = StorageApplicationPermissions.FutureAccessList.Add(rootFolder);

            var library = new Library
            {
                Name = rootFolder.DisplayName,
                RootPath = rootFolder.Path,
                RootFolder = rootFolder,
                AccessToken = token
            };

            await ScanLibraryAsync(library);
            Libraries.Add(library);
            SaveTokens();
            return library;
        }

        public void RemoveLibrary(Library library)
        {
            if (!string.IsNullOrEmpty(library.AccessToken))
            {
                if (StorageApplicationPermissions.FutureAccessList.ContainsItem(library.AccessToken))
                    StorageApplicationPermissions.FutureAccessList.Remove(library.AccessToken);
            }
            Libraries.Remove(library);
            SaveTokens();
        }

        public async Task ScanLibraryAsync(Library library)
        {
            library.Folders.Clear();
            library.RootFiles.Clear();

            var subFolders = await library.RootFolder.GetFoldersAsync();
            foreach (var folder in subFolders.OrderBy(f => f.DisplayName))
            {
                var audioFolder = await ScanFolderAsync(folder);
                if (audioFolder.Files.Count > 0)
                    library.Folders.Add(audioFolder);
            }

            var rootFiles = await GetAudioFilesAsync(library.RootFolder);
            library.RootFiles.AddRange(rootFiles.OrderBy(f => f.Name));
        }

        private async Task<AudioFolder> ScanFolderAsync(StorageFolder folder)
        {
            var audioFolder = new AudioFolder
            {
                Name = folder.DisplayName,
                Folder = folder,
                FolderPath = folder.Path
            };

            var files = await GetAudioFilesAsync(folder);
            audioFolder.Files.AddRange(files.OrderBy(f => f.Name));
            return audioFolder;
        }

        private async Task<List<AudioFile>> GetAudioFilesAsync(StorageFolder folder)
        {
            var result = new List<AudioFile>();
            var files = await folder.GetFilesAsync();

            foreach (var file in files)
            {
                if (!SupportedExtensions.Contains(file.FileType.ToLowerInvariant()))
                    continue;

                var audioFile = new AudioFile
                {
                    Name = file.DisplayName,
                    File = file,
                    FilePath = file.Path
                };

                result.Add(audioFile);
            }

            return result;
        }

        public async Task LoadMetadataAsync(Library library)
        {
            var allFiles = new List<AudioFile>();
            foreach (var folder in library.Folders)
                allFiles.AddRange(folder.Files);
            allFiles.AddRange(library.RootFiles);

            var totalFiles = allFiles.Count;
            System.Diagnostics.Debug.WriteLine($"[Library] LoadMetadata: {totalFiles} files, concurrency={App.MaxConcurrentRequests}");

            if (totalFiles == 0)
            {
                LibrariesChanged?.Invoke(this, EventArgs.Empty);
                MetadataLoaded?.Invoke(this, EventArgs.Empty);
                return;
            }

            // 获取 UI 调度器，用于线程间通信
            var dispatcher = Windows.ApplicationModel.Core.CoreApplication.MainView.CoreWindow.Dispatcher;

            // 使用 SemaphoreSlim 控制并发 I/O
            var concurrency = App.MaxConcurrentRequests > 0 ? App.MaxConcurrentRequests : 4;
            if (concurrency < 1) concurrency = 1;
            var semaphore = new SemaphoreSlim(concurrency);

            var completedCount = 0;
            var progressBatchSize = Math.Max(1, totalFiles / 20); // 约 5% 一次
            var tasks = new List<Task>();

            foreach (var audioFile in allFiles)
            {
                tasks.Add(Task.Run(async () =>
                {
                    await semaphore.WaitAsync();
                    try
                    {
                        await _metadata.PopulateAsync(audioFile);

                        var cover = await _coverArt.GetLocalCoverAsync(audioFile);
                        if (cover != null)
                        {
                            await dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
                            {
                                audioFile.CoverImage = cover;
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Library] Metadata error for {audioFile.Name}: {ex.Message}");
                    }
                    finally
                    {
                        var done = Interlocked.Increment(ref completedCount);
                        semaphore.Release();

                        // 每完成一批就通知进度，让 UI 逐步刷新
                        if (done % progressBatchSize == 0 || done == totalFiles)
                        {
                            var args = new MetadataProgressEventArgs { Completed = done, Total = totalFiles };
                            var _ = dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
                            {
                                MetadataProgress?.Invoke(this, args);
                            });
                        }
                    }
                }));
            }

            await Task.WhenAll(tasks);

            System.Diagnostics.Debug.WriteLine("[Library] LoadMetadata: all done");
            LibrariesChanged?.Invoke(this, EventArgs.Empty);
            MetadataLoaded?.Invoke(this, EventArgs.Empty);
        }

        public List<LibraryItem> GetBrowseItems(Library library)
        {
            var items = new List<LibraryItem>();
            items.AddRange(library.Folders.OrderBy(f => f.Name));
            items.AddRange(library.RootFiles.OrderBy(f => f.Name));
            return items;
        }

        private void SaveTokens()
        {
            var tokens = string.Join("|", Libraries
                .Where(l => !string.IsNullOrEmpty(l.AccessToken))
                .Select(l => l.AccessToken));
            var settings = ApplicationData.Current.LocalSettings;
            settings.Values[LibraryTokensKey] = tokens;
        }
    }
}
