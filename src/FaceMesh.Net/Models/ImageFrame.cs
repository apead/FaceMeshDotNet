namespace FaceMesh;

public enum PixelFormat
{

    Rgb24,

    Bgr24,

    Rgba32,

    Bgra32,

    Gray8,

    Yuv420,
}

public enum ImageRotation
{
    None = 0,
    Clockwise90 = 90,
    Clockwise180 = 180,
    Clockwise270 = 270,
}

public enum YuvRange
{

    Full,

    Limited,
}

public readonly ref struct ImageFrame
{

    public ReadOnlySpan<byte> Plane0 { get; }

    public ReadOnlySpan<byte> PlaneU { get; }

    public ReadOnlySpan<byte> PlaneV { get; }

    public int Width { get; }
    public int Height { get; }
    public PixelFormat Format { get; }

    public int RowStride { get; }

    public int ChromaRowStride { get; }

    public int ChromaPixelStride { get; }
    public YuvRange YuvRange { get; }
    public ImageRotation Rotation { get; }

    public int UprightWidth
    {
        get
        {
            if (Rotation == ImageRotation.Clockwise90 || Rotation == ImageRotation.Clockwise270)
                return Height;
            return Width;
        }
    }

    public int UprightHeight
    {
        get
        {
            if (Rotation == ImageRotation.Clockwise90 || Rotation == ImageRotation.Clockwise270)
                return Width;
            return Height;
        }
    }

    public ImageFrame(ReadOnlySpan<byte> pixels, int width, int height, PixelFormat format, int rowStride = 0,
        ImageRotation rotation = ImageRotation.None)
    {
        if (format == PixelFormat.Yuv420)
            throw new ArgumentException("Use ImageFrame.FromYuv420, FromNv21, FromNv12 or FromI420 for YUV frames.", nameof(format));
        ValidateSize(width, height);
        int bpp = BytesPerPixel(format);
        if (rowStride == 0) rowStride = width * bpp;
        if (rowStride < width * bpp) throw new ArgumentOutOfRangeException(nameof(rowStride));
        RequireLength(pixels, (long)rowStride * (height - 1) + (long)width * bpp, nameof(pixels));
        ValidateRotation(rotation);

        Plane0 = pixels;
        Width = width;
        Height = height;
        Format = format;
        RowStride = rowStride;
        Rotation = rotation;
    }

    private ImageFrame(ReadOnlySpan<byte> y, ReadOnlySpan<byte> u, ReadOnlySpan<byte> v, int width, int height,
        int yRowStride, int uvRowStride, int uvPixelStride, YuvRange range, ImageRotation rotation)
    {
        ValidateSize(width, height);
        ValidateRotation(rotation);
        if (yRowStride < width) throw new ArgumentOutOfRangeException(nameof(yRowStride));
        if (uvPixelStride < 1) throw new ArgumentOutOfRangeException(nameof(uvPixelStride));
        int cw = (width + 1) / 2, ch = (height + 1) / 2;
        if (uvRowStride < (cw - 1) * uvPixelStride + 1) throw new ArgumentOutOfRangeException(nameof(uvRowStride));
        RequireLength(y, (long)yRowStride * (height - 1) + width, "y");
        long chromaLength = (long)uvRowStride * (ch - 1) + (long)(cw - 1) * uvPixelStride + 1;
        RequireLength(u, chromaLength, "u");
        RequireLength(v, chromaLength, "v");

        Plane0 = y;
        PlaneU = u;
        PlaneV = v;
        Width = width;
        Height = height;
        Format = PixelFormat.Yuv420;
        RowStride = yRowStride;
        ChromaRowStride = uvRowStride;
        ChromaPixelStride = uvPixelStride;
        YuvRange = range;
        Rotation = rotation;
    }

    public static ImageFrame FromYuv420(ReadOnlySpan<byte> y, ReadOnlySpan<byte> u, ReadOnlySpan<byte> v,
        int width, int height, int yRowStride, int uvRowStride, int uvPixelStride,
        ImageRotation rotation = ImageRotation.None, YuvRange range = YuvRange.Full)
    {
        return new ImageFrame(y, u, v, width, height, yRowStride, uvRowStride, uvPixelStride, range, rotation);
    }

    public static ImageFrame FromNv21(ReadOnlySpan<byte> data, int width, int height,
        ImageRotation rotation = ImageRotation.None, YuvRange range = YuvRange.Full)
    {
        ValidateSize(width, height);
        int ySize = width * height, stride = (width + 1) / 2 * 2;
        RequireLength(data, ySize + (long)stride * ((height + 1) / 2), nameof(data));
        var vu = data[ySize..];
        return new(data[..ySize], vu[1..], vu, width, height, width, stride, 2, range, rotation);
    }

    public static ImageFrame FromNv12(ReadOnlySpan<byte> data, int width, int height,
        ImageRotation rotation = ImageRotation.None, YuvRange range = YuvRange.Full)
    {
        ValidateSize(width, height);
        int ySize = width * height, stride = (width + 1) / 2 * 2;
        RequireLength(data, ySize + (long)stride * ((height + 1) / 2), nameof(data));
        var uv = data[ySize..];
        return new(data[..ySize], uv, uv[1..], width, height, width, stride, 2, range, rotation);
    }

    public static ImageFrame FromI420(ReadOnlySpan<byte> data, int width, int height,
        ImageRotation rotation = ImageRotation.None, YuvRange range = YuvRange.Full)
    {
        ValidateSize(width, height);
        int ySize = width * height, cw = (width + 1) / 2, cSize = cw * ((height + 1) / 2);
        RequireLength(data, ySize + 2L * cSize, nameof(data));
        return new(data[..ySize], data.Slice(ySize, cSize), data.Slice(ySize + cSize, cSize),
            width, height, width, cw, 1, range, rotation);
    }

    internal static int BytesPerPixel(PixelFormat format)
    {
        switch (format)
        {
            case PixelFormat.Rgb24:
            case PixelFormat.Bgr24:
                return 3;
            case PixelFormat.Rgba32:
            case PixelFormat.Bgra32:
                return 4;
            case PixelFormat.Gray8:
                return 1;
            default:
                throw new ArgumentOutOfRangeException(nameof(format));
        }
    }

    private static void ValidateSize(int width, int height)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
    }

    private static void ValidateRotation(ImageRotation rotation)
    {
        if (rotation is not (ImageRotation.None or ImageRotation.Clockwise90 or ImageRotation.Clockwise180 or ImageRotation.Clockwise270))
            throw new ArgumentOutOfRangeException(nameof(rotation), "Rotation must be 0, 90, 180 or 270 degrees.");
    }

    private static void RequireLength(ReadOnlySpan<byte> span, long needed, string name)
    {
        if (span.Length < needed)
            throw new ArgumentException($"Buffer '{name}' holds {span.Length} bytes but the frame needs {needed}.", name);
    }
}
