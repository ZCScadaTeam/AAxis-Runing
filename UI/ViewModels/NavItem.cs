using ZC.Mvvm;
using ZC.UI;

namespace RecipePhotoApp.UI.ViewModels;

public partial class NavItem : ViewModel
{
	private readonly MainViewModel _shell;

	public NavItem(MainViewModel shell, string key, string title, string icon, UiViewModel page)
	{
		_shell = shell;
		Key = key;
		Title = title;
		Icon = icon;
		Page = page;
	}

	public string Key { get; }
	public string Title { get; }
	public string Icon { get; }
	public UiViewModel Page { get; }

	public bool IsActive => _shell.SelectedNavKey == Key;

	internal void RefreshActive() => OnDataChanged(nameof(IsActive));

	[RelayCommand]
	private void Navigate() => _shell.SelectNav(this);
}
