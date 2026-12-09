#if IOS || MACCATALYST
using AVFoundation;
using Microsoft.Maui.Handlers;
using UIKit;

namespace FaceMesh.Maui.Services;

public sealed class ApplePreviewView : UIView
{
    public AVCaptureVideoPreviewLayer PreviewLayer { get; } = new()
    {
        VideoGravity = AVLayerVideoGravity.ResizeAspect
    };

    public ApplePreviewView()
    {
        Layer.AddSublayer(PreviewLayer);
    }

    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        PreviewLayer.Frame = Bounds;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            PreviewLayer.Dispose();
        base.Dispose(disposing);
    }
}

public sealed class AppleCameraPreviewHandler : ViewHandler<CameraPreview, ApplePreviewView>
{
    public static readonly IPropertyMapper<CameraPreview, AppleCameraPreviewHandler> Mapper =
        new PropertyMapper<CameraPreview, AppleCameraPreviewHandler>(ViewHandler.ViewMapper);

    public AppleCameraPreviewHandler() : base(Mapper) { }
    protected override ApplePreviewView CreatePlatformView()
    {
        return new ApplePreviewView();
    }

    protected override void ConnectHandler(ApplePreviewView platformView)
    {
        base.ConnectHandler(platformView);
        ((AppleWebcamService)MauiContext!.Services.GetRequiredService<IWebcamService>()).Preview = platformView;
    }

    protected override void DisconnectHandler(ApplePreviewView platformView)
    {
        var service = (AppleWebcamService)MauiContext!.Services.GetRequiredService<IWebcamService>();
        if (service.Preview == platformView)
            service.Preview = null;
        base.DisconnectHandler(platformView);
    }
}
#endif
