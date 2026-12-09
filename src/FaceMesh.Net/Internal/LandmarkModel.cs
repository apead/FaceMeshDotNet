using Microsoft.ML.OnnxRuntime;

namespace FaceMesh.Internal;

internal sealed class LandmarkModel : IDisposable
{
    public const int InputSize = 256;
    public const int NumLandmarks = 478;

    private readonly InferenceSession _session;
    private readonly RunOptions _run = new();
    private readonly float[] _input = new float[InputSize * InputSize * 3];
    private readonly string _inputName;
    private readonly string[] _outputNames = ["Identity", "Identity_1"];

    public LandmarkModel(InferenceSession session)
    {
        _session = session;
        _inputName = session.InputNames[0];
    }

    public Landmark[] Run(in ImageFrame frame, PixelRoi roi, out float presence)
    {
        FrameSampler.WarpToTensor(frame, roi, InputSize, _input, 1f / 255f, 0f, zeroBorder: false);
        using var input = OrtValue.CreateTensorValueFromMemory(_input, [1, InputSize, InputSize, 3]);
        using var outputs = _session.Run(_run, [_inputName], [input], _outputNames);
        var raw = outputs[0].GetTensorDataAsSpan<float>();
        presence = 1f / (1f + MathF.Exp(-outputs[1].GetTensorDataAsSpan<float>()[0]));

        int w = frame.UprightWidth, h = frame.UprightHeight;
        float c = MathF.Cos(roi.Rotation), s = MathF.Sin(roi.Rotation);

        float zScale = roi.Size * (c * c / w + s * s / h);
        var result = new Landmark[NumLandmarks];
        for (int i = 0; i < NumLandmarks; i++)
        {
            float x = raw[3 * i] / InputSize - 0.5f;
            float y = raw[3 * i + 1] / InputSize - 0.5f;
            float z = raw[3 * i + 2] / InputSize;
            result[i] = new Landmark(
                ((c * x - s * y) * roi.Size + roi.CenterX) / w,
                ((s * x + c * y) * roi.Size + roi.CenterY) / h,
                z * zScale);
        }
        return result;
    }

    public static PixelRoi RoiFromLandmarks(ReadOnlySpan<Landmark> lm, int width, int height)
    {
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var p in lm)
        {
            float x = p.X * width, y = p.Y * height;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        float rotation = FaceDetector.RotationFrom(lm[33].X * width, lm[33].Y * height, lm[263].X * width, lm[263].Y * height);
        return new PixelRoi((minX + maxX) / 2, (minY + maxY) / 2, Math.Max(maxX - minX, maxY - minY) * 1.5f, rotation);
    }

    public void Dispose() { _session.Dispose(); _run.Dispose(); }
}

internal sealed class BlendshapeModel : IDisposable
{

    internal static readonly int[] Subset =
    [
        0, 1, 4, 5, 6, 7, 8, 10, 13, 14, 17, 21, 33, 37, 39, 40, 46, 52, 53, 54, 55, 58, 61, 63, 65, 66, 67, 70,
        78, 80, 81, 82, 84, 87, 88, 91, 93, 95, 103, 105, 107, 109, 127, 132, 133, 136, 144, 145, 146, 148, 149,
        150, 152, 153, 154, 155, 157, 158, 159, 160, 161, 162, 163, 168, 172, 173, 176, 178, 181, 185, 191, 195,
        197, 234, 246, 249, 251, 263, 267, 269, 270, 276, 282, 283, 284, 285, 288, 291, 293, 295, 296, 297, 300,
        308, 310, 311, 312, 314, 317, 318, 321, 323, 324, 332, 334, 336, 338, 356, 361, 362, 365, 373, 374, 375,
        377, 378, 379, 380, 381, 382, 384, 385, 386, 387, 388, 389, 390, 397, 398, 400, 402, 405, 409, 415, 454,
        466, 468, 469, 470, 471, 472, 473, 474, 475, 476, 477,
    ];

    private readonly InferenceSession _session;
    private readonly RunOptions _run = new();
    private readonly float[] _input = new float[146 * 2];
    private readonly string _inputName;
    private readonly string[] _outputNames;

    public BlendshapeModel(InferenceSession session)
    {
        _session = session;
        _inputName = session.InputNames[0];
        _outputNames = [session.OutputNames[0]];
    }

    public Blendshapes Run(ReadOnlySpan<Landmark> landmarks, int width, int height)
    {
        for (int i = 0; i < Subset.Length; i++)
        {
            var p = landmarks[Subset[i]];
            _input[2 * i] = p.X * width;
            _input[2 * i + 1] = p.Y * height;
        }
        using var input = OrtValue.CreateTensorValueFromMemory(_input, [1, Subset.Length, 2]);
        using var outputs = _session.Run(_run, [_inputName], [input], _outputNames);
        return new Blendshapes(outputs[0].GetTensorDataAsSpan<float>().ToArray());
    }

    public void Dispose() { _session.Dispose(); _run.Dispose(); }
}
