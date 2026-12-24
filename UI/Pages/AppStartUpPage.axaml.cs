using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SD = System.Drawing;

namespace RecipePhotoApp.UI.Pages;

/// <summary>
/// 启动页(对应参考项目 AppStartUpPage):
/// logo + 标题 + 进度条 + 状态文字。挂在 MainWindow.Content 上,
/// AppStartUpVM.OnCompleted 触发后由 MainWindow 主动切回默认主内容。
/// </summary>
public partial class AppStartUpPage : UserControl
{
    public AppStartUpPage()
    {
        InitializeComponent();
        this.Loaded += OnLoaded;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AppStartUpVM vm) return;

        // 从 assets/logo.ico 加载并转 PNG 给 VM
        // (DefCore 把 Assets/** 拍平到 $(OutDir)assets/,子目录结构被消掉)
        var icoPath = Path.Combine(AppContext.BaseDirectory, "assets", "logo.ico");
        if (!File.Exists(icoPath)) return;

        try
        {
            using var icon = new SD.Icon(icoPath, 128, 128);
            using var bmp = icon.ToBitmap();
            using var ms = new MemoryStream();
            bmp.Save(ms, SD.Imaging.ImageFormat.Png);
            ms.Position = 0;
            vm.LogoBitmap = new Avalonia.Media.Imaging.Bitmap(ms);
        }
        catch
        {
            /* ico 损坏时静默,启动页照常显示,只是没有 logo */
        }
    }
}