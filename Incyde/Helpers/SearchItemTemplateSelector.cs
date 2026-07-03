using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Incyde.Helpers
{
    /// <summary>
    /// 搜索结果混排：单曲用带"收藏/下载"按钮的模板，歌单/歌手/专辑用"封面+名称+副标题"的可点击跳转模板。
    /// </summary>
    public class SearchItemTemplateSelector : DataTemplateSelector
    {
        public DataTemplate SongTemplate { get; set; }
        public DataTemplate NavTemplate { get; set; }

        protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
        {
            if (item is Incyde.Models.AudioFile) return SongTemplate;
            return NavTemplate;
        }

        protected override DataTemplate SelectTemplateCore(object item)
        {
            if (item is Incyde.Models.AudioFile) return SongTemplate;
            return NavTemplate;
        }
    }
}
