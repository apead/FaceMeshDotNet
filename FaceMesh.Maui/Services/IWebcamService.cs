namespace FaceMesh.Maui.Services;

public sealed record WebcamFrame(string Status, IReadOnlyList<Landmark>? Landmarks = null,
    bool Mirror = false, int Width = 0, int Height = 0);
public sealed record WebcamDevice(string Id, string Name);

public interface IWebcamService
{
    bool IsSupported { get; }
    Task<IReadOnlyList<WebcamDevice>> GetDevicesAsync();
    Task RunAsync(WebcamDevice device, Func<WebcamFrame, Task> onFrame, CancellationToken cancellationToken);
}
