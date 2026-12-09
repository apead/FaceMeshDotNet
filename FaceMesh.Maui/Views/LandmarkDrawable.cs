namespace FaceMesh.Maui;

public sealed class LandmarkDrawable : IDrawable
{
    public IReadOnlyList<Landmark>? Landmarks { get; set; }
    public bool Mirror { get; set; }
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (Landmarks is null || ImageWidth <= 0 || ImageHeight <= 0)
            return;
        float scale = Math.Min(dirtyRect.Width / ImageWidth, dirtyRect.Height / ImageHeight);
        float width = ImageWidth * scale, height = ImageHeight * scale;
        float x = (dirtyRect.Width - width) / 2, y = (dirtyRect.Height - height) / 2;
        canvas.FillColor = Colors.Lime;
        foreach (var point in Landmarks)
            canvas.FillCircle(x + (Mirror ? 1 - point.X : point.X) * width,
                y + point.Y * height, 2);
    }
}
