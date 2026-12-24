using NLog;
using NLog.Config;
using ZC;
using ZC.EnhanceApp;

namespace RecipePhotoApp.UI;

/// <summary>
/// 将 LogViewModelTarget 注册到 NLog 配置的扩展方法
/// </summary>
public static class LogViewModelTargetExtensions
{
    /// <summary>
    /// 编程方式注册 LogViewModelTarget 到 AppLoggerFactory 的配置中，
    /// 确保日志能实时显示在 UI 中
    /// </summary>
    public static TApp UseLogViewModelTarget<TApp>(this TApp app) where TApp : IApp
    {
        // 从 IOC 获取框架注册的 AppLoggerFactory
        var logFactory = app.IOC.Get<AppLoggerFactory>();
        if (logFactory == null) return app;

        var config = logFactory.Configuration;
        if (config == null) return app;

        // 如果 NLog.config 中已经配置了该 Target，则跳过
        if (config.FindTargetByName<LogViewModelTarget>("LogViewModel") != null)
            return app;

        var target = new LogViewModelTarget
        {
            Name = "LogViewModel",
            Layout = "${longdate} ${level:uppercase=true} ${message}"
        };

        config.AddTarget(target);
        config.LoggingRules.Add(new LoggingRule("*", LogLevel.Debug, target));

        // 用 factory 的 ReconfigExistingLoggers 而不是全局 LogManager
        logFactory.ReconfigExistingLoggers();

        return app;
    }
}
