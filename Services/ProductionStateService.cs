using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ZC;
using ZC.LOG;
using RecipePhotoApp.Models;

namespace RecipePhotoApp.Services;

/// <summary>OK/NG 产量与当前配方名的线程安全持久化存储。</summary>
[RegisterToIOC(LifetimeType.Singleton)]
public class ProductionStateService
{
	public required AppConfig AppConfig { get; init; }
	public required ILogger ServiceLogger { get; init; }

	private readonly object _gate = new();
	private ProductionState _state = new();
	private long _version;

	public string StateFilePath => Path.Combine(AppContext.BaseDirectory, AppConfig.Operation.StateFile);
	public long Version => Interlocked.Read(ref _version);

	public void Load()
	{
		lock (_gate)
		{
			string path = StateFilePath;
			if (File.Exists(path))
			{
				try
				{
					ProductionState? loaded = JsonSerializer.Deserialize<ProductionState>(File.ReadAllText(path, Encoding.UTF8),
						new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
					if (loaded != null) _state = loaded;
				}
				catch (Exception ex)
				{
					ServiceLogger.Warn($"读取产量状态失败，使用 0 计数：{ex.Message}");
					_state = new ProductionState();
				}
			}
			_state.OkCount = Math.Max(0, _state.OkCount);
			_state.NgCount = Math.Max(0, _state.NgCount);
		}
		Interlocked.Increment(ref _version);
	}

	public ProductionState Snapshot()
	{
		lock (_gate)
		{
			return new ProductionState
			{
				OkCount = _state.OkCount,
				NgCount = _state.NgCount,
				CurrentRecipe = _state.CurrentRecipe,
			};
		}
	}

	public ProductionState RecordResult(bool ok)
	{
		ProductionState result;
		lock (_gate)
		{
			if (ok) _state.OkCount++;
			else _state.NgCount++;
			SaveLocked();
			result = SnapshotLocked();
		}
		Interlocked.Increment(ref _version);
		ServiceLogger.Info($"本次拍照判定：{(ok ? "OK" : "NG")}，累计 OK={result.OkCount}, NG={result.NgCount}, 良率={result.Yield:F1}%");
		return result;
	}

	public ProductionState ResetCounts()
	{
		ProductionState result;
		lock (_gate)
		{
			_state.OkCount = 0;
			_state.NgCount = 0;
			SaveLocked();
			result = SnapshotLocked();
		}
		Interlocked.Increment(ref _version);
		ServiceLogger.Info("OK/NG 计数已清零");
		return result;
	}

	public void SetCurrentRecipe(string recipeFileName)
	{
		lock (_gate)
		{
			if (_state.CurrentRecipe == recipeFileName) return;
			_state.CurrentRecipe = recipeFileName;
			SaveLocked();
		}
		Interlocked.Increment(ref _version);
	}

	private ProductionState SnapshotLocked() => new()
	{
		OkCount = _state.OkCount,
		NgCount = _state.NgCount,
		CurrentRecipe = _state.CurrentRecipe,
	};

	private void SaveLocked()
	{
		try
		{
			string path = StateFilePath;
			string? dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
			File.WriteAllText(path, JsonSerializer.Serialize(_state, new JsonSerializerOptions
			{
				WriteIndented = true,
				Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
			}), new UTF8Encoding(false));
		}
		catch (Exception ex)
		{
			ServiceLogger.Warn($"保存产量状态失败：{ex.Message}");
		}
	}
}
