using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace RecipePhotoApp.UI.Dialogs;

/// <summary>等待 TCP 回复超时后的模态弹窗：重拍当前照片或停止流程。</summary>
public sealed class RetryDialogWindow : Window
{
	public RetryDialogWindow(string message)
	{
		Title = "等待回复超时";
		Width = 400;
		SizeToContent = SizeToContent.Height;
		CanResize = false;
		ShowInTaskbar = false;
		WindowStartupLocation = WindowStartupLocation.CenterOwner;
		Background = Brush.Parse("#F7F9FC");

		var text = new TextBlock
		{
			Text = message,
			FontSize = 15,
			Foreground = Brush.Parse("#263238"),
			TextWrapping = TextWrapping.Wrap,
		};
		var stopButton = new Button
		{
			Content = "停止",
			MinWidth = 88,
			Padding = new Thickness(18, 8),
			Background = Brush.Parse("#E0E0E0"),
			Foreground = Brush.Parse("#263238"),
			IsCancel = true,
		};
		stopButton.Click += (_, _) => Close(false);
		var retryButton = new Button
		{
			Content = "重拍",
			MinWidth = 88,
			Padding = new Thickness(18, 8),
			Background = Brush.Parse("#1976D2"),
			Foreground = Brushes.White,
			FontWeight = FontWeight.SemiBold,
			IsDefault = true,
		};
		retryButton.Click += (_, _) => Close(true);

		var buttons = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 10,
			HorizontalAlignment = HorizontalAlignment.Right,
			Children = { stopButton, retryButton },
		};
		var content = new StackPanel
		{
			Spacing = 22,
			Children = { text, buttons },
		};
		Content = new Border
		{
			Background = Brushes.White,
			BorderBrush = Brush.Parse("#DFE3E8"),
			BorderThickness = new Thickness(1),
			CornerRadius = new CornerRadius(8),
			Padding = new Thickness(24),
			Child = content,
		};
		Opened += (_, _) => retryButton.Focus();
	}
}
