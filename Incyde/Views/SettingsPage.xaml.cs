using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Incyde.Models;
using Incyde.ViewModels;

namespace Incyde.Views
{
    public sealed partial class SettingsPage : Page
    {
        public SettingsViewModel ViewModel { get; } = new SettingsViewModel();

        public SettingsPage()
        {
            this.InitializeComponent();
            this.Loaded += OnPageLoaded;
        }

        // 阶段一真机排雷：一键测试「TLS 握手 + weapi 加密 + 搜索」，结果分三类显示。
        private async void OnTestNetEaseClick(object sender, RoutedEventArgs e)
        {
            NetEaseTestButton.IsEnabled = false;
            string result;
            try
            {
                result = await App.Netease.DiagnoseAsync();
            }
            catch (System.Exception ex)
            {
                result = "✗ 异常：" + ex.Message;
            }
            finally
            {
                NetEaseTestButton.IsEnabled = true;
            }

            var dialog = new ContentDialog
            {
                Title = "网易云连接测试",
                Content = new TextBlock { Text = result, TextWrapping = TextWrapping.Wrap },
                CloseButtonText = "关闭"
            };
            await dialog.ShowAsync();
        }

        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            var initVal = (double)ViewModel.MaxConcurrentRequests;
            ThreadSlider.Value = initVal;
            ThreadCountDisplay.Text = ViewModel.MaxConcurrentRequests.ToString();
            UpdateLoginDisplay();
            InitQualityCombo();
            var ignored = RefreshCacheSizeAsync();
        }

        private async System.Threading.Tasks.Task RefreshCacheSizeAsync()
        {
            if (CacheSizeText == null) return;

            var cache = App.StreamCache;
            if (cache == null)
            {
                CacheSizeText.Text = "在线缓存：0.0 MB";
                return;
            }

            CacheSizeText.Text = "计算中…";
            try
            {
                long bytes = await cache.GetCacheSizeBytesAsync();
                double mb = bytes / 1048576.0;
                CacheSizeText.Text = "在线缓存：" + mb.ToString("0.0") + " MB";
            }
            catch (System.Exception)
            {
                CacheSizeText.Text = "在线缓存：— MB";
            }
        }

        private async void OnClearCacheClick(object sender, RoutedEventArgs e)
        {
            var cache = App.StreamCache;
            if (cache == null) return;

            var confirm = new ContentDialog
            {
                Title = "清除缓存",
                Content = "清除所有在线缓存？",
                PrimaryButtonText = "清除",
                CloseButtonText = "取消"
            };
            var result = await confirm.ShowAsync();
            if (result != ContentDialogResult.Primary) return;

            ClearCacheButton.IsEnabled = false;
            try
            {
                await cache.ClearAsync();
                await RefreshCacheSizeAsync();
            }
            catch (System.Exception)
            {
                if (CacheSizeText != null)
                    CacheSizeText.Text = "清除失败";
            }
            finally
            {
                ClearCacheButton.IsEnabled = true;
            }
        }

        private void InitQualityCombo()
        {
            var level = Incyde.Services.Online.NeteaseApiClient.PlayLevel;
            int idx;
            switch (level)
            {
                case "standard": idx = 0; break;
                case "lossless": idx = 2; break;
                case "hires": idx = 3; break;
                default: idx = 1; break; // exhigh
            }
            QualityCombo.SelectedIndex = idx;
        }

        private void OnQualityChanged(object sender, SelectionChangedEventArgs e)
        {
            if (QualityCombo == null) return;
            string level;
            switch (QualityCombo.SelectedIndex)
            {
                case 0: level = "standard"; break;
                case 2: level = "lossless"; break;
                case 3: level = "hires"; break;
                default: level = "exhigh"; break;
            }
            Incyde.Services.Online.NeteaseApiClient.PlayLevel = level;
            Windows.Storage.ApplicationData.Current.LocalSettings.Values["PlayQuality"] = level;
        }

        private void UpdateLoginDisplay()
        {
            if (App.Netease.IsLoggedIn)
            {
                var acc = App.CurrentAccount;
                LoginTitleText.Text = acc != null && !string.IsNullOrEmpty(acc.Nickname)
                    ? acc.Nickname : "已登录网易云";
                LoginSubText.Text = "点击查看账号或退出登录";
            }
            else
            {
                LoginTitleText.Text = "扫码登录网易云";
                LoginSubText.Text = "登录后可用我的歌单、更高音质、收藏同步";
            }
        }

        private void OnNetEaseLoginClick(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(LoginPage));
        }

        private void OnBackClick(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack)
                Frame.GoBack();
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }

        private void OnThreadCountChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (ThreadCountDisplay == null) return;
            var intVal = (int)e.NewValue;
            ViewModel.MaxConcurrentRequests = intVal;
            ThreadCountDisplay.Text = intVal.ToString();
        }

        private void OnThemeSettingsClick(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(ThemeSettingsPage));
        }

        private void OnRescanClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var lib = btn?.Tag as Library;
            if (lib != null)
                ViewModel.RescanLibraryCommand.Execute(lib);
        }

        private void OnRemoveClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var lib = btn?.Tag as Library;
            if (lib != null)
                ViewModel.RemoveLibraryCommand.Execute(lib);
        }
    }
}
