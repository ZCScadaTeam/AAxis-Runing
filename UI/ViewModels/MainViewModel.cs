using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using ZC;
using ZC.Mvvm;
using ZC.UI;
using RecipePhotoApp.Models;
using RecipePhotoApp.Services;
using RecipePhotoApp.Services.Motion;
using RecipePhotoApp.UI.ViewModels.Pages;
using RecipePhotoApp.UI.Views;

namespace RecipePhotoApp.UI.ViewModels;

[RegisterToIOC(LifetimeType.Singleton)]
public partial class MainViewModel : UiVM<MainView>
{
	public required PhotoPageViewModel PhotoPage { get; init; }
	public required AlarmPageViewModel AlarmPage { get; init; }
	public required LogPageViewModel LogPage { get; init; }
	public required AlarmService AlarmService { get; init; }
	public required SafetyMonitorService SafetyMonitor { get; init; }
	public required MotionService MotionService { get; init; }

	public ObservableCollection<NavItem> NavItems { get; } = [];

	[ObservableProperty] private string _statusText = "拍照工位";
	[ObservableProperty] private int _activeAlarmCount;
	[ObservableProperty] private string _selectedNavKey = "photo";
	[ObservableProperty] private UiViewModel? _currentPage;
	[ObservableProperty] private object? _curMainContent;
	[ObservableProperty] private string _safetySummary = "安全监控初始化中...";
	[ObservableProperty] private IBrush _safetyBrush = Brush.Parse("#33FFFFFF");
	[ObservableProperty] private IBrush _safetyTextBrush = Brush.Parse("#FFFFFF");
	[ObservableProperty] private bool _isSafetyHealthy;
	[ObservableProperty] private string _modeBadge = "控制卡未连接";

	private DispatcherTimer? _timer;

	protected override Task OnInitialize(object? ctx, object? args)
	{
		BuildNavItems();
		SelectNav(NavItems.First());
		RefreshHeader();
		_timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
		_timer.Tick += (_, _) => RefreshHeader();
		_timer.Start();
		return base.OnInitialize(ctx, args);
	}

	private void BuildNavItems()
	{
		NavItems.Clear();
		NavItems.Add(new NavItem(this, "photo", "拍照工位", "▣", PhotoPage));
		NavItems.Add(new NavItem(this, "alarm", "报警记录", "!", AlarmPage));
		NavItems.Add(new NavItem(this, "log", "实时日志", "≡", LogPage));
	}

	private void RefreshHeader()
	{
		SafetySnapshot safety = SafetyMonitor.Current;
		ActiveAlarmCount = AlarmService.ActiveCount;
		string safetySummary = safety.Summary;
		if (safetySummary is "伺服未使能" or "提醒：伺服未使能")
			safetySummary = "轴未就绪";
		SafetySummary = safetySummary;
		IsSafetyHealthy = safety.IsHealthy && safety.AllAxesInPosition && safety.AllServosOn;
		SafetyBrush = IsSafetyHealthy ? Brush.Parse("#334CAF50") : (safety.IsHealthy ? Brush.Parse("#33FB8C00") : Brush.Parse("#33E53935"));
		SafetyTextBrush = IsSafetyHealthy ? Brush.Parse("#C8E6C9") : (safety.IsHealthy ? Brush.Parse("#FFE0B2") : Brush.Parse("#FFCDD2"));
		ModeBadge = MotionService.IsConnected ? "已连接 · iMC3042E" : "控制卡未连接";
	}

	internal void SelectNav(NavItem? item)
	{
		if (item is null) return;
		SelectedNavKey = item.Key;
		CurrentPage = item.Page;
		StatusText = item.Title;
	}

	partial void OnSelectedNavKeyChanged(string value)
	{
		foreach (NavItem item in NavItems)
			item.RefreshActive();
	}

	partial void OnCurrentPageChanged(UiViewModel? value)
	{
		CurMainContent = value is IViewProvider provider ? provider.GetView() : null;
	}
}
