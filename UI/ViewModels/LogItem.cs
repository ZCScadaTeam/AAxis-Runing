using Avalonia.Controls;
using Avalonia.Media;
using NLog;
using ZC.Mvvm;

namespace RecipePhotoApp.UI.ViewModels;

/// <summary>
/// 日志项 ViewModel
/// </summary>
public partial class LogItem : ObservableObject
{
    public string Message { get; } = string.Empty;
    public DateTime Timestamp { get; }

    [ObservableProperty]
    private bool _isContextSelected;

    public string FormattedMessage => $"[{Timestamp:HH:mm:ss}] {Message}";

    public LogLevel Level { get; } = LogLevel.Info;

    public IBrush LevelColor
    {
        get
        {
            if (Level == LogLevel.Debug) return Brushes.DarkGray;
            if (Level == LogLevel.Info) return Brushes.Green;
            if (Level == LogLevel.Warn) return Brushes.Orange;
            if (Level == LogLevel.Error) return Brushes.Red;
            if (Level == LogLevel.Fatal) return Brushes.Purple;
            return Brushes.White;
        }
    }

    public LogItem()
    {
    }

    public LogItem(string message, LogLevel level)
    {
        Message = message;
        Level = level;
        Timestamp = DateTime.Now;
    }

    public void CopyToClipboard()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime
            is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            var clipboard = TopLevel.GetTopLevel(desktop.MainWindow!)?.Clipboard;
            clipboard?.SetTextAsync(FormattedMessage);
        }
    }
}
