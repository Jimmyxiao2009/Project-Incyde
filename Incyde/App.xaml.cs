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
        public static PlayerViewModel Player { get; private set; }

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
            Library = new LibraryService(Metadata, CoverArt);
            Playback = new PlaybackService();
            Playlists = new PlaylistService();
        }

        private void OnUnhandledException(object sender, Windows.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            System.Diagnostics.Debug.WriteLine($"[App] UNHANDLED: {e.Message}");
            System.Diagnostics.Debug.WriteLine($"[App] Exception: {e.Exception}");
            System.Diagnostics.Debug.WriteLine($"[App] StackTrace: {e.Exception?.StackTrace}");
            e.Handled = true;
        }

        protected override async void OnLaunched(LaunchActivatedEventArgs e)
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

            if (e.PrelaunchActivated == false)
            {
                if (rootFrame.Content == null)
                {
                    rootFrame.Navigate(typeof(MainPage), e.Arguments);
                }
                Window.Current.Activate();
            }

            try
            {
                await System.Threading.Tasks.Task.WhenAll(
                    Library.LoadSavedLibrariesAsync(),
                    Playlists.LoadAsync());

                // 恢复播放状态（队列、播放模式、最近播放列表）
                var restored = await Playback.RestoreStateAsync();
                if (restored)
                {
                    // 告知 PlayerViewModel 已恢复的状态
                    Player.RefreshFromPlayback();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[App] OnLaunched error: {ex}");
            }
        }

        void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            throw new Exception("Failed to load Page " + e.SourcePageType.FullName);
        }

        private async void OnSuspending(object sender, SuspendingEventArgs e)
        {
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
