using Incyde.ViewModels;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Incyde.Views
{
    public sealed partial class ThemeSettingsPage : Page
    {
        public ThemeSettingsViewModel ViewModel { get; } = new ThemeSettingsViewModel();

        public ThemeSettingsPage()
        {
            this.InitializeComponent();
            ViewModel.PropertyChanged += (s, e) => Bindings.Update();
        }

        private void OnBackClick(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack)
                Frame.GoBack();
        }

        private void OnHamburgerClick(object sender, RoutedEventArgs e)
        {
            var mainPage = (Window.Current.Content as Frame)?.Content as MainPage;
            mainPage?.ToggleNavPane();
        }

        private void OnLightChecked(object sender, RoutedEventArgs e)
        {
            ViewModel.SelectedTheme = "Light";
        }

        private void OnDarkChecked(object sender, RoutedEventArgs e)
        {
            ViewModel.SelectedTheme = "Dark";
        }

        private void OnSystemChecked(object sender, RoutedEventArgs e)
        {
            ViewModel.SelectedTheme = "System";
        }

        private void OnMedievalChecked(object sender, RoutedEventArgs e)
        {
            ViewModel.SelectedTheme = "Medieval";
        }

        private void OnChineseFontChanged(object sender, TextChangedEventArgs e)
        {
            if (ChineseFontBox != null)
                ViewModel.ChineseFont = ChineseFontBox.Text;
        }

        private void OnEnglishFontChanged(object sender, TextChangedEventArgs e)
        {
            if (EnglishFontBox != null)
                ViewModel.EnglishFont = EnglishFontBox.Text;
        }
    }
}
