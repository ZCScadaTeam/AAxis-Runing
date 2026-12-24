using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace RecipePhotoApp.UI.Dialogs;

/// <summary>伺服驱动器报警（控制卡 error bit6 / 0x0040）发生时显示的模态提示。</summary>
public sealed class DriverAlarmDialogWindow : Window
{
	public DriverAlarmDialogWindow(string message)
	{
		Title = "伺服驱动器报警";
		Width = 440;
		SizeToContent = SizeToContent.Height;
		CanResize = false;
		ShowInTaskbar = false;
		WindowStartupLocation = WindowStartupLocation.CenterOwner;
		Background = Brush.Parse("#F7F9FC");

		var title = new TextBlock
		{
			Text = "伺服驱动器报警",
			FontSize = 18,
			FontWeight = FontWeight.Bold,
			Foreground = Brush.Parse("#C62828"),
		};
		var text = new TextBlock
		{
			Text = message,
			FontSize = 15,
			Foreground = Brush.Parse("#263238"),
			TextWrapping = TextWrapping.Wrap,
		};
		var okButton = new Button
		{
			Content = "知道了",
			MinWidth = 88,
			Padding = new Thickness(18, 8),
			Background = Brush.Parse("#1976D2"),
			Foreground = Brushes.White,
			FontWeight = FontWeight.SemiBold,
			IsDefault = true,
			IsCancel = true,
			HorizontalAlignment = HorizontalAlignment.Right,
		};
		okButton.Click += (_, _) => Close(true);

		var content = new StackPanel
		{
			Spacing = 16,
			Children = { title, text, okButton },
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
		Opened += (_, _) => okButton.Focus();
	}
}
