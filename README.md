# FaceMesh MAUI sample

**For educational purposes only.** See the [student's FaceMesh API guide](src/FaceMesh.Net/README.md)
for how the models work and how to use the API.

A standalone .NET 10 MAUI photo and live camera sample using the local `src\FaceMesh.Net` project and
its embedded models. This folder contains all source and model files needed to build the sample.
Choose an image to run `FaceLandmarker.Detect` off the UI thread, then see the detected landmarks and a
summary. Select a camera and choose **Start webcam** to use `DetectForVideo` to track landmarks.
**Stop webcam** releases it. The sample processes frames locally and does not upload them.

The app uses MVVM: `MainViewModel` handles the picker and UI state, and `FaceMeshPhotoService` decodes
the image, applies EXIF orientation, invokes FaceMesh and draws the results. It also examines overlapping
regions to find smaller faces in group photos; detection is not guaranteed. SkiaSharp supplies image
decoding and drawing.

## Source layout

The MAUI app keeps its pages and reusable UI controls together in `FaceMesh.Maui\Views`.
Platform-specific camera capture and preview handlers are under `FaceMesh.Maui\Platforms`, with
shared app logic in `Services` and `ViewModels`.

The FaceMesh library source is grouped by purpose:

- `src\FaceMesh.Net\Api`: the face landmarker and its options.
- `src\FaceMesh.Net\Models`: image input types, results, blendshapes, and landmark indices.
- `src\FaceMesh.Net\Internal`: the detector, model processing, and other implementation details.

The folder organization does not change the public `FaceMesh` namespace used by the examples.
The C# is written with students in mind: it favors explicit methods and blocks over `=>` shorthand.

FaceMesh uses Google's MediaPipe face detector, landmark, and blendshape models converted to ONNX,
plus MediaPipe face-geometry metadata. The model inference and surrounding detection, tracking, and
camera/photo UI are implemented in this project; the MediaPipe framework and Tasks API are not runtime
dependencies. See the [API guide](src/FaceMesh.Net/README.md#what-comes-from-mediapipe) and
[model notice](models/NOTICE.md) for details.

Live capture uses the same MAUI XAML layout on every platform: a `CameraPreview` backed by a native
preview, with a transparent `GraphicsView` drawing FaceMesh landmarks on top. Windows uses MediaCapture,
Android uses CameraX (front and rear cameras), and iOS and Mac Catalyst use AVFoundation. Camera frames
are analyzed separately from the native preview, without encoding a new preview image for each frame.
Stop the camera before switching, and use
**Refresh** after connecting or removing a device. Camera permission is requested when starting on
mobile. If capture fails, check camera privacy settings and whether another application is using the
camera. Capture stops when the app is backgrounded or the window closes.
On Android, FaceMesh reads YUV frames in the background; the front-camera preview and its landmark
overlay are mirrored like a selfie. Apple previews are not mirrored.

## Run

Install the .NET 10 SDK and the appropriate MAUI workload (`dotnet workload install maui`), along with
the platform prerequisites from the [.NET MAUI setup guide](https://learn.microsoft.com/dotnet/maui/get-started/installation).
Open `FaceMeshDotNet.sln` in Visual Studio, or build and run from this directory. For example, on Windows:

```powershell
dotnet restore .\FaceMeshDotNet.sln
dotnet build .\FaceMeshDotNet.sln
dotnet run --project .\FaceMesh.Maui\FaceMesh.Maui.csproj -f net10.0-windows10.0.19041.0
```

For Android, use `-f net10.0-android` and a configured emulator or device running Android 7.0 (API 24)
or later, as required by ONNX Runtime. Apple targets require a Mac
and Apple's platform tooling. Device-specific ONNX Runtime compatibility and performance should be
verified on the target device. The included model licence and provenance are in `models\NOTICE.md`.
