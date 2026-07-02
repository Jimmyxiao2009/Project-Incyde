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

        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            var initVal = (double)ViewModel.MaxConcurrentRequests;
            ThreadSlider.Value = initVal;
            ThreadCountDisplay.Text = ViewModel.MaxConcurrentRequests.ToString();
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
