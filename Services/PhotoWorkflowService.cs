using ZC;
using ZC.LOG;
using RecipePhotoApp.Models;
using RecipePhotoApp.Services.Motion;

namespace RecipePhotoApp.Services;

/// <summary>
/// 产品配方拍照流程（对应原方案 14 个模块）：
/// 加载配方 → Z 到一次拍照位并等所有轴到位 → DI0=ON → DI0=OFF →
/// TCP 发送 11：仅一次位时等待回复 1（OK）/2（NG）；有二次位时先等待回复 3（一次拍照完成），
/// 再 Z 到二次高度并等所有轴到位、发送 12 并等待回复 1（OK）/2（NG）→ 整轮计数并循环。
/// 任一步骤都要求安全监控无活动报警且所有轴在安全目标内。
/// </summary>
[RegisterToIOC(LifetimeType.Singleton)]
public class PhotoWorkflowService
{
	public required AppConfig AppConfig { get; init; }
	public required ILogger ServiceLogger { get; init; }
	public required MotionService MotionService { get; init; }
	public required SafetyMonitorService SafetyMonitor { get; init; }
	public required RecipeService RecipeService { get; init; }
	public required ProductionStateService ProductionState { get; init; }
	public required TcpClientService TcpClient { get; init; }
	public required AlarmService AlarmService { get; init; }

	private const string FirstPhotoSignal = "11";
	private const string SecondPhotoSignal = "12";
	private const int ReplyTimeoutMs = 3000;

	private readonly object _gate = new();
	private CancellationTokenSource? _cts;
	private Task? _loop;
	private TaskCompletionSource<bool>? _retryTcs;
	private WorkflowRunState _runState = WorkflowRunState.Stopped;
	private int _stepIndex = -1;
	private bool _awaitingVerdict;
	private bool _awaitingRetry;
	private bool _hasSecondary;
	private string _message = "待机";
	private int _completedCycles;
	private long _retrySerial;
	private WorkflowSnapshot _snapshot = new(WorkflowRunState.Stopped, -1, false, false, "待机", false, 0, 0);

	public WorkflowSnapshot Current => Volatile.Read(ref _snapshot);
	public bool IsRunning => Current.RunState == WorkflowRunState.Running;
	public bool IsFaulted => Current.RunState == WorkflowRunState.Faulted;
	public string ActiveRecipe => RecipeService.CurrentRecipe?.ProductName ?? "(无)";

	public bool Start(out string error)
	{
		lock (_gate)
		{
			if (_runState == WorkflowRunState.Running) { error = "流程已经在运行"; return false; }
			if (_runState == WorkflowRunState.Faulted) { error = "流程处于故障状态，请先执行“复位报警/故障”"; return false; }
			if (_loop != null && !_loop.IsCompleted) { error = "上一轮正在停止，请稍后重试"; return false; }
			if (!TcpClient.Snapshot.IsConnected) { error = "TCP 客户端未连接"; return false; }
			RecipeDefinition? recipe = RecipeService.CurrentRecipe;
			if (recipe == null || recipe.FileName == "（无）") { error = "没有可用配方，请检查 data/Recipes"; return false; }
			if (!double.IsFinite(recipe.PrimaryHeight)) { error = "一次拍照位不是有效数值"; return false; }
			if (recipe.HasSecondaryPhoto && !double.IsFinite(recipe.SecondaryHeight!.Value))
			{ error = "二次拍照位不是有效数值"; return false; }

			_cts = new CancellationTokenSource();
			_runState = WorkflowRunState.Running;
			_stepIndex = 0;
			_awaitingVerdict = false;
			_awaitingRetry = false;
			_retryTcs = null;
			_hasSecondary = recipe.HasSecondaryPhoto;
			_message = "准备启动";
			PublishLocked();
			CancellationToken token = _cts.Token;
			_loop = Task.Run(() => RunAsync(token));
			error = string.Empty;
			ServiceLogger.Info($"拍照流程启动：配方={recipe.ProductName}, 一次={recipe.PrimaryHeight:F3} mm"
				+ (recipe.HasSecondaryPhoto ? $", 二次={recipe.SecondaryHeight!.Value:F3} mm" : ", 无二次拍照"));
			return true;
		}
	}

	public void Stop()
	{
		CancellationTokenSource? cts;
		lock (_gate)
		{
			if (_runState != WorkflowRunState.Running) return;
			cts = _cts;
			_awaitingVerdict = false;
			_awaitingRetry = false;
			_retryTcs = null;
			_runState = WorkflowRunState.Stopped;
			_message = "已停止";
			PublishLocked();
		}
		try { cts?.Cancel(); } catch { }
		SafetyMonitor.ArmPositionSupervision(false);
		MotionService.StopAll();
		ServiceLogger.Warn("拍照流程已由用户停止，全部轴停止");
	}

	/// <summary>流程故障或硬件报警后的复位：停止流程、清 emstop/暂停/轴错误、确认报警。</summary>
	public void ResetFaults()
	{
		Stop();
		lock (_gate)
		{
			_awaitingVerdict = false;
			_awaitingRetry = false;
			_retryTcs = null;
			_runState = WorkflowRunState.Stopped;
			_stepIndex = -1;
			_message = "已复位，等待启动";
			PublishLocked();
		}
		SafetyMonitor.ResetHardwareFaults();
		AlarmService.AcknowledgeAll();
		ServiceLogger.Info("流程/报警复位完成");
	}

	public bool Retry()
	{
		TaskCompletionSource<bool>? retry;
		lock (_gate)
		{
			if (_runState != WorkflowRunState.Running || !_awaitingRetry || _retryTcs == null)
				return false;
			retry = _retryTcs;
			_retryTcs = null;
			_awaitingRetry = false;
			_message = "正在重拍";
			PublishLocked();
		}
		retry.TrySetResult(true);
		ServiceLogger.Info("用户选择重拍");
		return true;
	}

	private async Task RunAsync(CancellationToken ct)
	{
		try
		{
			await WaitForReadyAsync(ct);
			while (!ct.IsCancellationRequested)
			{
				await RunOneCycleAsync(ct);
				if (!AppConfig.Operation.LoopAfterVerdict)
				{
					CompleteStopped("本轮拍照完成");
					return;
				}
				SetStep(0, "等待下一轮");
				await Task.Delay(100, ct);
			}
		}
		catch (OperationCanceledException)
		{
			CompleteStopped("已停止");
		}
		catch (Exception ex)
		{
			ServiceLogger.Error("拍照流程故障：" + ex.Message);
			MotionService.StopAll();
			lock (_gate)
			{
				if (_runState == WorkflowRunState.Running)
				{
					_runState = WorkflowRunState.Faulted;
					_awaitingVerdict = false;
					_awaitingRetry = false;
					_retryTcs = null;
					_message = "流程故障：" + ex.Message;
					PublishLocked();
				}
			}
		}
	}

	private async Task WaitForReadyAsync(CancellationToken ct)
	{
		// 等待安全监控至少完成一拍（安全状态是同步安全监控线程发布的快照）。
		for (int i = 0; i < 40; i++)
		{
			SafetySnapshot s = SafetyMonitor.Current;
			if (s.Axes.Count == AppConfig.Motion.Axes.Count && (s.Connected || !s.Connected && i > 10))
				break;
			await Task.Delay(50, ct);
		}

		await Task.Delay(50, ct);
		ThrowIfAlarms();
		SafetySnapshot safety = SafetyMonitor.Current;
		if (!safety.Connected || !safety.Valid)
			throw new InvalidOperationException(safety.Summary);
		if (!safety.AllServosOn)
		{
			SetStep(0, "正在使能全部轴");
			if (!MotionService.EnableAll(out string error))
				throw new InvalidOperationException("伺服使能失败：" + error);
			for (int i = 0; i < 40 && !SafetyMonitor.Current.AllServosOn; i++)
				await Task.Delay(50, ct);
			if (!SafetyMonitor.Current.AllServosOn)
				throw new InvalidOperationException("等待伺服使能反馈超时，请检查驱动器/急停状态");
		}
		ThrowIfAlarms();

		RecipeDefinition recipe = RecipeService.CurrentRecipe ?? throw new InvalidOperationException("没有可用配方");
		SafetyMonitor.SetZTarget(recipe.PrimaryHeight);
		SafetyMonitor.ArmPositionSupervision(true);
	}

	private async Task RunOneCycleAsync(CancellationToken ct)
	{
		RecipeDefinition recipe = RecipeService.CurrentRecipe ?? throw new InvalidOperationException("没有可用配方");
		AxisConfig zAxis = AppConfig.Motion.Axes.FirstOrDefault(a => a.Id == AppConfig.Operation.ZAxisId)
			?? throw new InvalidOperationException($"未配置轴（Id={AppConfig.Operation.ZAxisId}）");

		SetStep(0, $"配方：{recipe.ProductName}，一次拍照位 {recipe.PrimaryHeight:F3} mm"
			+ (recipe.HasSecondaryPhoto ? $"，二次拍照位 {recipe.SecondaryHeight!.Value:F3} mm" : "，无二次拍照"));
		ThrowIfAlarms();
		await Task.Delay(80, ct);

			SetStep(1, $"轴移动到一次拍照位 {recipe.PrimaryHeight:F3} mm");
		SafetyMonitor.SetZTarget(recipe.PrimaryHeight);
		if (!MotionService.MoveAxis(zAxis.Id, recipe.PrimaryHeight, zAxis.RunVel, out string moveError))
			throw new InvalidOperationException("轴下发运动失败：" + moveError);
		await WaitForInPositionAsync(recipe.PrimaryHeight, ct);

		SetStep(2, "等待启动信号 DI0=ON");
		await WaitForDiAsync(true, 0, false, ct);
		SetStep(2, "等待启动信号 DI0=OFF");
		await WaitForDiAsync(false, AppConfig.Operation.DiOffTimeoutMs, true, ct);

		SetStep(3, "发送一次拍照触发信号 11");
		await EnsureInPositionAsync(recipe.PrimaryHeight, ct);
		TcpClient.DrainReceivedLines();
		SendTriggerSignal(FirstPhotoSignal, "一次拍照");
		bool ok;

		if (recipe.HasSecondaryPhoto)
		{
			// 有二次位时，第一次拍照回复 3 仅代表一次拍照完成，不是 OK/NG 结果。
			await WaitForFirstPhotoCompleteAsync("一次拍照", FirstPhotoSignal, ct);
			double secondHeight = recipe.SecondaryHeight!.Value;
			SetStep(4, $"轴移动到二次拍照位 {secondHeight:F3} mm");
			SafetyMonitor.SetZTarget(secondHeight);
			if (!MotionService.MoveAxis(zAxis.Id, secondHeight, zAxis.RunVel, out string moveError2))
			throw new InvalidOperationException("轴下发二次运动失败：" + moveError2);
			await WaitForInPositionAsync(secondHeight, ct);
			SetStep(4, "发送二次拍照触发信号 12");
			await EnsureInPositionAsync(secondHeight, ct);
			TcpClient.DrainReceivedLines();
			SendTriggerSignal(SecondPhotoSignal, "二次拍照");
			ok = await WaitForVerdictAsync("二次拍照", SecondPhotoSignal, ct);
		}
		else
		{
			ok = await WaitForVerdictAsync("一次拍照", FirstPhotoSignal, ct);
			SetStep(4, "当前配方没有二次拍照位，跳过二次拍照触发");
			await Task.Delay(80, ct);
		}

		ProductionState.RecordResult(ok);
		lock (_gate)
		{
			_completedCycles++;
			_awaitingVerdict = false;
			_awaitingRetry = false;
			_stepIndex = 0;
			_message = $"本轮{(ok ? "OK" : "NG")}已计数，等待下一轮";
			PublishLocked();
		}
	}

	private async Task WaitForInPositionAsync(double expectedZ, CancellationToken ct)
	{
		DateTime deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(100, AppConfig.Operation.PositionTimeoutMs));
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			ThrowIfAlarms();
			SafetySnapshot safety = SafetyMonitor.Current;
			if (!safety.Connected || !safety.Valid)
				throw new InvalidOperationException(safety.Summary);
			AxisSafetySnapshot? z = safety.Axes.FirstOrDefault(a => a.Id == AppConfig.Operation.ZAxisId);
			bool targetSynced = z != null && Math.Abs(z.TargetMm - expectedZ) < 1e-6;
			if (targetSynced && safety.AllAxesInPosition && safety.AllServosOn && safety.IsHealthy)
				return;
			if (DateTime.UtcNow >= deadline)
				throw new TimeoutException($"等待轴到位超时（{AppConfig.Operation.PositionTimeoutMs} ms），目标 Z={expectedZ:F3} mm，{SafetyMonitor.Current.Summary}");
			await Task.Delay(20, ct);
		}
	}

	private async Task EnsureInPositionAsync(double expectedZ, CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		ThrowIfAlarms();
		SafetySnapshot safety = SafetyMonitor.Current;
		AxisSafetySnapshot? z = safety.Axes.FirstOrDefault(a => a.Id == AppConfig.Operation.ZAxisId);
		if (!safety.Connected || !safety.Valid)
			throw new InvalidOperationException(safety.Summary);
		if (z == null || Math.Abs(z.TargetMm - expectedZ) >= 1e-6)
			throw new InvalidOperationException("轴到位安全目标尚未同步");
		if (!safety.AllServosOn)
			throw new InvalidOperationException("伺服未使能，禁止拍照");
		if (!safety.AllAxesInPosition)
			throw new InvalidOperationException("轴未到位，禁止拍照：" + safety.Summary);
		if (!safety.IsHealthy)
			throw new InvalidOperationException("安全监控异常，禁止拍照：" + safety.Summary);
		await Task.CompletedTask;
	}

	private async Task WaitForDiAsync(bool on, int timeoutMs, bool timeoutPass, CancellationToken ct)
	{
		DateTime start = DateTime.UtcNow;
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			ThrowIfAlarms();
			SafetySnapshot safety = SafetyMonitor.Current;
			if (!safety.Connected || !safety.Valid)
				throw new InvalidOperationException(safety.Summary);
			if (safety.Di0 == on) return;
			if (timeoutMs > 0 && (DateTime.UtcNow - start).TotalMilliseconds >= timeoutMs)
			{
				if (timeoutPass)
				{
					ServiceLogger.Warn($"等待 DI0={(on ? "ON" : "OFF")} 超时 {timeoutMs} ms，按原方案放行");
					return;
				}
				throw new TimeoutException($"等待 DI0={(on ? "ON" : "OFF")} 超时 {timeoutMs} ms");
			}
			await Task.Delay(20, ct);
		}
	}

	private async Task<bool> WaitForVerdictAsync(string photoName, string signal, CancellationToken ct)
	{
		string reply = await WaitForAcceptedReplyAsync(photoName, signal, false, ct);
		return reply == "1";
	}

	private Task WaitForFirstPhotoCompleteAsync(string photoName, string signal, CancellationToken ct)
		=> WaitForAcceptedReplyAsync(photoName, signal, true, ct);

	/// <param name="expectCompletion">true=只接受一次拍照完成回复 3；false=只接受最终结果回复 1/2。</param>
	private async Task<string> WaitForAcceptedReplyAsync(string photoName, string signal, bool expectCompletion,
		CancellationToken ct)
	{
		while (true)
		{
			lock (_gate)
			{
				_awaitingVerdict = true;
				_awaitingRetry = false;
				_message = expectCompletion
					? $"等待{photoName}回复 3（一次拍照完成）"
					: $"等待{photoName}回复（1=OK，2=NG）";
				PublishLocked();
			}
			using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
			Task<string> pending = TcpClient.ReadLineAsync(attemptCts.Token);
			DateTime deadline = DateTime.UtcNow.AddMilliseconds(ReplyTimeoutMs);
			try
			{
				while (true)
				{
					EnsureWaitSafety(photoName, ct);
					if (pending.IsCompleted)
					{
						string reply = (await pending).Trim();
						bool accepted = expectCompletion ? reply == "3" : (reply == "1" || reply == "2");
						if (accepted)
						{
							lock (_gate)
							{
								_awaitingVerdict = false;
								_awaitingRetry = false;
								_message = expectCompletion
									? $"{photoName}回复 3（一次拍照完成）"
									: $"{photoName}回复 {reply}（{(reply == "1" ? "OK" : "NG")}）";
								PublishLocked();
							}
							if (expectCompletion)
								ServiceLogger.Info($"TCP {photoName}完成回复：3（一次拍照完成）");
							else
								ServiceLogger.Info($"TCP {photoName}判定回复：{reply}（{(reply == "1" ? "OK" : "NG")}）");
							return reply;
						}

						ServiceLogger.Warn(expectCompletion
							? $"忽略无效 TCP 回复（{photoName}，等待 3）：{reply}"
							: $"忽略无效 TCP 判定回复（{photoName}，等待 1 或 2）：{reply}");
						pending = TcpClient.ReadLineAsync(attemptCts.Token);
						continue;
					}

					TimeSpan remaining = deadline - DateTime.UtcNow;
					if (remaining <= TimeSpan.Zero) break;
					TimeSpan slice = remaining < TimeSpan.FromMilliseconds(50) ? remaining : TimeSpan.FromMilliseconds(50);
					await Task.WhenAny(pending, Task.Delay(slice, ct));
				}
			}
			finally
			{
				attemptCts.Cancel();
			}

			ServiceLogger.Warn($"等待{photoName}回复超时（{ReplyTimeoutMs} ms），显示重拍");
			await WaitForRetryAsync(photoName, ct);
			TcpClient.DrainReceivedLines();
			SendTriggerSignal(signal, photoName);
		}
	}

	private async Task WaitForRetryAsync(string photoName, CancellationToken ct)
	{
		var retry = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		lock (_gate)
		{
			if (_runState != WorkflowRunState.Running)
				throw new OperationCanceledException(ct);
			_awaitingVerdict = false;
			_awaitingRetry = true;
			_retrySerial++;
			_retryTcs = retry;
			_message = $"等待{photoName}回复超时（{ReplyTimeoutMs / 1000} 秒）";
			PublishLocked();
		}
		try
		{
			while (true)
			{
				EnsureWaitSafety(photoName, ct);
				Task completed = await Task.WhenAny(retry.Task, Task.Delay(50, ct));
				if (completed == retry.Task) return;
			}
		}
		finally
		{
			lock (_gate)
			{
				if (ReferenceEquals(_retryTcs, retry))
				{
					_retryTcs = null;
					_awaitingRetry = false;
					if (_runState == WorkflowRunState.Running) PublishLocked();
				}
			}
		}
	}

	private void EnsureWaitSafety(string photoName, CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		ThrowIfAlarms();
		SafetySnapshot safety = SafetyMonitor.Current;
		if (!safety.Connected || !safety.Valid)
			throw new InvalidOperationException(safety.Summary);
		if (!safety.AllServosOn)
			throw new InvalidOperationException($"等待{photoName}期间伺服失去使能");
		if (!safety.AllAxesInPosition)
			throw new InvalidOperationException($"等待{photoName}期间轴离开安全位置");
		if (!TcpClient.Snapshot.IsConnected)
			throw new InvalidOperationException($"等待{photoName}期间 TCP 连接已断开");
	}

	private void ThrowIfAlarms()
	{
		IReadOnlyList<AlarmRecord> active = AlarmService.GetActiveSnapshot();
		if (active.Count == 0) return;
		string detail = string.Join("；", active.Take(3).Select(a => $"{a.Source}: {a.Message}"));
		throw new InvalidOperationException("安全监控活动报警：" + detail);
	}

	private void SendTriggerSignal(string signal, string photoName)
	{
		if (!TcpClient.Snapshot.IsConnected)
			throw new InvalidOperationException($"TCP 未连接，无法发送{photoName}触发信号 {signal}");
		if (!TcpClient.SendLine(signal))
			throw new InvalidOperationException($"{photoName}触发信号 {signal} 发送失败");
		lock (_gate)
		{
			_message = $"{photoName}触发信号已发送：{signal}";
			PublishLocked();
		}
		ServiceLogger.Info($"TCP {photoName}触发信号已发送：{signal}");
	}

	private void SetStep(int step, string message)
	{
		lock (_gate)
		{
			if (_runState != WorkflowRunState.Running) return;
			_stepIndex = step;
			_message = message;
			PublishLocked();
		}
	}

	private void CompleteStopped(string message)
	{
		lock (_gate)
		{
			if (_runState != WorkflowRunState.Running) return;
			_runState = WorkflowRunState.Stopped;
			_awaitingVerdict = false;
			_awaitingRetry = false;
			_retryTcs = null;
			_message = message;
			PublishLocked();
		}
	}

	private void PublishLocked()
	{
		Volatile.Write(ref _snapshot, new WorkflowSnapshot(
			_runState, _stepIndex, _awaitingVerdict, _hasSecondary, _message,
			_awaitingRetry, _retrySerial, _completedCycles));
	}
}
