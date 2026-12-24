using System.Collections.ObjectModel;
using Avalonia.Threading;
using ZC;
using ZC.Mvvm;
using RecipePhotoApp.Models;
using RecipePhotoApp.Services;
using RecipePhotoApp.UI.Views.Pages;

namespace RecipePhotoApp.UI.ViewModels.Pages;

[RegisterToIOC(LifetimeType.Singleton)]
public partial class AlarmPageViewModel : UiVM<AlarmPageView>
{
	public required AlarmService AlarmService { get; init; }

	public ObservableCollection<AlarmRow> ActiveAlarms { get; } = [];
	public ObservableCollection<AlarmRow> HistoryAlarms { get; } = [];

	[ObservableProperty] private string _activeCountText = "0";
	[ObservableProperty] private string _historyCountText = "0";
	[ObservableProperty] private string _emptyActiveText = "无活动报警";
	[ObservableProperty] private bool _hasActiveAlarms;

	private DispatcherTimer? _timer;
	private long _lastVersion = -1;

	protected override Task OnInitialize(object? ctx, object? args)
	{
		Refresh();
		_timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
		_timer.Tick += (_, _) => Refresh();
		_timer.Start();
		return base.OnInitialize(ctx, args);
	}

	[RelayCommand]
	private void AcknowledgeAll()
	{
		AlarmService.AcknowledgeAll();
		Refresh();
	}

	private void Refresh()
	{
		long version = AlarmService.Version;
		if (version == _lastVersion) return;
		_lastVersion = version;
		ActiveAlarms.Clear();
		foreach (AlarmRecord alarm in AlarmService.GetActiveSnapshot())
			ActiveAlarms.Add(ToRow(alarm));
		HistoryAlarms.Clear();
		foreach (AlarmRecord alarm in AlarmService.GetHistorySnapshot())
			HistoryAlarms.Add(ToRow(alarm));
		ActiveCountText = ActiveAlarms.Count.ToString();
		HistoryCountText = HistoryAlarms.Count.ToString();
		HasActiveAlarms = ActiveAlarms.Count > 0;
	}

	private static AlarmRow ToRow(AlarmRecord alarm) => new()
	{
		StateText = alarm.ClearTime == null ? "活动" : "已恢复",
		LevelText = alarm.Level,
		Code = alarm.Code,
		Source = alarm.Source,
		Message = alarm.Message,
		TriggerTimeText = alarm.TriggerTime.ToString("MM-dd HH:mm:ss.fff"),
		ClearTimeText = alarm.ClearTime?.ToString("MM-dd HH:mm:ss.fff") ?? "--",
		AcknowledgeText = alarm.IsAcknowledged ? (alarm.AcknowledgeTime?.ToString("HH:mm:ss") ?? "已确认") : "未确认",
	};
}
