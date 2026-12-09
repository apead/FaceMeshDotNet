using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using FaceMesh.Maui.Services;

namespace FaceMesh.Maui.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly FaceMeshPhotoService _service;
    private readonly IWebcamService _webcam;
    private readonly Command _pickPhotoCommand;
    private readonly Command _startWebcamCommand;
    private readonly Command _stopWebcamCommand;
    private readonly Command _refreshWebcamsCommand;
    private CancellationTokenSource? _webcamCancellation;
    private bool _isWebcamRunning;
    private bool _isBusy;
    private string _status = "Choose a photo to get started.";
    private ImageSource? _preview;
    private WebcamDevice? _selectedWebcam;

    public MainViewModel(FaceMeshPhotoService service, IWebcamService webcam)
    {
        _service = service;
        _webcam = webcam;
        _pickPhotoCommand = new Command(PickPhotoCommandExecute, CanPickPhoto);
        _startWebcamCommand = new Command(StartWebcamCommandExecute, CanStartWebcam);
        _stopWebcamCommand = new Command(StopWebcamCommandExecute, CanStopWebcam);
        _refreshWebcamsCommand = new Command(RefreshWebcamsCommandExecute, CanRefreshWebcams);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ICommand PickPhotoCommand
    {
        get { return _pickPhotoCommand; }
    }

    public ICommand StartWebcamCommand
    {
        get { return _startWebcamCommand; }
    }

    public ICommand StopWebcamCommand
    {
        get { return _stopWebcamCommand; }
    }

    public ICommand RefreshWebcamsCommand
    {
        get { return _refreshWebcamsCommand; }
    }

    public bool WebcamSupported
    {
        get { return _webcam.IsSupported; }
    }

    public event Action<WebcamFrame>? CameraFrameReceived;
    public bool ShowImagePreview
    {
        get { return !IsWebcamRunning; }
    }

    public bool CanSelectWebcam
    {
        get { return WebcamSupported && !IsBusy && !IsWebcamRunning; }
    }

    public ObservableCollection<WebcamDevice> Webcams { get; } = new();

    public WebcamDevice? SelectedWebcam
    {
        get
        {
            return _selectedWebcam;
        }
        set
        {
            if (SetProperty(ref _selectedWebcam, value))
                _startWebcamCommand.ChangeCanExecute();
        }
    }

    public async Task RefreshWebcamsAsync()
    {
        if (!CanSelectWebcam)
            return;
        IsBusy = true;
        try
        {
            var selectedId = SelectedWebcam?.Id;
            var devices = await _webcam.GetDevicesAsync();
            Webcams.Clear();
            foreach (var device in devices)
                Webcams.Add(device);
            WebcamDevice? selected = null;
            foreach (var device in Webcams)
            {
                if (device.Id == selectedId)
                {
                    selected = device;
                    break;
                }
            }
            if (selected is null && Webcams.Count > 0)
                selected = Webcams[0];
            SelectedWebcam = selected;
            Status = Webcams.Count == 0 ? "No webcams found. Connect a camera and refresh." : "Select a webcam and start it, or choose a photo.";
        }
        catch (Exception ex)
        {
            Webcams.Clear();
            SelectedWebcam = null;
            Status = $"Could not list webcams: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public bool IsWebcamRunning
    {
        get
        {
            return _isWebcamRunning;
        }
        private set
        {
            if (SetProperty(ref _isWebcamRunning, value))
            {
                RefreshCommands();
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowImagePreview)));
            }
        }
    }

    public bool IsBusy
    {
        get
        {
            return _isBusy;
        }
        private set
        {
            if (SetProperty(ref _isBusy, value))
                RefreshCommands();
        }
    }

    public string Status
    {
        get
        {
            return _status;
        }

        private set
        {
            SetProperty(ref _status, value);
        }
    }

    public ImageSource? Preview
    {
        get
        {
            return _preview;
        }

        private set
        {
            SetProperty(ref _preview, value);
        }
    }

    private async Task PickPhotoAsync()
    {
        IsBusy = true;
        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Choose a face photo",
                FileTypes = FilePickerFileType.Images
            });
            if (file is null)
                return;

            Preview = null;
            Status = "Detecting face landmarks...";
            await using var stream = await file.OpenReadAsync();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            var photo = buffer.ToArray();
            var result = await Task.Run(delegate
            {
                return _service.Analyze(photo);
            });
            Preview = ImageSource.FromStream(CreatePreviewStream);
            Status = result.Summary;

            Stream CreatePreviewStream()
            {
                return new MemoryStream(result.AnnotatedPng, writable: false);
            }
        }
        catch (Exception ex)
        {
            Status = $"Could not analyze the photo: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task StartWebcamAsync()
    {
        WebcamDevice? device = SelectedWebcam;
        if (device is null)
            return;

        using var cancellation = new CancellationTokenSource();
        _webcamCancellation = cancellation;
        IsWebcamRunning = true;
        Preview = null;
        Status = "Starting webcam...";
        try
        {
#if ANDROID || IOS || MACCATALYST
            var permission = await Permissions.RequestAsync<Permissions.Camera>();
            cancellation.Token.ThrowIfCancellationRequested();
            if (permission != PermissionStatus.Granted)
                throw new InvalidOperationException("Camera permission was denied. Enable camera access in device settings.");
#endif
            Task HandleFrame(WebcamFrame frame)
            {
                return MainThread.InvokeOnMainThreadAsync(UpdateFrame);

                void UpdateFrame()
                {
                    if (cancellation.IsCancellationRequested)
                        return;
                    CameraFrameReceived?.Invoke(frame);
                    Status = frame.Status;
                }
            }

            await _webcam.RunAsync(device, HandleFrame, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Status = "Webcam stopped.";
        }
        catch (Exception ex)
        {
            Status = $"Webcam error: {ex.Message}";
        }
        finally
        {
            CameraFrameReceived?.Invoke(new WebcamFrame(Status));
            _webcamCancellation = null;
            IsWebcamRunning = false;
        }
    }

    public void StopWebcam()
    {
        CancellationTokenSource? cancellation = _webcamCancellation;
        if (cancellation is null || cancellation.IsCancellationRequested)
            return;
        cancellation.Cancel();
        Status = "Stopping webcam...";
        RefreshCommands();
    }

    private async void PickPhotoCommandExecute(object? parameter)
    {
        await PickPhotoAsync();
    }

    private async void StartWebcamCommandExecute(object? parameter)
    {
        await StartWebcamAsync();
    }

    private void StopWebcamCommandExecute(object? parameter)
    {
        StopWebcam();
    }

    private async void RefreshWebcamsCommandExecute(object? parameter)
    {
        await RefreshWebcamsAsync();
    }

    private bool CanPickPhoto(object? parameter)
    {
        return !IsBusy && !IsWebcamRunning;
    }

    private bool CanStartWebcam(object? parameter)
    {
        return WebcamSupported && !IsBusy && !IsWebcamRunning && SelectedWebcam is not null;
    }

    private bool CanStopWebcam(object? parameter)
    {
        return IsWebcamRunning && _webcamCancellation is not null && !_webcamCancellation.IsCancellationRequested;
    }

    private bool CanRefreshWebcams(object? parameter)
    {
        return WebcamSupported && !IsBusy && !IsWebcamRunning;
    }

    private void RefreshCommands()
    {
        _pickPhotoCommand.ChangeCanExecute();
        _startWebcamCommand.ChangeCanExecute();
        _stopWebcamCommand.ChangeCanExecute();
        _refreshWebcamsCommand.ChangeCanExecute();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanSelectWebcam)));
    }

    private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}
