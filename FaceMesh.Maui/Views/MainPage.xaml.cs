using FaceMesh.Maui.ViewModels;
using FaceMesh.Maui.Services;

namespace FaceMesh.Maui;

public partial class MainPage : ContentPage
{
    private readonly MainViewModel _viewModel;
    private bool _initialized;

    public MainPage(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
        var drawable = new LandmarkDrawable();
        LandmarkOverlay.Drawable = drawable;
        viewModel.CameraFrameReceived += OnCameraFrameReceived;

        void OnCameraFrameReceived(WebcamFrame frame)
        {
            drawable.Landmarks = frame.Landmarks;
            drawable.Mirror = frame.Mirror;
            drawable.ImageWidth = frame.Width;
            drawable.ImageHeight = frame.Height;
            LandmarkOverlay.Invalidate();
        }
    }

    public void StopWebcam()
    {
        _viewModel.StopWebcam();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_initialized)
            return;
        _initialized = true;
        await _viewModel.RefreshWebcamsAsync();
    }
}
