using System;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Incyde.Services;
using Incyde.Services.Online;
using Incyde.ViewModels;
using Incyde.Views;

namespace Incyde
{
    sealed partial class App : Application
    {
        private const string ThemeSettingKey = "AppTheme";
        private const string ChineseFontKey = "ChineseFont";
        private const string EnglishFontKey = "EnglishFont";

        public static PlaybackService Playback { get; private set; }
        public static LibraryService Library { get; private set; }
        public static MetadataService Metadata { get; private set; }
        public static CoverArtService CoverArt { get; private set; }
        public static CacheService Cache { get; private set; }
        public static PlaylistService Playlists { get; private set; }
        public static NeteaseApiClient Netease { get; private set; }
        public static FavoritesService Favorites { get; private set; }
        public static DownloadService Downloads { get; private set; }
        public static StreamCacheService StreamCache { get; private set; }
        public static PlayerViewModel Player { get; private set; }

        /// <summary>当前登录的网易云账号（未登录为 null）。登录页/状态查询后设置。</summary>
        public static Incyde.Models.NeteaseAccount CurrentAccount { get; set; }

        private const string MaxConcurrentKey = "MaxConcurrentRequests";

        public static int MaxConcurrentRequests { get; private set; } = 3;

        public App()
        {
            LoadTheme();
            LoadMaxConcurrentRequests();
            this.UnhandledException += OnUnhandledException;
            this.InitializeComponent();
            this.Suspending += OnSuspending;

            Cache = new CacheService();
            Metadata = new MetadataService();
            CoverArt = new CoverArtService(Cache);
            Library = new LibraryService(Metadata);
            Playback = new PlaybackService();
            Playlists = new PlaylistService();
            Netease = new NeteaseApiClient();
            // 启动即把持久化的登录 cookie 写回，保持登录态
            Netease.RestorePersistedCookies();
            // 恢复在线音质设置
            var savedQuality = ApplicationData.Current.LocalSettings.Values["PlayQuality"] as string;
            if (!string.IsNullOrEmpty(savedQuality)) NeteaseApiClient.PlayLevel = savedQuality;
            Favorites = new FavoritesService();
            Downloads = new DownloadService();
            StreamCache = new StreamCacheService();

            // 在线曲目播放时：①已下载的本地文件 ②流式缓存（听过即存）③网易云现取地址（有时效）
            // 现取地址若为可直接下载的音频文件，顺手丢进流式缓存，下次重播走本地、省流量、可离线。
            Playback.OnlineUrlResolver = async track =>
            {
                // 标记当前在播曲目，容量淘汰时绝不删正被打开的缓存源
                StreamCache.NowPlayingId = track.OnlineId;

                var local = Downloads.GetLocalPlayUri(track.OnlineId);
                if (!string.IsNullOrEmpty(local)) return local;

                var cached = StreamCache.TryGetPath(track.OnlineId);
                // 命中索引还要确认文件真在（可能被清缓存/淘汰删掉），否则回退现取，避免播放静默失败
                if (!string.IsNullOrEmpty(cached) && System.IO.File.Exists(cached))
                    return "ms-appdata:///local/streamcache/" + System.IO.Path.GetFileName(cached);

                var url = await Netease.ResolvePlayUrlAsync(track.OnlineId);
                if (!string.IsNullOrEmpty(url) && IsCacheableAudioUrl(url))
                {
                    var ignore = StreamCache.CacheAsync(track, url); // 后台缓存，不阻塞起播
                }
                return url;
            };
        }

        // 只缓存指向单个音频文件的直链（.mp3/.flac/.m4a/.aac），
        // 避免把 m3u8 之类的流清单当成音频字节缓存下来导致重播损坏。
        private static bool IsCacheableAudioUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            var u = url.ToLowerInvariant();
            int q = u.IndexOf('?');
            if (q >= 0) u = u.Substring(0, q);
            return u.EndsWith(".mp3") || u.EndsWith(".flac") || u.EndsWith(".m4a") || u.EndsWith(".aac");
        }

        private void OnUnhandledException(object sender, Windows.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            // 同步写入 LocalSettings（崩溃处理里可靠，无需 await），下次启动弹窗显示真实异常。
            try
            {
                var detail = e.Exception != null ? e.Exception.ToString() : e.Message;
                ApplicationData.Current.LocalSettings.Values["LastCrash"] = detail;
            }
            catch { }

            System.Diagnostics.Debug.WriteLine($"[App] UNHANDLED: {e.Message}");
            System.Diagnostics.Debug.WriteLine($"[App] Exception: {e.Exception}");
            System.Diagnostics.Debug.WriteLine($"[App] StackTrace: {e.Exception?.StackTrace}");
#if DEBUG
            e.Handled = true;
#else
            e.Handled = false;
#endif
        }

        /// <summary>
        /// 若上次运行记录了未处理异常，启动后弹窗显示，便于真机上无调试器也能看到崩溃原因。
        /// </summary>
        private async System.Threading.Tasks.Task ShowLastCrashIfAnyAsync()
        {
            try
            {
                var settings = ApplicationData.Current.LocalSettings;
                var crash = settings.Values["LastCrash"] as string;
                if (string.IsNullOrEmpty(crash)) return;
                settings.Values.Remove("LastCrash");

                var text = crash.Length > 1500 ? crash.Substring(0, 1500) : crash;
                var dialog = new ContentDialog
                {
                    Title = "上次崩溃信息",
                    Content = new ScrollViewer
                    {
                        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }
                    },
                    CloseButtonText = "关闭"
                };
                await dialog.ShowAsync();
            }
            catch { }
        }

        protected override async void OnLaunched(LaunchActivatedEventArgs e)
        {
            var rootFrame = EnsureRootFrame();

            if (e.PrelaunchActivated == false)
            {
                if (rootFrame.Content == null)
                {
                    rootFrame.Navigate(typeof(MainPage), e.Arguments);
                }
                Window.Current.Activate();

                // 启动后若发现上次崩溃记录，弹窗显示真实异常（不阻塞后续加载）
                var crashReport = ShowLastCrashIfAnyAsync();

                // 仅在真正激活（非预启动）时做重活：加载库/歌单/收藏/下载/流缓存索引、
                // 恢复播放状态、回填账号。预启动没有可见窗口，不该跑这些网络/磁盘重活，
                // 否则会在后台重复初始化并与真正启动时的初始化撞车。
                await InitServicesOnceAsync();
            }
        }

        /// <summary>
        /// 通过文件关联打开音频（资源管理器“用律栖打开”/其他应用分享文件）。
        /// 不重写此方法，OnActivated 会走默认逻辑、丢弃 FileActivatedEventArgs.Files，
        /// 清单里声明的 .mp3/.flac/... 关联将形同虚设（点开文件只是空启动到主页）。
        /// </summary>
        protected override async void OnFileActivated(FileActivatedEventArgs args)
        {
            var rootFrame = EnsureRootFrame();
            if (rootFrame.Content == null)
                rootFrame.Navigate(typeof(MainPage));
            Window.Current.Activate();

            await InitServicesOnceAsync();

            try
            {
                var tracks = new System.Collections.Generic.List<Incyde.Models.AudioFile>();
                foreach (var item in args.Files)
                {
                    var file = item as StorageFile;
                    if (file == null) continue;
                    tracks.Add(new Incyde.Models.AudioFile
                    {
                        Name = file.DisplayName,
                        File = file,
                        FilePath = file.Path
                    });
                }
                if (tracks.Count > 0)
                    await Playback.PlayQueueAsync(tracks, 0);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[App] OnFileActivated error: {ex}");
            }
        }

        /// <summary>确保根 Frame、共享 Player VM、外观资源就绪；launch / file 激活共用。</summary>
        private Frame EnsureRootFrame()
        {
            var rootFrame = Window.Current.Content as Frame;
            if (rootFrame == null)
            {
                rootFrame = new Frame();
                rootFrame.NavigationFailed += OnNavigationFailed;
                Window.Current.Content = rootFrame;
            }

            if (Player == null)
                Player = new PlayerViewModel();

            ApplyAppearanceResources();
            return rootFrame;
        }

        private bool _servicesInitialized;
        private readonly System.Threading.SemaphoreSlim _initLock =
            new System.Threading.SemaphoreSlim(1, 1);

        /// <summary>
        /// 加载持久化数据 + 恢复播放状态 + 回填账号。多次激活（启动/文件打开）只跑一次，
        /// 避免重复 Add 库导致重复项。失败保持已置位（与旧行为一致：每进程一次，不重试）。
        /// </summary>
        private async System.Threading.Tasks.Task InitServicesOnceAsync()
        {
            if (_servicesInitialized) return;
            await _initLock.WaitAsync();

            try
            {
                if (_servicesInitialized) return;

                await System.Threading.Tasks.Task.WhenAll(
                    Library.LoadSavedLibrariesAsync(),
                    Playlists.LoadAsync(),
                    Favorites.LoadAsync(),
                    Downloads.LoadAsync(),
                    StreamCache.InitAsync());

                // 恢复播放状态（队列、播放模式、最近播放列表）
                var restored = await Playback.RestoreStateAsync();
                if (restored)
                {
                    // 告知 PlayerViewModel 已恢复的状态
                    Player.RefreshFromPlayback();
                }

                // 若持久化 cookie 仍有效，拉一次账号信息（用于设置页/发现页显示昵称）
                if (Netease.IsLoggedIn && CurrentAccount == null)
                {
                    try { CurrentAccount = await Netease.GetLoginStatusAsync(); }
                    catch { }
                }

                _servicesInitialized = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[App] InitServices error: {ex}");
            }
            finally
            {
                _initLock.Release();
            }
        }

        void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            throw new Exception("Failed to load Page " + e.SourcePageType.FullName);
        }

        private async void OnSuspending(object sender, SuspendingEventArgs e)
        {
            // 必须 await 写入完成后再放行 deferral，否则进程会在文件写完前被冻结/终止，丢失状态
            var deferral = e.SuspendingOperation.GetDeferral();
            try
            {
                await Playback.SaveStateAsync();
            }
            finally
            {
                deferral.Complete();
            }
        }

        private void LoadTheme()
        {
            var settings = ApplicationData.Current.LocalSettings;
            var value = settings.Values[ThemeSettingKey] as string;
            if (value == "Light")
                this.RequestedTheme = ApplicationTheme.Light;
            else if (value == "Dark")
                this.RequestedTheme = ApplicationTheme.Dark;
            else if (value == "Medieval")
                this.RequestedTheme = ApplicationTheme.Light;
        }

        public static void SetTheme(string theme)
        {
            var settings = ApplicationData.Current.LocalSettings;
            settings.Values[ThemeSettingKey] = theme;
        }

        public static string GetThemeSetting()
        {
            var settings = ApplicationData.Current.LocalSettings;
            return settings.Values[ThemeSettingKey] as string ?? "System";
        }

        public static string GetChineseFont()
        {
            var settings = ApplicationData.Current.LocalSettings;
            return settings.Values[ChineseFontKey] as string ?? "KaiTi";
        }

        public static string GetEnglishFont()
        {
            var settings = ApplicationData.Current.LocalSettings;
            return settings.Values[EnglishFontKey] as string ?? "Garamond";
        }

        public static void SetChineseFont(string fontName)
        {
            var settings = ApplicationData.Current.LocalSettings;
            settings.Values[ChineseFontKey] = string.IsNullOrWhiteSpace(fontName) ? "KaiTi" : fontName.Trim();
            ApplyFontResource();
        }

        public static void SetEnglishFont(string fontName)
        {
            var settings = ApplicationData.Current.LocalSettings;
            settings.Values[EnglishFontKey] = string.IsNullOrWhiteSpace(fontName) ? "Garamond" : fontName.Trim();
            ApplyFontResource();
        }

        private static void ApplyAppearanceResources(ResourceDictionary resources)
        {
            ApplyFontResource(resources);

            if (GetThemeSetting() != "Medieval")
                return;

            var dictionaries = resources.ThemeDictionaries;
            var lightDictionary = dictionaries["Light"] as ResourceDictionary;
            if (lightDictionary == null)
                return;

            lightDictionary["PageBackgroundBrush"] = new ImageBrush
            {
                ImageSource = new BitmapImage(new Uri("ms-appx:///Assets/Themes/MedievalParchment.png")),
                Stretch = Stretch.UniformToFill
            };
            lightDictionary["PrimaryTextBrush"] = new SolidColorBrush(Color.FromArgb(255, 35, 24, 16));
            lightDictionary["SecondaryTextBrush"] = new SolidColorBrush(Color.FromArgb(255, 82, 55, 34));
            lightDictionary["SurfaceBrush"] = new SolidColorBrush(Color.FromArgb(255, 246, 232, 198));
            lightDictionary["AccentBrush"] = new SolidColorBrush(Color.FromArgb(255, 124, 32, 28));
            lightDictionary["PaneBrush"] = new SolidColorBrush(Color.FromArgb(255, 232, 202, 140));
        }

        private static void ApplyFontResource()
        {
            try
            {
                var resources = Current?.Resources;
                if (resources == null)
                    return;

                ApplyFontResource(resources);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[App] ApplyFontResource skipped: {ex.Message}");
            }
        }

        private static void ApplyAppearanceResources()
        {
            try
            {
                var resources = Current?.Resources;
                if (resources == null)
                    return;

                ApplyAppearanceResources(resources);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[App] ApplyAppearanceResources skipped: {ex.Message}");
            }
        }

        private static void ApplyFontResource(ResourceDictionary resources)
        {
            resources["AppContentFontFamily"] = new FontFamily($"{GetEnglishFont()}, {GetChineseFont()}");
        }

        private void LoadMaxConcurrentRequests()
        {
            var settings = ApplicationData.Current.LocalSettings;
            var value = settings.Values[MaxConcurrentKey];
            if (value != null && value is int)
            {
                var intVal = (int)value;
                if (intVal > 0)
                    MaxConcurrentRequests = intVal;
            }
        }

        public static void SetMaxConcurrentRequests(int value)
        {
            if (value < 1) value = 1;
            if (value > 16) value = 16;
            MaxConcurrentRequests = value;
            var settings = ApplicationData.Current.LocalSettings;
            settings.Values[MaxConcurrentKey] = value;
        }
    }
}
