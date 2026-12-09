using Android.Content;
using Android.Hardware.Camera2;
using Android.Runtime;
using AndroidX.Camera.Core;
using AndroidX.Camera.Lifecycle;
using AndroidX.Camera.View;
using AndroidX.Camera.Core.ResolutionSelector;
using AndroidX.Core.Content;
using AndroidX.Lifecycle;
using FaceMesh.Maui.Services;
using Java.Util.Concurrent;
using CameraFacing = Android.Hardware.Camera2.LensFacing;

namespace FaceMesh.Maui.Platforms.Android;

public sealed class WebcamService : IWebcamService
{
    public PreviewView? Preview { get; set; }
    public bool IsSupported
    {
        get { return true; }
    }

    public Task<IReadOnlyList<WebcamDevice>> GetDevicesAsync()
    {
        var manager = (CameraManager)(global::Android.App.Application.Context.GetSystemService(Context.CameraService)
            ?? throw new InvalidOperationException("Android camera service is unavailable."));
        var cameras = new List<WebcamDevice>();
        foreach (var id in manager.GetCameraIdList())
        {
            using var characteristics = manager.GetCameraCharacteristics(id);
            var facing = (characteristics.Get(CameraCharacteristics.LensFacing) as Java.Lang.Integer)?.IntValue();
            if (facing == (int)CameraFacing.Front && !HasCamera(cameras, "front"))
                cameras.Add(new WebcamDevice("front", "Front camera"));
            if (facing == (int)CameraFacing.Back && !HasCamera(cameras, "back"))
                cameras.Add(new WebcamDevice("back", "Rear camera"));
        }
        return Task.FromResult<IReadOnlyList<WebcamDevice>>(cameras);
    }

    public async Task RunAsync(WebcamDevice device, Func<WebcamFrame, Task> onFrame, CancellationToken cancellationToken)
    {
        var activity = Platform.CurrentActivity ?? throw new InvalidOperationException("Camera activity is unavailable.");
        if (activity is not ILifecycleOwner owner)
            throw new InvalidOperationException("The camera requires a lifecycle-aware activity.");
        using var executor = Executors.NewSingleThreadExecutor()!;
        using var landmarker = await Task.Run(CreateLandmarker, cancellationToken);
        using var preview = new Preview.Builder().Build()
            ?? throw new InvalidOperationException("Could not create camera preview.");
        var resolution = new ResolutionSelector.Builder()
            .SetResolutionStrategy(new ResolutionStrategy(new global::Android.Util.Size(640, 480),
                ResolutionStrategy.FallbackRuleClosestHigherThenLower))!.Build();
        using var analysis = new ImageAnalysis.Builder()
            .SetResolutionSelector(resolution)!
            .SetBackpressureStrategy(ImageAnalysis.StrategyKeepOnlyLatest)!
            .SetOutputImageFormat(ImageAnalysis.OutputImageFormatYuv420888)!
            .Build() ?? throw new InvalidOperationException("Could not create camera analysis.");
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var analyzer = new Analyzer(landmarker, onFrame, finished, cancellationToken, device.Id == "front");
        analysis.SetAnalyzer(executor, analyzer);
        ProcessCameraProvider? provider = null;
        void CancelFinished()
        {
            finished.TrySetCanceled(cancellationToken);
        }

        using var cancellation = cancellationToken.Register(CancelFinished);
        try
        {
            var future = ProcessCameraProvider.GetInstance(activity);
            var ready = new TaskCompletionSource<ProcessCameraProvider>(TaskCreationOptions.RunContinuationsAsynchronously);
            void CompleteCameraProvider()
            {
                try { ready.TrySetResult(future.Get()!.JavaCast<ProcessCameraProvider>()); }
                catch (Exception ex) { ready.TrySetException(ex); }
            }

            future.AddListener(new Java.Lang.Runnable(CompleteCameraProvider), ContextCompat.GetMainExecutor(activity)!);
            provider = await ready.Task.WaitAsync(cancellationToken);
            void SetupCamera()
            {
                cancellationToken.ThrowIfCancellationRequested();
                var view = Preview ?? throw new InvalidOperationException("Camera preview is unavailable.");
                var viewport = view.ViewPort ?? throw new InvalidOperationException("Camera preview is not ready. Try starting again.");
                preview.SetSurfaceProvider(ContextCompat.GetMainExecutor(activity)!, view.SurfaceProvider);
                var selector = device.Id == "front" ? CameraSelector.DefaultFrontCamera : CameraSelector.DefaultBackCamera;
                var group = new UseCaseGroup.Builder().SetViewPort(viewport)!.AddUseCase(preview)!
                    .AddUseCase(analysis)!.Build();
                provider.BindToLifecycle(owner, selector!, group!);
            }

            await MainThread.InvokeOnMainThreadAsync(SetupCamera);
            await finished.Task;
        }
        finally
        {
            if (provider is not null)
            {
                void UnbindCamera()
                {
                    provider.Unbind(analysis, preview);
                }

                await MainThread.InvokeOnMainThreadAsync(UnbindCamera);
            }
            analysis.ClearAnalyzer();
            executor.Shutdown();
            void WaitForExecutor()
            {
                while (!executor.AwaitTermination(1, TimeUnit.Seconds!)) { }
            }

            await Task.Run(WaitForExecutor);
        }
    }

    private sealed class Analyzer(FaceLandmarker landmarker, Func<WebcamFrame, Task> onFrame,
        TaskCompletionSource finished, CancellationToken cancellation, bool mirror) : Java.Lang.Object, ImageAnalysis.IAnalyzer
    {
        private long _lastFrame;

        public void Analyze(IImageProxy? image)
        {
            if (image is null)
            {
                finished.TrySetException(new InvalidOperationException("Camera returned an empty frame."));
                return;
            }
            try
            {
                if (cancellation.IsCancellationRequested)
                    return;
                var info = image.ImageInfo ?? throw new InvalidOperationException("Camera frame metadata is missing.");
                long timestamp = info.Timestamp / 1_000_000;
                timestamp = Math.Max(timestamp, _lastFrame + 1);
                _lastFrame = timestamp;
                var planes = image.GetPlanes();
                if (planes is null || planes.Length != 3)
                    throw new InvalidOperationException("Camera did not provide YUV image planes.");
                var crop = image.CropRect ?? throw new InvalidOperationException("Camera frame crop is missing.");
                if (planes[1].RowStride != planes[2].RowStride || planes[1].PixelStride != planes[2].PixelStride)
                    throw new InvalidOperationException("Camera returned incompatible chroma strides.");
                static unsafe ReadOnlySpan<byte> Plane(Java.Nio.ByteBuffer? buffer, int offset)
                {
                    if (buffer is null)
                        throw new InvalidOperationException("Camera image plane is missing.");
                    var address = JNIEnv.GetDirectBufferAddress(buffer.Handle);
                    if (address == IntPtr.Zero || offset < 0 || offset > buffer.Remaining())
                        throw new InvalidOperationException("Camera image plane buffer is unavailable.");
                    return new ReadOnlySpan<byte>((byte*)address + buffer.Position() + offset, buffer.Remaining() - offset);
                }
                if (planes[0].PixelStride != 1)
                    throw new InvalidOperationException("Camera returned an unsupported Y plane stride.");
                int left = crop.Left & ~1, top = crop.Top & ~1;
                int dx = crop.Left - left, dy = crop.Top - top;
                int width = crop.Right - left, height = crop.Bottom - top;
                int yOffset = top * planes[0].RowStride + left;
                int uvOffset = top / 2 * planes[1].RowStride + left / 2 * planes[1].PixelStride;
                ImageRotation rotation;
                switch (info.RotationDegrees)
                {
                    case 0:
                        rotation = ImageRotation.None;
                        break;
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
                        throw new InvalidOperationException("Unsupported camera rotation.");
                }
                var frame = ImageFrame.FromYuv420(Plane(planes[0].Buffer, yOffset),
                    Plane(planes[1].Buffer, uvOffset), Plane(planes[2].Buffer, uvOffset),
                    width, height, planes[0].RowStride, planes[1].RowStride,
                    planes[1].PixelStride, rotation);
                var result = landmarker.DetectForVideo(frame, timestamp);
                var face = result.Faces.FirstOrDefault();
                string status;
                if (face is null)
                {
                    status = "Camera running. No face detected.";
                }
                else
                {
                    status = $"Camera running. {face.Landmarks.Count} landmarks. Inference: {result.Timings.Total:F0} ms.";
                }

                int offsetX, offsetY, croppedWidth, croppedHeight;
                switch (rotation)
                {
                    case ImageRotation.None:
                        offsetX = dx;
                        offsetY = dy;
                        croppedWidth = width - dx;
                        croppedHeight = height - dy;
                        break;
                    case ImageRotation.Clockwise90:
                        offsetX = 0;
                        offsetY = dx;
                        croppedWidth = height - dy;
                        croppedHeight = width - dx;
                        break;
                    case ImageRotation.Clockwise180:
                        offsetX = 0;
                        offsetY = 0;
                        croppedWidth = width - dx;
                        croppedHeight = height - dy;
                        break;
                    case ImageRotation.Clockwise270:
                        offsetX = dy;
                        offsetY = 0;
                        croppedWidth = height - dy;
                        croppedHeight = width - dx;
                        break;
                    default:
                        throw new InvalidOperationException("Unsupported camera rotation.");
                }

                IReadOnlyList<Landmark>? points = null;
                if (face is not null)
                {
                    var croppedPoints = new List<Landmark>();
                    foreach (var point in face.Landmarks)
                    {
                        croppedPoints.Add(new Landmark(
                            (point.X * result.ImageWidth - offsetX) / croppedWidth,
                            (point.Y * result.ImageHeight - offsetY) / croppedHeight,
                            point.Z));
                    }
                    points = croppedPoints;
                }

                onFrame(new WebcamFrame(status, points, mirror, croppedWidth, croppedHeight)).GetAwaiter().GetResult();
            }
            catch (Exception ex) { finished.TrySetException(ex); }
            finally { image.Close(); }
        }
    }

    private static bool HasCamera(List<WebcamDevice> cameras, string id)
    {
        foreach (var camera in cameras)
        {
            if (camera.Id == id)
                return true;
        }
        return false;
    }

    private static FaceLandmarker CreateLandmarker()
    {
        return FaceLandmarker.Create(new FaceLandmarkerOptions
        {
            SmoothLandmarks = true,
            ExecutionProvider = ExecutionProvider.Xnnpack
        });
    }
}
