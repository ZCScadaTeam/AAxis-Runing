namespace RecipePhotoApp.UI.ViewModels;

public sealed class AlarmRow
{
	public string StateText { get; init; } = string.Empty;
	public string LevelText { get; init; } = string.Empty;
	public string Code { get; init; } = string.Empty;
	public string Source { get; init; } = string.Empty;
	public string Message { get; init; } = string.Empty;
	public string TriggerTimeText { get; init; } = string.Empty;
	public string ClearTimeText { get; init; } = string.Empty;
	public string AcknowledgeText { get; init; } = string.Empty;
}
