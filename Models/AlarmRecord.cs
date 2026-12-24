using SqlSugar;

namespace RecipePhotoApp.Models;

/// <summary>报警记录（活动与历史共用；ClearTime 为空即当前仍活动）。</summary>
[SugarTable("AlarmRecords")]
public class AlarmRecord
{
	[SugarColumn(IsPrimaryKey = true, IsIdentity = true)]
	public int Id { get; set; }
	public string Key { get; set; } = string.Empty;
	public string Code { get; set; } = string.Empty;
	public string Source { get; set; } = string.Empty;
	public string Level { get; set; } = "Warning";
	public string Message { get; set; } = string.Empty;
	public DateTime TriggerTime { get; set; }
	[SugarColumn(IsNullable = true)]
	public DateTime? ClearTime { get; set; }
	[SugarColumn(IsNullable = true)]
	public DateTime? AcknowledgeTime { get; set; }
	public bool IsAcknowledged { get; set; }

	[SugarColumn(IsIgnore = true)]
	public bool IsActive => ClearTime == null;

	public AlarmRecord Clone() => (AlarmRecord)MemberwiseClone();
}

public sealed record AlarmCondition(string Key, string Code, string Level, string Source, string Message);
