# RecipePhotoApp — 产品配方拍照站

基于 **ZC.CORE / IndustrialTemplate**（Avalonia 11 + ReactiveUI + ZC 框架）改造的**独立 .NET 11 产品配方拍照程序**，对应 `docs/reference/产品配方拍照方案.zv`。

## 功能

- **配方拍照流程**（对应原 14 个模块）
  1. 加载产品配方 `产品X.rep`
  2. Z 轴（轴 0）移动到一次拍照位，等待到位
  3. 等待启动信号 DI0=ON，再等待 DI0=OFF
  4. TCP 发送 `11` 触发一次拍照，最多等待 3 秒：配方仅有 `一次拍照位` 时等待结果 `1`（OK）或 `2`（NG）；配方有 `二次拍照位` 时只等待 `3`（一次拍照完成）
  5. 配方有 `二次拍照位` 时：Z 移动到二次高度，等待到位后 TCP 发送 `12` 触发二次拍照，等待结果 `1`（OK）或 `2`（NG）
  6. 一轮拍照结束：最终结果 `1` 记 OK、`2` 记 NG；累计 OK/NG/良率并保存一次
  7. 默认继续下一轮（`LoopAfterVerdict=true`）
- **回复超时弹窗**：3 秒内没有收到当前步骤期望的回复（一次完成 `3` 或最终结果 `1` / `2`），弹出“等待回复超时”对话框，点击 **重拍** 重新发送当前一次的触发信号并重新等待 3 秒；点击 **停止** 结束流程
- **驱动器报警弹窗**：控制卡 error bit 6（`0x0040`，伺服报警输入有效）产生 `A001 伺服驱动报警` 时，主页显示模态“伺服驱动器报警”弹窗；同时记录报警、停止全部轴并阻断流程
- **主页连接控制卡**
  - 主页顶部“控制卡连接”栏：选择网口、填写 NodeID（0..63），点击 **打开设备** 连接研为 iMC3042E
  - **刷新网口** 重新调用 `PKG_IMC_FindNetCard` 枚举网口；**断开** 手动断开并释放句柄
  - 程序启动时**不自动连接**；连接成功前“开始运行”按钮禁用
- **轴到位安全监控**（后台 20ms 轮询，不单独占用页面）
  - 通信断开、状态轮询失败、心跳超时
  - 伺服报警、急停、正/负硬限位
  - 伺服使能、运动中/静止、指令位置到位判定（`PKG_IMC_GetCurpos`）
  - 流程运行时若轴静止且偏离安全目标超过容差并持续 `PositionFaultDelayMs`，产生到位超差报警并停止全部轴
  - 拍照前再次强制检查：无活动报警、全部轴到位、伺服已使能
  - 监控摘要实时显示在主页顶部安全横幅；各项状态和报警进入“报警记录”页
- **报警监控**
  - 活动报警 + 历史记录（SQLite `AlarmRecords`），确认报警
  - 报警自动恢复（条件消失即写恢复时间），记录保留
- **配方管理**：切换产品、录入/编辑一次和二次拍照位、读取当前位置、示教、新增配方、清零计数
- **Z 轴参数**：在主页设置速度、加速度以及点动加速度、点动起始速度、点动速度并保存到配置
- **手动操作**：主页提供“伺服使能”、点动轴下拉框以及正/负两个点动按钮；下拉框按控制卡实际轴数列出 `轴0..轴N-1`（默认轴 0），选中轴用于点动；点动按钮按住运行、松开停止
- **TCP/IP 客户端**：主页可配置地址/端口（默认 `127.0.0.1:8000`）、连接/断开，按行收发 UTF-8 文本，收发内容记入日志；流程运行时发送 `11`（一次拍照触发）和 `12`（二次拍照触发），接收一次完成回复 `3` 以及最终结果回复 `1` / `2`
- **页面**：拍照工位 / 报警记录 / 实时日志

## 运行

```powershell
cd 'D:\Ver pro\RecipePhotoApp'
dotnet build RecipePhotoApp.csproj -c Debug -m:1
.\bin\Debug\RecipePhotoApp.exe
```

目标框架 `net11.0-windows`，依赖 ZC.CORE 预编译库位于 `libs/framework`、`libs/common`；研为原生库位于 `libs/imc`，构建时复制到 exe 同目录。

程序以 `WinExe` 构建；框架在 Debug 目录启动时会自动分配控制台，`App.cs` 在启动后调用 `ConsoleUtils.FreeConsole()` 释放，NLog 只写 `data/logs/` 文件。

研为 `PKG_IMC_*` 函数按厂商约定为“返回非零成功、返回 0 失败”，成功返回值不一定是 1（例如 `SetVelAccLim` 可能返回 `1007`），不能用 `== 1` 判断成功。

### 许可

模板自带 ZC 授权门禁，本程序产品 ID 为 `RecipePhotoApp`（见 `LicenseInfo.cs`）。本机已通过 `D:\Ver pro\ZC.CORE\tools\LicenseForge` 签发并激活测试许可；其他机器请用签发工具为该产品 ID 签发后激活。

## 实机连接

1. 安装研为 IMC 驱动 / WinPcap（沿用主程序运行环境）。
2. 启动程序，在主页顶部“控制卡连接”栏点击“刷新网口”，在列表中选择实际网口（如 `0: xxx`）。
3. 填写控制卡拨码设置的 NodeID（默认 0，范围 0..63），点击“打开设备”。
4. 连接成功后顶部显示 `● iMC3042E 已连接`，主页安全横幅更新；确认 Z 轴状态和 DI0 信号。
5. 当前位置和到位判定统一使用指令位置：轮询按控制卡实际轴数读取所有轴，按厂商 C# 示例调用 `PKG_IMC_GetCurpos(h, ref curpos[0], n)`，某轴读到 0 时用该轴的 `curposLoc(225)` 兜底；显示和到位判定取 `Operation.ZAxisId` 对应的轴，不使用编码器反馈。
6. 画面提示“轴未到位（待机）”时可点击“开始运行”：程序自动使能全部轴，然后按拍照流程移动并等待到位。

研为驱动只实现本程序所需的最小集合：

- 网口枚举：`PKG_IMC_FindNetCard`
- 轮询：`PKG_IMC_GetCurpos`、`GetErrorReg`、`GetMoving`、`GetGin`、`GetMulParam`（回退 `GetParam16`）
- 运动：`PKG_IMC_SetAccel` + `PKG_IMC_MoveAbs`（Z 轴绝对定位，wait=0）；`PKG_IMC_MoveVel`（按住点动、`MoveVel(0,0)` 停止）
- 连接时按厂商配置步骤应用运动必需参数：`ClearIMC`、`SetPulWidth(1000ns)`、`SetVelAccLim`、`SetStopfilt(1)`、`SetExitfilt(0)`，并按配置调用 `SetAlm` 启用/禁用伺服报警输入及设置极性；不调用会清除位置的 `ClearAxis`
- 使能：`PKG_IMC_SetEna(1)` 后按厂商“控制卡函数使用一般步骤”写 `runLoc=-1`；同时读取 `enaLoc`、`GetParam16(enaLoc)` 和 `GetConfig.ena` 确认驱动器使能状态
- 停止：`P2Pstop` + `MoveVel(0,0)` + 32 位清零 `mcstgvel` / `mcsvel` + `mcsgo=0` + `ClearIMC`
- 复位：`PKG_IMC_Emstop(0)` + `PKG_IMC_Pause(0)` + 逐轴 `PKG_IMC_ClearError`
- 连接时主动清除上次遗留的 `emstop/hpause` 锁存（否则卡能读状态但所有运动不执行）

程序启动时未连接控制卡会在报警记录中显示“控制卡未连接”，连接成功后自动恢复。

### 拍照触发信号

程序不读取本地图像，也不显示图像。Z 轴到位且安全条件满足后，通过 TCP 客户端按行发送：

- 一次拍照：`11`
- 二次拍照：`12`（仅启用二次拍照位时发送）

触发信号和回复均为按行 UTF-8 文本：

- 一次拍照：发送 `11`；配方仅有 `一次拍照位` 时等待一行 `1`（OK）或 `2`（NG）；配方有 `二次拍照位` 时等待一行 `3`（一次拍照完成）
- 二次拍照：发送 `12`，等待一行 `1`（OK）或 `2`（NG）
- 每触发一次就等待对应回复；收到回复后才继续下一步/计数。
- 有二次拍照位时，第一张的 `3` 只表示完成、不做 OK/NG 判定；第二张的 `1` 记 OK、`2` 记 NG，一轮只计数一次。
- 每次触发前都要求对应目标位置到位（`WaitForInPositionAsync` + `EnsureInPositionAsync`）。
- 每次发送触发信号后最多等待 3 秒；超时显示模态弹窗，点击“重拍”会重新发送当前一次（`11` 或 `12`）的触发信号，点击“停止”或关闭弹窗则停止流程。
- TCP 断开、硬件报警或轴离开安全位置会使流程故障。
- 其它回复会记入日志并被忽略。开始运行前必须先连接 TCP 服务端；发送失败会停止全部轴并进入流程故障状态。

## 配置

源文件在 `Assets/@data/AppConfig.json5`，构建复制到 `bin\Debug\data\AppConfig.json5`（模板拷贝任务会把 `@data` 下文件**拍平到 `data/`**，所以配方也在 `data/` 根下）。

- `Motion.NetCardIndex` / `Motion.NodeId`: 启动时网口列表与 NodeID 输入的默认预选值
- `Motion.OpenTimeoutMs`: 打开控制卡超时
- `Motion.ServoAlarmEnabled` / `Motion.ServoAlarmActiveHigh`: 连接时调用 `SetAlm(ena,polar,axis)` 启用伺服报警输入；默认启用、低电平有效（`false`）。驱动器 ALM 接线为高电平有效时把 `ServoAlarmActiveHigh` 改为 `true`
- `Motion.Axes`: 仅 Z 轴（`Id=0`、名称、速度、加减速、点动参数、到位容差）；默认 `Feed=5000`（脉冲当量，脉冲/圈）、`Screw=5`（单位行程，mm/圈），换算 `PulsesPerMm=Feed/Screw=1000` 脉冲/mm；容差 0.05 mm。点动参数按 `Example/Jog.cs`：`JogAcc=1` 脉冲/ms²、`JogStartVel=10` 脉冲/ms、`JogVel=20` 脉冲/ms
- `Safety.PollIntervalMs` / `HeartbeatTimeoutMs` / `PositionFaultDelayMs` / `StopOnFault`
- `Operation.ZAxisId`: 默认 0（Z 轴）
- `Operation.PositionTimeoutMs`: 15000（原方案等待多轴到位超时）
- `Operation.DiOffTimeoutMs`: 3000（原方案 DI0=OFF 超时放行）
- `Operation.RecipeDirectory`: 默认 `data`
- `Operation.LoopAfterVerdict`: 回复判定并计数后是否继续下一轮
- `Tcp.Host` / `Tcp.Port`: TCP 客户端默认 `127.0.0.1` / `8000`；主页连接/保存后写回配置

### 主页操作

- **读取当前位置**：轮询按控制卡实际轴数读取所有轴，按厂商 C# 示例用 `ref int` 调用 `PKG_IMC_GetCurpos(h, ref curpos[0], n)` 读取指令位置，并以它的返回值为准；仅当它失败或某轴读到 0 时，才用 `PKG_IMC_GetParam32(h, curposLoc(225), ref value, axis)` 对相应轴兜底。不使用编码器反馈。原始值单位为脉冲，按各轴 `Feed/Screw` 换算为 mm；显示、示教和到位判定取 `Operation.ZAxisId` 对应的轴。
- **保存配方**：把界面输入的一次/二次拍照位保存到当前 `.rep`。
- **录入一次 / 录入二次**：读取当前轴位置，写入对应拍照位并立即保存当前配方；录入二次会自动勾选“启用二次拍照”。
- **示教一次 / 示教二次**：按界面当前填写的一次/二次拍照位作为目标，以轴速度移动到该位置并等待到位。未连接、伺服未使能、轴报警/限位、流程运行或故障时不允许移动；示教移动期间可点“停止”中断。
- **Z 轴参数**：填写脉冲当量（脉冲/圈，默认 5000）、单位行程（mm/圈，默认 5）、速度（mm/s）、加速度（mm/s²），以及点动加速度（脉冲/ms²，默认 1）、点动起始速度（脉冲/ms，默认 10）、点动速度（脉冲/ms，默认 20）后点“保存”，同时写入配置。换算比例 `PulsesPerMm=脉冲当量/单位行程`，默认 1000 脉冲/mm；运行加速度和减速度按同一值保存。点动时直接使用界面当前三个点动参数，保存后下次启动仍保留。
- **伺服使能**：控制卡已连接且伺服未使能时点击“伺服使能”手动下发使能；按钮最多等待 2 秒确认控制器 `ServoOn` 反馈，确认后按钮文字变为“已使能”并禁用。使能状态依次取 `enaLoc` 批量值、`GetParam16(enaLoc)` 直读值、厂商示例 `Cfg.cs` 使用的 `GetConfig.ena`（驱动器使能配置）兜底，避免固件差异造成误报。伺服状态只在该按钮上显示，顶部状态栏不再重复显示“伺服未使能”。若 2 秒内没有反馈，则提示“使能未生效：未检测到伺服反馈”。
- **点动**：先通过“点动轴”下拉框选择控制卡实际存在的轴（`MotionSnapshot.AxisCount` 给出的 `轴0..轴N-1`，默认轴 0），再按住“◀ 点动”向负方向运动，按住“点动 ▶”向正方向运动；按下时按厂商 `Example/Jog.cs` 直接调用 `SetAccel(acc,acc)` + `MoveVel(startVel,tgVel)`，松开鼠标、失去指针捕获、切换页面或窗口失去焦点时对开始点动的同一轴用 `MoveVel(0,0)` 停止。选中轴只影响点动，自动流程仍使用 `Operation.ZAxisId`（默认 0）。三个点动参数直接按界面填写的脉冲单位下发，不再经过 mm 换算；手动点动只要求控制卡已连接且自动流程未运行/未故障，不依赖使能反馈或 Busy/报警位判断。
- **TCP**：修改地址、端口后点“连接”；状态显示在 TCP 行；“断开”停止连接。发送 `11` / `12` 和收到的一行文本都会写入实时日志。

### 配方文件

沿用主程序 `.rep` 格式（ZVision `Variables` JSON 包装）。当前 `data` 下有：

| 文件 | 一次拍照位 | 二次拍照位 |
|---|---|---|
| `产品A.rep` | 10 mm | 无 |
| `产品B.rep` | 25 mm | 35 mm |

界面编辑一次/二次高度后点击“保存配方”会回写 `.rep`，保留原始 `ModuleParam` 等字段。

## 目录结构

```
RecipePhotoApp/
├── App.cs                      启动/DI/配置/数据库
├── Models/                     配置、配方、报警、运动/安全/流程快照
├── Services/
│   ├── RecipeService.cs        读取/保存/新增 .rep 配方
│   ├── ProductionStateService.cs  OK/NG 持久化
│   ├── AlarmService.cs         活动/历史报警 + SQLite
│   ├── SafetyMonitorService.cs 轴到位安全监控（20ms）
│   ├── PhotoWorkflowService.cs 拍照流程状态机
│   └── Motion/
│       ├── IMotionBackend.cs
│       ├── ImcMotionBackend.cs 研为 iMC3042E 最小独立驱动
│       └── MotionService.cs
├── Hardware/Imc/               IMC_Pkg P/Invoke 绑定 + 参数地址表
├── UI/
│   ├── Dialogs/                等待回复超时重拍弹窗、驱动器报警弹窗
│   ├── ViewModels/Pages/        Photo / Alarm / Log
│   └── Views/Pages/             Avalonia 视图
├── Assets/@data/               AppConfig.json5 / NLog.config / Recipes
├── docs/reference/             原产品配方拍照方案副本
└── libs/                       ZC 预编译库 + imc 原生库
```

## 与原方案的对应

原方案模块：
1. C# 脚本 切换配方 → `RecipeService.Load/Select`
2. 配方高度移动（一次）→ `PhotoWorkflowService` 第 1 步 Z 绝对运动 + 安全到位等待
3. 等待 Z 轴到位（轴 0，一次高度，容差 0.05mm，15s）→ `SafetyMonitorService` 到位判定 + `WaitForInPositionAsync`
4. 运动与 IO 等待 DI0=ON（无超时）→ `WaitForDiAsync(true)`
5. 运动与 IO 等待 DI0=OFF（3s 超时放行）→ `WaitForDiAsync(false, 3000, passTimeout:true)`
6. TCP 发送一次拍照触发信号 `11` → `PhotoWorkflowService.SendTriggerSignal`
7. 仅一次位时等待一次回复 `1` / `2`；有二次位时等待一次完成回复 `3`；超时 3 秒弹窗重拍 → `PhotoWorkflowService.WaitForVerdictAsync` / `WaitForFirstPhotoCompleteAsync` / `RetryDialogWindow`
8. 条件：存在 `二次拍照位` → `RecipeDefinition.HasSecondaryPhoto`
9. 配方高度移动（二次）→ 第二次 Z 绝对运动 + 安全到位
10. TCP 发送二次拍照触发信号 `12`，并等待回复 `1` / `2`（同样 3 秒超时重拍）
11. 条件结束
12. 一轮只以最终结果计数：`1` 记 OK、`2` 记 NG → `PhotoWorkflowService.RunOneCycleAsync`
13. C# 脚本 计数 → `ProductionStateService.RecordResult`

原方案没有视觉评价模块（`拍照结果` 仅沿用上一值），独立程序改为等待 TCP 回复得到 OK / NG 再计数：无二次位时 `11` 直接等 `1` / `2`，有二次位时 `11` 只等完成回复 `3`，`12` 再等最终结果 `1` / `2`。

原方案没有的增强（按本次要求加入）：后台轴到位安全监控、报警记录/确认/历史、急停与通信/心跳故障处理、手动伺服使能与 Z 轴点动、回复超时重拍。
