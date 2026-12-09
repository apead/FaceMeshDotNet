using System.Diagnostics;
using FaceMesh.Maui.Services;
using Microsoft.UI.Xaml.Controls;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.Core;
using Windows.Media.Devices;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using Windows.Security.Cryptography;

namespace FaceMesh.Maui.Platforms.Windows;

public sealed class WebcamService : IWebcamService
{
    public MediaPlayerElement? Preview { get; set; }
    public bool IsSupported
    {
        get { return true; }
    }

    public async Task<IReadOnlyList<WebcamDevice>> GetDevicesAsync()
    {
        var devices = await DeviceInformation.FindAllAsync(MediaDevice.GetVideoCaptureSelector());
        var webcams = new List<WebcamDevice>();
        foreach (var device in devices)
            webcams.Add(new WebcamDevice(device.Id, device.Name));
        return webcams;
    }

    public async Task RunAsync(WebcamDevice device, Func<WebcamFrame, Task> onFrame, CancellationToken cancellationToken)
    {
        using var capture = new MediaCapture();
        using var processor = await Task.Run(CreateProcessor, cancellationToken);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void CancelFinished()
        {
            finished.TrySetCanceled(cancellationToken);
        }

        using var cancellation = cancellationToken.Register(CancelFinished);
        MediaFrameReader? reader = null;
        MediaPlayer? player = null;
        MediaPlayerElement? view = null;
        Task? pending = null;
        var gate = new object();
        var clock = Stopwatch.StartNew();
        void OnFailure(MediaCapture sender, MediaCaptureFailedEventArgs args)
        {
            finished.TrySetException(new InvalidOperationException($"Camera error: {args.Message}"));
        }

        void OnPlayerFailure(MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            finished.TrySetException(new InvalidOperationException($"Camera preview error: {args.ErrorMessage}"));
        }

        void OnFrame(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
        {
            lock (gate)
            {
                if (cancellationToken.IsCancellationRequested || pending is { IsCompleted: false })
                    return;
                var frame = sender.TryAcquireLatestFrame();
                if (frame is null)
                    return;

                async Task ProcessFrame()
                {
                    try
                    {
                        using (frame)
                        {
                            using var source = frame.VideoMediaFrame?.SoftwareBitmap;
                            if (source is null)
                                throw new InvalidOperationException("Camera did not provide a CPU video frame.");
                            using var bitmap = SoftwareBitmap.Convert(source, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                            var buffer = new global::Windows.Storage.Streams.Buffer(checked((uint)(bitmap.PixelWidth * bitmap.PixelHeight * 4)));
                            bitmap.CopyToBuffer(buffer);
                            CryptographicBuffer.CopyToByteArray(buffer, out byte[] pixels);
                            var result = processor.Process(pixels, bitmap.PixelWidth, bitmap.PixelHeight, PixelFormat.Bgra32,
                                bitmap.PixelWidth * 4, ImageRotation.None, clock.ElapsedMilliseconds);
                            await onFrame(result);
                        }
                    }
                    catch (Exception ex) { finished.TrySetException(ex); }
                }

                pending = Task.Run(ProcessFrame);
            }
        }

        capture.Failed += OnFailure;
        try
        {
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                VideoDeviceId = device.Id,
                StreamingCaptureMode = StreamingCaptureMode.Video,
                SharingMode = MediaCaptureSharingMode.SharedReadOnly,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu
            });
            cancellationToken.ThrowIfCancellationRequested();
            MediaFrameSource? source = null;
            foreach (var frameSource in capture.FrameSources.Values)
            {
                if (frameSource.Info.SourceKind != MediaFrameSourceKind.Color)
                    continue;
                if (source is null ||
                    frameSource.Info.MediaStreamType == MediaStreamType.VideoPreview)
                    source = frameSource;
                if (source.Info.MediaStreamType == MediaStreamType.VideoPreview)
                    break;
            }
            if (source is null)
                throw new InvalidOperationException("No color camera stream is available.");
            reader = await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            reader.FrameArrived += OnFrame;
            var start = await reader.StartAsync();
            if (start != MediaFrameReaderStartStatus.Success)
                throw new InvalidOperationException($"Could not start camera frame reader: {start}.");
            void ConfigurePreview()
            {
                cancellationToken.ThrowIfCancellationRequested();
                view = Preview ?? throw new InvalidOperationException("Camera preview is unavailable.");
                player = new MediaPlayer { RealTimePlayback = true, AutoPlay = false,
                    Source = MediaSource.CreateFromMediaFrameSource(source) };
                player.MediaFailed += OnPlayerFailure;
                view.SetMediaPlayer(player);
                player.Play();
            }

            await MainThread.InvokeOnMainThreadAsync(ConfigurePreview);
            await finished.Task;
        }
        finally
        {
            if (reader is not null)
            {
                reader.FrameArrived -= OnFrame;
                await reader.StopAsync();
            }
            Task? processing;
            lock (gate) processing = pending;
            if (processing is not null)
                await processing;
            void ClearPreview()
            {
                if (player is not null)
                {
                    player.MediaFailed -= OnPlayerFailure;
                    player.Pause();
                    view?.SetMediaPlayer(null);
                    player.Dispose();
                }
            }

            await MainThread.InvokeOnMainThreadAsync(ClearPreview);
            reader?.Dispose();
            capture.Failed -= OnFailure;
        }
    }

    private static LiveFrameProcessor CreateProcessor()
    {
        return new LiveFrameProcessor();
    }
}
