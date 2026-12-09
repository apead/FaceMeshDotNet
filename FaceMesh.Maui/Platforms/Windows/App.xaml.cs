using Microsoft.UI.Xaml;

namespace FaceMesh.Maui.WinUI;

public partial class App : MauiWinUIApplication
{




	public App()
	{
		this.InitializeComponent();
	}

	protected override MauiApp CreateMauiApp()
	{
		return MauiProgram.CreateMauiApp();
	}
}
