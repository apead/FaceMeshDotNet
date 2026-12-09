using AndroidX.Camera.View;
using Microsoft.Maui.Handlers;

namespace FaceMesh.Maui.Platforms.Android;

public sealed class CameraPreviewHandler : ViewHandler<CameraPreview, PreviewView>
{
    public static readonly IPropertyMapper<CameraPreview, CameraPreviewHandler> Mapper =
        new PropertyMapper<CameraPreview, CameraPreviewHandler>(ViewHandler.ViewMapper);

    public CameraPreviewHandler() : base(Mapper) { }

    protected override PreviewView CreatePlatformView()
    {
        var view = new PreviewView(Context);
        view.SetImplementationMode(PreviewView.ImplementationMode.Compatible!);
        view.SetScaleType(PreviewView.ScaleType.FitCenter!);
        return view;
    }

    protected override void ConnectHandler(PreviewView platformView)
    {
        base.ConnectHandler(platformView);
        ((WebcamService)MauiContext!.Services.GetRequiredService<Services.IWebcamService>()).Preview = platformView;
    }

    protected override void DisconnectHandler(PreviewView platformView)
    {
        var service = (WebcamService)MauiContext!.Services.GetRequiredService<Services.IWebcamService>();
        if (service.Preview == platformView)
            service.Preview = null;
        base.DisconnectHandler(platformView);
    }
}
