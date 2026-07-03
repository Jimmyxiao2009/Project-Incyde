using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Incyde.Models;

namespace Incyde.Views
{
    /// <summary>
    /// 网易云扫码登录。用网易云 App 扫二维码 → 轮询确认 → 写入并持久化登录 cookie。
    /// 二维码图像暂用公共生成服务渲染 codekey URL；登录与持久化全在本地完成。
    /// </summary>
    public sealed partial class LoginPage : Page
    {
        private DispatcherTimer _timer;
        private string _unikey;
        private bool _checking;

        public LoginPage()
        {
            this.InitializeComponent();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (App.Netease.IsLoggedIn)
            {
                var acc = App.CurrentAccount ?? await App.Netease.GetLoginStatusAsync();
                if (acc != null)
                {
                    App.CurrentAccount = acc;
                    ShowAccount(acc);
                    return;
                }
                // cookie 在但取不到账号，按未登录处理
            }
            await StartQrAsync();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            StopTimer();
        }

        private async System.Threading.Tasks.Task StartQrAsync()
        {
            AccountPanel.Visibility = Visibility.Collapsed;
            QrPanel.Visibility = Visibility.Visible;
            QrStatus.Text = "正在获取二维码…";

            string unikey = await App.Netease.GetLoginQrKeyAsync();
            if (string.IsNullOrEmpty(unikey))
            {
                QrStatus.Text = "二维码获取失败，请检查网络后点刷新";
                return;
            }
            _unikey = unikey;

            var codeUrl = App.Netease.BuildQrCodeUrl(unikey);
            var qrImgUrl = "https://api.qrserver.com/v1/create-qr-code/?size=320x320&data="
                + Uri.EscapeDataString(codeUrl);
            try { QrImage.Source = new BitmapImage(new Uri(qrImgUrl)); }
            catch { }

            QrStatus.Text = "请打开网易云音乐 App，用「扫一扫」扫描上方二维码登录";
            StartTimer();
        }

        private void StartTimer()
        {
            StopTimer();
            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(2500);
            _timer.Tick += OnTick;
            _timer.Start();
        }

        private void StopTimer()
        {
            if (_timer != null)
            {
                _timer.Stop();
                _timer.Tick -= OnTick;
                _timer = null;
            }
        }

        private async void OnTick(object sender, object e)
        {
            if (_checking || string.IsNullOrEmpty(_unikey)) return;
            _checking = true;
            try
            {
                int code = await App.Netease.CheckQrLoginAsync(_unikey);
                if (code == 803)
                {
                    StopTimer();
                    QrStatus.Text = "登录成功，正在获取账号…";
                    var acc = await App.Netease.GetLoginStatusAsync();
                    App.CurrentAccount = acc;
                    if (acc != null) ShowAccount(acc);
                    else QrStatus.Text = "登录成功";
                }
                else if (code == 802)
                {
                    QrStatus.Text = "已扫描，请在手机上点击确认登录";
                }
                else if (code == 800)
                {
                    StopTimer();
                    QrStatus.Text = "二维码已过期，正在刷新…";
                    await StartQrAsync();
                }
                else if (code == 801)
                {
                    QrStatus.Text = "请用网易云音乐 App「扫一扫」扫描上方二维码";
                }
                else
                {
                    // 其它/未知码（如风控 8810、参数错误）直接显示，便于真机无调试器时定位
                    QrStatus.Text = "等待登录…(状态码 " + code + ")";
                }
            }
            catch (Exception ex)
            {
                // 之前静默吞掉轮询异常，导致“扫码后无反应”时完全看不到原因。
                // 显示出来：若每次轮询都抛错，这里会持续提示真实异常（网络/解析/接口变更）。
                QrStatus.Text = "登录轮询出错：" + ex.Message;
                System.Diagnostics.Debug.WriteLine($"[Login] poll error: {ex}");
            }
            finally { _checking = false; }
        }

        private void ShowAccount(NeteaseAccount acc)
        {
            StopTimer();
            QrPanel.Visibility = Visibility.Collapsed;
            AccountPanel.Visibility = Visibility.Visible;
            NicknameText.Text = acc.Nickname ?? "网易云用户";
            if (!string.IsNullOrEmpty(acc.AvatarUrl))
            {
                try { AvatarImage.Source = new BitmapImage(new Uri(acc.AvatarUrl)); }
                catch { }
            }
        }

        private async void OnRefreshQrClick(object sender, RoutedEventArgs e)
        {
            await StartQrAsync();
        }

        private async void OnLogoutClick(object sender, RoutedEventArgs e)
        {
            App.Netease.Logout();
            App.CurrentAccount = null;
            await StartQrAsync();
        }

        private void OnBackClick(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack) Frame.GoBack();
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            MainPage.ToggleNav();
        }
    }
}
