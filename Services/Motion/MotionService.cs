using ZC;
using ZC.LOG;
using RecipePhotoApp.Models;

namespace RecipePhotoApp.Services.Motion;

/// <summary>运动卡门面：创建研为后端、串行化命令、管理用户发起的连接，并发布最新状态快照。</summary>
[RegisterToIOC(LifetimeType.Singleton)]
public class MotionService
{
	public required AppConfig AppConfig { get; init; }
	public required ILogger ServiceLogger { get; init; }

	private readonly object _gate = new();
	private IMotionBackend? _backend;
	private MotionSnapshot _snapshot = MotionSnapshot.Empty("运动卡未连接，请在主页选择网口和 NodeID 后打开设备");

	public MotionSnapshot Snapshot => Volatile.Read(ref _snapshot);
	public IReadOnlyList<AxisConfig> Axes => AppConfig.Motion.Axes;
	public string ModeName => "iMC3042E";
	public bool IsConnected => Snapshot.Connected;

	/// <summary>由安全监控服务在轮询循环开始前调用；只创建后端，不自动连接控制卡。</summary>
	public void Initialize()
	{
		lock (_gate)
			EnsureBackendLocked();
	}

	public IReadOnlyList<string> ListNetCards(out string error)
	{
		lock (_gate)
			return ImcMotionBackend.ListNetCards(out error);
	}

	/// <summary>用户在主页选择网口和 NodeID 后打开设备（连接控制卡）。</summary>
	public bool Connect(int netCardIndex, int nodeId, out string error)
	{
		lock (_gate)
		{
			if (netCardIndex < 0) { error = "请选择网口"; return false; }
			if (nodeId < 0 || nodeId > 63) { error = "NodeID 必须在 0..63 范围"; return false; }
			EnsureBackendLocked();
			AppConfig.Motion.NetCardIndex = netCardIndex;
			AppConfig.Motion.NodeId = nodeId;
			_backend!.Disconnect();
			bool ok = _backend.Connect(out error);
			if (ok)
			{
				Volatile.Write(ref _snapshot, _backend.Poll());
				ServiceLogger.Info($"控制卡已打开：网口 {netCardIndex}，NodeID {nodeId}");
			}
			else
			{
				ServiceLogger.Warn($"控制卡打开失败（网口 {netCardIndex}，NodeID {nodeId}）：{error}");
				Volatile.Write(ref _snapshot, new MotionSnapshot(DateTime.UtcNow, false, false, false, Array.Empty<AxisSnapshot>(), error));
			}
			return ok;
		}
	}

	public void Poll()
	{
		lock (_gate)
		{
			EnsureBackendLocked();
			Volatile.Write(ref _snapshot, _backend!.Poll());
		}
	}

	public bool MoveAxis(short axisId, double targetMm, double speedMmPerSec, out string error)
	{
		lock (_gate)
		{
			if (_backend == null) { error = "运动卡未初始化"; return false; }
			if (!_backend.IsConnected) { error = "控制卡未连接，请先在主页打开设备"; return false; }
			AxisConfig? axis = AppConfig.Motion.Axes.FirstOrDefault(a => a.Id == axisId);
			if (axis == null) { error = $"轴 {axisId} 未配置"; return false; }
			bool ok = _backend.MoveAbsolute(axis, targetMm, speedMmPerSec, out error);
			if (!ok) ServiceLogger.Warn($"轴[{axis.Name}]绝对运动下发失败：{error}");
			return ok;
		}
	}

	public bool Jog(short axisId, int direction, double startVelPulsePerMs, double targetVelPulsePerMs,
		double accPulsePerMs2, out string error)
	{
		lock (_gate)
		{
			if (_backend == null) { error = "运动卡未初始化"; return false; }
			if (!_backend.IsConnected) { error = "控制卡未连接"; return false; }
			if (direction != 1 && direction != -1) { error = "点动方向无效"; return false; }
			if (!double.IsFinite(startVelPulsePerMs) || startVelPulsePerMs <= 0
				|| !double.IsFinite(targetVelPulsePerMs) || targetVelPulsePerMs <= 0
				|| !double.IsFinite(accPulsePerMs2) || accPulsePerMs2 <= 0)
			{
				error = "点动参数无效";
				return false;
			}
			// 与厂商 Example/Jog.cs 一致：点动轴由用户从下拉框选择，不要求该轴有配方向配置。
			bool ok = _backend.StartJog(axisId, direction, startVelPulsePerMs, targetVelPulsePerMs, accPulsePerMs2, out error);
			if (!ok) ServiceLogger.Warn($"轴[{axisId}]点动下发失败：{error}");
			return ok;
		}
	}

	public bool StopJog(short axisId, out string error)
	{
		lock (_gate)
		{
			if (_backend == null) { error = "运动卡未初始化"; return false; }
			if (!_backend.IsConnected) { error = "控制卡未连接"; return false; }
			bool ok = _backend.StopJog(axisId, out error);
			if (!ok) ServiceLogger.Warn($"轴[{axisId}]点动停止失败：{error}");
			return ok;
		}
	}

	public bool EnableAll(out string error)
	{
		lock (_gate)
		{
			if (_backend == null) { error = "运动卡未初始化"; return false; }
			if (!_backend.IsConnected) { error = "控制卡未连接，请先在主页打开设备"; return false; }
			bool ok = _backend.EnableAll(out error);
			if (!ok) ServiceLogger.Warn("伺服使能失败：" + error);
			else ServiceLogger.Info("全部拍照轴已下发使能");
			return ok;
		}
	}

	public bool ClearAlarms(out string error)
	{
		lock (_gate)
		{
			if (_backend == null) { error = "运动卡未初始化"; return false; }
			if (!_backend.IsConnected) { error = "控制卡未连接"; return false; }
			_backend.ClearAlarms(out error);
			if (!string.IsNullOrEmpty(error)) ServiceLogger.Warn("清报警失败：" + error);
			else ServiceLogger.Info("已清除急停/暂停锁存及轴错误寄存器");
			return string.IsNullOrEmpty(error);
		}
	}

	public void StopAll()
	{
		lock (_gate)
		{
			try { _backend?.StopAll(); }
			catch (Exception ex) { ServiceLogger.Warn("停止全部轴异常：" + ex.Message); }
		}
	}

	/// <summary>用户主动断开控制卡（不退出程序）。</summary>
	public void DisconnectCard()
	{
		lock (_gate)
		{
			_backend?.Disconnect();
			Volatile.Write(ref _snapshot, MotionSnapshot.Empty("已断开控制卡"));
		}
	}

	/// <summary>应用停止时关闭句柄，不再自动重连。</summary>
	public void Disconnect()
	{
		lock (_gate)
		{
			_backend?.Dispose();
			_backend = null;
		}
	}

	private void EnsureBackendLocked()
	{
		if (_backend != null) return;
		_backend = new ImcMotionBackend(AppConfig, ServiceLogger);
	}
}
