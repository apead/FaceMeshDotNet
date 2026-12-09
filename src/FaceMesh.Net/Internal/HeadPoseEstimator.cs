using System.Numerics;
using System.Text.Json;

namespace FaceMesh.Internal;

internal sealed class HeadPoseEstimator
{
    private const int MeshSize = 468;
    private const double Near = 1.0;

    private readonly double[] _canonical;
    private readonly int[] _ids;
    private readonly double[] _weights;
    private readonly double _fovDegrees;

    public HeadPoseEstimator(byte[] geometryJson, double verticalFovDegrees)
    {
        using var doc = JsonDocument.Parse(geometryJson);
        var vertices = doc.RootElement.GetProperty("vertices");
        if (vertices.GetArrayLength() != MeshSize) throw new InvalidDataException("Canonical face mesh must have 468 vertices.");
        _canonical = new double[3 * MeshSize];
        int i = 0;
        foreach (var v in vertices.EnumerateArray())
        {
            _canonical[i] = v[0].GetDouble();
            _canonical[MeshSize + i] = v[1].GetDouble();
            _canonical[2 * MeshSize + i] = v[2].GetDouble();
            i++;
        }
        var ids = new List<int>();
        var weights = new List<double>();
        foreach (var b in doc.RootElement.GetProperty("procrustes").EnumerateArray())
        {
            double w = b[1].GetDouble();
            if (w <= 0) continue;
            ids.Add(b[0].GetInt32());
            weights.Add(w);
        }
        _ids = ids.ToArray();
        _weights = weights.ToArray();
        _fovDegrees = verticalFovDegrees;
    }

    public float[] Estimate(ReadOnlySpan<Landmark> landmarks, int width, int height)
    {
        double hNear = 2 * Near * Math.Tan(0.5 * _fovDegrees * Math.PI / 180);
        double wNear = width * hNear / height;
        double left = -0.5 * wNear, bottom = -0.5 * hNear;

        int n = _ids.Length;
        var sx = new double[n];
        var sy = new double[n];
        var sz = new double[n];
        double depthSum = 0;
        for (int i = 0; i < MeshSize; i++) depthSum += landmarks[i].Z * wNear;
        double depthOffset = depthSum / MeshSize;
        for (int k = 0; k < n; k++)
        {
            var p = landmarks[_ids[k]];
            sx[k] = p.X * wNear + left;
            sy[k] = (1 - p.Y) * hNear + bottom;
            sz[k] = p.Z * wNear;
        }

        var tmp = new double[3 * n];

        for (int k = 0; k < n; k++) { tmp[k] = sx[k]; tmp[n + k] = sy[k]; tmp[2 * n + k] = -sz[k]; }
        double s1 = ScaleOf(Solve(tmp));

        Unproject(sx, sy, sz, depthOffset, s1, tmp);
        double s2 = ScaleOf(Solve(tmp));

        Unproject(sx, sy, sz, depthOffset, s1 * s2, tmp);
        var m = Solve(tmp);

        var result = new float[16];
        for (int i = 0; i < 16; i++) result[i] = (float)m[i];
        return result;
    }

    public static HeadPose ToHeadPose(ReadOnlySpan<float> m)
    {

        double scale = Math.Sqrt(m[0] * m[0] + m[4] * m[4] + m[8] * m[8]);

        double r02 = m[2] / scale, r10 = m[4] / scale, r11 = m[5] / scale, r12 = m[6] / scale, r22 = m[10] / scale;
        double pitch = Math.Asin(Math.Clamp(-r12, -1, 1));
        double yaw = Math.Atan2(r02, r22);
        double roll = Math.Atan2(r10, r11);
        const double toDeg = 180 / Math.PI;
        return new HeadPose((float)(pitch * toDeg), (float)(yaw * toDeg), (float)(roll * toDeg),
            new Vector3(m[3], m[7], m[11]));
    }

    private void Unproject(double[] sx, double[] sy, double[] sz, double depthOffset, double scale, double[] dst)
    {
        int n = sx.Length;
        for (int k = 0; k < n; k++)
        {
            double z = (sz[k] - depthOffset + Near) / scale;
            dst[k] = sx[k] * z / Near;
            dst[n + k] = sy[k] * z / Near;
            dst[2 * n + k] = -z;
        }
    }

    private static double ScaleOf(double[] m)
    {
        return Math.Sqrt(m[0] * m[0] + m[4] * m[4] + m[8] * m[8]);
    }

    private double[] Solve(double[] target)
    {
        int n = _ids.Length;
        Span<double> sw = stackalloc double[n];
        double total = 0;
        for (int k = 0; k < n; k++) { sw[k] = Math.Sqrt(_weights[k]); total += _weights[k]; }

        var ws = new double[3 * n];
        var wt = new double[3 * n];
        Span<double> com = stackalloc double[3];
        for (int a = 0; a < 3; a++)
            for (int k = 0; k < n; k++)
            {
                double src = _canonical[a * MeshSize + _ids[k]];
                ws[a * n + k] = src * sw[k];
                wt[a * n + k] = target[a * n + k] * sw[k];
                com[a] += src * _weights[k];
            }
        for (int a = 0; a < 3; a++) com[a] /= total;
        var cws = new double[3 * n];
        for (int a = 0; a < 3; a++)
            for (int k = 0; k < n; k++)
                cws[a * n + k] = ws[a * n + k] - com[a] * sw[k];

        Span<double> S = stackalloc double[9];
        for (int a = 0; a < 3; a++)
            for (int b = 0; b < 3; b++)
            {
                double sum = 0;
                for (int k = 0; k < n; k++) sum += cws[a * n + k] * wt[b * n + k];
                S[3 * a + b] = sum;
            }
        var rot = OptimalRotation(S);

        double num = 0, den = 0;
        for (int k = 0; k < n; k++)
            for (int a = 0; a < 3; a++)
            {
                double rc = rot[3 * a] * cws[k] + rot[3 * a + 1] * cws[n + k] + rot[3 * a + 2] * cws[2 * n + k];
                num += rc * wt[a * n + k];
                den += cws[a * n + k] * ws[a * n + k];
            }
        double scale = num / den;

        var m = new double[16];
        for (int a = 0; a < 3; a++)
        {
            double t = 0;
            for (int k = 0; k < n; k++)
            {
                double rs = scale * (rot[3 * a] * ws[k] + rot[3 * a + 1] * ws[n + k] + rot[3 * a + 2] * ws[2 * n + k]);
                t += (wt[a * n + k] - rs) * sw[k];
            }
            m[4 * a] = scale * rot[3 * a];
            m[4 * a + 1] = scale * rot[3 * a + 1];
            m[4 * a + 2] = scale * rot[3 * a + 2];
            m[4 * a + 3] = t / total;
        }
        m[15] = 1;
        return m;
    }

    internal static double[] OptimalRotation(ReadOnlySpan<double> S)
    {
        double sxx = S[0], sxy = S[1], sxz = S[2], syx = S[3], syy = S[4], syz = S[5], szx = S[6], szy = S[7], szz = S[8];
        var N = new double[16]
        {
            sxx + syy + szz, syz - szy,        szx - sxz,        sxy - syx,
            syz - szy,       sxx - syy - szz,  sxy + syx,        szx + sxz,
            szx - sxz,       sxy + syx,       -sxx + syy - szz,  syz + szy,
            sxy - syx,       szx + sxz,        syz + szy,       -sxx - syy + szz,
        };
        var q = LargestEigenvector4(N);
        double w = q[0], x = q[1], y = q[2], z = q[3];
        return
        [
            w * w + x * x - y * y - z * z, 2 * (x * y - w * z),           2 * (x * z + w * y),
            2 * (y * x + w * z),           w * w - x * x + y * y - z * z, 2 * (y * z - w * x),
            2 * (z * x - w * y),           2 * (z * y + w * x),           w * w - x * x - y * y + z * z,
        ];
    }

    private static double[] LargestEigenvector4(double[] a)
    {
        var v = new double[16];
        for (int i = 0; i < 4; i++) v[5 * i] = 1;
        for (int sweep = 0; sweep < 50; sweep++)
        {
            double off = 0;
            for (int p = 0; p < 4; p++)
                for (int q = p + 1; q < 4; q++)
                    off += a[4 * p + q] * a[4 * p + q];
            if (off < 1e-30) break;
            for (int p = 0; p < 4; p++)
                for (int q = p + 1; q < 4; q++)
                {
                    double apq = a[4 * p + q];
                    if (Math.Abs(apq) < 1e-300) continue;
                    double theta = (a[4 * q + q] - a[4 * p + p]) / (2 * apq);
                    double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                    if (theta == 0) t = 1;
                    double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                    for (int k = 0; k < 4; k++)
                    {
                        double akp = a[4 * k + p], akq = a[4 * k + q];
                        a[4 * k + p] = c * akp - s * akq;
                        a[4 * k + q] = s * akp + c * akq;
                    }
                    for (int k = 0; k < 4; k++)
                    {
                        double apk = a[4 * p + k], aqk = a[4 * q + k];
                        a[4 * p + k] = c * apk - s * aqk;
                        a[4 * q + k] = s * apk + c * aqk;
                    }
                    for (int k = 0; k < 4; k++)
                    {
                        double vkp = v[4 * k + p], vkq = v[4 * k + q];
                        v[4 * k + p] = c * vkp - s * vkq;
                        v[4 * k + q] = s * vkp + c * vkq;
                    }
                }
        }
        int best = 0;
        for (int i = 1; i < 4; i++) if (a[5 * i] > a[5 * best]) best = i;
        return [v[best], v[4 + best], v[8 + best], v[12 + best]];
    }
}
