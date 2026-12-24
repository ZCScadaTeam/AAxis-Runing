using ZC;
using ZC.CFG;
using ZC.DB;
using System.Text.Json.Serialization;

namespace RecipePhotoApp.Models;

/// <summary>应用配置：运动、到位安全监控和拍照流程参数。</summary>
public class AppConfig : IConfig
{
	private IConfigContext? _configContext;

	public TaskServiceHostOptions TaskServiceHostOptions { get; set; } = TaskServiceHostOptions.CreateDefault();
	public List<DatabaseConnectionConfig> Databases { get; set; } = [];
	public MotionConfig Motion { get; set; } = new();
	public SafetyConfig Safety { get; set; } = new();
	public OperationConfig Operation { get; set; } = new();
	public TcpClientConfig Tcp { get; set; } = new();

	public IConfigContext? AccessConfigContext(IConfigContext? context = null, bool isWrite = false)
	{
		if (context != null || isWrite)
			return _configContext = context;
		return _configContext;
	}
}

public class MotionConfig
{
	public int NetCardIndex { get; set; }
	public int NodeId { get; set; }
	public int OpenTimeoutMs { get; set; } = 1000;
	/// <summary>是否通过 PKG_IMC_SetAlm 启用控制卡的伺服报警输入。</summary>
	public bool ServoAlarmEnabled { get; set; } = true;
	/// <summary>伺服报警输入极性：false=低电平有效（厂商默认），true=高电平有效。</summary>
	public bool ServoAlarmActiveHigh { get; set; }
	public List<AxisConfig> Axes { get; set; } = AxisConfig.CreateDefaultAxes();
}

public class AxisConfig
{
	public short Id { get; set; }
	public string Name { get; set; } = string.Empty;
	/// <summary>脉冲当量：单位行程对应的脉冲数（每圈脉冲数）。</summary>
	public double Feed { get; set; } = 5000;
	/// <summary>单位行程：与 Feed 对应的行程（mm/圈）。</summary>
	public double Screw { get; set; } = 5;
	[JsonIgnore]
	public double PulsesPerMm => Feed > 0 && Screw > 0 ? Feed / Screw : 1000;
	public double Acc { get; set; } = 2000;
	public double Dec { get; set; } = 2000;
	public double RunVel { get; set; } = 300;
	/// <summary>点动加速度（脉冲/ms²），与厂商 Example/Jog.cs 一致。</summary>
	public double JogAcc { get; set; } = 1;
	/// <summary>点动起始速度（脉冲/ms），与厂商 Example/Jog.cs 一致。</summary>
	public double JogStartVel { get; set; } = 10;
	/// <summary>点动目标速度（脉冲/ms），与厂商 Example/Jog.cs 一致。</summary>
	public double JogVel { get; set; } = 20;
	/// <summary>到位判定容差（mm），来自原方案的 MotionWaitInPosition / 配方高度移动模块。</summary>
	public double PositionTolerance { get; set; } = 0.1;

	public static List<AxisConfig> CreateDefaultAxes() =>
	[
		new()
		{
			Id = 0,
			Name = "轴",
			Feed = 5000,
			Screw = 5,
			PositionTolerance = 0.05,
			Acc = 1500,
			Dec = 1500,
			RunVel = 200,
			JogAcc = 1,
			JogStartVel = 10,
			JogVel = 20,
		},
	];
}

public class SafetyConfig
{
	public bool Enabled { get; set; } = true;
	public int PollIntervalMs { get; set; } = 20;
	/// <summary>超过该时间没有有效轮询结果即判定为心跳超时。</summary>
	public int HeartbeatTimeoutMs { get; set; } = 1000;
	/// <summary>目标变化/启动到位监控后，轴静止且偏离目标超过该时间才报“到位超差”。</summary>
	public int PositionFaultDelayMs { get; set; } = 1500;
	public bool StopOnFault { get; set; } = true;
}

public class OperationConfig
{
	// 模板的 Assets/@data 拷贝任务会把子目录拍平到输出目录的 data/ 下。
	public string RecipeDirectory { get; set; } = "data";
	public string StateFile { get; set; } = "data/state.json";
	public string DefaultRecipe { get; set; } = "产品A.rep";
	public short ZAxisId { get; set; } = 0;
	public int PositionTimeoutMs { get; set; } = 15000;
	public int DiOffTimeoutMs { get; set; } = 3000;
	public bool LoopAfterVerdict { get; set; } = true;
}

public class TcpClientConfig
{
	public string Host { get; set; } = "127.0.0.1";
	public int Port { get; set; } = 8000;
}
