using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Windows.ApplicationModel.Core;
using Windows.UI.Core;

namespace Incyde.ViewModels
{
    public abstract class ViewModelBase : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private readonly CoreDispatcher _dispatcher =
            CoreApplication.MainView.CoreWindow.Dispatcher;

        protected void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (Equals(field, value)) return;
            field = value;
            NotifyOnUI(name);
        }

        protected void RaisePropertyChanged([CallerMemberName] string name = null)
        {
            NotifyOnUI(name);
        }

        private void NotifyOnUI(string name)
        {
            if (_dispatcher.HasThreadAccess)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
            }
            else
            {
                var _ = _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)));
            }
        }

        /// <summary>
        /// 在 UI 线程上执行 action。供 ViewModel 在后台线程触发的事件里安全地改 ObservableCollection
        /// （集合若绑定到 UI，在后台线程修改会抛 RPC_E_WRONG_THREAD）。
        /// </summary>
        protected void RunOnUI(Action action)
        {
            if (action == null) return;
            if (_dispatcher.HasThreadAccess)
                action();
            else
            {
                var _ = _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => action());
            }
        }
    }
}
