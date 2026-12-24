using System.IO;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ZC;
using ZC.UI;
using RecipePhotoApp.UI.ViewModels;
using SD = System.Drawing;

namespace RecipePhotoApp.UI.Views;

[RegisterToIOC(LifetimeType.Singleton)]
public partial class MainView : UiView
{
	public MainView()
	{
		InitializeComponent();
		// 顶栏作为窗体可拖动区
		TitleBarBorder.PointerPressed += OnTitleBarPointerPressed;
		// logo:从 exe 同目录读 logo.ico,转 PNG 喂给 Image
		TrySetLogo();
		// 监听窗体最大化状态变化,同步按钮图标
		this.Loaded += (_, _) =>
		{
			if (GetHostWindow() is Window w)
			{
				w.PropertyChanged += (_, e) =>
				{
					if (e.Property == Window.WindowStateProperty)
						SyncMaximizeIcon();
				};
				SyncMaximizeIcon();
			}
		};
	}

	private void TrySetLogo()
	{
		try
		{
			// Assets/** 在 DefCore 里被拍平到 $(OutDir)assets/,所以这里直接 assets/logo.ico
			var icoPath = Path.Combine(AppContext.BaseDirectory, "assets", "logo.ico");
			if (!File.Exists(icoPath)) return;

			using var icon = new SD.Icon(icoPath, 128, 128);
			using var bmp = icon.ToBitmap();
			using var ms = new MemoryStream();
			bmp.Save(ms, SD.Imaging.ImageFormat.Png);
			ms.Position = 0;
			ViewLogoImage.Source = new Avalonia.Media.Imaging.Bitmap(ms);
		}
		catch
		{
			/* 静默失败 */
		}
	}

	private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
	{
		var w = GetHostWindow();
		if (w == null) return;
		if (e.GetCurrentPoint(w).Properties.IsLeftButtonPressed)
			w.BeginMoveDrag(e);
	}

	private Window? GetHostWindow() => TopLevel.GetTopLevel(this) as Window;

	private void OnViewMinimizeClick(object? sender, RoutedEventArgs e)
		=> GetHostWindow()?.WindowState = WindowState.Minimized;

	private void OnViewMaximizeClick(object? sender, RoutedEventArgs e)
	{
		var w = GetHostWindow();
		if (w == null) return;
		w.WindowState = w.WindowState == WindowState.Maximized
			? WindowState.Normal
			: WindowState.Maximized;
	}

	/// <summary>同步顶栏最大化按钮的图标:正常状态显示"最大化",最大化后显示"还原"</summary>
	private void SyncMaximizeIcon()
	{
		var w = GetHostWindow();
		if (w == null) return;
		var isMax = w.WindowState == WindowState.Maximized;
		var key = isMax ? "WindowRestoreGlyph" : "WindowMaximizeGlyph";
		var app = Avalonia.Application.Current;
		if (app?.Resources.TryGetResource(key, app.ActualThemeVariant, out var res) == true
			&& res is Avalonia.Media.Geometry g)
		{
			ViewMaximizeIcon.Data = g;
		}
	}

	private void OnViewCloseClick(object? sender, RoutedEventArgs e)
		=> GetHostWindow()?.Close();
}
