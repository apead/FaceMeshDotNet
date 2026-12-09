using Microsoft.Maui.Handlers;
using Microsoft.UI.Xaml.Controls;

namespace FaceMesh.Maui.Platforms.Windows;

public sealed class CameraPreviewHandler : ViewHandler<CameraPreview, MediaPlayerElement>
{
    public static readonly IPropertyMapper<CameraPreview, CameraPreviewHandler> Mapper =
        new PropertyMapper<CameraPreview, CameraPreviewHandler>(ViewHandler.ViewMapper);

    public CameraPreviewHandler() : base(Mapper) { }

    protected override MediaPlayerElement CreatePlatformView()
    {
        return new MediaPlayerElement
        {
            AreTransportControlsEnabled = false,
            Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform
        };
    }

    protected override void ConnectHandler(MediaPlayerElement platformView)
    {
        base.ConnectHandler(platformView);
        ((WebcamService)MauiContext!.Services.GetRequiredService<Services.IWebcamService>()).Preview = platformView;
    }

    protected override void DisconnectHandler(MediaPlayerElement platformView)
    {
        var service = (WebcamService)MauiContext!.Services.GetRequiredService<Services.IWebcamService>();
        if (service.Preview == platformView)
            service.Preview = null;
        base.DisconnectHandler(platformView);
    }
}
