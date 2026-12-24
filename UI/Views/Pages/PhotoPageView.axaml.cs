using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ZC;
using ZC.UI;
using RecipePhotoApp.UI.ViewModels.Pages;

namespace RecipePhotoApp.UI.Views.Pages;

[RegisterToIOC(LifetimeType.Singleton)]
public partial class PhotoPageView : UiView
{
	private TopLevel? _topLevel;

	public PhotoPageView()
	{
		InitializeComponent();
		JogNegativeButton.AddHandler(PointerPressedEvent, OnJogNegativePointerPressed, RoutingStrategies.Tunnel, true);
		JogNegativeButton.AddHandler(PointerReleasedEvent, OnJogPointerReleased, RoutingStrategies.Tunnel, true);
		JogPositiveButton.AddHandler(PointerPressedEvent, OnJogPositivePointerPressed, RoutingStrategies.Tunnel, true);
		JogPositiveButton.AddHandler(PointerReleasedEvent, OnJogPointerReleased, RoutingStrategies.Tunnel, true);
		JogNegativeButton.PointerCaptureLost += OnJogPointerCaptureLost;
		JogPositiveButton.PointerCaptureLost += OnJogPointerCaptureLost;
		AttachedToVisualTree += (_, _) =>
		{
			_topLevel = TopLevel.GetTopLevel(this);
			if (_topLevel is Window window) window.Deactivated += OnWindowDeactivated;
		};
		DetachedFromVisualTree += (_, _) =>
		{
			if (_topLevel is Window window) window.Deactivated -= OnWindowDeactivated;
			_topLevel = null;
			(DataContext as PhotoPageViewModel)?.EndJog();
		};
	}

	private void OnJogNegativePointerPressed(object? sender, PointerPressedEventArgs e) => OnJogPointerPressed(sender, e, -1);

	private void OnJogPositivePointerPressed(object? sender, PointerPressedEventArgs e) => OnJogPointerPressed(sender, e, 1);

	private void OnJogPointerPressed(object? sender, PointerPressedEventArgs e, int direction)
	{
		if (sender is not Button button || DataContext is not PhotoPageViewModel vm) return;
		if (!e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) return;
		if (vm.BeginJog(direction)) e.Pointer.Capture(button);
	}

	private void OnJogPointerReleased(object? sender, PointerReleasedEventArgs e)
	{
		(DataContext as PhotoPageViewModel)?.EndJog();
		e.Pointer.Capture(null);
	}

	private void OnJogPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
		=> (DataContext as PhotoPageViewModel)?.EndJog();

	private void OnWindowDeactivated(object? sender, EventArgs e)
		=> (DataContext as PhotoPageViewModel)?.EndJog();
}
