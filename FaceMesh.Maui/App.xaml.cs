namespace FaceMesh.Maui;

public partial class App : Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        InitializeComponent();
        _services = services;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var page = _services.GetRequiredService<MainPage>();
        var window = new Window(page);
        void StopWebcam(object? sender, EventArgs args)
        {
            page.StopWebcam();
        }

        window.Destroying += StopWebcam;
        window.Stopped += StopWebcam;
        return window;
    }
}
