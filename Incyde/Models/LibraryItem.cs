using System.ComponentModel;
using System.Runtime.CompilerServices;
using Windows.ApplicationModel.Core;
using Windows.UI.Core;
using Windows.UI.Xaml.Media.Imaging;

namespace Incyde.Models
{
    public enum LibraryItemKind
    {
        Folder,
        File
    }

    public abstract class LibraryItem : INotifyPropertyChanged
    {
        public string Name { get; set; } = "";
        public virtual string DisplayName => Name;
        public abstract LibraryItemKind Kind { get; }
        public abstract string IconGlyph { get; }
        public abstract string Subtitle { get; }
        public abstract BitmapImage CoverImage { get; set; }

        /// <summary>列表项是否显示收藏(红心)按钮。文件夹默认不显示，曲目重写为显示。</summary>
        public virtual Windows.UI.Xaml.Visibility FavButtonVisibility => Windows.UI.Xaml.Visibility.Collapsed;

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>
        /// 触发属性变更通知。
        /// 注意：列表项用经典 {Binding}，它不会自动把 PropertyChanged 封送到 UI 线程；
        /// 而元数据/封面可能在后台线程写入，故此处统一封送，避免跨线程更新 UI 崩溃。
        /// 当没有绑定订阅（列表项未实现或已被虚拟化回收）时直接跳过，避免加载时刷爆调度器。
        /// </summary>
        protected void RaisePropertyChanged([CallerMemberName] string name = null)
        {
            var handler = PropertyChanged;
            if (handler == null) return;

            // 属性 setter 可能在后台线程被调用（启动时元数据加载）。
            // 通知绝不能抛出到调用方，否则可能终止进程，故整体兜底。
            try
            {
                var dispatcher = CoreApplication.MainView?.CoreWindow?.Dispatcher;
                if (dispatcher == null || dispatcher.HasThreadAccess)
                {
                    handler(this, new PropertyChangedEventArgs(name));
                }
                else
                {
                    var ignored = dispatcher.RunAsync(CoreDispatcherPriority.Low,
                        () => handler(this, new PropertyChangedEventArgs(name)));
                }
            }
            catch
            {
                // 吞掉通知过程中的异常，保证属性赋值本身不受影响
            }
        }

        protected bool SetField<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            RaisePropertyChanged(name);
            return true;
        }
    }
}
