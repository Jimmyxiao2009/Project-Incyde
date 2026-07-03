using Incyde.Helpers;
using System.Windows.Input;

namespace Incyde.ViewModels
{
    public class ThemeSettingsViewModel : ViewModelBase
    {
        private string _selectedTheme;
        private string _chineseFont;
        private string _englishFont;

        public string SelectedTheme
        {
            get { return _selectedTheme; }
            set
            {
                Set(ref _selectedTheme, value);
                App.SetTheme(value);
                RaiseThemeProperties();
            }
        }

        public string ChineseFont
        {
            get { return _chineseFont; }
            set
            {
                Set(ref _chineseFont, value);
                App.SetChineseFont(value);
                RaisePropertyChanged(nameof(FontPreview));
            }
        }

        public string EnglishFont
        {
            get { return _englishFont; }
            set
            {
                Set(ref _englishFont, value);
                App.SetEnglishFont(value);
                RaisePropertyChanged(nameof(FontPreview));
            }
        }

        public bool? IsLightChecked => SelectedTheme == "Light";
        public bool? IsDarkChecked => SelectedTheme == "Dark";
        public bool? IsSystemChecked => SelectedTheme == "System";
        public bool? IsMedievalChecked => SelectedTheme == "Medieval";

        public string ThemeNote => SelectedTheme == "System"
            ? "跟随系统设置，重启后生效"
            : "重启应用后生效";

        public string FontPreview => $"{EnglishFont}, {ChineseFont}";

        public ICommand ResetFontCommand { get; }

        public ThemeSettingsViewModel()
        {
            _selectedTheme = App.GetThemeSetting();
            _chineseFont = App.GetChineseFont();
            _englishFont = App.GetEnglishFont();
            ResetFontCommand = new RelayCommand(ResetFonts);
        }

        private void ResetFonts()
        {
            ChineseFont = "KaiTi";
            EnglishFont = "Garamond";
        }

        private void RaiseThemeProperties()
        {
            RaisePropertyChanged(nameof(IsLightChecked));
            RaisePropertyChanged(nameof(IsDarkChecked));
            RaisePropertyChanged(nameof(IsSystemChecked));
            RaisePropertyChanged(nameof(IsMedievalChecked));
            RaisePropertyChanged(nameof(ThemeNote));
        }
    }
}
