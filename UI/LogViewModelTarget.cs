using RecipePhotoApp.UI.ViewModels.Pages;
using NLog;
using NLog.Targets;

namespace RecipePhotoApp.UI;

/// <summary>
/// 自定义 NLog Target，将日志事件实时转发到 LogPageViewModel
/// 需要在 NLog.config 中配置此 Target，日志才能显示在 UI 中
/// </summary>
[Target("LogViewModelTarget")]
public sealed class LogViewModelTarget : TargetWithLayout
{
    protected override void Write(LogEventInfo logEvent)
    {
        var message = Layout.Render(logEvent);
        var level = logEvent.Level;
        LogPageViewModel.Instance?.AddLog(message, level);
    }
}
