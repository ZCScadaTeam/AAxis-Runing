using System.Runtime.InteropServices;
using ZC.LOG;
using imcpkg;
using RecipePhotoApp.Models;

namespace RecipePhotoApp.Services.Motion;

/// <summary>
/// 研为 iMC3042E 最小独立驱动：只实现拍照站需要的状态轮询、使能、绝对运动、停止与清报警。
/// 所有 IMC_Pkg.dll 调用经同一把锁串行化；厂商函数返回非零表示成功、0 表示失败（非零值不一定是 1）。
/// </summary>
public sealed class ImcMotionBackend : IMotionBackend
{
	private const uint ImcType3042E = 0x3042;
	private readonly AppConfig _appConfig;
	private readonly ILogger _logger;
	private readonly object _gate = new();
	private IntPtr _handle;
	private int _naxis;
	private bool _connected;
	private DateTime _lastPositionDiagUtc = DateTime.MinValue;
	private string _lastPositionDiagKey = string.Empty;

	public ImcMotionBackend(AppConfig appConfig, ILogger logger)
	{
		_appConfig = appConfig;
		_logger = logger;
	}

	public bool IsConnected { get { lock (_gate) return _connected && _handle != IntPtr.Zero; } }

	/// <summary>供主页“选择网口”下拉框使用：返回“索引: 网卡名”列表。</summary>
	public static IReadOnlyList<string> ListNetCards(out string error)
	{
		try
		{
			byte[] info = new byte[16 * 256];
			int count = 0;
			int findRet = IMC_Pkg.PKG_IMC_FindNetCard(info, ref count);
			if (findRet == 0 || count <= 0)
			{
				error = "未搜索到网卡：请确认已安装研为 IMC 驱动/WinPcap，且网卡已连接（PKG_IMC_FindNetCard=" + findRet + "）" + SdkErrorLocked();
				return Array.Empty<string>();
			}
			var list = new List<string>();
			for (int i = 0; i < Math.Min(count, 16); i++)
			{
				int offset = i * 256;
				int len = 0;
				while (len < 255 && info[offset + len] != 0) len++;
				string name = System.Text.Encoding.ASCII.GetString(info, offset, len).Trim();
				list.Add($"{i}: {(string.IsNullOrEmpty(name) ? "(未命名网卡)" : name)}");
			}
			error = string.Empty;
			return list;
		}
		catch (Exception ex)
		{
			error = "枚举网口异常：" + ex.Message;
			return Array.Empty<string>();
		}
	}

	public bool Connect(out string error)
	{
		lock (_gate)
		{
			if (_connected && _handle != IntPtr.Zero) { error = string.Empty; return true; }
			IntPtr newHandle = IntPtr.Zero;
			try
			{
				byte[] info = new byte[16 * 256];
				int count = 0;
				int findRet = IMC_Pkg.PKG_IMC_FindNetCard(info, ref count);
				if (findRet == 0 || count <= 0)
				{
					error = "未搜索到网卡：请确认已安装研为 IMC 驱动/WinPcap，且网卡已连接（PKG_IMC_FindNetCard=" + findRet + "）";
					return false;
				}
				MotionConfig motion = _appConfig.Motion;
				if (motion.NetCardIndex < 0 || motion.NetCardIndex >= count)
				{
					error = $"网卡序号 {motion.NetCardIndex} 超出范围（共 {count} 块）";
					return false;
				}

				newHandle = IMC_Pkg.PKG_IMC_OpenX(motion.NetCardIndex, motion.NodeId, Math.Max(100, motion.OpenTimeoutMs), 0);
				if (newHandle == IntPtr.Zero)
				{
					error = $"PKG_IMC_OpenX(网卡 {motion.NetCardIndex}, NodeID {motion.NodeId}) 返回空句柄：检查网线/拨码/驱动。" + SdkErrorLocked();
					return false;
				}
				int naxis = IMC_Pkg.PKG_IMC_GetNaxis(newHandle);
				if (naxis <= 0)
				{
					error = $"读取轴数失败：PKG_IMC_GetNaxis={naxis}" + SdkErrorLocked();
					IMC_Pkg.PKG_IMC_Close(newHandle);
					return false;
				}

				// 上次会话若遗留 emstop/hpause 锁存，Open 不会自动清掉；不释放时所有运动都不执行。
				short latchedEmStop = 0, latchedPause = 0;
				IMC_Pkg.PKG_IMC_GetParam16(newHandle, ImcParam.emstopLoc, ref latchedEmStop, 0);
				IMC_Pkg.PKG_IMC_GetParam16(newHandle, ImcParam.hpauseLoc, ref latchedPause, 0);
				if (latchedEmStop != 0 || latchedPause != 0)
				{
					int emClear = IMC_Pkg.PKG_IMC_Emstop(newHandle, 0);
					int pauseClear = IMC_Pkg.PKG_IMC_Pause(newHandle, 0);
					_logger.Warn($"研为卡检测到上次遗留的急停/暂停锁存（emstop=0x{(ushort)latchedEmStop:X4}, hpause=0x{(ushort)latchedPause:X4}），"
						+ $"连接时清除结果 Emstop={emClear}, Pause={pauseClear}" + SdkErrorLocked());
				}

				_naxis = Math.Min(naxis, 16);
				if (!ApplyRequiredMotionConfigLocked(newHandle, out string configError))
				{
					error = configError;
					IMC_Pkg.PKG_IMC_Close(newHandle);
					return false;
				}
				_handle = newHandle;
				_connected = true;
				_lastPositionDiagUtc = DateTime.MinValue;
				_lastPositionDiagKey = string.Empty;
				uint type = IMC_Pkg.PKG_IMC_GetType(newHandle);
				if (type != ImcType3042E)
					_logger.Warn($"研为卡型号 0x{type:X4} 非 iMC3042E(0x3042)，按兼容模式继续");
				_logger.Info($"研为 iMC3042E 已连接：网卡 {motion.NetCardIndex}, NodeID {motion.NodeId}, 轴数 {_naxis}, 型号 0x{type:X4}");
				try
				{
					string dllPath = Path.Combine(AppContext.BaseDirectory, "IMC_Pkg.dll");
					FileInfo dllFile = new(dllPath);
					PositionDiagLog.Write("SESSION",
						$"connected netcard={motion.NetCardIndex} nodeId={motion.NodeId} naxis={_naxis} pid={Environment.ProcessId} "
						+ $"x64Process={Environment.Is64BitProcess} os64={Environment.Is64BitOperatingSystem} "
						+ $"operationZAxisId={_appConfig.Operation.ZAxisId} axes=[{string.Join("; ", _appConfig.Motion.Axes.Select(a => $"id={a.Id},name={a.Name},ppm={a.PulsesPerMm:F3}"))}] "
						+ $"dll={dllPath} dllExists={dllFile.Exists} dllLength={(dllFile.Exists ? dllFile.Length : 0)} "
						+ $"dllWriteTime={(dllFile.Exists ? dllFile.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss") : "-")} "
						+ $"logFile={PositionDiagLog.LogFilePath}");
				}
				catch { }
				error = string.Empty;
				return true;
			}
			catch (Exception ex)
			{
				error = $"研为卡初始化异常：{ex.Message}";
				if (newHandle != IntPtr.Zero) { try { IMC_Pkg.PKG_IMC_Close(newHandle); } catch { } }
				return false;
			}
		}
	}

	/// <summary>
	/// 按厂商《控制卡函数使用一般步骤》配置运动必需项：清 FIFO、脉冲宽度、速度/加速度极限、
	/// 错误停止策略。不调用 ClearAxis，避免清除当前位置和状态。
	/// </summary>
	private bool ApplyRequiredMotionConfigLocked(IntPtr h, out string error)
	{
		int ret = IMC_Pkg.PKG_IMC_ClearIMC(h);
		if (ret == 0)
		{
			error = "配置控制卡失败：ClearIMC=" + ret + SdkErrorLocked();
			return false;
		}
		foreach (AxisConfig axis in _appConfig.Motion.Axes)
		{
			if (axis.Id < 0 || axis.Id >= _naxis) continue;
			double maxSpeedPulsePerMs = Math.Max(axis.RunVel * axis.PulsesPerMm / 1000.0, axis.JogVel);
			double maxAccelPulsePerMs2 = Math.Max(
				Math.Max(axis.Acc, axis.Dec) * axis.PulsesPerMm / 1_000_000.0, axis.JogAcc);
			double velLimit = Math.Min(32767.0, Math.Max(1000.0, maxSpeedPulsePerMs * 1.5));
			double accLimit = Math.Min(32767.0, Math.Max(1000.0, maxAccelPulsePerMs2 * 1.5));

			ret = IMC_Pkg.PKG_IMC_SetPulWidth(h, 1000, axis.Id);
			if (ret != 0) ret = IMC_Pkg.PKG_IMC_SetVelAccLim(h, velLimit, accLimit, axis.Id);
			if (ret != 0) ret = IMC_Pkg.PKG_IMC_SetStopfilt(h, 1, axis.Id);
			if (ret != 0) ret = IMC_Pkg.PKG_IMC_SetExitfilt(h, 0, axis.Id);
			// 伺服报警输入默认不使能（手册 8.3.2.12）；启用后报警输入有效会置 error bit6（0x0040）。
			if (ret != 0) ret = IMC_Pkg.PKG_IMC_SetAlm(h,
				_appConfig.Motion.ServoAlarmEnabled ? 1 : 0,
				_appConfig.Motion.ServoAlarmActiveHigh ? 1 : 0, axis.Id);
			if (ret == 0)
			{
				error = $"配置轴 {axis.Id} 运动参数失败（{ret}）" + SdkErrorLocked();
				return false;
			}
			_logger.Info($"轴 {axis.Id} 运动配置已应用：PulWidth=1000ns, VelLim={velLimit:F3} pulse/ms, "
				+ $"AccLim={accLimit:F3} pulse/ms², ServoAlarm={(_appConfig.Motion.ServoAlarmEnabled ? "启用" : "禁用")}, "
				+ $"AlarmPolarity={(_appConfig.Motion.ServoAlarmActiveHigh ? "高电平有效" : "低电平有效")}");
		}
		error = string.Empty;
		return true;
	}

	public void Disconnect()
	{
		lock (_gate)
		{
			if (_handle != IntPtr.Zero)
			{
				try { StopAllLocked(); } catch { }
				try { IMC_Pkg.PKG_IMC_Close(_handle); } catch { }
			}
			try { PositionDiagLog.Write("SESSION", "disconnected"); } catch { }
			_handle = IntPtr.Zero;
			_connected = false;
		}
	}

	public MotionSnapshot Poll()
	{
		lock (_gate)
		{
			IntPtr h = _handle;
			if (h == IntPtr.Zero || !_connected)
				return new MotionSnapshot(DateTime.UtcNow, false, false, false, Array.Empty<AxisSnapshot>(), "研为卡未连接");

			int n = Math.Max(1, _naxis);
			int[] curpos = new int[n];
			ushort[] err = new ushort[n], moving = new ushort[n], gin = new ushort[32];
			// 现场配置了多个轴（3 个），Z 轴不一定是轴 0，所以 GetCurpos 必须按实际轴数读取全部轴。
			// 按厂商 Form1 示例使用 ref int 接收数组首元素，与官方 C# 包装签名一致。
			int[] getCurposRaw = new int[n];
			int getRet = IMC_Pkg.PKG_IMC_GetCurpos(h, ref getCurposRaw[0], n);
			// 诊断版每次都读取两个来源；只在 GetCurpos 某轴为 0 时用该轴 225 寄存器兜底，
			// 绝不无条件覆盖：否则 GetCurpos 已读到的非零位置会被 GetParam32 的 0 覆盖。
			int[] directPosRaw = new int[n];
			int[] directRetRaw = new int[n];
			bool directAllOk = true;
			for (int axis = 0; axis < n; axis++)
			{
				int directPos = 0;
				int directRet = IMC_Pkg.PKG_IMC_GetParam32(h, ImcParam.curposLoc, ref directPos, axis);
				directPosRaw[axis] = directPos;
				directRetRaw[axis] = directRet;
				if (directRet == 0) directAllOk = false;
				curpos[axis] = getCurposRaw[axis];
			}
			int posRet = getRet;
			if (getRet == 0)
			{
				if (directAllOk)
				{
					for (int axis = 0; axis < n; axis++) curpos[axis] = directPosRaw[axis];
					posRet = 1;
				}
			}
			else
			{
				for (int axis = 0; axis < n; axis++)
				{
					if (curpos[axis] == 0 && directRetRaw[axis] != 0 && directPosRaw[axis] != 0)
						curpos[axis] = directPosRaw[axis];
				}
			}
			// 编码器反馈位置用于界面显示；GetEncp 返回机械位置，批量结果异常时用 encpLoc(78) 直读兜底。
			int[] encp = new int[n];
			bool[] encValid = new bool[n];
			int encRet = IMC_Pkg.PKG_IMC_GetEncp(h, ref encp[0], n);
			for (int axis = 0; axis < n; axis++)
			{
				encValid[axis] = encRet != 0;
				int directEnc = 0;
				int directEncRet = IMC_Pkg.PKG_IMC_GetParam32(h, ImcParam.encpLoc, ref directEnc, axis);
				if (directEncRet != 0)
				{
					encp[axis] = directEnc;
					encValid[axis] = true;
				}
			}
			int errRet = IMC_Pkg.PKG_IMC_GetErrorReg(h, err, n);
			int movRet = IMC_Pkg.PKG_IMC_GetMoving(h, moving, n);
			int ginRet = IMC_Pkg.PKG_IMC_GetGin(h, gin);

			// —— 临时位置诊断：写入程序目录 data/logs/position-diag.log，排查后删除 ——
			ushort diagErr0 = err[0], diagMoving0 = moving[0];
			string diagKey = $"{getRet}|{string.Join(",", getCurposRaw)}|{string.Join(",", directRetRaw)}|{string.Join(",", directPosRaw)}|"
				+ $"{posRet}|{string.Join(",", curpos)}|{encRet}|{string.Join(",", encp)}|{string.Join(",", encValid)}|"
				+ $"{errRet}|{diagErr0}|{movRet}|{diagMoving0}|{ginRet}";
			DateTime diagNow = DateTime.UtcNow;
			double diagSinceMs = (diagNow - _lastPositionDiagUtc).TotalMilliseconds;
			if (_lastPositionDiagKey.Length == 0 || diagSinceMs >= 1000 || (diagKey != _lastPositionDiagKey && diagSinceMs >= 100))
			{
				int diagMcspos = 0, diagCurVel = 0;
				int diagMcsposRet = IMC_Pkg.PKG_IMC_GetParam32(h, ImcParam.mcsposLoc, ref diagMcspos, 0);
				int diagCurVelRet = IMC_Pkg.PKG_IMC_GetParam32(h, ImcParam.curvelLoc, ref diagCurVel, 0);
				PositionDiagLog.Write("POS",
					$"naxis={n} zAxisId={_appConfig.Operation.ZAxisId} getRet={getRet} getRaw=[{string.Join(",", getCurposRaw)}] "
					+ $"paramRet=[{string.Join(",", directRetRaw)}] paramRaw=[{string.Join(",", directPosRaw)}] final=[{string.Join(",", curpos)}] posRet={posRet} "
					+ $"encRet={encRet} encRaw=[{string.Join(",", encp)}] encValid=[{string.Join(",", encValid)}] "
					+ $"errRet={errRet} err0=0x{diagErr0:X4} movRet={movRet} moving0={diagMoving0} ginRet={ginRet} "
					+ $"mcsRet={diagMcsposRet} mcsRaw={diagMcspos} velRet={diagCurVelRet} velRaw={diagCurVel} vel={ImcParam.FromS1616(diagCurVel):F3}");
				_lastPositionDiagUtc = diagNow;
				_lastPositionDiagKey = diagKey;
			}

			if (posRet == 0 || errRet == 0 || movRet == 0 || ginRet == 0)
			{
				string message = $"读取轴状态失败（Curpos={posRet}, Error={errRet}, Moving={movRet}, Gin={ginRet}）" + SdkErrorLocked();
				return new MotionSnapshot(DateTime.UtcNow, true, false, false, Array.Empty<AxisSnapshot>(), message);
			}

			WR_MUL_DES[] block = CreateStatusBlock(n);
			int blockRet = IMC_Pkg.PKG_IMC_GetMulParam(h, block, block.Length);
			if (blockRet == 0 && !FillStatusBlockLocked(h, block, n))
			{
				string message = "读取 aio/ena/homed/curvel 状态失败" + SdkErrorLocked();
				return new MotionSnapshot(DateTime.UtcNow, true, false, false, Array.Empty<AxisSnapshot>(), message);
			}

			var axes = new List<AxisSnapshot>();
			foreach (AxisConfig cfg in _appConfig.Motion.Axes)
			{
				if (cfg.Id < 0 || cfg.Id >= n) continue;
				int i = cfg.Id;
				ushort aio = block[i * 4].data_0;
				ushort ena = block[i * 4 + 1].data_0;
				ushort homed = block[i * 4 + 2].data_0;
				ushort error = err[i];
				// 厂商示例用 GetConfig 的 ena 表示驱动器使能；部分固件下 enaLoc 批量读回为 0。
				// 额外直读 ena 寄存器，再以驱动器配置的 ena 兜底，避免误报“未检测到伺服反馈”。
				bool servoOn = ena != 0;
				if (!servoOn)
				{
					short directEna = 0;
					if (IMC_Pkg.PKG_IMC_GetParam16(h, ImcParam.enaLoc, ref directEna, cfg.Id) != 0)
						servoOn = directEna != 0;
				}
				if (!servoOn && TryReadDriverConfigLocked(h, cfg.Id, out DriverAxisConfig driverConfig))
					servoOn = driverConfig.DrvEna != 0;
				// GetCurpos 返回的是脉冲数，界面、配方和安全到位比较统一使用 mm。
				double pulsesPerMm = cfg.PulsesPerMm;
				double commandPositionMm = curpos[i] / pulsesPerMm;
				double feedbackPositionMm = encValid[i] ? encp[i] / pulsesPerMm : double.NaN;
				axes.Add(new AxisSnapshot(
					cfg.Id, cfg.Name, commandPositionMm, feedbackPositionMm, encValid[i], servoOn,
					(error & 0x0040) != 0, (error & 0x0010) != 0,
					(error & 0x0001) != 0, (error & 0x0002) != 0,
					(aio & 0x0004) != 0, homed != 0, moving[i] != 0));
			}
			return new MotionSnapshot(DateTime.UtcNow, true, true, (gin[0] & 1) != 0, axes, string.Empty, _naxis);
		}
	}

	public bool MoveAbsolute(AxisConfig axis, double targetMm, double speedMmPerSec, out string error)
	{
		lock (_gate)
		{
			IntPtr h = _handle;
			if (h == IntPtr.Zero || !_connected) { error = "研为卡未连接"; return false; }
			if (!double.IsFinite(targetMm)) { error = "目标位置非法"; return false; }

			long targetPulse = (long)Math.Round(targetMm * axis.PulsesPerMm);
			int target = (int)Math.Clamp(targetPulse, int.MinValue, int.MaxValue);
			double speed = speedMmPerSec > 0 ? speedMmPerSec : axis.RunVel;
			double tgVel = ImcParam.ClampS1616(Math.Abs(speed) * axis.PulsesPerMm / 1000.0);
			double startVel = Math.Min(tgVel, ImcParam.ClampS1616(tgVel * 0.1));
			double acc = ImcParam.ClampS1616(axis.Acc * axis.PulsesPerMm / 1_000_000.0);
			double dec = ImcParam.ClampS1616((axis.Dec > 0 ? axis.Dec : axis.Acc) * axis.PulsesPerMm / 1_000_000.0);

			int accRet = IMC_Pkg.PKG_IMC_SetAccel(h, acc, dec, axis.Id);
			int moveRet = accRet != 0 ? IMC_Pkg.PKG_IMC_MoveAbs(h, target, startVel, tgVel, 0, axis.Id) : 0;
			if (accRet == 0 || moveRet == 0)
			{
				error = $"运动下发失败（SetAccel={accRet}, MoveAbs={moveRet}）" + SdkErrorLocked();
				return false;
			}
			error = string.Empty;
			return true;
		}
	}

	public bool StartJog(short axisId, int direction, double startVelPulsePerMs,
		double targetVelPulsePerMs, double accPulsePerMs2, out string error)
	{
		lock (_gate)
		{
			IntPtr h = _handle;
			if (h == IntPtr.Zero || !_connected) { error = "研为卡未连接"; return false; }
			if (axisId < 0 || axisId >= _naxis) { error = $"点动轴 {axisId} 不存在（控制卡轴数 {_naxis}）"; return false; }
			if (direction != 1 && direction != -1) { error = "点动方向无效"; return false; }
			if (!double.IsFinite(startVelPulsePerMs) || startVelPulsePerMs <= 0
				|| !double.IsFinite(targetVelPulsePerMs) || targetVelPulsePerMs <= 0
				|| !double.IsFinite(accPulsePerMs2) || accPulsePerMs2 <= 0)
			{
				error = "点动参数无效";
				return false;
			}

			int sign = direction < 0 ? -1 : 1;
			// 与厂商 Example/Jog.cs 完全一致：三个值直接使用脉冲/ms、脉冲/ms²，不再做 mm 换算。
			double startVel = ImcParam.ClampS1616(startVelPulsePerMs);
			double tgVel = ImcParam.ClampS1616(targetVelPulsePerMs);
			double acc = ImcParam.ClampS1616(accPulsePerMs2);

			int accRet = IMC_Pkg.PKG_IMC_SetAccel(h, acc, acc, axisId);
			int jogRet = accRet != 0 ? IMC_Pkg.PKG_IMC_MoveVel(h, sign * startVel, sign * tgVel, axisId) : 0;
			PositionDiagLog.Write("JOG",
				$"start axis={axisId} dir={direction} startVel={sign * startVel:F3} tgVel={sign * tgVel:F3} acc={acc:F3} "
				+ $"setAccelRet={accRet} moveVelRet={jogRet}");
			if (accRet == 0 || jogRet == 0)
			{
				error = $"点动下发失败（SetAccel={accRet}, MoveVel={jogRet}）" + SdkErrorLocked();
				return false;
			}
			_logger.Info($"点动参数下发：axis={axisId}, startVel={sign * startVel:F3} pulse/ms, "
				+ $"tgVel={sign * tgVel:F3} pulse/ms, acc={acc:F3} pulse/ms²");
			error = string.Empty;
			return true;
		}
	}

	public bool StopJog(short axisId, out string error)
	{
		lock (_gate)
		{
			IntPtr h = _handle;
			if (h == IntPtr.Zero || !_connected) { error = "研为卡未连接"; return false; }
			int ret = IMC_Pkg.PKG_IMC_MoveVel(h, 0, 0, axisId);
			PositionDiagLog.Write("JOG", $"stop axis={axisId} moveVelRet={ret}");
			error = ret != 0 ? string.Empty : $"点动停止失败（MoveVel={ret}）" + SdkErrorLocked();
			return ret != 0;
		}
	}

	public bool EnableAll(out string error)
	{
		lock (_gate)
		{
			IntPtr h = _handle;
			if (h == IntPtr.Zero || !_connected) { error = "研为卡未连接"; return false; }
			bool ok = true;
			foreach (AxisConfig axis in _appConfig.Motion.Axes)
			{
				if (axis.Id < 0 || axis.Id >= _naxis) continue;
				// 厂商“控制卡函数使用一般步骤”要求：ena 写非零使能驱动器，run 写 -1 运行轴；
				// 两者缺一都不会执行运动规划。
				int enaRet = IMC_Pkg.PKG_IMC_SetEna(h, 1, axis.Id);
				int runRet = enaRet != 0
					? IMC_Pkg.PKG_IMC_SetParam16(h, ImcParam.runLoc, -1, axis.Id, 0)
					: 0;
				if (enaRet == 0 || runRet == 0) ok = false;
			}
			error = ok ? string.Empty : "至少一个轴使能失败" + SdkErrorLocked();
			return ok;
		}
	}

	private static bool TryReadDriverConfigLocked(IntPtr h, int axisId, out DriverAxisConfig cfg)
	{
		cfg = new DriverAxisConfig();
		int ret = IMC_Pkg.PKG_IMC_GetConfig(
			h,
			ref cfg.Steptime, ref cfg.PulPolar, ref cfg.DirPolar,
			ref cfg.EncpEna, ref cfg.EncpMode, ref cfg.EncpDir, ref cfg.EncpFactor,
			ref cfg.VelLim, ref cfg.AccLim, ref cfg.DrvEna,
			ref cfg.PlimitEna, ref cfg.PlimitPolar, ref cfg.NlimitEna, ref cfg.NlimitPolar,
			ref cfg.AlmEna, ref cfg.AlmPolar, ref cfg.INPena, ref cfg.INPpolar, axisId);
		return ret != 0;
	}

	private sealed class DriverAxisConfig
	{
		public uint Steptime;
		public int PulPolar;
		public int DirPolar;
		public int EncpEna;
		public int EncpMode;
		public int EncpDir;
		public double EncpFactor;
		public double VelLim;
		public double AccLim;
		public int DrvEna;
		public int PlimitEna;
		public int PlimitPolar;
		public int NlimitEna;
		public int NlimitPolar;
		public int AlmEna;
		public int AlmPolar;
		public int INPena;
		public int INPpolar;
	}

	public void ClearAlarms(out string error)
	{
		lock (_gate)
		{
			IntPtr h = _handle;
			if (h == IntPtr.Zero || !_connected) { error = "研为卡未连接"; return; }
			int em = IMC_Pkg.PKG_IMC_Emstop(h, 0);
			int pause = IMC_Pkg.PKG_IMC_Pause(h, 0);
			bool ok = em != 0 && pause != 0;
			for (int axis = 0; axis < _naxis; axis++)
				if (IMC_Pkg.PKG_IMC_ClearError(h, axis) == 0) ok = false;
			error = ok ? string.Empty : $"清报警/解除急停存在失败（Emstop={em}, Pause={pause}）" + SdkErrorLocked();
		}
	}

	public void StopAll()
	{
		lock (_gate)
		{
			if (_handle != IntPtr.Zero) StopAllLocked();
		}
	}

	public void Dispose() => Disconnect();

	private void StopAllLocked()
	{
		IntPtr h = _handle;
		if (h == IntPtr.Zero) return;
		for (int axis = 0; axis < Math.Max(1, _naxis); axis++)
		{
			IMC_Pkg.PKG_IMC_P2Pstop(h, axis);
			IMC_Pkg.PKG_IMC_MoveVel(h, 0, 0, axis);
			IMC_Pkg.PKG_IMC_SetParam32(h, ImcParam.mcstgvelLoc, 0, axis, 0);
			IMC_Pkg.PKG_IMC_SetParam16(h, ImcParam.mcsgoLoc, 0, axis, 0);
			IMC_Pkg.PKG_IMC_SetParam32(h, ImcParam.mcsvelLoc, 0, axis, 0);
		}
		IMC_Pkg.PKG_IMC_ClearIMC(h);
	}

	private static WR_MUL_DES[] CreateStatusBlock(int axisCount)
	{
		// 与主程序同样按 aio(16)/ena(16)/homed(16)/curvel(32) 每轴四项批量读取。
		WR_MUL_DES[] block = new WR_MUL_DES[axisCount * 4];
		for (int a = 0; a < axisCount; a++)
		{
			int i = a * 4;
			block[i] = new WR_MUL_DES { addr = ImcParam.aioLoc, axis = (ushort)a, len = 1 };
			block[i + 1] = new WR_MUL_DES { addr = ImcParam.enaLoc, axis = (ushort)a, len = 1 };
			block[i + 2] = new WR_MUL_DES { addr = ImcParam.homedLoc, axis = (ushort)a, len = 1 };
			block[i + 3] = new WR_MUL_DES { addr = ImcParam.curvelLoc, axis = (ushort)a, len = 2 };
		}
		return block;
	}

	private static bool FillStatusBlockLocked(IntPtr h, WR_MUL_DES[] block, int axisCount)
	{
		bool ok = true;
		for (int a = 0; a < axisCount; a++)
		{
			short aio = 0, ena = 0, homed = 0;
			int vel = 0;
			int i = a * 4;
			if (IMC_Pkg.PKG_IMC_GetParam16(h, ImcParam.aioLoc, ref aio, a) != 0) block[i].data_0 = (ushort)aio; else ok = false;
			if (IMC_Pkg.PKG_IMC_GetParam16(h, ImcParam.enaLoc, ref ena, a) != 0) block[i + 1].data_0 = (ushort)ena; else ok = false;
			if (IMC_Pkg.PKG_IMC_GetParam16(h, ImcParam.homedLoc, ref homed, a) != 0) block[i + 2].data_0 = (ushort)homed; else ok = false;
			if (IMC_Pkg.PKG_IMC_GetParam32(h, ImcParam.curvelLoc, ref vel, a) != 0)
			{
				block[i + 3].data_0 = (ushort)(vel & 0xFFFF);
				block[i + 3].data_1 = (short)(vel >> 16);
			}
			else ok = false;
		}
		return ok;
	}

	private static string SdkErrorLocked()
	{
		try
		{
			IntPtr p = IMC_Pkg.PKG_IMC_GetFunErrStr();
			if (p == IntPtr.Zero) return string.Empty;
			string s = Marshal.PtrToStringAnsi(p) ?? string.Empty;
			return string.IsNullOrWhiteSpace(s) ? string.Empty : " 错误：" + s;
		}
		catch { return string.Empty; }
	}
}
