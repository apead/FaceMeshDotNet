using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace FaceMesh.Maui.Services;

public sealed record PhotoAnalysis(byte[] AnnotatedPng, string Summary);

public sealed class FaceMeshPhotoService
{
    private sealed record LocatedFace(Face Face, int X, int Y, int Width, int Height)
    {
        public float CenterX
        {
            get { return X + Face.Roi.CenterX * Width; }
        }

        public float CenterY
        {
            get { return Y + Face.Roi.CenterY * Height; }
        }

        public float Size
        {
            get { return Math.Max(Face.Roi.Width * Width, Face.Roi.Height * Height); }
        }
    }

    public PhotoAnalysis Analyze(byte[] photo)
    {
        using var data = SKData.CreateCopy(photo);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("This image format is not supported.");
        using var decoded = SKBitmap.Decode(codec) ?? throw new InvalidDataException("The image could not be decoded.");
        using var upright = MakeUpright(decoded, codec.EncodedOrigin);

        var pixels = new byte[checked(upright.RowBytes * upright.Height)];
        Marshal.Copy(upright.GetPixels(), pixels, 0, pixels.Length);
        using var landmarker = FaceLandmarker.Create(new FaceLandmarkerOptions { NumFaces = 10 });
        var clock = Stopwatch.StartNew();
        var faces = new List<LocatedFace>();

        void DetectRegion(int x, int y, int width, int height)
        {
            var frame = new ImageFrame(pixels.AsSpan(y * upright.RowBytes + x * 4),
                width, height, PixelFormat.Rgba32, upright.RowBytes);
            var result = landmarker.Detect(frame);
            foreach (var face in result.Faces)
            {
                var candidate = new LocatedFace(face, x, y, width, height);
                if (candidate.CenterX < x || candidate.CenterX >= x + width ||
                    candidate.CenterY < y || candidate.CenterY >= y + height)
                    continue;
                int duplicate = -1;
                for (int i = 0; i < faces.Count; i++)
                {
                    float dx = faces[i].CenterX - candidate.CenterX;
                    float dy = faces[i].CenterY - candidate.CenterY;
                    float radius = Math.Min(faces[i].Size, candidate.Size) * 0.35f;
                    if (dx * dx + dy * dy < radius * radius)
                    {
                        duplicate = i;
                        break;
                    }
                }
                if (duplicate < 0)
                    faces.Add(candidate);
                else if (candidate.Face.PresenceScore > faces[duplicate].Face.PresenceScore)
                    faces[duplicate] = candidate;
            }
        }

        DetectRegion(0, 0, upright.Width, upright.Height);
        int side = Math.Max(1, Math.Max(upright.Width, upright.Height) / 2);
        int tileWidth = Math.Min(side, upright.Width);
        int tileHeight = Math.Min(side, upright.Height);
        foreach (int y in TileStarts(upright.Height, tileHeight))
            foreach (int x in TileStarts(upright.Width, tileWidth))
                DetectRegion(x, y, tileWidth, tileHeight);
        clock.Stop();

        using var canvas = new SKCanvas(upright);
        using var paint = new SKPaint
        {
            Color = SKColors.Lime,
            IsAntialias = true,
            Style = SKPaintStyle.Fill
        };
        foreach (var face in faces)
            foreach (var point in face.Face.Landmarks)
                canvas.DrawCircle(face.X + point.X * face.Width, face.Y + point.Y * face.Height,
                    Math.Max(1.5f, face.Size / 100f), paint);
        canvas.Flush();

        using var image = SKImage.FromBitmap(upright);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("The annotated image could not be encoded.");
        var first = faces.FirstOrDefault();
        var summary = first is null
            ? $"No face detected. Try a closer, well-lit photo. ({clock.Elapsed.TotalMilliseconds:F0} ms)"
            : $"Detected {faces.Count} face(s), {first.Face.Landmarks.Count} landmarks per face. " +
              $"Detection: {clock.Elapsed.TotalMilliseconds:F0} ms.";
        return new PhotoAnalysis(png.ToArray(), summary);
    }

    private static IEnumerable<int> TileStarts(int length, int tileSize)
    {
        if (tileSize == length)
        {
            yield return 0;
            yield break;
        }

        int last = length - tileSize;
        int step = Math.Max(1, tileSize / 2);
        for (int position = 0; position < last; position += step)
            yield return position;
        yield return last;
    }

    private static SKBitmap MakeUpright(SKBitmap source, SKEncodedOrigin origin)
    {
        int w = source.Width, h = source.Height;
        bool swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var upright = new SKBitmap(new SKImageInfo(swap ? h : w, swap ? w : h,
            SKColorType.Rgba8888, SKAlphaType.Premul));


        int a, b, tx, c, d, ty;
        switch (origin)
        {
            case SKEncodedOrigin.TopRight:
                a = -1; b = 0; tx = w; c = 0; d = 1; ty = 0;
                break;
            case SKEncodedOrigin.BottomRight:
                a = -1; b = 0; tx = w; c = 0; d = -1; ty = h;
                break;
            case SKEncodedOrigin.BottomLeft:
                a = 1; b = 0; tx = 0; c = 0; d = -1; ty = h;
                break;
            case SKEncodedOrigin.LeftTop:
                a = 0; b = 1; tx = 0; c = 1; d = 0; ty = 0;
                break;
            case SKEncodedOrigin.RightTop:
                a = 0; b = -1; tx = h; c = 1; d = 0; ty = 0;
                break;
            case SKEncodedOrigin.RightBottom:
                a = 0; b = -1; tx = h; c = -1; d = 0; ty = w;
                break;
            case SKEncodedOrigin.LeftBottom:
                a = 0; b = 1; tx = 0; c = -1; d = 0; ty = w;
                break;
            default:
                a = 1; b = 0; tx = 0; c = 0; d = 1; ty = 0;
                break;
        }
        using var canvas = new SKCanvas(upright);
        canvas.Clear(SKColors.White);
        canvas.SetMatrix(new SKMatrix
        {
            ScaleX = a, SkewX = b, TransX = tx,
            SkewY = c, ScaleY = d, TransY = ty, Persp2 = 1
        });
        canvas.DrawBitmap(source, 0, 0);
        canvas.Flush();
        return upright;
    }
}
