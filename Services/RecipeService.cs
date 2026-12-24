using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZC;
using ZC.LOG;
using RecipePhotoApp.Models;

namespace RecipePhotoApp.Services;

/// <summary>
/// 读取/保存与主程序兼容的 .rep 配方文件（ZVision 方案 Variables 格式）。
/// 独立程序只消费“一次拍照位 / 二次拍照位”两个高度变量。
/// </summary>
[RegisterToIOC(LifetimeType.Singleton)]
public class RecipeService
{
	public required AppConfig AppConfig { get; init; }
	public required ILogger ServiceLogger { get; init; }

	private readonly object _gate = new();
	private readonly List<RecipeDefinition> _recipes = [];
	private RecipeDefinition? _current;

	public string RecipeDirectory => Path.Combine(AppContext.BaseDirectory, AppConfig.Operation.RecipeDirectory);

	public void Load()
	{
		lock (_gate)
		{
			_recipes.Clear();
			if (!Directory.Exists(RecipeDirectory))
				Directory.CreateDirectory(RecipeDirectory);

			foreach (string file in Directory.GetFiles(RecipeDirectory, "*.rep").OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
			{
				RecipeDefinition? recipe = ParseFile(file);
				if (recipe != null)
					_recipes.Add(recipe);
			}

			string? previous = _current?.FileName;
			RecipeDefinition? found = previous == null ? null : _recipes.FirstOrDefault(r => Path.GetFileName(r.FileName).Equals(previous, StringComparison.OrdinalIgnoreCase));
			found ??= _recipes.FirstOrDefault(r => Path.GetFileName(r.FileName).Equals(AppConfig.Operation.DefaultRecipe, StringComparison.OrdinalIgnoreCase));
			_current = found ?? _recipes.FirstOrDefault();
			_current ??= CreateFallback();
		}
		ServiceLogger.Info($"配方已加载：{GetRecipesSnapshot().Count} 个，当前 {CurrentRecipe?.ProductName ?? "(无)"}");
	}

	public IReadOnlyList<RecipeDefinition> GetRecipesSnapshot()
	{
		lock (_gate)
			return _recipes.ToList();
	}

	public RecipeDefinition? CurrentRecipe
	{
		get
		{
			lock (_gate)
				return _current;
		}
	}

	public bool Select(string fileName)
	{
		RecipeDefinition? found;
		lock (_gate)
		{
			found = _recipes.FirstOrDefault(r => Path.GetFileName(r.FileName).Equals(fileName, StringComparison.OrdinalIgnoreCase));
			if (found == null)
				return false;
			_current = found;
		}
		ServiceLogger.Info($"切换配方：{found.ProductName}（一次拍照位 {found.PrimaryHeight:F3} mm"
			+ (found.HasSecondaryPhoto ? $"，二次拍照位 {found.SecondaryHeight!.Value:F3} mm" : "，无二次拍照") + "）");
		return true;
	}

	/// <summary>保存一、二次拍照高度；secondary=null 时删除“二次拍照”相关变量。</summary>
	public RecipeDefinition? Save(RecipeDefinition recipe, double primaryHeight, double? secondaryHeight)
	{
		if (string.IsNullOrWhiteSpace(recipe.FileName))
			return null;
		string path = Path.Combine(RecipeDirectory, Path.GetFileName(recipe.FileName));
		if (!File.Exists(path))
			return null;

		JsonObject? root = JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject;
		JsonArray? vars = root?["payload"]?["$values"] as JsonArray;
		if (vars == null)
		{
			ServiceLogger.Error($"配方格式不正确：{path}");
			return null;
		}

		SetDoubleVar(vars, "一次拍照位", primaryHeight, "当前配方的一次拍照位高度(mm)");
		SetStringVar(vars, "产品名", recipe.ProductName, "当前产品配方名称");
		if (secondaryHeight.HasValue)
		{
			SetDoubleVar(vars, "二次拍照位", secondaryHeight.Value, "当前配方的二次拍照位高度(mm)");
			SetBoolVar(vars, "二次拍照", true, "当前配方是否启用二次拍照");
		}
		else
		{
			RemoveVar(vars, "二次拍照位");
			RemoveVar(vars, "二次拍照");
		}

		File.WriteAllText(path, root!.ToJsonString(new JsonSerializerOptions
		{
			WriteIndented = true,
			Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
		}), new UTF8Encoding(false));

		RecipeDefinition? updated = ParseFile(path);
		if (updated == null)
			return null;

		lock (_gate)
		{
			int index = _recipes.FindIndex(r => Path.GetFileName(r.FileName).Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase));
			if (index >= 0) _recipes[index] = updated;
			else _recipes.Add(updated);
			if (_current != null && Path.GetFileName(_current.FileName).Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
				_current = updated;
		}
		ServiceLogger.Info($"配方已保存：{updated.ProductName}，一次拍照位 {updated.PrimaryHeight:F3} mm"
			+ (updated.HasSecondaryPhoto ? $"，二次拍照位 {updated.SecondaryHeight!.Value:F3} mm" : "，无二次拍照"));
		return updated;
	}

	/// <summary>以当前配方文件的结构克隆一个新配方并切换到它。</summary>
	public RecipeDefinition? Create(string productName, double primaryHeight, double? secondaryHeight)
	{
		productName = productName.Trim();
		if (string.IsNullOrWhiteSpace(productName) || productName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
			return null;

		string fileName = productName.EndsWith(".rep", StringComparison.OrdinalIgnoreCase) ? productName : productName + ".rep";
		string path = Path.Combine(RecipeDirectory, fileName);
		if (File.Exists(path))
			return null;

		RecipeDefinition? source = CurrentRecipe ?? GetRecipesSnapshot().FirstOrDefault();
		string? sourcePath = source == null ? null : Path.Combine(RecipeDirectory, Path.GetFileName(source.FileName));
		if (sourcePath == null || !File.Exists(sourcePath))
			sourcePath = Directory.GetFiles(RecipeDirectory, "*.rep").FirstOrDefault();
		if (sourcePath == null)
			return null;

		JsonObject? root = JsonNode.Parse(File.ReadAllText(sourcePath, Encoding.UTF8)) as JsonObject;
		JsonArray? vars = root?["payload"]?["$values"] as JsonArray;
		if (vars == null)
			return null;

		SetStringVar(vars, "产品名", productName, "当前产品配方名称");
		SetDoubleVar(vars, "一次拍照位", primaryHeight, "当前配方的一次拍照位高度(mm)");
		if (secondaryHeight.HasValue)
		{
			SetDoubleVar(vars, "二次拍照位", secondaryHeight.Value, "当前配方的二次拍照位高度(mm)");
			SetBoolVar(vars, "二次拍照", true, "当前配方是否启用二次拍照");
		}
		else
		{
			RemoveVar(vars, "二次拍照位");
			RemoveVar(vars, "二次拍照");
		}

		File.WriteAllText(path, root!.ToJsonString(new JsonSerializerOptions
		{
			WriteIndented = true,
			Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
		}), new UTF8Encoding(false));

		RecipeDefinition? created = ParseFile(path);
		if (created == null)
			return null;

		lock (_gate)
		{
			_recipes.Add(created);
			_current = created;
		}
		ServiceLogger.Info($"新增配方：{created.ProductName}");
		return created;
	}

	private RecipeDefinition CreateFallback()
	{
		ServiceLogger.Warn($"配方目录没有可用 .rep 文件：{RecipeDirectory}");
		return new RecipeDefinition { FileName = "（无）", ProductName = "无配方", PrimaryHeight = 0 };
	}

	private static RecipeDefinition? ParseFile(string path)
	{
		try
		{
			JsonObject? root = JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject;
			JsonArray? vars = root?["payload"]?["$values"] as JsonArray;
			if (vars == null) return null;

			string? product = null;
			double? primary = null;
			double? secondary = null;
			foreach (JsonNode? node in vars)
			{
				if (node is not JsonObject obj) continue;
				string name = ReadString(obj["_name"]) ?? string.Empty;
				if (name == "产品名") product = ReadString(obj["_value"]) ?? ReadString(obj["_text"]);
				else if (name == "一次拍照位" || name == "Z高度") primary = ReadDouble(obj["_value"]);
				else if (name == "二次拍照位" || name == "Z二次高度") secondary = ReadDouble(obj["_value"]);
			}

			if (primary == null) return null;
			return new RecipeDefinition
			{
				FileName = Path.GetFileName(path),
				ProductName = string.IsNullOrWhiteSpace(product) ? Path.GetFileNameWithoutExtension(path) : product,
				PrimaryHeight = primary.Value,
				SecondaryHeight = secondary,
			};
		}
		catch
		{
			return null;
		}
	}

	private static string? ReadString(JsonNode? node)
	{
		if (node is null) return null;
		try { return node.GetValue<string>(); }
		catch { return node.ToString(); }
	}

	private static double? ReadDouble(JsonNode? node)
	{
		if (node is null) return null;
		try { return node.GetValue<double>(); }
		catch
		{
			return double.TryParse(node.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
				? value : null;
		}
	}

	private static JsonObject? FindVar(JsonArray vars, string name)
	{
		foreach (JsonNode? node in vars)
			if (node is JsonObject obj && ReadString(obj["_name"]) == name)
				return obj;
		return null;
	}

	private static JsonObject CloneTemplate(JsonArray vars, string dataType)
	{
		JsonObject? template = null;
		foreach (JsonNode? node in vars)
		{
			if (node is not JsonObject obj) continue;
			if (ReadString(obj["_DataType"]) == dataType) { template = obj; break; }
			template ??= obj;
		}
		JsonObject clone = template?.DeepClone() as JsonObject ?? new JsonObject();
		int maxIndex = -1;
		foreach (JsonNode? node in vars)
			if (node is JsonObject obj && obj["_Index"] is JsonValue v && v.TryGetValue(out int idx))
				maxIndex = Math.Max(maxIndex, idx);
		clone["_Index"] = maxIndex + 1;
		clone["_DataType"] = dataType;
		clone["_Link"] = null;
		clone["_Expression"] = "NULL";
		clone["_category"] = "全部";
		if (clone["<ModuleParam>k__BackingField"] is JsonObject moduleParam)
			moduleParam["<ModuleNo>k__BackingField"] = 0;
		vars.Add(clone);
		return clone;
	}

	private static void SetDoubleVar(JsonArray vars, string name, double value, string note)
	{
		JsonObject? obj = FindVar(vars, name) ?? CloneTemplate(vars, "double");
		obj["_name"] = name;
		obj["_DataType"] = "double";
		obj["_value"] = value;
		obj["_text"] = value.ToString("0.############", CultureInfo.InvariantCulture);
		obj["_note"] = note;
		if (obj["<ModuleParam>k__BackingField"] is JsonObject moduleParam)
			moduleParam["<ModuleName>k__BackingField"] = name;
	}

	private static void SetBoolVar(JsonArray vars, string name, bool value, string note)
	{
		JsonObject? obj = FindVar(vars, name) ?? CloneTemplate(vars, "bool");
		obj["_name"] = name;
		obj["_DataType"] = "bool";
		obj["_value"] = value;
		obj["_text"] = value ? "True" : "False";
		obj["_note"] = note;
		if (obj["<ModuleParam>k__BackingField"] is JsonObject moduleParam)
			moduleParam["<ModuleName>k__BackingField"] = name;
	}

	private static void SetStringVar(JsonArray vars, string name, string value, string note)
	{
		JsonObject? obj = FindVar(vars, name) ?? CloneTemplate(vars, "string");
		obj["_name"] = name;
		obj["_DataType"] = "string";
		obj["_value"] = value;
		obj["_text"] = value;
		obj["_note"] = note;
		if (obj["<ModuleParam>k__BackingField"] is JsonObject moduleParam)
			moduleParam["<ModuleName>k__BackingField"] = name;
	}

	private static void RemoveVar(JsonArray vars, string name)
	{
		for (int i = vars.Count - 1; i >= 0; i--)
		{
			if (vars[i] is JsonObject obj && ReadString(obj["_name"]) == name)
				vars.RemoveAt(i);
		}
	}
}
