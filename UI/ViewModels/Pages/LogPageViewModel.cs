using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia.Threading;
using NLog;
using ZC;
using ZC.LOG;
using ZC.Mvvm;
using RecipePhotoApp.UI.Views.Pages;

// 消除歧义：LogLevel = NLog.LogLevel, ILogger = ZC.LOG.ILogger
using LogLevel = NLog.LogLevel;
using ILogger = ZC.LOG.ILogger;

namespace RecipePhotoApp.UI.ViewModels.Pages;

/// <summary>
/// 实时日志页面 ViewModel
/// 支持日志级别筛选、文本搜索、自动滚动、前台压测
/// （后台灌入测试已移到 MonitorPageViewModel，从实时监控页触发）
/// </summary>
[RegisterToIOC(LifetimeType.Singleton)]
public partial class LogPageViewModel : UiVM<LogPageView>
{
    public static LogPageViewModel? Instance { get; private set; }
    public required ILogger UILogger { get; init; }

    public List<LogLevel> LogLevels { get; } = new()
    {
        LogLevel.Trace, LogLevel.Debug, LogLevel.Info,
        LogLevel.Warn, LogLevel.Error, LogLevel.Fatal
    };

    public Action? NewLogAdd;

    private const int MaxLogCount = 200;

    private readonly ObservableCollection<LogItem> _filteredItems = new();
    private readonly ObservableCollection<LogItem> _logItems = new();

    public IReadOnlyList<LogItem> LogItems => _filteredItems;

    [ObservableProperty]
    private LogLevel _filterLevel = LogLevel.Trace;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _isStressTestRunning;

    /// <summary>
    /// 是否在新日志到来时自动滚动到底部。
    /// 关掉后,用户可以自由滚动查看历史日志,新日志不会打断浏览。
    /// 重新打开会立即滚到底部。
    /// </summary>
    [ObservableProperty]
    private bool _autoScroll = true;

    public LogPageViewModel()
    {
        Instance = this;
    }

    protected override Task OnInitialize(object? ctx, object? args)
    {
        UILogger.Info("📋 实时日志界面已就绪");
        return base.OnInitialize(ctx, args);
    }

    /// <summary>线程安全的添加日志</summary>
    public void AddLog(string message, LogLevel level)
    {
        var item = new LogItem(message, level);
        Dispatcher.UIThread.Post(() =>
        {
            if (_logItems.Count >= MaxLogCount)
                _logItems.RemoveAt(0);
            _logItems.Add(item);
            if (ShouldInclude(item))
                _filteredItems.Add(item);
            NewLogAdd?.Invoke();
        });
    }

    [RelayCommand]
    private void Clear()
    {
        Dispatcher.UIThread.Post(() =>
        {
            _logItems.Clear();
            _filteredItems.Clear();
        });
    }

    // ══════════════════════════════════════════════
    //  前台压测（直接写入 ViewModel，测纯 UI 渲染性能）
    // ══════════════════════════════════════════════

    [RelayCommand]
    private async Task StressTestLight() => await RunStressTest("轻量", 50, 5, 50);

    [RelayCommand]
    private async Task StressTestHeavy() => await RunStressTest("重量", 200, 10, 10);

    [RelayCommand]
    private async Task StressTestExtreme() => await RunStressTest("极限", 200, 20, 5);

    private async Task RunStressTest(string label, int batchSize, int batchCount, int intervalMs)
    {
        if (IsStressTestRunning) return;
        IsStressTestRunning = true;

        // 线程安全的清空
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _logItems.Clear();
            _filteredItems.Clear();
        });

        // Logger 由 DI 注入，名称自动设为 LogPageViewModel
        var totalMessages = batchSize * batchCount;
        var sw = Stopwatch.StartNew();
        long totalUiDelayMs = 0;
        var maxUiDelayMs = 0L;

        UILogger.Info($"════ 🧪 {label}压测：{totalMessages}条（{batchSize}×{batchCount}批, {intervalMs}ms间隔）════");

        for (var batch = 1; batch <= batchCount; batch++)
        {
            var batchSw = Stopwatch.StartNew();

            for (var i = 0; i < batchSize; i++)
            {
                LogLevel level = (i % 10) switch
                {
                    0 => LogLevel.Error,
                    1 or 2 => LogLevel.Warn,
                    _ => LogLevel.Info,
                };

                var item = new LogItem($"[{label} #{batch * batchSize + i}] 性能测试 - {Guid.NewGuid():N}"[..40], level);

                Dispatcher.UIThread.Post(() =>
                {
                    if (_logItems.Count >= MaxLogCount)
                        _logItems.RemoveAt(0);
                    _logItems.Add(item);
                    if (ShouldInclude(item))
                        _filteredItems.Add(item);
                });
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                NewLogAdd?.Invoke();
                var batchElapsed = batchSw.ElapsedMilliseconds;
                totalUiDelayMs += batchElapsed;
                if (batchElapsed > maxUiDelayMs) maxUiDelayMs = batchElapsed;
            });

            if (batch < batchCount)
                await Task.Delay(intervalMs);
        }

        sw.Stop();
        var totalTime = sw.ElapsedMilliseconds;
        var throughput = totalTime > 0 ? totalMessages * 1000L / totalTime : 0;
        var avgBatch = batchCount > 0 ? totalUiDelayMs / batchCount : 0;

        UILogger.Info($"════ 🧪 {label}压测完成 ════");
        UILogger.Info($"  消息: {totalMessages}条 | 耗时: {totalTime}ms | 吞吐: {throughput}条/秒");
        UILogger.Info($"  平均批次: {avgBatch}ms | 最慢批次: {maxUiDelayMs}ms | 列表: {_logItems.Count}/{MaxLogCount}");

        var rating = throughput switch
        {
            >= 5000 => "🟢 优秀",
            >= 2000 => "🟡 良好",
            >= 500 => "🟠 一般",
            _ => "🔴 需优化",
        };
        UILogger.Info($"  评级: {rating}");

        IsStressTestRunning = false;
    }

    partial void OnFilterLevelChanged(LogLevel value) => UpdateFilteredItems();
    partial void OnSearchTextChanged(string value) => UpdateFilteredItems();

    private void UpdateFilteredItems()
    {
        Dispatcher.UIThread.Post(() =>
        {
            _filteredItems.Clear();
            foreach (var item in _logItems)
            {
                if (ShouldInclude(item))
                    _filteredItems.Add(item);
            }
        });
    }

    private bool ShouldInclude(LogItem item)
    {
        if (item.Level.Ordinal < FilterLevel.Ordinal) return false;
        if (!string.IsNullOrWhiteSpace(SearchText) &&
            !item.FormattedMessage.Contains(SearchText, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}
