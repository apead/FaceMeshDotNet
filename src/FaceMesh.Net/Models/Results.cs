using System.Numerics;

namespace FaceMesh;

public readonly record struct Landmark(float X, float Y, float Z)
{

    public Vector3 ToPixels(int imageWidth, int imageHeight)
    {
        return new Vector3(X * imageWidth, Y * imageHeight, Z * imageWidth);
    }

    public Landmark Mirrored()
    {
        return new Landmark(1f - X, Y, Z);
    }
}

public readonly record struct NormalizedRect(float CenterX, float CenterY, float Width, float Height, float Rotation);

public readonly record struct HeadPose(float Pitch, float Yaw, float Roll, Vector3 Translation);

public readonly record struct FaceLandmarkerTimings(double Detection, double Landmarks, double Blendshapes, double Total);

public sealed class Face
{
    internal Face(Landmark[] landmarks, float presence, NormalizedRect roi, Blendshapes? blendshapes,
        float[]? transform, HeadPose? pose, bool fromTracking)
    {
        Landmarks = landmarks;
        PresenceScore = presence;
        Roi = roi;
        Blendshapes = blendshapes;
        TransformationMatrix = transform;
        HeadPose = pose;
        FromTracking = fromTracking;
    }

    public IReadOnlyList<Landmark> Landmarks { get; }

    public float PresenceScore { get; }

    public NormalizedRect Roi { get; }

    public Blendshapes? Blendshapes { get; }

    public IReadOnlyList<float>? TransformationMatrix { get; }

    public HeadPose? HeadPose { get; }

    public bool FromTracking { get; }
}

public sealed class FaceLandmarkerResult
{
    internal FaceLandmarkerResult(IReadOnlyList<Face> faces, int width, int height, long timestampMs,
        bool ranDetector, FaceLandmarkerTimings timings)
    {
        Faces = faces;
        ImageWidth = width;
        ImageHeight = height;
        TimestampMs = timestampMs;
        RanDetector = ranDetector;
        Timings = timings;
    }

    public IReadOnlyList<Face> Faces { get; }

    public int ImageWidth { get; }

    public int ImageHeight { get; }

    public long TimestampMs { get; }

    public bool RanDetector { get; }

    public FaceLandmarkerTimings Timings { get; }
}
