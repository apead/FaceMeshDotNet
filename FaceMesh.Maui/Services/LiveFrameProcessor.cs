namespace FaceMesh.Maui.Services;

public sealed class LiveFrameProcessor : IDisposable
{
    private readonly FaceLandmarker _landmarker = FaceLandmarker.Create(new FaceLandmarkerOptions
    {
        SmoothLandmarks = true
    });
    private long _lastTimestamp = -1;

    public WebcamFrame Process(ReadOnlySpan<byte> pixels, int width, int height, PixelFormat format, int stride,
        ImageRotation rotation, long timestamp)
    {
        timestamp = Math.Max(timestamp, _lastTimestamp + 1);
        _lastTimestamp = timestamp;
        var result = _landmarker.DetectForVideo(new ImageFrame(pixels, width, height, format, stride, rotation), timestamp);
        var face = result.Faces.FirstOrDefault();
        string status;
        if (face is null)
            status = "Camera running. No face detected.";
        else
            status = $"Camera running. {face.Landmarks.Count} landmarks. Inference: {result.Timings.Total:F0} ms.";
        return new WebcamFrame(status, face?.Landmarks, false, result.ImageWidth, result.ImageHeight);
    }

    public void Dispose()
    {
        _landmarker.Dispose();
    }
}
