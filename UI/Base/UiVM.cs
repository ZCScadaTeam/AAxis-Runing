using Avalonia.Controls;
using ZC.UI;
using ZCApp.UI;

namespace RecipePhotoApp.UI;

public partial class UiVM<T> : CommonUiVM<T> where T : Control, IUiView
{
	public new AppVM GetAppVM() => (AppVM)AvaloniaApplication.Current.AppVM;
}
