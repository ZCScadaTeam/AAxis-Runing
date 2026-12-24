namespace RecipePhotoApp.Models;

/// <summary>从 .rep 配方文件读取的拍照高度定义。</summary>
public sealed class RecipeDefinition
{
	public string FileName { get; set; } = string.Empty;
	public string ProductName { get; set; } = string.Empty;
	public double PrimaryHeight { get; set; }
	public double? SecondaryHeight { get; set; }
	public bool HasSecondaryPhoto => SecondaryHeight.HasValue;

	public override string ToString() => ProductName;
}

public sealed class ProductionState
{
	public int OkCount { get; set; }
	public int NgCount { get; set; }
	public int TotalCount => OkCount + NgCount;
	public double Yield => TotalCount > 0 ? Math.Round(OkCount * 100.0 / TotalCount, 1) : 0;
	public string CurrentRecipe { get; set; } = string.Empty;
}
