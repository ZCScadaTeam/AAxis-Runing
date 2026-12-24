using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RecipePhotoApp.UI.ViewModels;
using ZC.UI.Models;
using RecipePhotoApp.UI.Views;
using ZCApp.UI;

namespace RecipePhotoApp.UI;

[RegisterToIOC(LifetimeType.Singleton, AliasMapTo = [typeof(CommonAppVM)])]
public partial class AppVM : CommonAppVM
{
	public new AvaloniaApplication Ui { get; set; } = AvaloniaApplication.Current;

	public override IEnumerable<INavigationInfo> CreateNavigations() => new NavigationInfo[]
	{
		new("/Main") { ViewModel = typeof(MainViewModel), AllowClose = false },
	};

	protected override Task OnInitialize(object? ctx, object? args)
	{
		if (Design.IsDesignMode) return Task.CompletedTask;
		
		var navManager = Ui.MainView.NavManager!;
		Ui.MainView.Toast?.Position = UiMessagePosition.BottomCenter;
		
		var navigationInfos = CreateNavigations().ToArray();
		navManager.AddNavigationInfos(navigationInfos);
		navManager.Enabled = true;
		navManager.Navigate(navigationInfos.First());
		
		return base.OnInitialize(ctx, args);
	}
}