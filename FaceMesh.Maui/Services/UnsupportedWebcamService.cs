namespace FaceMesh.Maui.Services;

public sealed class UnsupportedWebcamService : IWebcamService
{
    public bool IsSupported
    {
        get { return false; }
    }

    public Task<IReadOnlyList<WebcamDevice>> GetDevicesAsync()
    {
        return Task.FromResult<IReadOnlyList<WebcamDevice>>(new List<WebcamDevice>());
    }

    public Task RunAsync(WebcamDevice device, Func<WebcamFrame, Task> onFrame, CancellationToken cancellationToken)
    {
        return Task.FromException(new PlatformNotSupportedException("The live webcam sample currently supports Windows only."));
    }
}
