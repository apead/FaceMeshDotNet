#if IOS || MACCATALYST
using System.Runtime.InteropServices;
using AVFoundation;
using CoreFoundation;
using CoreMedia;
using CoreVideo;
using Foundation;
using Microsoft.Maui.Devices;

namespace FaceMesh.Maui.Services;

public sealed class AppleWebcamService : IWebcamService
{
    public ApplePreviewView? Preview { get; set; }
    public bool IsSupported
    {
        get { return true; }
    }

    private static AVCaptureDeviceDiscoverySession Discover()
    {
#if IOS
        AVCaptureDeviceType[] types = [AVCaptureDeviceType.BuiltInWideAngleCamera];
#else
        AVCaptureDeviceType[] types = [AVCaptureDeviceType.BuiltInWideAngleCamera, AVCaptureDeviceType.External];
#endif
        return AVCaptureDeviceDiscoverySession.Create(types, AVMediaTypes.Video, AVCaptureDevicePosition.Unspecified);
    }

    public Task<IReadOnlyList<WebcamDevice>> GetDevicesAsync()
    {
        using var discovery = Discover();
        var devices = new List<WebcamDevice>();
        foreach (var camera in discovery.Devices)
            devices.Add(new WebcamDevice(camera.UniqueID, camera.LocalizedName));
        return Task.FromResult<IReadOnlyList<WebcamDevice>>(devices);
    }

    public async Task RunAsync(WebcamDevice device, Func<WebcamFrame, Task> onFrame, CancellationToken cancellationToken)
    {
        using var discovery = Discover();
        AVCaptureDevice? camera = null;
        foreach (var discoveredCamera in discovery.Devices)
        {
            if (discoveredCamera.UniqueID == device.Id)
            {
                camera = discoveredCamera;
                break;
            }
        }
        if (camera is null)
            throw new InvalidOperationException("The selected camera is no longer available. Refresh the camera list.");
        using var session = new AVCaptureSession { SessionPreset = AVCaptureSession.Preset640x480 };
        using var input = new AVCaptureDeviceInput(camera, out var error);
        if (error is not null)
            throw new InvalidOperationException($"Could not open camera: {error.LocalizedDescription}");
        if (!session.CanAddInput(input))
            throw new InvalidOperationException("Could not add the selected camera.");
        session.AddInput(input);
        using var output = new AVCaptureVideoDataOutput { AlwaysDiscardsLateVideoFrames = true };
        using var pixelType = NSNumber.FromInt32((int)CVPixelFormatType.CV32BGRA);
        using var settings = NSDictionary.FromObjectAndKey(pixelType, CVPixelBuffer.PixelFormatTypeKey);
        output.WeakVideoSettings = settings;
        if (!session.CanAddOutput(output))
            throw new InvalidOperationException("Could not configure camera video output.");
        session.AddOutput(output);

        using var processor = await Task.Run(CreateProcessor, cancellationToken);
        using var queue = new DispatchQueue("facemesh.camera");
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var capture = new FrameDelegate(processor, onFrame, finished, cancellationToken);
        ApplePreviewView? preview = null;
#if IOS
        void SetRotation(DisplayRotation rotation)
        {
            switch (rotation)
            {
                case DisplayRotation.Rotation90:
                    capture.Rotation = 0;
                    break;
                case DisplayRotation.Rotation180:
                    capture.Rotation = 270;
                    break;
                case DisplayRotation.Rotation270:
                    capture.Rotation = 180;
                    break;
                default:
                    capture.Rotation = 90;
                    break;
            }
            if (preview?.PreviewLayer.Connection is { } connection && connection.SupportsVideoOrientation)
            {
                switch (rotation)
                {
                    case DisplayRotation.Rotation90:
                        connection.VideoOrientation = AVCaptureVideoOrientation.LandscapeRight;
                        break;
                    case DisplayRotation.Rotation180:
                        connection.VideoOrientation = AVCaptureVideoOrientation.PortraitUpsideDown;
                        break;
                    case DisplayRotation.Rotation270:
                        connection.VideoOrientation = AVCaptureVideoOrientation.LandscapeLeft;
                        break;
                    default:
                        connection.VideoOrientation = AVCaptureVideoOrientation.Portrait;
                        break;
                }
            }
        }
        void DisplayChanged(object? sender, DisplayInfoChangedEventArgs args)
        {
            SetRotation(args.DisplayInfo.Rotation);
        }
#endif
        void CancelFinished()
        {
            finished.TrySetCanceled(cancellationToken);
        }

        using var registration = cancellationToken.Register(CancelFinished);
        try
        {
            void SetupPreview()
            {
                cancellationToken.ThrowIfCancellationRequested();
                preview = Preview ?? throw new InvalidOperationException("Camera preview is unavailable.");
                preview.PreviewLayer.Session = session;
                if (preview.PreviewLayer.Connection is { } connection && connection.SupportsVideoMirroring)
                {
                    connection.AutomaticallyAdjustsVideoMirroring = false;
                    connection.VideoMirrored = false;
                }
#if IOS
                SetRotation(DeviceDisplay.Current.MainDisplayInfo.Rotation);
                DeviceDisplay.Current.MainDisplayInfoChanged += DisplayChanged;
#endif
            }

            await MainThread.InvokeOnMainThreadAsync(SetupPreview);
            output.SetSampleBufferDelegate(capture, queue);
            void StartSession()
            {
                cancellationToken.ThrowIfCancellationRequested();
                session.StartRunning();
                if (!session.Running)
                    throw new InvalidOperationException("Camera failed to start.");
            }

            await Task.Run(StartSession);
            await finished.Task;
        }
        finally
        {
#if IOS
            DeviceDisplay.Current.MainDisplayInfoChanged -= DisplayChanged;
#endif
            await Task.Run(session.StopRunning);
            output.SetSampleBufferDelegate(null, null);
            void DrainQueue()
            {
                void EmptyAction() { }
                queue.DispatchSync(EmptyAction);
            }

            await Task.Run(DrainQueue);
            void ClearPreview()
            {
                if (preview is not null)
                    preview.PreviewLayer.Session = null;
            }

            await MainThread.InvokeOnMainThreadAsync(ClearPreview);
        }
    }

    private static LiveFrameProcessor CreateProcessor()
    {
        return new LiveFrameProcessor();
    }

    private sealed class FrameDelegate : AVCaptureVideoDataOutputSampleBufferDelegate
    {
        private readonly LiveFrameProcessor _processor;
        private readonly Func<WebcamFrame, Task> _onFrame;
        private readonly TaskCompletionSource _finished;
        private readonly CancellationToken _cancellation;
        private long _lastFrame;

        public FrameDelegate(LiveFrameProcessor processor, Func<WebcamFrame, Task> onFrame,
            TaskCompletionSource finished, CancellationToken cancellation)
        {
            _processor = processor;
            _onFrame = onFrame;
            _finished = finished;
            _cancellation = cancellation;
        }

        public int Rotation { get; set; }

        public override void DidOutputSampleBuffer(AVCaptureOutput output, CMSampleBuffer sampleBuffer, AVCaptureConnection connection)
        {
            try
            {
                if (_cancellation.IsCancellationRequested)
                    return;
                long timestamp = (long)(sampleBuffer.PresentationTimeStamp.Seconds * 1000);
                if (timestamp - _lastFrame < 100)
                    return;
                _lastFrame = timestamp;
                using var buffer = sampleBuffer.GetImageBuffer() as CVPixelBuffer
                    ?? throw new InvalidOperationException("Camera did not provide a pixel buffer.");
                buffer.Lock(CVPixelBufferLock.ReadOnly);
                try
                {
                    int width = (int)buffer.Width, height = (int)buffer.Height, stride = (int)buffer.BytesPerRow;
                    var pixels = new byte[checked(stride * height)];
                    Marshal.Copy(buffer.BaseAddress, pixels, 0, pixels.Length);
                    ImageRotation rotation;
                    switch (Rotation)
                    {
                        case 90:
                            rotation = ImageRotation.Clockwise90;
                            break;
                        case 180:
                            rotation = ImageRotation.Clockwise180;
                            break;
                        case 270:
                            rotation = ImageRotation.Clockwise270;
                            break;
                        default:
                            rotation = ImageRotation.None;
                            break;
                    }
                    var frame = _processor.Process(pixels, width, height, PixelFormat.Bgra32, stride, rotation, timestamp);
                    _onFrame(frame).GetAwaiter().GetResult();
                }
                finally { buffer.Unlock(CVPixelBufferLock.ReadOnly); }
            }
            catch (Exception ex) { _finished.TrySetException(ex); }
            finally { sampleBuffer.Dispose(); }
        }
    }
}
#endif
