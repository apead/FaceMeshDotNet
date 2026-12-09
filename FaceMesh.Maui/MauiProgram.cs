using Microsoft.Extensions.Logging;
using Microsoft.Maui.Hosting;
using FaceMesh.Maui.Services;
using FaceMesh.Maui.ViewModels;

namespace FaceMesh.Maui;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(ConfigureFonts);

		builder.Services.AddSingleton<FaceMeshPhotoService>();
#if WINDOWS
		builder.Services.AddSingleton<IWebcamService, Platforms.Windows.WebcamService>();
#elif ANDROID
		builder.Services.AddSingleton<IWebcamService, Platforms.Android.WebcamService>();
#elif IOS || MACCATALYST
		builder.Services.AddSingleton<IWebcamService, Services.AppleWebcamService>();
#else
		builder.Services.AddSingleton<IWebcamService, UnsupportedWebcamService>();
#endif
		builder.Services.AddTransient<MainViewModel>();
		builder.Services.AddTransient<MainPage>();
#if ANDROID
		builder.ConfigureMauiHandlers(ConfigureAndroidHandlers);
#elif WINDOWS
		builder.ConfigureMauiHandlers(ConfigureWindowsHandlers);
#elif IOS || MACCATALYST
		builder.ConfigureMauiHandlers(ConfigureAppleHandlers);
#endif

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}

	private static void ConfigureFonts(IFontCollection fonts)
	{
		fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
		fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
	}

#if ANDROID
	private static void ConfigureAndroidHandlers(IMauiHandlersCollection handlers)
	{
		handlers.AddHandler<CameraPreview, Platforms.Android.CameraPreviewHandler>();
	}
#elif WINDOWS
	private static void ConfigureWindowsHandlers(IMauiHandlersCollection handlers)
	{
		handlers.AddHandler<CameraPreview, Platforms.Windows.CameraPreviewHandler>();
	}
#elif IOS || MACCATALYST
	private static void ConfigureAppleHandlers(IMauiHandlersCollection handlers)
	{
		handlers.AddHandler<CameraPreview, Services.AppleCameraPreviewHandler>();
	}
#endif
}
