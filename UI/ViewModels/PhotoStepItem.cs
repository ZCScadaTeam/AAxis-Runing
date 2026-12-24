using Avalonia.Media;
using ZC.Mvvm;

namespace RecipePhotoApp.UI.ViewModels;

/// <summary>右侧步骤卡片的显示模型（状态变化时直接更新绑定画刷）。</summary>
public partial class WorkflowStepItem : ObservableObject
{
	private static readonly IBrush PendingCard = Brush.Parse("#F7F9FC");
	private static readonly IBrush PendingBorder = Brush.Parse("#DFE3E8");
	private static readonly IBrush PendingBar = Brush.Parse("#B0BEC5");
	private static readonly IBrush PendingBadge = Brush.Parse("#ECEFF1");
	private static readonly IBrush PendingText = Brush.Parse("#90A4AE");
	private static readonly IBrush RunningCard = Brush.Parse("#E3F2FD");
	private static readonly IBrush RunningBorder = Brush.Parse("#1976D2");
	private static readonly IBrush RunningBar = Brush.Parse("#1976D2");
	private static readonly IBrush RunningText = Brush.Parse("#1565C0");
	private static readonly IBrush DoneCard = Brush.Parse("#E8F5E9");
	private static readonly IBrush DoneBorder = Brush.Parse("#A5D6A7");
	private static readonly IBrush DoneBar = Brush.Parse("#43A047");
	private static readonly IBrush DoneText = Brush.Parse("#2E7D32");
	private static readonly IBrush SkipCard = Brush.Parse("#F5F5F5");
	private static readonly IBrush SkipBorder = Brush.Parse("#E0E0E0");
	private static readonly IBrush SkipBar = Brush.Parse("#BDBDBD");
	private static readonly IBrush SkipText = Brush.Parse("#9E9E9E");
	private static readonly IBrush FaultCard = Brush.Parse("#FFEBEE");
	private static readonly IBrush FaultBorder = Brush.Parse("#EF9A9A");
	private static readonly IBrush FaultBar = Brush.Parse("#E53935");
	private static readonly IBrush FaultText = Brush.Parse("#C62828");
	private static readonly IBrush White = Brush.Parse("#FFFFFF");

	public WorkflowStepItem(int number, string title, string subtitle)
	{
		Number = number;
		Title = title;
		Subtitle = subtitle;
		Apply("Pending", "待机");
	}

	public int Number { get; }
	public string Title { get; }
	public string Subtitle { get; }

	[ObservableProperty] private IBrush _cardBrush = PendingCard;
	[ObservableProperty] private IBrush _borderBrush = PendingBorder;
	[ObservableProperty] private IBrush _barBrush = PendingBar;
	[ObservableProperty] private IBrush _badgeBrush = PendingBadge;
	[ObservableProperty] private IBrush _badgeTextBrush = PendingText;
	[ObservableProperty] private IBrush _statusBrush = PendingText;
	[ObservableProperty] private string _statusText = "待机";
	[ObservableProperty] private Thickness _borderThicknessValue = new(1);

	public void Apply(string state, string statusText)
	{
		StatusText = statusText;
		switch (state)
		{
			case "Running":
				CardBrush = RunningCard; BorderBrush = RunningBorder; BarBrush = RunningBar;
				BadgeBrush = RunningBar; BadgeTextBrush = White; StatusBrush = RunningText; BorderThicknessValue = new Thickness(2);
				break;
			case "Done":
				CardBrush = DoneCard; BorderBrush = DoneBorder; BarBrush = DoneBar;
				BadgeBrush = DoneBar; BadgeTextBrush = White; StatusBrush = DoneText; BorderThicknessValue = new Thickness(1);
				break;
			case "Skipped":
				CardBrush = SkipCard; BorderBrush = SkipBorder; BarBrush = SkipBar;
				BadgeBrush = SkipBorder; BadgeTextBrush = SkipText; StatusBrush = SkipText; BorderThicknessValue = new Thickness(1);
				break;
			case "Faulted":
				CardBrush = FaultCard; BorderBrush = FaultBorder; BarBrush = FaultBar;
				BadgeBrush = FaultBar; BadgeTextBrush = White; StatusBrush = FaultText; BorderThicknessValue = new Thickness(2);
				break;
			default:
				CardBrush = PendingCard; BorderBrush = PendingBorder; BarBrush = PendingBar;
				BadgeBrush = PendingBadge; BadgeTextBrush = PendingText; StatusBrush = PendingText; BorderThicknessValue = new Thickness(1);
				break;
		}
	}
}
