using Microsoft.ML.OnnxRuntime;

namespace FaceMesh.Internal;

internal readonly record struct Detection(float Score, float CenterX, float CenterY, float Width, float Height, float[] Keypoints);

internal sealed class FaceDetector : IDisposable
{
    public const int InputSize = 128;
    private const int NumAnchors = 896;
    private const int NumCoords = 16;
    private const float NmsIouThreshold = 0.3f;

    private static readonly float[] AnchorCenters = BuildAnchors();

    private readonly InferenceSession _session;
    private readonly RunOptions _run = new();
    private readonly float[] _input = new float[InputSize * InputSize * 3];
    private readonly string _inputName;
    private readonly string[] _outputNames = ["regressors", "classificators"];

    public FaceDetector(InferenceSession session)
    {
        _session = session;
        _inputName = session.InputNames[0];
    }

    public List<Detection> Detect(in ImageFrame frame, float minScore)
    {
        int w = frame.UprightWidth, h = frame.UprightHeight;
        float side = Math.Max(w, h);

        var roi = new PixelRoi(w / 2f, h / 2f, side, 0f);
        FrameSampler.WarpToTensor(frame, roi, InputSize, _input, 1f / 127.5f, -1f, zeroBorder: true);

        using var input = OrtValue.CreateTensorValueFromMemory(_input, [1, InputSize, InputSize, 3]);
        using var outputs = _session.Run(_run, [_inputName], [input], _outputNames);
        var reg = outputs[0].GetTensorDataAsSpan<float>();
        var cls = outputs[1].GetTensorDataAsSpan<float>();

        var candidates = new List<(float Score, float[] Box)>();
        for (int a = 0; a < NumAnchors; a++)
        {
            float score = Sigmoid(Math.Clamp(cls[a], -100f, 100f));
            if (score < minScore) continue;
            float ax = AnchorCenters[2 * a], ay = AnchorCenters[2 * a + 1];
            var d = new float[NumCoords];
            var r = reg.Slice(a * NumCoords, NumCoords);
            for (int k = 0; k < NumCoords; k++) d[k] = r[k] / InputSize;
            d[0] += ax; d[1] += ay;
            for (int k = 4; k < NumCoords; k += 2) { d[k] += ax; d[k + 1] += ay; }
            candidates.Add((score, d));
        }

        var results = new List<Detection>();
        candidates.Sort(CompareCandidatesByScore);
        while (candidates.Count > 0)
        {
            var best = candidates[0];
            float wsum = 0, x0 = 0, y0 = 0, x1 = 0, y1 = 0;
            var kps = new float[12];
            for (int i = candidates.Count - 1; i >= 0; i--)
            {
                var c = candidates[i];
                if (i != 0 && Iou(best.Box, c.Box) <= NmsIouThreshold) continue;
                float s = c.Score;
                wsum += s;
                x0 += (c.Box[0] - c.Box[2] / 2) * s;
                y0 += (c.Box[1] - c.Box[3] / 2) * s;
                x1 += (c.Box[0] + c.Box[2] / 2) * s;
                y1 += (c.Box[1] + c.Box[3] / 2) * s;
                for (int k = 0; k < 12; k++) kps[k] += c.Box[4 + k] * s;
                candidates.RemoveAt(i);
            }
            x0 /= wsum; y0 /= wsum; x1 /= wsum; y1 /= wsum;

            for (int k = 0; k < 12; k += 2)
            {
                kps[k] = (kps[k] / wsum - 0.5f) * side + w / 2f;
                kps[k + 1] = (kps[k + 1] / wsum - 0.5f) * side + h / 2f;
            }
            float centerX = (((x0 + x1) / 2) - 0.5f) * side + w / 2f;
            float centerY = (((y0 + y1) / 2) - 0.5f) * side + h / 2f;
            results.Add(new Detection(best.Score, centerX, centerY,
                (x1 - x0) * side, (y1 - y0) * side, kps));
        }
        return results;
    }

    public static PixelRoi RoiFromDetection(in Detection d)
    {
        float rotation = RotationFrom(d.Keypoints[0], d.Keypoints[1], d.Keypoints[2], d.Keypoints[3]);
        return new PixelRoi(d.CenterX, d.CenterY, Math.Max(d.Width, d.Height) * 1.5f, rotation);
    }

    public static float RotationFrom(float x0, float y0, float x1, float y1)
    {
        float angle = -MathF.Atan2(-(y1 - y0), x1 - x0);
        return angle - 2 * MathF.PI * MathF.Floor((angle + MathF.PI) / (2 * MathF.PI));
    }

    private static float Iou(float[] a, float[] b)
    {
        float ax0 = a[0] - a[2] / 2, ay0 = a[1] - a[3] / 2, ax1 = a[0] + a[2] / 2, ay1 = a[1] + a[3] / 2;
        float bx0 = b[0] - b[2] / 2, by0 = b[1] - b[3] / 2, bx1 = b[0] + b[2] / 2, by1 = b[1] + b[3] / 2;
        float iw = Math.Max(0, Math.Min(ax1, bx1) - Math.Max(ax0, bx0));
        float ih = Math.Max(0, Math.Min(ay1, by1) - Math.Max(ay0, by0));
        float inter = iw * ih;
        float union = (ax1 - ax0) * (ay1 - ay0) + (bx1 - bx0) * (by1 - by0) - inter;
        return union <= 0 ? 0 : inter / union;
    }

    private static int CompareCandidatesByScore((float Score, float[] Box) left, (float Score, float[] Box) right)
    {
        return right.Score.CompareTo(left.Score);
    }

    private static float Sigmoid(float x)
    {
        return 1f / (1f + MathF.Exp(-x));
    }

    private static float[] BuildAnchors()
    {
        int[] strides = [8, 16, 16, 16];
        var centers = new List<float>(NumAnchors * 2);
        int layer = 0;
        while (layer < strides.Length)
        {
            int stride = strides[layer], perCell = 0;
            while (layer < strides.Length && strides[layer] == stride) { perCell += 2; layer++; }
            int fm = (int)Math.Ceiling(InputSize / (double)stride);
            for (int y = 0; y < fm; y++)
                for (int x = 0; x < fm; x++)
                    for (int n = 0; n < perCell; n++)
                    {
                        centers.Add((x + 0.5f) / fm);
                        centers.Add((y + 0.5f) / fm);
                    }
        }
        if (centers.Count != NumAnchors * 2) throw new InvalidOperationException("Anchor count mismatch.");
        return centers.ToArray();
    }

    public void Dispose() { _session.Dispose(); _run.Dispose(); }
}
