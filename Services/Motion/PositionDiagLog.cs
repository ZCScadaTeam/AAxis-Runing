using System.Text;

namespace RecipePhotoApp.Services.Motion;

/// <summary>
/// 临时位置诊断日志：不依赖 NLog，直接追加到程序目录下 data/logs/position-diag.log。
/// 写入失败不得影响控制卡轮询。
/// </summary>
internal static class PositionDiagLog
{
	private static readonly object Gate = new();
	public static readonly string LogFilePath = Path.Combine(AppContext.BaseDirectory, "data", "logs", "position-diag.log");

	public static void Write(string tag, string message)
	{
		try
		{
			lock (Gate)
			{
				string? dir = Path.GetDirectoryName(LogFilePath);
				if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
				File.AppendAllText(LogFilePath,
					$"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{tag}] {message}{Environment.NewLine}",
					new UTF8Encoding(false));
			}
		}
		catch
		{
			// 诊断日志失败不能影响控制卡轮询和运动。
		}
	}
}
