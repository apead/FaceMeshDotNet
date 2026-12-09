using System.Diagnostics;
using FaceMesh.Internal;

namespace FaceMesh;

public sealed class FaceLandmarker : IDisposable
{
    private readonly FaceLandmarkerOptions _options;
    private readonly FaceDetector _detector;
    private readonly LandmarkModel _landmarks;
    private readonly BlendshapeModel? _blendshapes;
    private readonly HeadPoseEstimator? _pose;
    private readonly List<PixelRoi> _tracked = [];
    private readonly List<LandmarkSmoother> _smoothers = [];
    private long _lastTimestampMs = long.MinValue;
    private bool _disposed;

    private FaceLandmarker(FaceLandmarkerOptions options)
    {
        options.Validate();
        _options = options;
        _detector = new FaceDetector(ModelLoader.CreateSession(
            ModelLoader.ReadModel(ModelLoader.Detector, options.ModelDirectory), options, out var active));
        ActiveExecutionProvider = active;
        _landmarks = new LandmarkModel(ModelLoader.CreateSession(
            ModelLoader.ReadModel(ModelLoader.Landmarks, options.ModelDirectory), options, out _));
        if (options.OutputBlendshapes)
            _blendshapes = new BlendshapeModel(ModelLoader.CreateSession(
                ModelLoader.ReadModel(ModelLoader.BlendshapeModel, options.ModelDirectory), options, out _));
        if (options.OutputFacialTransformationMatrix)
            _pose = new HeadPoseEstimator(ModelLoader.ReadEmbedded(ModelLoader.Geometry), options.CameraVerticalFovDegrees);
    }

    public static FaceLandmarker Create(FaceLandmarkerOptions? options = null)
    {
        return new FaceLandmarker(options ?? new FaceLandmarkerOptions());
    }

    public ExecutionProvider ActiveExecutionProvider { get; }

    public FaceLandmarkerResult Detect(in ImageFrame frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Process(frame, 0, track: false);
    }

    public FaceLandmarkerResult DetectForVideo(in ImageFrame frame, long timestampMs)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (timestampMs <= _lastTimestampMs)
            throw new ArgumentException($"Timestamps must increase: got {timestampMs} after {_lastTimestampMs}.", nameof(timestampMs));
        _lastTimestampMs = timestampMs;
        return Process(frame, timestampMs, track: true);
    }

    public void Reset()
    {
        _tracked.Clear();
        _smoothers.Clear();
        _lastTimestampMs = long.MinValue;
    }

    private FaceLandmarkerResult Process(in ImageFrame frame, long timestampMs, bool track)
    {
        long t0 = Stopwatch.GetTimestamp();
        int w = frame.UprightWidth, h = frame.UprightHeight;
        double detMs = 0, lmMs = 0, bsMs = 0;
        bool ranDetector = false;

        var found = new List<(Landmark[] Lm, float Presence, PixelRoi Roi, bool Tracked)>();

        if (track)
        {
            long t = Stopwatch.GetTimestamp();
            foreach (var roi in _tracked)
            {
                var lm = _landmarks.Run(frame, roi, out float presence);
                if (presence >= _options.MinTrackingConfidence) found.Add((lm, presence, roi, true));
            }
            lmMs += Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        }

        if (found.Count < _options.NumFaces)
        {
            long t = Stopwatch.GetTimestamp();
            var detections = _detector.Detect(frame, _options.MinDetectionConfidence);
            detMs = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            ranDetector = true;

            t = Stopwatch.GetTimestamp();
            foreach (var d in detections)
            {
                if (found.Count >= _options.NumFaces) break;
                var roi = FaceDetector.RoiFromDetection(d);
                bool overlaps = false;
                foreach (var face in found)
                {
                    if (Overlaps(face.Roi, roi))
                    {
                        overlaps = true;
                        break;
                    }
                }
                if (overlaps) continue;
                var lm = _landmarks.Run(frame, roi, out float presence);
                if (presence >= _options.MinFacePresenceConfidence) found.Add((lm, presence, roi, false));
            }
            lmMs += Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        }

        found.Sort(CompareFacesByPresence);
        if (found.Count > _options.NumFaces) found.RemoveRange(_options.NumFaces, found.Count - _options.NumFaces);

        if (track)
        {
            _tracked.Clear();
            while (_smoothers.Count < found.Count) _smoothers.Add(new LandmarkSmoother());
            for (int i = found.Count; i < _smoothers.Count; i++) _smoothers[i].Reset();
        }
        var faces = new List<Face>(found.Count);
        for (int i = 0; i < found.Count; i++)
        {
            var (lm, presence, roi, tracked) = found[i];
            Blendshapes? bs = null;
            float[]? matrix = null;
            HeadPose? pose = null;
            if (_blendshapes is not null)
            {
                long t = Stopwatch.GetTimestamp();
                bs = _blendshapes.Run(lm, w, h);
                bsMs += Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            }
            if (_pose is not null)
            {
                matrix = _pose.Estimate(lm, w, h);
                pose = HeadPoseEstimator.ToHeadPose(matrix);
            }
            var output = lm;
            if (track)
            {
                var next = LandmarkModel.RoiFromLandmarks(lm, w, h);
                _tracked.Add(next);
                if (_options.SmoothLandmarks) output = _smoothers[i].Apply(lm, timestampMs, next.Size / 1.5f, w, h);
            }
            var rect = new NormalizedRect(roi.CenterX / w, roi.CenterY / h, roi.Size / w, roi.Size / h, roi.Rotation);
            faces.Add(new Face(output, presence, rect, bs, matrix, pose, tracked));
        }

        var timings = new FaceLandmarkerTimings(detMs, lmMs, bsMs, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        return new FaceLandmarkerResult(faces, w, h, timestampMs, ranDetector, timings);
    }

    private static bool Overlaps(PixelRoi a, PixelRoi b)
    {
        float dx = a.CenterX - b.CenterX, dy = a.CenterY - b.CenterY;
        float r = Math.Min(a.Size, b.Size) * 0.25f;
        return dx * dx + dy * dy < r * r;
    }

    private static int CompareFacesByPresence(
        (Landmark[] Lm, float Presence, PixelRoi Roi, bool Tracked) left,
        (Landmark[] Lm, float Presence, PixelRoi Roi, bool Tracked) right)
    {
        return right.Presence.CompareTo(left.Presence);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _detector.Dispose();
        _landmarks.Dispose();
        _blendshapes?.Dispose();
    }
}
