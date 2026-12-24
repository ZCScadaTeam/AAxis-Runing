using Avalonia.Threading;
using System.ComponentModel;
using ZC;
using ZC.UI;
using RecipePhotoApp.UI.ViewModels.Pages;

namespace RecipePhotoApp.UI.Views.Pages;

[RegisterToIOC(LifetimeType.Singleton)]
public partial class LogPageView : UiView
{
    private Action? _scrollHandler;
    private bool _handlerAttached;
    private LogPageViewModel? _subscribedVm;

    public LogPageView()
    {
        InitializeComponent();

        this.AttachedToVisualTree += (_, _) =>
        {
            if (DataContext is not LogPageViewModel vm) return;

            // 重新 attach 时先滚动到底（展示之前积累的日志）
            Dispatcher.UIThread.Post(() =>
            {
                LogScrollViewer?.ScrollToEnd();
            });

            // 避免重复订阅 NewLogAdd
            if (_handlerAttached) return;

            _scrollHandler = () =>
            {
                // 只在 AutoScroll 开时滚到底;关掉时让用户自由浏览
                if (vm.AutoScroll)
                    Dispatcher.UIThread.Post(() => { LogScrollViewer?.ScrollToEnd(); });
            };
            vm.NewLogAdd += _scrollHandler;

            // 订阅 AutoScroll 属性变化:从关变开时立即滚到底,无需等下一条日志
            vm.PropertyChanged += OnVmPropertyChanged;
            _subscribedVm = vm;

            _handlerAttached = true;
        };

        this.DetachedFromVisualTree += (_, _) =>
        {
            if (!_handlerAttached) return;

            if (_subscribedVm != null)
            {
                _subscribedVm.PropertyChanged -= OnVmPropertyChanged;
                _subscribedVm = null;
            }
            if (DataContext is LogPageViewModel vm && _scrollHandler != null)
            {
                vm.NewLogAdd -= _scrollHandler;
                _scrollHandler = null;
                _handlerAttached = false;
            }
        };
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LogPageViewModel.AutoScroll) && sender is LogPageViewModel { AutoScroll: true })
        {
            // 用户重新打开自动滚动,立即滚到底
            Dispatcher.UIThread.Post(() => { LogScrollViewer?.ScrollToEnd(); });
        }
    }
}
