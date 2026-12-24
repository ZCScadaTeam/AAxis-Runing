using Avalonia.Controls;
using Avalonia.Interactivity;
using ZCApp.UI;
using RecipePhotoApp.UI.Pages;

namespace RecipePhotoApp.UI;

[RegisterToIOC(LifetimeType = LifetimeType.Singleton, AliasMapTo = [typeof(CommonMainWindow)])]
public partial class MainWindow : CommonMainWindow
{
	private AppStartUpVM? _startupVm;
	private AppStartUpPage? _startupPage;
	private bool _startupSwapped;

	public MainWindow()
	{
		InitializeComponent();
		// 标题栏(logo + 3 个窗口按钮)已挪到 MainView 顶栏,本窗体只承载主内容。
		// 启动页:窗体首次显示时压入一个覆盖层,进度跑满后摘除,露出主内容。
		// 覆盖层由基类 CommonMainWindow 统一管理 —— 它也用同一套机制挂授权锁屏,
		// 两层遮罩的先后顺序由优先级决定,这里不需要关心。
		this.Loaded += OnFirstLoaded;
		// 最大化/全屏时隐藏边缘缩放命中区域，恢复正常窗口后再启用。
		this.PropertyChanged += (_, e) =>
		{
			if (e.Property == WindowStateProperty)
				WindowResizeOverlay.IsVisible = WindowState == WindowState.Normal;
		};
		WindowResizeOverlay.IsVisible = WindowState == WindowState.Normal;
	}

	private void OnFirstLoaded(object? sender, RoutedEventArgs e)
	{
		if (_startupSwapped) return;
		_startupSwapped = true;

		_startupVm = App.Current.IOC.Get<AppStartUpVM>();

		_startupPage = new AppStartUpPage { DataContext = _startupVm };
		ShowOverlay(_startupPage);

		_startupVm.OnCompleted += async () =>
		{
			if (_startupPage is { } page) HideOverlay(page);
			_startupPage = null;
			_startupVm = null;
			await System.Threading.Tasks.Task.CompletedTask;
		};
	}
}
