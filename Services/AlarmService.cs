using ZC;
using ZC.Tasks;
using ZC.LOG;
using SqlSugar;
using RecipePhotoApp.Models;

namespace RecipePhotoApp.Services;

/// <summary>
/// 报警状态机：由安全监控循环每拍提交“当前仍然成立的条件集合”，
/// 服务只在新出现时产生记录、条件消失时写清除时间，并把历史落 SQLite。
/// </summary>
[RegisterToIOC(LifetimeType.Singleton)]
[RegisterToTaskService(StartMode = TaskStartMode.Automatic, Priority = 90)]
public class AlarmService : MainTaskService
{
	public required ILogger ServiceLogger { get; set; }

	private readonly ISqlSugarClient _db;
	private readonly object _gate = new();
	private readonly Dictionary<string, AlarmRecord> _active = new(StringComparer.Ordinal);
	private readonly List<AlarmRecord> _history = [];
	private long _version;
	private DateTime _lastDbErrorLog = DateTime.MinValue;

	public AlarmService(ISqlSugarClient db)
	{
		_db = db;
	}

	public long Version => Interlocked.Read(ref _version);

	public override IMainTaskServiceOptions GetServiceOptions() => DefaultAsyncMainTaskServiceOptions;

	protected override Task OnInitialize(object? ctx, object? args)
	{
		try
		{
			// 进程上次异常退出时留在库里的“活动”记录先收敛为已清除，避免刷新界面时误报。
			List<AlarmRecord> leftovers = _db.Queryable<AlarmRecord>().Where(x => x.ClearTime == null).ToList();
			foreach (AlarmRecord record in leftovers)
			{
				record.ClearTime = DateTime.Now;
				_db.Updateable(record).ExecuteCommand();
			}
			_history.AddRange(_db.Queryable<AlarmRecord>().OrderByDescending(x => x.Id).Take(300).ToList());
		}
		catch (Exception ex)
		{
			ServiceLogger.Warn($"加载报警历史失败：{ex.Message}");
		}
		ServiceLogger.Info("报警监控服务已就绪");
		return Task.CompletedTask;
	}

	protected override async Task Main(CancellationToken ctk)
	{
		while (!ctk.IsCancellationRequested)
			await Task.Delay(1000, ctk);
	}

	/// <summary>提交当前成立的条件集合；未出现在集合中的活动报警会被置为已清除。</summary>
	public void UpdateConditions(IReadOnlyList<AlarmCondition> conditions)
	{
		bool changed = false;
		lock (_gate)
		{
			var incoming = new Dictionary<string, AlarmCondition>(StringComparer.Ordinal);
			foreach (AlarmCondition condition in conditions)
				incoming[condition.Key] = condition;

			foreach (AlarmCondition condition in incoming.Values)
			{
				if (_active.ContainsKey(condition.Key)) continue;
				var record = new AlarmRecord
				{
					Key = condition.Key,
					Code = condition.Code,
					Source = condition.Source,
					Level = condition.Level,
					Message = condition.Message,
					TriggerTime = DateTime.Now,
				};
				_active[condition.Key] = record;
				_history.Insert(0, record);
				if (_history.Count > 400) _history.RemoveRange(400, _history.Count - 400);
				TryDb(() => { record.Id = _db.Insertable(record).ExecuteReturnIdentity(); }, "写入报警记录");
				changed = true;
				ServiceLogger.Warn($"[{record.Level}] {record.Code} {record.Source}：{record.Message}");
			}

			foreach (string key in _active.Keys.Where(k => !incoming.ContainsKey(k)).ToList())
			{
				AlarmRecord record = _active[key];
				record.ClearTime = DateTime.Now;
				_active.Remove(key);
				TryDb(() => _db.Updateable(record).ExecuteCommand(), "更新报警清除时间");
				changed = true;
				ServiceLogger.Info($"报警恢复：{record.Code} {record.Source}：{record.Message}");
			}
		}
		if (changed) Interlocked.Increment(ref _version);
	}

	public int ActiveCount
	{
		get
		{
			lock (_gate)
				return _active.Count;
		}
	}

	public IReadOnlyList<AlarmRecord> GetActiveSnapshot()
	{
		lock (_gate)
			return _active.Values.OrderByDescending(r => r.TriggerTime).Select(r => r.Clone()).ToList();
	}

	public IReadOnlyList<AlarmRecord> GetHistorySnapshot()
	{
		lock (_gate)
			return _history.OrderByDescending(r => r.TriggerTime).Take(300).Select(r => r.Clone()).ToList();
	}

	public void AcknowledgeAll()
	{
		bool changed = false;
		lock (_gate)
		{
			foreach (AlarmRecord record in _active.Values)
			{
				if (record.IsAcknowledged) continue;
				record.IsAcknowledged = true;
				record.AcknowledgeTime = DateTime.Now;
				TryDb(() => _db.Updateable(record).ExecuteCommand(), "报警确认");
				changed = true;
			}
		}
		if (changed)
		{
			Interlocked.Increment(ref _version);
			ServiceLogger.Info("活动报警已全部确认");
		}
	}

	public void Acknowledge(string key)
	{
		bool changed = false;
		lock (_gate)
		{
			if (_active.TryGetValue(key, out AlarmRecord? record) && !record.IsAcknowledged)
			{
				record.IsAcknowledged = true;
				record.AcknowledgeTime = DateTime.Now;
				TryDb(() => _db.Updateable(record).ExecuteCommand(), "报警确认");
				changed = true;
			}
		}
		if (changed) Interlocked.Increment(ref _version);
	}

	private void TryDb(Action action, string what)
	{
		try { action(); }
		catch (Exception ex)
		{
			if ((DateTime.Now - _lastDbErrorLog).TotalSeconds >= 5)
			{
				_lastDbErrorLog = DateTime.Now;
				ServiceLogger.Warn($"{what}失败：{ex.Message}");
			}
		}
	}
}
