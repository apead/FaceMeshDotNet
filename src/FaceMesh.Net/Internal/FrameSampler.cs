using System.Runtime.CompilerServices;

namespace FaceMesh.Internal;

internal readonly record struct PixelRoi(float CenterX, float CenterY, float Size, float Rotation);

internal static class FrameSampler
{

    public static void WarpToTensor(in ImageFrame frame, PixelRoi roi, int size, Span<float> dst,
        float scale, float offset, bool zeroBorder)
    {
        float c = MathF.Cos(roi.Rotation), s = MathF.Sin(roi.Rotation);
        float k = roi.Size / size;
        float a00 = c * k, a01 = -s * k, a10 = s * k, a11 = c * k;
        float half = size / 2f;
        int o = 0;
        for (int i = 0; i < size; i++)
        {
            float di = i - half;
            float rowX = roi.CenterX + a01 * di;
            float rowY = roi.CenterY + a11 * di;
            for (int j = 0; j < size; j++)
            {
                float dj = j - half;
                float ux = rowX + a00 * dj;
                float uy = rowY + a10 * dj;
                SampleUpright(frame, ux, uy, zeroBorder, out float r, out float g, out float b);
                dst[o++] = r * scale + offset;
                dst[o++] = g * scale + offset;
                dst[o++] = b * scale + offset;
            }
        }
    }

    public static void SampleUpright(in ImageFrame frame, float ux, float uy, bool zeroBorder,
        out float r, out float g, out float b)
    {

        float cx = ux + 0.5f, cy = uy + 0.5f;
        float sx, sy;
        switch (frame.Rotation)
        {
            case ImageRotation.Clockwise90: sx = cy; sy = frame.Height - cx; break;
            case ImageRotation.Clockwise180: sx = frame.Width - cx; sy = frame.Height - cy; break;
            case ImageRotation.Clockwise270: sx = frame.Width - cy; sy = cx; break;
            default: sx = cx; sy = cy; break;
        }
        sx -= 0.5f;
        sy -= 0.5f;

        int x0 = (int)MathF.Floor(sx), y0 = (int)MathF.Floor(sy);
        float fx = sx - x0, fy = sy - y0;
        Tap(frame, x0, y0, zeroBorder, out float r00, out float g00, out float b00);
        Tap(frame, x0 + 1, y0, zeroBorder, out float r10, out float g10, out float b10);
        Tap(frame, x0, y0 + 1, zeroBorder, out float r01, out float g01, out float b01);
        Tap(frame, x0 + 1, y0 + 1, zeroBorder, out float r11, out float g11, out float b11);
        float w00 = (1 - fx) * (1 - fy), w10 = fx * (1 - fy), w01 = (1 - fx) * fy, w11 = fx * fy;
        r = r00 * w00 + r10 * w10 + r01 * w01 + r11 * w11;
        g = g00 * w00 + g10 * w10 + g01 * w01 + g11 * w11;
        b = b00 * w00 + b10 * w10 + b01 * w01 + b11 * w11;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Tap(in ImageFrame frame, int x, int y, bool zeroBorder, out float r, out float g, out float b)
    {
        if ((uint)x >= (uint)frame.Width || (uint)y >= (uint)frame.Height)
        {
            if (zeroBorder) { r = g = b = 0; return; }
            x = Math.Clamp(x, 0, frame.Width - 1);
            y = Math.Clamp(y, 0, frame.Height - 1);
        }
        ReadPixel(frame, x, y, out r, out g, out b);
    }

    public static void ReadPixel(in ImageFrame frame, int x, int y, out float r, out float g, out float b)
    {
        var p = frame.Plane0;
        switch (frame.Format)
        {
            case PixelFormat.Rgb24:
            {
                int i = y * frame.RowStride + x * 3;
                r = p[i]; g = p[i + 1]; b = p[i + 2];
                return;
            }
            case PixelFormat.Bgr24:
            {
                int i = y * frame.RowStride + x * 3;
                b = p[i]; g = p[i + 1]; r = p[i + 2];
                return;
            }
            case PixelFormat.Rgba32:
            {
                int i = y * frame.RowStride + x * 4;
                r = p[i]; g = p[i + 1]; b = p[i + 2];
                return;
            }
            case PixelFormat.Bgra32:
            {
                int i = y * frame.RowStride + x * 4;
                b = p[i]; g = p[i + 1]; r = p[i + 2];
                return;
            }
            case PixelFormat.Gray8:
                r = g = b = p[y * frame.RowStride + x];
                return;
            default:
            {
                float yv = p[y * frame.RowStride + x];
                int ci = (y >> 1) * frame.ChromaRowStride + (x >> 1) * frame.ChromaPixelStride;
                float u = frame.PlaneU[ci] - 128f, v = frame.PlaneV[ci] - 128f;
                if (frame.YuvRange == YuvRange.Limited)
                {

                    yv = 1.164383f * (yv - 16f);
                    r = yv + 1.596027f * v;
                    g = yv - 0.391762f * u - 0.812968f * v;
                    b = yv + 2.017232f * u;
                }
                else
                {

                    r = yv + 1.402f * v;
                    g = yv - 0.344136f * u - 0.714136f * v;
                    b = yv + 1.772f * u;
                }
                r = Math.Clamp(r, 0f, 255f);
                g = Math.Clamp(g, 0f, 255f);
                b = Math.Clamp(b, 0f, 255f);
                return;
            }
        }
    }
}
