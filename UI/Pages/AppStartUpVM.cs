using Avalonia.Threading;
using ZC.Mvvm;

namespace RecipePhotoApp.UI.Pages;

/// <summary>
/// 启动页 ViewModel。
/// 用 DispatcherTimer 平滑推进度条;Progress 达到 100 时触发 OnCompleted 事件,
/// 由订阅方(MainWindow)把 Content 切回主页面。
///
/// 注意:这里用 ObservableObject 而非 UiVM&lt;TView&gt;,因为 AppStartUpPage 是普通 UserControl
/// 而不是 IUiView;启动页 VM 不需要访问 View,只通过 OnCompleted 通知外部切页。
/// </summary>
[RegisterToIOC(LifetimeType.Singleton)]
public partial class AppStartUpVM : ObservableObject
{
    [ObservableProperty]
    public partial double Progress { get; set; } = 0;

    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

    /// <summary>启动页 logo(Avalonia Bitmap, 由 Page 在 Loaded 时填充)。</summary>
    [ObservableProperty]
    public partial Avalonia.Media.Imaging.Bitmap? LogoBitmap { get; set; }

    /// <summary>进度跑满时触发一次,订阅方负责切回主页。</summary>
    public event Func<Task>? OnCompleted;

    public bool IsCompleted { get; private set; }

    private IDisposable? _timerHandle;
    private double _maxProgress = 100;
    private int _totalTimeMs = 500;
    private DateTime _setTime;

    /// <summary>
    /// 设定本次进度跑的"目标值"和"总耗时",内部用 DispatcherTimer 平滑递增到目标。
    /// 第一次调用时启动 Timer;之后只更新目标值,平滑过渡。
    /// </summary>
    public void SetProgress(double maxProgress, int totalTimeMs, string? status = null)
    {
        if (status != null) StatusText = status;
        _maxProgress = maxProgress;
        _totalTimeMs = totalTimeMs;
        _setTime = DateTime.Now;

        if (_timerHandle == null) Start();
    }

    private void Start()
    {
        _timerHandle?.Dispose();
        _timerHandle = DispatcherTimer.Run(OnTick, TimeSpan.FromMilliseconds(30), DispatcherPriority.Default);
    }

    private bool OnTick()
    {
        var elapsedMs = (DateTime.Now - _setTime).TotalMilliseconds;
        var target = _maxProgress * elapsedMs / Math.Max(_totalTimeMs, 1);

        if (Progress < target && Progress < _maxProgress)
        {
            Progress = Math.Min(target, _maxProgress);
            return true;
        }

        if (Progress < 100) return true;  // 还没到 100,继续 tick

        // 跑满了,触发完成事件,停掉 timer
        _timerHandle = null;
        if (!IsCompleted)
        {
            IsCompleted = true;
            if (OnCompleted != null)
                Dispatcher.UIThread.InvokeAsync(OnCompleted);
        }
        return false;
    }
}