using Microsoft.ML.OnnxRuntime;

namespace FaceMesh;

public enum ExecutionProvider
{

    Cpu,

    Xnnpack,

    CoreMl,

    Nnapi,
}

public sealed class FaceLandmarkerOptions
{

    public int NumFaces { get; set; } = 1;

    public float MinDetectionConfidence { get; set; } = 0.5f;

    public float MinFacePresenceConfidence { get; set; } = 0.5f;

    public float MinTrackingConfidence { get; set; } = 0.5f;

    public bool OutputBlendshapes { get; set; } = true;

    public bool OutputFacialTransformationMatrix { get; set; } = true;

    public float CameraVerticalFovDegrees { get; set; } = 63f;

    public bool SmoothLandmarks { get; set; }

    public ExecutionProvider ExecutionProvider { get; set; } = ExecutionProvider.Cpu;

    public int IntraOpNumThreads { get; set; } = 2;

    public string? ModelDirectory { get; set; }

    public Action<SessionOptions>? ConfigureSession { get; set; }

    internal void Validate()
    {
        if (NumFaces < 1) throw new ArgumentOutOfRangeException(nameof(NumFaces));
        foreach (var (name, v) in new[] {
            (nameof(MinDetectionConfidence), MinDetectionConfidence),
            (nameof(MinFacePresenceConfidence), MinFacePresenceConfidence),
            (nameof(MinTrackingConfidence), MinTrackingConfidence) })
            if (v is < 0 or > 1) throw new ArgumentOutOfRangeException(name, "Must be between 0 and 1.");
        if (CameraVerticalFovDegrees is <= 0 or >= 180) throw new ArgumentOutOfRangeException(nameof(CameraVerticalFovDegrees));
        if (IntraOpNumThreads < 0) throw new ArgumentOutOfRangeException(nameof(IntraOpNumThreads));
    }
}
