using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;
using ZC;
using ZC.CFG;
using ZC.LOG;
using ZC.Mvvm;
using RecipePhotoApp.Models;
using RecipePhotoApp.Services;
using RecipePhotoApp.Services.Motion;
using RecipePhotoApp.UI.Dialogs;
using RecipePhotoApp.UI.Views.Pages;

namespace RecipePhotoApp.UI.ViewModels.Pages;

[RegisterToIOC(LifetimeType.Singleton)]
public partial class PhotoPageViewModel : UiVM<PhotoPageView>
{
	public required AppConfig AppConfig { get; init; }
	public required RecipeService RecipeService { get; init; }
	public required ProductionStateService ProductionState { get; init; }
	public required PhotoWorkflowService Workflow { get; init; }
	public required SafetyMonitorService SafetyMonitor { get; init; }
	public required MotionService MotionService { get; init; }
	public required AlarmService AlarmService { get; init; }
	public required TcpClientService TcpClient { get; init; }
	public required IConfigManager ConfigManager { get; init; }
	public required ILogger UILogger { get; init; }

	public ObservableCollection<RecipeDefinition> Recipes { get; } = [];
	public ObservableCollection<WorkflowStepItem> Steps { get; } = [];
	public ObservableCollection<string> NetCards { get; } = [];
	public ObservableCollection<string> JogAxes { get; } = [];

	[ObservableProperty] private RecipeDefinition? _selectedRecipe;
	[ObservableProperty] private int _selectedNetCardIndex = -1;
	[ObservableProperty] private string _nodeIdText = "0";
	[ObservableProperty] private string _connectionText = "未连接";
	[ObservableProperty] private IBrush _connectionBrush = Brush.Parse("#C62828");
	[ObservableProperty] private string _connectionMessage = string.Empty;
	[ObservableProperty] private bool _canConnect = true;
	[ObservableProperty] private bool _canDisconnect;
	[ObservableProperty] private string _di0Text = "OFF";
	[ObservableProperty] private string _tcpHostText = "127.0.0.1";
	[ObservableProperty] private string _tcpPortText = "8000";
	[ObservableProperty] private string _tcpStatusText = "未连接";
	[ObservableProperty] private IBrush _tcpStatusBrush = Brush.Parse("#C62828");
	[ObservableProperty] private string _tcpMessage = string.Empty;
	[ObservableProperty] private bool _canConnectTcp = true;
	[ObservableProperty] private bool _canDisconnectTcp;
	[ObservableProperty] private string _primaryHeightText = "0";
	[ObservableProperty] private string _secondHeightText = "0";
	[ObservableProperty] private bool _secondPhotoEnabled;
	[ObservableProperty] private string _axisSpeedText = "200";
	[ObservableProperty] private string _axisAccelText = "1500";
	[ObservableProperty] private string _axisJogAccelText = "1";
	[ObservableProperty] private string _axisJogStartSpeedText = "10";
	[ObservableProperty] private string _axisJogSpeedText = "20";
	[ObservableProperty] private string _axisFeedText = "5000";
	[ObservableProperty] private string _axisScrewText = "5";
	[ObservableProperty] private string _axisConfigMessage = string.Empty;
	[ObservableProperty] private string _servoButtonText = "伺服使能";
	[ObservableProperty] private bool _canEnableServo;
	[ObservableProperty] private bool _canJog;
	[ObservableProperty] private int _selectedJogAxisIndex;
	[ObservableProperty] private bool _canSelectJogAxis;
	[ObservableProperty] private string _recipeMessage = "就绪";
	[ObservableProperty] private string _statusMessage = "待机";
	[ObservableProperty] private string _safetyBanner = "安全监控：--";
	[ObservableProperty] private IBrush _safetyBannerBrush = Brush.Parse("#ECEFF1");
	[ObservableProperty] private IBrush _safetyBannerTextBrush = Brush.Parse("#455A64");
	[ObservableProperty] private string _currentZText = "--";
	[ObservableProperty] private string _okCountText = "0";
	[ObservableProperty] private string _ngCountText = "0";
	[ObservableProperty] private string _yieldText = "0.0%";
	[ObservableProperty] private string _totalCountText = "0";
	[ObservableProperty] private bool _isRunning;
	[ObservableProperty] private bool _isFaulted;
	[ObservableProperty] private bool _awaitingVerdict;
	[ObservableProperty] private bool _canStart = true;
	[ObservableProperty] private bool _canStop;
	[ObservableProperty] private bool _canEdit = true;
	[ObservableProperty] private bool _canReadPosition;
	[ObservableProperty] private string _newRecipeName = string.Empty;
	[ObservableProperty] private string _newRecipeHeightText = "0";
	[ObservableProperty] private bool _newRecipeSecondPhoto;
	[ObservableProperty] private string _newRecipeSecondHeightText = "0";

	private DispatcherTimer? _timer;
	private DateTime _lastUiPositionDiagUtc = DateTime.MinValue;
	private bool _loading;
	private bool _jogActive;
	private bool _teaching;
	private CancellationTokenSource? _teachCts;
	private readonly List<short> _jogAxisIds = [];
	private string _jogAxisOptionsKey = string.Empty;
	private short _activeJogAxisId = -1;
	private bool _servoEnabling;
	private bool _retryDialogOpen;
	private bool _driverAlarmDialogOpen;
	private readonly HashSet<string> _shownDriverAlarmKeys = new(StringComparer.Ordinal);
	private long _seenRetrySerial;

	protected override Task OnInitialize(object? ctx, object? args)
	{
		Recipes.Clear();
		RecipeService.Load();
		foreach (RecipeDefinition recipe in RecipeService.GetRecipesSnapshot())
			Recipes.Add(recipe);
		_loading = true;
		SelectedRecipe = Recipes.FirstOrDefault(r => r.FileName == RecipeService.CurrentRecipe?.FileName) ?? Recipes.FirstOrDefault();
		_loading = false;
		LoadDraftFromRecipe(SelectedRecipe);
		NodeIdText = AppConfig.Motion.NodeId.ToString(CultureInfo.InvariantCulture);
		AxisConfig? zAxis = ZAxisConfig;
		if (zAxis != null)
		{
			AxisSpeedText = FormatHeight(zAxis.RunVel);
			AxisAccelText = FormatHeight(zAxis.Acc);
			AxisJogAccelText = FormatHeight(zAxis.JogAcc);
			AxisJogStartSpeedText = FormatHeight(zAxis.JogStartVel);
			AxisJogSpeedText = FormatHeight(zAxis.JogVel);
			AxisFeedText = FormatHeight(zAxis.Feed);
			AxisScrewText = FormatHeight(zAxis.Screw);
		}
		TcpHostText = AppConfig.Tcp.Host;
		TcpPortText = AppConfig.Tcp.Port.ToString(CultureInfo.InvariantCulture);
		LoadNetCards();

		Steps.Clear();
		Steps.Add(new WorkflowStepItem(1, "切换配方", ""));
		Steps.Add(new WorkflowStepItem(2, "拍照位定位", ""));
		Steps.Add(new WorkflowStepItem(3, "等待启动", ""));
		Steps.Add(new WorkflowStepItem(4, "一次拍照触发", ""));
		Steps.Add(new WorkflowStepItem(5, "二次拍照触发", ""));

		RefreshUi();
		_timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
		_timer.Tick += (_, _) => RefreshUi();
		_timer.Start();
		return base.OnInitialize(ctx, args);
	}

	partial void OnSelectedRecipeChanged(RecipeDefinition? value)
	{
		if (_loading || value == null) return;
		if (Workflow.IsRunning)
		{
			UILogger.Warn("运行中禁止切换配方");
			return;
		}
		if (RecipeService.Select(value.FileName))
		{
			ProductionState.SetCurrentRecipe(value.FileName);
			LoadDraftFromRecipe(value);
			RecipeMessage = "已切换";
		}
	}

	[RelayCommand]
	private void RefreshNetCards()
	{
		if (MotionService.IsConnected)
		{
			ConnectionMessage = "已连接";
			return;
		}
		LoadNetCards();
	}

	[RelayCommand]
	private void ConnectCard()
	{
		if (IsRunning) { ConnectionMessage = "请先停止运行"; return; }
		if (MotionService.IsConnected) { ConnectionMessage = "已连接"; return; }
		if (SelectedNetCardIndex < 0 || SelectedNetCardIndex >= NetCards.Count)
		{
			ConnectionMessage = "请选择网口";
			return;
		}
		if (!int.TryParse(NodeIdText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int nodeId)
			|| nodeId < 0 || nodeId > 63)
		{
			ConnectionMessage = "NodeID 无效";
			return;
		}
		CanConnect = false;
		ConnectionMessage = "正在打开...";
		bool ok = MotionService.Connect(SelectedNetCardIndex, nodeId, out string error);
		if (ok)
		{
			AppConfig.Motion.NetCardIndex = SelectedNetCardIndex;
			AppConfig.Motion.NodeId = nodeId;
			ConnectionMessage = SaveConfig(out _) ? "已打开" : "已打开（配置保存失败）";
		}
		else ConnectionMessage = "打开失败：" + error;
		RefreshUi();
	}

	[RelayCommand]
	private void DisconnectCard()
	{
		EndJog();
		if (IsRunning) Workflow.Stop();
		MotionService.DisconnectCard();
		ConnectionMessage = "已断开";
		RefreshUi();
	}

	private void LoadNetCards()
	{
		IReadOnlyList<string> cards = MotionService.ListNetCards(out string error);
		NetCards.Clear();
		foreach (string card in cards) NetCards.Add(card);
		if (cards.Count > 0)
		{
			SelectedNetCardIndex = Math.Clamp(AppConfig.Motion.NetCardIndex, 0, cards.Count - 1);
			ConnectionMessage = $"网口 {cards.Count}";
		}
		else
		{
			SelectedNetCardIndex = -1;
			ConnectionMessage = error;
		}
	}

	[RelayCommand]
	private void SaveRecipe()
	{
		SaveRecipeFromDraft("已保存");
	}

	private bool SaveRecipeFromDraft(string successMessage)
	{
		if (Workflow.IsRunning) { RecipeMessage = "运行中"; return false; }
		if (_teaching) { RecipeMessage = "示教移动中"; return false; }
		if (SelectedRecipe == null) { RecipeMessage = "未选择配方"; return false; }
		if (!TryParseHeight(PrimaryHeightText, out double primary))
		{ RecipeMessage = "一次拍照位无效"; return false; }
		double? secondary = null;
		if (SecondPhotoEnabled)
		{
			if (!TryParseHeight(SecondHeightText, out double second))
			{ RecipeMessage = "二次拍照位无效"; return false; }
			secondary = second;
		}
		RecipeDefinition? updated = RecipeService.Save(SelectedRecipe, primary, secondary);
		if (updated == null)
		{
			RecipeMessage = "配方保存失败";
			return false;
		}
		ReloadRecipeList(updated.FileName, updated);
		RecipeMessage = successMessage;
		UILogger.Info("配方已保存：" + updated.ProductName);
		return true;
	}

	[RelayCommand]
	private void ReadCurrentPosition()
	{
		if (!TryReadCurrentZ(out double z, out string error)) { RecipeMessage = error; return; }
		CurrentZText = $"{z:F3} mm";
		RecipeMessage = "已读取";
	}

	[RelayCommand]
	private void RecordPrimary()
	{
		if (Workflow.IsRunning) { RecipeMessage = "运行中"; return; }
		if (_teaching) { RecipeMessage = "示教移动中"; return; }
		if (!TryReadCurrentZ(out double z, out string error)) { RecipeMessage = error; return; }
		PrimaryHeightText = FormatHeight(z);
		SaveRecipeFromDraft("一次拍照位已录入");
	}

	[RelayCommand]
	private void RecordSecondary()
	{
		if (Workflow.IsRunning) { RecipeMessage = "运行中"; return; }
		if (_teaching) { RecipeMessage = "示教移动中"; return; }
		if (!TryReadCurrentZ(out double z, out string error)) { RecipeMessage = error; return; }
		SecondPhotoEnabled = true;
		SecondHeightText = FormatHeight(z);
		SaveRecipeFromDraft("二次拍照位已录入");
	}

	[RelayCommand]
	private async Task TeachPrimary()
	{
		if (!TryParseHeight(PrimaryHeightText, out double target))
		{
			RecipeMessage = "一次拍照位无效";
			return;
		}
		await TeachToPositionAsync(target, "一次拍照位");
	}

	[RelayCommand]
	private async Task TeachSecondary()
	{
		if (!SecondPhotoEnabled)
		{
			RecipeMessage = "未启用二次拍照";
			return;
		}
		if (!TryParseHeight(SecondHeightText, out double target))
		{
			RecipeMessage = "二次拍照位无效";
			return;
		}
		await TeachToPositionAsync(target, "二次拍照位");
	}

	private async Task TeachToPositionAsync(double targetMm, string positionName)
	{
		if (_teaching) return;
		if (Workflow.IsRunning) { RecipeMessage = "运行中"; return; }
		if (Workflow.IsFaulted) { RecipeMessage = "故障状态，请先复位"; return; }
		if (_jogActive) { RecipeMessage = "点动中"; return; }
		if (!MotionService.IsConnected) { RecipeMessage = "控制卡未连接"; return; }
		AxisConfig? axis = ZAxisConfig;
		if (axis == null) { RecipeMessage = "未配置轴"; return; }

		MotionService.Poll();
		MotionSnapshot motion = MotionService.Snapshot;
		if (!motion.Valid) { RecipeMessage = "位置读取失败：" + motion.Message; return; }
		AxisSnapshot? found = motion.Axes.Cast<AxisSnapshot?>().FirstOrDefault(a => a!.Value.Id == axis.Id);
		if (!found.HasValue) { RecipeMessage = "未读到轴位置"; return; }
		AxisSnapshot current = found.Value;
		if (!current.ServoOn) { RecipeMessage = "伺服未使能，请先点击伺服使能"; return; }
		if (current.Alarm || current.EmergencyStop || current.PositiveLimit || current.NegativeLimit)
		{
			RecipeMessage = "轴报警或限位，不能示教移动";
			return;
		}
		if (current.Busy) { RecipeMessage = "轴正在运动"; return; }
		if (Math.Abs(current.CommandPositionMm - targetMm) <= axis.PositionTolerance)
		{
			RecipeMessage = $"已在{positionName} {targetMm:F3} mm";
			return;
		}

		_teaching = true;
		_teachCts = new CancellationTokenSource();
		CancellationToken ct = _teachCts.Token;
		RefreshUi();
		try
		{
			RecipeMessage = $"正在移动到{positionName} {targetMm:F3} mm";
			if (!MotionService.MoveAxis(axis.Id, targetMm, axis.RunVel, out string moveError))
			{
				RecipeMessage = "示教移动失败：" + moveError;
				return;
			}
			DateTime deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(100, AppConfig.Operation.PositionTimeoutMs));
			while (true)
			{
				await Task.Delay(20, ct);
				MotionSnapshot snapshot = MotionService.Snapshot;
				if (!snapshot.Valid)
				{
					MotionService.StopAll();
					RecipeMessage = "示教中止：位置读取失败：" + snapshot.Message;
					return;
				}
				AxisSnapshot? latest = snapshot.Axes.Cast<AxisSnapshot?>().FirstOrDefault(a => a!.Value.Id == axis.Id);
				if (!latest.HasValue)
				{
					MotionService.StopAll();
					RecipeMessage = "示教中止：未读到轴位置";
					return;
				}
				AxisSnapshot axisNow = latest.Value;
				if (axisNow.Alarm || axisNow.EmergencyStop || axisNow.PositiveLimit || axisNow.NegativeLimit)
				{
					MotionService.StopAll();
					RecipeMessage = "示教中止：轴报警或限位";
					return;
				}
				if (!axisNow.Busy && Math.Abs(axisNow.CommandPositionMm - targetMm) <= axis.PositionTolerance)
				{
					RecipeMessage = $"已到达{positionName} {targetMm:F3} mm";
					return;
				}
				if (DateTime.UtcNow >= deadline)
				{
					MotionService.StopAll();
					RecipeMessage = $"示教超时：未到达{positionName} {targetMm:F3} mm";
					return;
				}
			}
		}
		catch (OperationCanceledException)
		{
			MotionService.StopAll();
			RecipeMessage = "已停止";
		}
		catch (Exception ex)
		{
			MotionService.StopAll();
			RecipeMessage = "示教失败：" + ex.Message;
		}
		finally
		{
			_teaching = false;
			_teachCts?.Dispose();
			_teachCts = null;
			RefreshUi();
		}
	}

	[RelayCommand]
	private void SaveAxisConfig()
	{
		if (Workflow.IsRunning) { AxisConfigMessage = "运行中"; return; }
		AxisConfig? axis = ZAxisConfig;
		if (axis == null) { AxisConfigMessage = "未配置轴"; return; }
		if (!TryParsePositive(AxisSpeedText, out double speed)
			|| !TryParsePositive(AxisAccelText, out double acceleration)
			|| !TryParsePositive(AxisJogAccelText, out double jogAcceleration)
			|| !TryParsePositive(AxisJogStartSpeedText, out double jogStartSpeed)
			|| !TryParsePositive(AxisJogSpeedText, out double jogSpeed)
			|| !TryParsePositive(AxisFeedText, out double feed)
			|| !TryParsePositive(AxisScrewText, out double screw))
		{
			AxisConfigMessage = "数值无效";
			return;
		}
		axis.RunVel = speed;
		axis.Acc = acceleration;
		axis.Dec = acceleration;
		axis.JogAcc = jogAcceleration;
		axis.JogStartVel = jogStartSpeed;
		axis.JogVel = jogSpeed;
		axis.Feed = feed;
		axis.Screw = screw;
		AxisConfigMessage = SaveConfig(out _) ? "已保存" : "保存失败";
		UILogger.Info($"轴参数已保存：脉冲当量={feed:F3}，单位行程={screw:F3} mm，换算={axis.PulsesPerMm:F3} 脉冲/mm，"
			+ $"速度={speed:F3} mm/s，加速度={acceleration:F3} mm/s²，点动加速度={jogAcceleration:F3} 脉冲/ms²，"
			+ $"点动起始速度={jogStartSpeed:F3} 脉冲/ms，点动速度={jogSpeed:F3} 脉冲/ms");
	}

	[RelayCommand]
	private async Task EnableServo()
	{
		if (Workflow.IsRunning) { AxisConfigMessage = "运行中"; return; }
		if (Workflow.IsFaulted) { AxisConfigMessage = "故障状态"; return; }
		if (!MotionService.IsConnected) { AxisConfigMessage = "控制卡未连接"; return; }
		if (_servoEnabling) return;
		_servoEnabling = true;
		AxisConfigMessage = "正在使能...";
		RefreshUi();
		bool feedbackOn = false;
		try
		{
			if (!MotionService.EnableAll(out string error))
			{
				AxisConfigMessage = "使能失败：" + error;
				UILogger.Warn("轴伺服使能失败：" + error);
				return;
			}
			for (int i = 0; i < 40; i++)
			{
				await Task.Delay(50);
				MotionService.Poll();
				feedbackOn = IsZServoOn();
				RefreshUi();
				if (feedbackOn) break;
			}
			if (feedbackOn)
			{
				AxisConfigMessage = string.Empty;
				UILogger.Info("轴伺服已使能（反馈确认）");
			}
			else
			{
				AxisConfigMessage = "使能未生效：未检测到伺服反馈";
				UILogger.Warn("轴伺服使能指令已返回，但 2 秒内未检测到伺服使能反馈");
			}
		}
		catch (Exception ex)
		{
			AxisConfigMessage = "使能失败：" + ex.Message;
			UILogger.Warn("轴伺服使能异常：" + ex.Message);
		}
		finally
		{
			_servoEnabling = false;
			RefreshUi();
		}
	}

	private bool IsZServoOn()
	{
		MotionSnapshot motion = MotionService.Snapshot;
		if (!motion.Valid) return false;
		AxisSnapshot? z = motion.Axes.Cast<AxisSnapshot?>().FirstOrDefault(a => a!.Value.Id == AppConfig.Operation.ZAxisId);
		return z?.ServoOn == true;
	}

	public bool BeginJog(int direction)
	{
		if (_jogActive) return false;
		if (Workflow.IsRunning) { AxisConfigMessage = "运行中"; return false; }
		if (Workflow.IsFaulted) { AxisConfigMessage = "故障状态"; return false; }
		if (!MotionService.IsConnected) { AxisConfigMessage = "控制卡未连接"; return false; }
		short axisId = SelectedJogAxisId;
		if (axisId < 0) { AxisConfigMessage = "请选择点动轴"; return false; }
		if (!TryParsePositive(AxisJogAccelText, out double jogAcceleration)
			|| !TryParsePositive(AxisJogStartSpeedText, out double jogStartSpeed)
			|| !TryParsePositive(AxisJogSpeedText, out double jogSpeed))
		{
			AxisConfigMessage = "点动参数无效";
			return false;
		}
		if (!MotionService.Jog(axisId, direction, jogStartSpeed, jogSpeed, jogAcceleration, out string error))
		{
			AxisConfigMessage = error;
			UILogger.Warn($"轴{axisId}点动被拒绝：" + error);
			return false;
		}
		_jogActive = true;
		_activeJogAxisId = axisId;
		CanStart = false;
		AxisConfigMessage = "点动中";
		UILogger.Info($"轴{axisId}点动：方向={(direction > 0 ? "+" : "-")}，起始速度={jogStartSpeed:F3} 脉冲/ms，"
			+ $"速度={jogSpeed:F3} 脉冲/ms，加速度={jogAcceleration:F3} 脉冲/ms²");
		return true;
	}

	public void EndJog()
	{
		if (!_jogActive) return;
		_jogActive = false;
		short axisId = _activeJogAxisId;
		_activeJogAxisId = -1;
		if (axisId < 0) return;
		if (MotionService.StopJog(axisId, out string stopError))
		{
			AxisConfigMessage = "点动已停止";
			UILogger.Info($"轴{axisId}点动已停止");
			return;
		}

		MotionService.StopAll();
		AxisConfigMessage = "停止失败：" + (string.IsNullOrEmpty(stopError) ? "控制卡未连接" : stopError);
		UILogger.Warn($"轴{axisId}点动停止失败，已尝试停止全部轴：" + stopError);
	}

	[RelayCommand]
	private void ConnectTcp()
	{
		if (!TryParsePositive(TcpPortText, out double portValue) || portValue > 65535 || portValue != Math.Floor(portValue))
		{ TcpMessage = "端口无效"; return; }
		TcpMessage = "正在连接...";
		if (TcpClient.Connect(TcpHostText.Trim(), (int)portValue, out string error))
		{
			AppConfig.Tcp.Host = TcpHostText.Trim();
			AppConfig.Tcp.Port = (int)portValue;
			TcpMessage = SaveConfig(out _) ? "已连接" : "已连接（配置保存失败）";
		}
		else TcpMessage = error;
		RefreshUi();
	}

	[RelayCommand]
	private void DisconnectTcp()
	{
		TcpClient.Disconnect();
		TcpMessage = "已断开";
		RefreshUi();
	}

	[RelayCommand]
	private void AddRecipe()
	{
		if (Workflow.IsRunning) { RecipeMessage = "运行中不能新增配方"; return; }
		string name = NewRecipeName.Trim();
		if (string.IsNullOrWhiteSpace(name)) { RecipeMessage = "缺少名称"; return; }
		if (!TryParseHeight(NewRecipeHeightText, out double primary)) { RecipeMessage = "一次拍照位无效"; return; }
		double? secondary = null;
		if (NewRecipeSecondPhoto)
		{
			if (!TryParseHeight(NewRecipeSecondHeightText, out double second)) { RecipeMessage = "二次拍照位无效"; return; }
			secondary = second;
		}
		RecipeDefinition? created = RecipeService.Create(name, primary, secondary);
		if (created == null) { RecipeMessage = "新增失败"; return; }
		ReloadRecipeList(created.FileName, created);
		ProductionState.SetCurrentRecipe(created.FileName);
		NewRecipeName = string.Empty;
		RecipeMessage = "已新增";
		UILogger.Info("新增配方：" + created.ProductName);
	}

	[RelayCommand]
	private void ClearCounts()
	{
		ProductionState.ResetCounts();
		RefreshProductionUi(ProductionState.Snapshot());
		RecipeMessage = "已清零";
	}

	[RelayCommand]
	private void Start()
	{
		if (SelectedRecipe == null) { RecipeMessage = "未选择配方"; return; }
		if (_jogActive) { RecipeMessage = "点动中"; return; }
		if (_teaching) { RecipeMessage = "示教移动中"; return; }
		if (!MotionService.IsConnected) { RecipeMessage = "控制卡未连接"; return; }
		if (!TcpClient.Snapshot.IsConnected) { RecipeMessage = "TCP 未连接"; return; }
		if (!DraftMatchesCurrentRecipe())
		{ RecipeMessage = "配方未保存"; return; }
		if (!Workflow.Start(out string error))
		{
			RecipeMessage = error;
			UILogger.Warn("流程启动被拒绝：" + error);
			return;
		}
		RecipeMessage = "已启动";
	}

	[RelayCommand]
	private void Stop()
	{
		EndJog();
		_teachCts?.Cancel();
		Workflow.Stop();
		RecipeMessage = "已停止";
	}

	[RelayCommand]
	private void ResetFaults()
	{
		EndJog();
		_teachCts?.Cancel();
		Workflow.ResetFaults();
		RecipeMessage = "已复位";
	}

	private void ReloadRecipeList(string selectedFileName, RecipeDefinition? selected)
	{
		_loading = true;
		Recipes.Clear();
		foreach (RecipeDefinition recipe in RecipeService.GetRecipesSnapshot())
			Recipes.Add(recipe);
		SelectedRecipe = Recipes.FirstOrDefault(r => r.FileName == selectedFileName) ?? Recipes.FirstOrDefault();
		_loading = false;
		LoadDraftFromRecipe(SelectedRecipe ?? selected);
	}

	private void LoadDraftFromRecipe(RecipeDefinition? recipe)
	{
		if (recipe == null)
		{
			PrimaryHeightText = "0";
			SecondPhotoEnabled = false;
			SecondHeightText = "0";
			return;
		}
		PrimaryHeightText = FormatHeight(recipe.PrimaryHeight);
		SecondPhotoEnabled = recipe.HasSecondaryPhoto;
		SecondHeightText = FormatHeight(recipe.SecondaryHeight ?? 0);
	}

	private bool DraftMatchesCurrentRecipe()
	{
		RecipeDefinition? current = RecipeService.CurrentRecipe;
		if (current == null || SelectedRecipe == null || current.FileName != SelectedRecipe.FileName) return false;
		if (!TryParseHeight(PrimaryHeightText, out double primary) || Math.Abs(primary - current.PrimaryHeight) > 1e-9) return false;
		if (SecondPhotoEnabled != current.HasSecondaryPhoto) return false;
		if (SecondPhotoEnabled && (!TryParseHeight(SecondHeightText, out double second)
			|| !current.SecondaryHeight.HasValue || Math.Abs(second - current.SecondaryHeight.Value) > 1e-9)) return false;
		return true;
	}

	private AxisConfig? ZAxisConfig => AppConfig.Motion.Axes.FirstOrDefault(a => a.Id == AppConfig.Operation.ZAxisId);

	private short SelectedJogAxisId => SelectedJogAxisIndex >= 0 && SelectedJogAxisIndex < _jogAxisIds.Count
		? _jogAxisIds[SelectedJogAxisIndex]
		: (short)-1;

	/// <summary>
	/// 与厂商 Example/Jog.cs 的轴下拉框一致：列出控制卡报告的全部轴（0..轴数-1）。
	/// 未连接时按已配置的轴显示，避免下拉框为空。
	/// </summary>
	private void RefreshJogAxes(MotionSnapshot motion)
	{
		List<short> desired;
		if (motion.AxisCount > 0)
			desired = Enumerable.Range(0, motion.AxisCount).Select(i => (short)i).ToList();
		else if (motion.Connected && _jogAxisIds.Count > 0)
			return; // 轮询暂时无效时保留已读取到的轴列表
		else
		{
			desired = AppConfig.Motion.Axes.Select(a => a.Id).Distinct().OrderBy(id => id).ToList();
			if (desired.Count == 0) desired.Add(0);
		}
		string key = string.Join(",", desired);
		if (key == _jogAxisOptionsKey) return;
		short previousId = SelectedJogAxisId;
		_jogAxisOptionsKey = key;
		_jogAxisIds.Clear();
		_jogAxisIds.AddRange(desired);
		JogAxes.Clear();
		foreach (short id in desired) JogAxes.Add($"轴{id}");
		int index = _jogAxisIds.IndexOf(previousId);
		SelectedJogAxisIndex = index >= 0 ? index : 0;
	}

	private bool TryReadCurrentZ(out double z, out string error)
	{
		z = double.NaN;
		if (!MotionService.IsConnected) { error = "控制卡未连接"; return false; }
		MotionService.Poll();
		MotionSnapshot snapshot = MotionService.Snapshot;
		if (!snapshot.Valid) { error = snapshot.Message; return false; }
		AxisSnapshot? found = snapshot.Axes.Cast<AxisSnapshot?>().FirstOrDefault(a => a!.Value.Id == AppConfig.Operation.ZAxisId);
		if (!found.HasValue) { error = "未读到轴"; return false; }
		AxisSnapshot axis = found.Value;
		z = axis.FeedbackPositionMm;
		PositionDiagLog.Write("UI",
			$"TryReadCurrentZ snapshotValid={snapshot.Valid} motionAxes={snapshot.Axes.Count} cmd={axis.CommandPositionMm:F3} "
			+ $"feedbackValid={axis.FeedbackValid} feedback={axis.FeedbackPositionMm:F3}");
		if (!axis.FeedbackValid || !double.IsFinite(z)) { error = "编码器反馈位置无效"; return false; }
		error = string.Empty;
		return true;
	}

	private bool SaveConfig(out string error)
	{
		Result result = ConfigManager.SaveConfig(AppConfig, Path.Combine(AppContext.BaseDirectory, "data", "AppConfig.json5"));
		if (result.IsError())
		{
			error = result.Error?.ToString() ?? "保存失败";
			return false;
		}
		error = string.Empty;
		return true;
	}

	private void RefreshUi()
	{
		WorkflowSnapshot workflow = Workflow.Current;
		IReadOnlyList<AlarmRecord> activeAlarmRecords = AlarmService.GetActiveSnapshot();
		int activeAlarms = activeAlarmRecords.Count;
		CheckDriverAlarmDialog(activeAlarmRecords);
		if (workflow.AwaitingRetry && workflow.RetrySerial != _seenRetrySerial
			&& !_retryDialogOpen && !_driverAlarmDialogOpen
			&& !activeAlarmRecords.Any(a => a.Code == "A001"))
		{
			_seenRetrySerial = workflow.RetrySerial;
			_ = ShowRetryDialogAsync(workflow.Message);
		}
		SafetySnapshot safety = SafetyMonitor.Current;
		ProductionState production = ProductionState.Snapshot();

		IsRunning = workflow.RunState == WorkflowRunState.Running;
		IsFaulted = workflow.RunState == WorkflowRunState.Faulted;
		AwaitingVerdict = workflow.AwaitingVerdict;
		bool connected = MotionService.IsConnected;
		MotionSnapshot motion = MotionService.Snapshot;
		RefreshJogAxes(motion);
		AxisSnapshot? motionZ = motion.Valid
			? motion.Axes.Cast<AxisSnapshot?>().FirstOrDefault(a => a!.Value.Id == AppConfig.Operation.ZAxisId)
			: null;
		bool servoOn = motionZ?.ServoOn == true;
		if (servoOn && AxisConfigMessage == "使能未生效：未检测到伺服反馈")
			AxisConfigMessage = string.Empty;
		CanStart = !IsRunning && !IsFaulted && connected && !_jogActive && !_teaching && !_servoEnabling && TcpClient.Snapshot.IsConnected;
		CanStop = IsRunning || _teaching;
		CanEdit = !IsRunning && !_teaching;
		CanReadPosition = connected && !IsRunning && !_teaching;
		CanConnect = !connected && !IsRunning;
		CanDisconnect = connected;
		ServoButtonText = servoOn ? "已使能" : "伺服使能";
		CanEnableServo = connected && motion.Valid && !IsRunning && !IsFaulted && !_jogActive && !_teaching && !_servoEnabling && !servoOn;
		// 点动按住期间必须保持按钮启用；禁用正在持有指针的按钮会触发 PointerCaptureLost，
		// 立即进入 EndJog() 发出 MoveVel(0,0)，表现为按下后电机不动。
		// 与厂商 Example/Jog.cs 一致：手动点动只要求设备已连接且自动流程未占用。
		CanJog = connected && !IsRunning && !IsFaulted && !_teaching && !_servoEnabling && SelectedJogAxisId >= 0;
		CanSelectJogAxis = !IsRunning && !_jogActive && !_teaching && !_servoEnabling;
		StatusMessage = workflow.Message;
		ConnectionText = connected ? "● iMC3042E 已连接" : "○ 未连接";
		ConnectionBrush = connected ? Brush.Parse("#2E7D32") : Brush.Parse("#C62828");
		Di0Text = safety.Di0 ? "ON" : "OFF";
		TcpClientSnapshot tcp = TcpClient.Snapshot;
		TcpStatusText = tcp.IsConnected ? "已连接" : "未连接";
		TcpStatusBrush = tcp.IsConnected ? Brush.Parse("#2E7D32") : Brush.Parse("#C62828");
		CanConnectTcp = !tcp.IsConnected;
		CanDisconnectTcp = tcp.IsConnected;
		if (!tcp.IsConnected && tcp.Message != "未连接" && !string.IsNullOrWhiteSpace(tcp.Message))
			TcpMessage = tcp.Message;

		bool inPositionOk = safety.AllAxesInPosition && safety.AllServosOn;
		bool safe = safety.IsHealthy && activeAlarms == 0 && inPositionOk;
		SafetyBanner = safe ? "安全监控：正常"
			: (!connected ? "安全监控：控制卡未连接"
				: (activeAlarms > 0 ? $"安全监控：报警 {activeAlarms}"
					: (!safety.IsHealthy ? "安全监控：异常" : "安全监控：轴未到位")));
		SafetyBannerBrush = safe ? Brush.Parse("#E8F5E9") : (safety.IsHealthy ? Brush.Parse("#FFF8E1") : Brush.Parse("#FFEBEE"));
		SafetyBannerTextBrush = safe ? Brush.Parse("#2E7D32") : (safety.IsHealthy ? Brush.Parse("#E65100") : Brush.Parse("#C62828"));

		AxisSafetySnapshot? z = safety.Axes.FirstOrDefault(a => a.Id == AppConfig.Operation.ZAxisId);
		string newZText = motionZ.HasValue && motionZ.Value.FeedbackValid && double.IsFinite(motionZ.Value.FeedbackPositionMm)
			? $"{motionZ.Value.FeedbackPositionMm:F3} mm"
			: "--";
		// —— 临时位置诊断：确认 UI 读到的 SafetySnapshot 以及要写入的文本 ——
		DateTime uiDiagNow = DateTime.UtcNow;
		if ((uiDiagNow - _lastUiPositionDiagUtc).TotalMilliseconds >= 250)
		{
			_lastUiPositionDiagUtc = uiDiagNow;
			PositionDiagLog.Write("UI",
				$"hash={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this)} safetyHash={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(SafetyMonitor)} "
				+ $"motionHash={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(MotionService)} safetyTime={safety.DateTimeUtc.ToString("HH:mm:ss.fff")} "
				+ $"safetyValid={safety.Valid} safetyAxes={safety.Axes.Count} zNull={z == null} "
				+ $"zCheck={(z == null ? "null" : z.CheckPositionMm.ToString("F3"))} oldText={CurrentZText} newText={newZText} "
				+ $"motionValid={motion.Valid} motionAxes={motion.Axes.Count} "
				+ $"motionCmd={(motionZ.HasValue ? motionZ.Value.CommandPositionMm.ToString("F3") : "null")} "
				+ $"motionFeedback={(motionZ.HasValue && motionZ.Value.FeedbackValid ? motionZ.Value.FeedbackPositionMm.ToString("F3") : "invalid")}");
		}
		CurrentZText = newZText;

		RefreshProductionUi(production);
		ApplyStepStates(workflow);
	}

	private void CheckDriverAlarmDialog(IReadOnlyList<AlarmRecord> activeAlarms)
	{
		List<AlarmRecord> driverAlarms = activeAlarms.Where(a => a.Code == "A001").ToList();
		if (driverAlarms.Count == 0)
		{
			_shownDriverAlarmKeys.Clear();
			return;
		}
		if (_driverAlarmDialogOpen || _retryDialogOpen) return;
		List<AlarmRecord> unseen = driverAlarms.Where(a => !_shownDriverAlarmKeys.Contains(a.Key)).ToList();
		if (unseen.Count == 0) return;
		_ = ShowDriverAlarmDialogAsync(unseen);
	}

	private async Task ShowDriverAlarmDialogAsync(IReadOnlyList<AlarmRecord> alarms)
	{
		_driverAlarmDialogOpen = true;
		foreach (AlarmRecord alarm in alarms) _shownDriverAlarmKeys.Add(alarm.Key);
		try
		{
			Window? owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
			if (owner == null)
			{
				RecipeMessage = "无法显示驱动器报警弹窗";
				return;
			}
			string detail = string.Join("\n", alarms.Select(a => $"{a.Source}：{a.Message}（{a.Code}）"));
			string message = $"检测到驱动器报警：\n{detail}\n\n请检查驱动器并排除故障，再点击“复位/清报警”。";
			var dialog = new DriverAlarmDialogWindow(message);
			await dialog.ShowDialog<bool>(owner);
		}
		catch (Exception ex)
		{
			UILogger.Warn("驱动器报警弹窗异常：" + ex.Message);
		}
		finally
		{
			_driverAlarmDialogOpen = false;
			RefreshUi();
		}
	}

	private async Task ShowRetryDialogAsync(string message)
	{
		_retryDialogOpen = true;
		try
		{
			Window? owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
			if (owner == null)
			{
				RecipeMessage = "无法显示重拍弹窗";
				return;
			}
			var dialog = new RetryDialogWindow(message);
			bool retry = await dialog.ShowDialog<bool>(owner);
			if (retry)
			{
				RecipeMessage = Workflow.Retry() ? "正在重拍" : "当前不可重拍";
			}
			else
			{
				Workflow.Stop();
				RecipeMessage = "已停止";
			}
		}
		catch (Exception ex)
		{
			UILogger.Warn("重拍弹窗异常：" + ex.Message);
		}
		finally
		{
			_retryDialogOpen = false;
			RefreshUi();
		}
	}

	private void RefreshProductionUi(ProductionState production)
	{
		OkCountText = production.OkCount.ToString(CultureInfo.InvariantCulture);
		NgCountText = production.NgCount.ToString(CultureInfo.InvariantCulture);
		TotalCountText = production.TotalCount.ToString(CultureInfo.InvariantCulture);
		YieldText = $"{production.Yield:F1}%";
	}

	private void ApplyStepStates(WorkflowSnapshot workflow)
	{
		for (int i = 0; i < Steps.Count; i++)
		{
			string state;
			string text;
			if (workflow.RunState == WorkflowRunState.Faulted)
			{
				if (i < workflow.StepIndex) { state = "Done"; text = "完成"; }
				else if (i == workflow.StepIndex) { state = "Faulted"; text = "故障"; }
				else { state = "Pending"; text = "待机"; }
			}
			else if (workflow.RunState == WorkflowRunState.Running)
			{
				if (workflow.StepIndex >= Steps.Count)
				{
					if (i == 4 && !workflow.HasSecondaryPhoto) { state = "Skipped"; text = "跳过"; }
					else { state = "Done"; text = "完成"; }
				}
				else if (i < workflow.StepIndex) { state = "Done"; text = "完成"; }
				else if (i == workflow.StepIndex)
				{
					if (i == 4 && !workflow.HasSecondaryPhoto) { state = "Skipped"; text = "跳过"; }
					else { state = "Running"; text = "进行中"; }
				}
				else { state = "Pending"; text = "待机"; }
			}
			else { state = "Pending"; text = "待机"; }
			Steps[i].Apply(state, text);
		}
	}

	private static bool TryParseHeight(string? text, out double value)
	{
		return double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
	}

	private static bool TryParsePositive(string? text, out double value)
	{
		return TryParseHeight(text, out value) && value > 0;
	}

	private static string FormatHeight(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
