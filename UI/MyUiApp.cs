using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ZC;
using ZC.Types;
using ReactiveUI.Avalonia;
using ZCApp.UI;

namespace RecipePhotoApp.UI;

public class MyUiApp : CommonUiApp
{
	public override void Initialize()
	{
		AvaloniaXamlLoader.Load(this);
		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
			desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
	}

	public static AppBuilder Build() =>
		AppBuilder.Configure<MyUiApp>()
			.UseSkia()
			.UsePlatformDetect()
			.LogToTrace()
			.UseReactiveUI();

	public static Task StartAsync()
	{
		UiThread = new Thread(AvaloniaMain, 1024 * 1024 * 10) { Name = "AppUI", IsBackground = false };
		UiThread.TrySetApartmentState(ApartmentState.STA);
		UiUtils.Implement.IsUiThreadImplement = thread => thread == UiThread;
		UiThread.Start();
		return AvaloniaInitializedCompletionSource.Task;
	}

	private static void AvaloniaMain()
	{
		AppCore app;
		try
		{
			try
			{
				app = AppCore.Current;
			}
			catch (Exception)
			{
				// Ignore
			}

			Build().StartWithClassicDesktopLifetime(Environment.GetCommandLineArgs());
		}
		catch (Exception ex)
		{
			if (Debugger.IsAttached)
				Debugger.Break();
			Console.Error.WriteLine(ex);
		}
		finally
		{
			app = AppCore.Current;
			try
			{
				// 当前线程是 Avalonia UI 线程，其 SynchronizationContext 会捕获 app.Stop 内部的续体；
				// 在这里同步等待会自锁（窗口已关闭但进程不退出），必须把清理放到线程池执行。
				Task cleanup = Task.Run(async () =>
				{
					if (app.ServiceStatus is LifecycleStatus.Started or LifecycleStatus.Starting)
						await app.Stop().ConfigureAwait(false);
					await app.Destroy().ConfigureAwait(false);
				});
				cleanup.Wait(TimeSpan.FromSeconds(8));
			}
			catch (Exception ex)
			{
				Console.Error.WriteLine(ex);
			}
			finally
			{
				Environment.Exit(0);
			}
		}
	}
}
