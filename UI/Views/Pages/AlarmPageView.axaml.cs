using ZC;
using ZC.UI;

namespace RecipePhotoApp.UI.Views.Pages;

[RegisterToIOC(LifetimeType.Singleton)]
public partial class AlarmPageView : UiView
{
	public AlarmPageView()
	{
		InitializeComponent();
	}
}
