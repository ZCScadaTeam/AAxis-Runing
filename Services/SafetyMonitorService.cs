using ZC;
using ZC.Tasks;
using ZC.LOG;
using RecipePhotoApp.Models;
using RecipePhotoApp.Services.Motion;

namespace RecipePhotoApp.Services;

/// <summary>
/// 轴安全监控：每拍读取运动卡状态，检查通信/心跳、伺服报警、急停、硬限位和“安全目标到位”。
/// 报警条件统一交给 AlarmService 记录；新增致命报警时按配置停止全部轴。
/// 到位监控只在流程运行时 Armed=true 后触发“静止且超差”的到位报警，避免待机时误报。
/// </summary>
[RegisterToIOC(LifetimeType.Singleton)]
[RegisterToTaskService(StartMode = TaskStartMode.Automatic, Priority = 80)]
public class SafetyMonitorService : MainTaskService
{
	public required AppConfig AppConfig { get; init; }
	public required ILogger ServiceLogger { get; init; }
	public required MotionService MotionService { get; init; }
	public required AlarmService AlarmService { get; init; }
	public required RecipeService RecipeService { get; init; }

	private readonly object _targetGate = new();
	private readonly Dictionary<short, double> _targets = new();
	private readonly Dictionary<short, DateTime> _targetChangedUtc = new();
	private DateTime _lastGoodPollUtc = DateTime.MinValue;
	private volatile bool _armed;
	private volatile bool _lastCritical;
	private volatile bool _initialized;
	private DateTime _lastSafetyDiagUtc = DateTime.MinValue;
	private SafetySnapshot _snapshot = new(DateTime.UtcNow, false, false, false, false, false, false, false, 0, "--", Array.Empty<AxisSafetySnapshot>());

	public SafetySnapshot Current => Volatile.Read(ref _snapshot);

	public override IMainTaskServiceOptions GetServiceOptions() => DefaultAsyncMainTaskServiceOptions;

	protected override Task OnInitialize(object? ctx, object? args)
	{
		if (!_initialized)
		{
			_initialized = true;
			MotionService.Initialize();
			InitializeTargetsFromIdleState();
			ServiceLogger.Info($"轴安全监控初始化：控制卡=iMC3042E, 轮询={AppConfig.Safety.PollIntervalMs}ms, "
				+ $"心跳超时={AppConfig.Safety.HeartbeatTimeoutMs}ms, 到位依据=指令位置");
		}
		return base.OnInitialize(ctx, args);
	}

	protected override async Task Main(CancellationToken ctk)
	{
		int delayMs = Math.Clamp(AppConfig.Safety.PollIntervalMs, 5, 1000);
		while (!ctk.IsCancellationRequested)
		{
			try
			{
				PollOnce();
			}
			catch (Exception ex)
			{
				ServiceLogger.Error("轴安全监控轮询异常：" + ex.Message);
			}
			try
			{
				await Task.Delay(delayMs, ctk);
			}
			catch (OperationCanceledException)
			{
				break;
			}
		}

		try { MotionService.StopAll(); } catch { }
		try { MotionService.Disconnect(); } catch { }
		ServiceLogger.Info("轴安全监控已停止");
	}

	/// <summary>设置拍照流程的 Z 轴安全目标；目标变化会重新开始到位超差计时。</summary>
	public void SetZTarget(double targetMm)
	{
		short zId = AppConfig.Operation.ZAxisId;
		lock (_targetGate)
		{
			if (_targets.TryGetValue(zId, out double old) && Math.Abs(old - targetMm) < 1e-9)
				return;
			_targets[zId] = targetMm;
			_targetChangedUtc[zId] = DateTime.UtcNow;
		}
		ServiceLogger.Info($"安全目标 Z 轴更新：{targetMm:F3} mm");
	}

	/// <summary>流程启动时开启到位安全监控；停止/复位时关闭。Z 轴目标由配方/流程设置。</summary>
	public void ArmPositionSupervision(bool armed)
	{
		lock (_targetGate)
		{
			if (_armed == armed) return;
			_armed = armed;
			if (armed)
			{
				foreach (AxisConfig axis in AppConfig.Motion.Axes)
					_targetChangedUtc[axis.Id] = DateTime.UtcNow;
			}
		}
		ServiceLogger.Info(armed ? "轴到位安全监控：已启用" : "轴到位安全监控：已暂停");
	}

	public void ResetHardwareFaults()
	{
		ArmPositionSupervision(false);
		MotionService.ClearAlarms(out string error);
		if (!string.IsNullOrEmpty(error)) ServiceLogger.Warn("复位硬件报警：" + error);
	}

	private void InitializeTargetsFromIdleState()
	{
		lock (_targetGate)
		{
			_targets.Clear();
			_targetChangedUtc.Clear();
			foreach (AxisConfig axis in AppConfig.Motion.Axes)
			{
				_targets[axis.Id] = 0;
				_targetChangedUtc[axis.Id] = DateTime.UtcNow;
			}
			short zId = AppConfig.Operation.ZAxisId;
			_targets[zId] = RecipeService.CurrentRecipe?.PrimaryHeight ?? 0;
		}
	}

	private void SyncIdleTargetsToRecipeLocked()
	{
		if (_armed) return;
		// 未启动时 X/Y 目标 0、Z 目标跟随当前配方一次拍照位；不产生报警，只用于展示“轴是否到位”。
		lock (_targetGate)
		{
			foreach (AxisConfig axis in AppConfig.Motion.Axes)
			{
				double wanted = axis.Id == AppConfig.Operation.ZAxisId
					? RecipeService.CurrentRecipe?.PrimaryHeight ?? 0
					: 0;
				if (!_targets.TryGetValue(axis.Id, out double current) || Math.Abs(current - wanted) > 1e-9)
				{
					_targets[axis.Id] = wanted;
					_targetChangedUtc[axis.Id] = DateTime.UtcNow;
				}
			}
		}
	}

	private void PollOnce()
	{
		MotionService.Poll();
		MotionSnapshot motion = MotionService.Snapshot;
		DateTime now = DateTime.UtcNow;
		SafetyConfig safety = AppConfig.Safety;
		bool heartbeatOk = false;
		long pollAgeMs;
		if (motion.Connected && motion.Valid)
		{
			_lastGoodPollUtc = now;
			pollAgeMs = 0;
			heartbeatOk = true;
		}
		else
		{
			pollAgeMs = _lastGoodPollUtc == DateTime.MinValue ? -1 : (long)(now - _lastGoodPollUtc).TotalMilliseconds;
			heartbeatOk = _lastGoodPollUtc != DateTime.MinValue && pollAgeMs <= safety.HeartbeatTimeoutMs;
		}

		SyncIdleTargetsToRecipeLocked();

		var conditions = new List<AlarmCondition>();
		if (!motion.Connected)
			conditions.Add(new AlarmCondition("MOTION_DISCONNECTED", "E101", "Critical", "运动卡",
				$"控制卡未连接：{motion.Message}"));
		else if (!motion.Valid)
			conditions.Add(new AlarmCondition("MOTION_POLL_INVALID", "E102", "Critical", "运动卡",
				$"轴状态读取失败：{motion.Message}"));
		else if (safety.Enabled && !heartbeatOk)
			conditions.Add(new AlarmCondition("MOTION_HEARTBEAT", "E103", "Critical", "运动卡",
				$"轮询心跳超时（{pollAgeMs} ms > {safety.HeartbeatTimeoutMs} ms）"));

		var axisSnapshots = new List<AxisSafetySnapshot>();
		if (motion.Valid)
		{
			foreach (AxisConfig axis in AppConfig.Motion.Axes)
			{
				AxisSnapshot? found = motion.Axes.Cast<AxisSnapshot?>().FirstOrDefault(a => a!.Value.Id == axis.Id);
				bool hasAxis = found.HasValue;
				AxisSnapshot a = found ?? default;

				double target;
				DateTime changed;
				lock (_targetGate)
				{
					if (!_targets.TryGetValue(axis.Id, out target)) target = 0;
					if (!_targetChangedUtc.TryGetValue(axis.Id, out changed)) changed = now;
				}

				double checkPos = hasAxis ? a.CommandPositionMm : double.NaN;
				double error = hasAxis ? checkPos - target : double.NaN;
				bool within = hasAxis && Math.Abs(error) <= axis.PositionTolerance;
				bool inPosition = hasAxis && within && !a.Busy;
				axisSnapshots.Add(new AxisSafetySnapshot(
					axis.Id, axis.Name,
					hasAxis ? a.CommandPositionMm : double.NaN,
					checkPos, target, error, axis.PositionTolerance, inPosition,
					hasAxis && a.Busy, hasAxis && a.ServoOn, hasAxis && a.Alarm, hasAxis && a.EmergencyStop,
					hasAxis && a.PositiveLimit, hasAxis && a.NegativeLimit, hasAxis && a.Origin, hasAxis && a.HomeDone));

				if (!hasAxis) continue;
				if (a.Alarm)
					conditions.Add(new AlarmCondition($"AXIS{axis.Id}_ALARM", "A001", "Critical", axis.Name, "伺服驱动报警"));
				if (a.EmergencyStop)
					conditions.Add(new AlarmCondition($"AXIS{axis.Id}_ESTOP", "A002", "Critical", axis.Name, "急停输入/锁存触发"));
				if (a.PositiveLimit)
					conditions.Add(new AlarmCondition($"AXIS{axis.Id}_PLIM", "A003", "Critical", axis.Name, "正限位触发"));
				if (a.NegativeLimit)
					conditions.Add(new AlarmCondition($"AXIS{axis.Id}_NLIM", "A004", "Critical", axis.Name, "负限位触发"));

				if (!_armed || !safety.Enabled) continue;
				if (!a.ServoOn)
					conditions.Add(new AlarmCondition($"AXIS{axis.Id}_SERVO", "A005", "Warning", axis.Name, "伺服未使能"));
				else if (!a.Busy && !within && (now - changed).TotalMilliseconds >= safety.PositionFaultDelayMs)
					conditions.Add(new AlarmCondition($"AXIS{axis.Id}_POSITION", "A006", "Critical", axis.Name,
						$"到位超差：实际 {checkPos:F3} mm，目标 {target:F3} mm，误差 {error:F3} mm，容差 ±{axis.PositionTolerance:F3} mm"));
			}
		}

		if (safety.Enabled)
			AlarmService.UpdateConditions(conditions);
		else
			AlarmService.UpdateConditions([]);

		bool criticalNow = conditions.Any(c => c.Level == "Critical");
		if (criticalNow && !_lastCritical && safety.StopOnFault)
		{
			ServiceLogger.Warn("安全监控检测到新的致命报警，立即停止全部轴");
			MotionService.StopAll();
		}
		_lastCritical = criticalNow;

		bool connectedValid = motion.Connected && motion.Valid;
		bool allServosOn = connectedValid && axisSnapshots.Count == AppConfig.Motion.Axes.Count && axisSnapshots.All(a => a.ServoOn);
		bool allInPosition = connectedValid && axisSnapshots.Count == AppConfig.Motion.Axes.Count && axisSnapshots.All(a => a.InPosition);
		bool healthy = connectedValid && heartbeatOk && conditions.Count == 0;
		string summary;
		if (!motion.Connected) summary = "控制卡未连接";
		else if (!motion.Valid) summary = "读取失败";
		else if (!heartbeatOk) summary = "心跳超时";
		else if (conditions.FirstOrDefault(c => c.Level == "Critical") is { } critical) summary = "安全异常：" + critical.Message;
		else if (conditions.FirstOrDefault() is { } warning) summary = "提醒：" + warning.Message;
		else if (!allServosOn) summary = "伺服未使能";
		else if (!allInPosition) summary = _armed ? "等待到位" : "轴未到位";
		else summary = "正常";

		Volatile.Write(ref _snapshot, new SafetySnapshot(
			now, motion.Connected, motion.Valid, healthy, allInPosition, allServosOn, _armed,
			motion.Di0, pollAgeMs, summary, axisSnapshots));

		// —— 临时位置诊断：确认 SafetyMonitor 收到的运动快照和发布的 SafetySnapshot ——
		if ((now - _lastSafetyDiagUtc).TotalMilliseconds >= 250)
		{
			_lastSafetyDiagUtc = now;
			short zId = AppConfig.Operation.ZAxisId;
			AxisSnapshot? motionZ = motion.Valid
				? motion.Axes.Cast<AxisSnapshot?>().FirstOrDefault(a => a!.Value.Id == zId)
				: null;
			AxisSafetySnapshot? calcZ = axisSnapshots.FirstOrDefault(a => a.Id == zId);
			AxisSafetySnapshot? snapZ = _snapshot.Axes.FirstOrDefault(a => a.Id == zId);
			PositionDiagLog.Write("SAFETY",
				$"hash={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this)} motionHash={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(MotionService)} "
				+ $"motionValid={motion.Valid} motionAxes={motion.Axes.Count} motionZ={(motionZ.HasValue ? motionZ.Value.CommandPositionMm.ToString("F3") : "null")} "
				+ $"motionMsg={motion.Message} calcZ={(calcZ == null ? "null" : calcZ.CheckPositionMm.ToString("F3"))} "
				+ $"snapAxes={_snapshot.Axes.Count} snapZ={(snapZ == null ? "null" : snapZ.CheckPositionMm.ToString("F3"))} summary={summary}");
		}
	}
}
