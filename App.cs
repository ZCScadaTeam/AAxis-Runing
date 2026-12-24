using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using ZC;
using ZC.DB;
using ZC.Development;
using ZC.EnhanceApp;
using ZCApp;
using SqlSugar;
using RecipePhotoApp.Models;
using RecipePhotoApp.Services;
using RecipePhotoApp.UI;
using RecipePhotoApp.UI.Pages;
using ZC.Utils;

// ——— 软件授权（机器指纹 + RSA 许可证 + 限时试用）———
// 门禁在框架层 ZCApp.Core.dll 的 CommonAppCore.Initialize()，应用源码不直接调用授权 API。
// 产品 ID 声明在 LicenseInfo.cs（AssemblyMetadata: ZC.ProductId）。

Result.EnableCollectErrorStackTrace = true;
DevUtils.DebugMode = DevDebugMode.LocalDebug;
EnhanceAppCore.InitializeEnvironment();
ObjectContainerOptions.Default.EnableCyclicDependencyCheck = true;

ZC.CFG.JsonConfigManager.DefaultJsonOptions.Converters.Add(new JsonStringEnumConverter());

var configDir = Path.Combine(AppContext.BaseDirectory, "data");
var configPath = Path.Combine(configDir, "AppConfig.json5");
var databasePath = Path.Combine(configDir, "recipephoto.db");
var config = new AppConfig
{
	TaskServiceHostOptions = TaskServiceHostOptions.CreateDefault(),
	Databases = [new DatabaseConnectionConfig(null, DatabaseType.Sqlite, $"Data Source={databasePath}")],
	Motion = new MotionConfig(),
	Safety = new SafetyConfig(),
	Operation = new OperationConfig(),
};
config = Debugger.IsAttached ? config : AppCore.LoadConfig<AppConfig>(configPath, config);
// SQLite 的相对路径按当前工作目录解析会随启动方式漂移；固定到 exe 同目录 data/。
if (config.Databases.Count > 0)
	config.Databases[0].ConnectionString = $"Data Source={databasePath}";

var app = new App(config)
	.UseLogger(Path.Combine(configDir, "NLog.config"))
	.UseUi(MyUiApp.StartAsync)
	.UseLogViewModelTarget()
	.AddToIOC(typeof(App).Assembly.GetTypes(), RegistrationMode.Override)
	.AddToIOC(typeof(CommonAppCore).Assembly.GetTypes(), RegistrationMode.Override)
	.AddToIOC(typeof(CommonUiAppCore).Assembly.GetTypes(), RegistrationMode.Override)
	.UseDatabase(config.Databases)
	.UseDbKeyValueStorage();

// 框架在 Debug 目录启动或挂调试器时会主动 AllocConsole；本程序是纯界面程序，启动后释放控制台。
if (!Debugger.IsAttached && OperatingSystem.IsWindows())
	ConsoleUtils.FreeConsole();

await app.Initialize();
await app.Start();
while (true) await Task.Delay(1000);

public sealed class App : CommonUiAppCore
{
	public App(AppConfig config)
	{
		Config = config;
	}

	public new AppConfig Config
	{
		get => (AppConfig)base.Config!;
		set => base.Config = value;
	}

	protected override async Task OnInitialize(object? ctx, object? args)
	{
		await StartUi();
		using var dbClient = IOC.Get<ISqlSugarClient>();
		dbClient.CodeFirst.InitTables(typeof(AlarmRecord));
		IOC.Get<AppStartUpVM>()?.SetProgress(35, 400, "正在加载产品配方与安全监控...");

		RecipeService recipes = IOC.Get<RecipeService>();
		ProductionStateService production = IOC.Get<ProductionStateService>();
		recipes.Load();
		production.Load();
		string currentRecipe = production.Snapshot().CurrentRecipe;
		if (!string.IsNullOrWhiteSpace(currentRecipe))
			recipes.Select(currentRecipe);

		await base.OnInitialize(ctx, args);
	}

	protected override async Task OnStart(object? ctx, object? args)
	{
		await StartTaskServices();
		IOC.Get<AppStartUpVM>()?.SetProgress(100, 500, "启动完成");
	}

	public override TimeSpan GetLoopInterval() => TimeSpan.FromMinutes(1);
}

public static partial class Program
{
	public static AppBuilder BuildAvaloniaApp() => MyUiApp.Build();
}

public static class AppLoader
{
#if RELEASE
	[ModuleInitializer]
#endif
	public static void Initialize() => CommonLibLoader.Initialize();
}
