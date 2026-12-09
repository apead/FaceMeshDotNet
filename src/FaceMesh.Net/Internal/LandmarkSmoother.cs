namespace FaceMesh.Internal;

internal sealed class LandmarkSmoother
{
    private const double MinCutoff = 0.05, Beta = 80, DerivativeCutoff = 1.0;

    private double[]? _x, _dx;
    private long _lastMs;

    public void Reset()
    {
        _x = null;
    }

    public Landmark[] Apply(Landmark[] raw, long timestampMs, float faceSizePx, int width, int height)
    {
        int n = raw.Length * 3;
        if (_x is null || _x.Length != n || timestampMs <= _lastMs)
        {
            _x = new double[n];
            _dx = new double[n];
            for (int i = 0; i < raw.Length; i++)
            {
                _x[3 * i] = raw[i].X * width;
                _x[3 * i + 1] = raw[i].Y * height;
                _x[3 * i + 2] = raw[i].Z * width;
            }
            _lastMs = timestampMs;
            return raw;
        }

        double dt = (timestampMs - _lastMs) / 1000.0;
        _lastMs = timestampMs;
        double norm = Math.Max(faceSizePx, 1);
        var result = new Landmark[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            double x = Filter(3 * i, raw[i].X * width, dt, norm);
            double y = Filter(3 * i + 1, raw[i].Y * height, dt, norm);
            double z = Filter(3 * i + 2, raw[i].Z * width, dt, norm);
            result[i] = new Landmark((float)(x / width), (float)(y / height), (float)(z / width));
        }
        return result;
    }

    private double Filter(int i, double value, double dt, double norm)
    {
        double prev = _x![i];
        double dx = (value - prev) / norm / dt;
        double edx = _dx![i] + Alpha(DerivativeCutoff, dt) * (dx - _dx[i]);
        _dx[i] = edx;
        double cutoff = MinCutoff + Beta * Math.Abs(edx);
        double x = prev + Alpha(cutoff, dt) * (value - prev);
        _x[i] = x;
        return x;
    }

    private static double Alpha(double cutoff, double dt)
    {
        double tau = 1 / (2 * Math.PI * cutoff);
        return 1 / (1 + tau / dt);
    }
}
