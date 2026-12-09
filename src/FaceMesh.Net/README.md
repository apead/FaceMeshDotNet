# FaceMesh API: a student's guide

> **For educational purposes only.** This sample is for learning and experimentation.
> It is not a medical device, a safety system, or a reliable way to identify people,
> determine their emotions, or make decisions about them.

FaceMesh finds points on faces in an image. For example, it can return points around
the eyes, nose, and mouth so you can draw a mesh over a photo or a live camera view.
It can also estimate facial movement scores and head orientation. These are model
estimates, not facts about a person's health or intentions.

## What is it built with?

- **C# and .NET 10:** the library is a managed port of the MediaPipe Face
  Landmarker pipeline. The accompanying app uses .NET MAUI and MVVM.
- **MediaPipe models converted to ONNX:** separate models find a face, estimate
  landmarks, and calculate optional facial movement scores called blendshapes.
- **ONNX Runtime:** runs the models locally. The default execution provider uses
  the CPU; other providers may be requested where available.
- **SkiaSharp:** used by the sample app to decode photos and draw results. It is
  not required by the core FaceMesh API if you already have pixel data.

The models are embedded in the library at build time from the sample's `models`
folder. See [model provenance and licensing](../../models/NOTICE.md) for the
original models, conversion details, and license. The MAUI sample also processes
images locally; it does not upload them.

## What comes from MediaPipe?

This project uses the **MediaPipe Face Landmarker models and processing
approach**, not the MediaPipe framework or its Tasks API at runtime. The three
TFLite neural-network models from Google's `face_landmarker.task` bundle were
converted to ONNX:

- **BlazeFace short-range detector** finds face regions.
- **Face landmark model** estimates 478 landmarks for each region, including
  iris points.
- **Blendshape model** optionally estimates 52 facial movement scores.

The bundle's face-geometry metadata was also converted to JSON. The C# code
uses its canonical face mesh and weights to estimate a facial transformation
matrix and head pose. The library implements the surrounding pipeline in C#:
pixel sampling and rotation, detection decoding and overlap suppression,
tracking between video frames, and optional landmark smoothing. ONNX Runtime
runs the converted models; there is no MediaPipe runtime dependency.

The MAUI app supplies camera access, photo decoding, and drawing separately.
It uses platform camera APIs rather than MediaPipe's camera or display
utilities. See [model provenance and licensing](../../models/NOTICE.md) for
the exact source files and conversion details.

## Source folders

The library source is grouped by purpose. `Api` contains `FaceLandmarker` and
its options. `Models` contains image input types, results, blendshapes, and
landmark indices. `Internal` contains the detector and model-processing
implementation. The folder layout does not change the public `FaceMesh`
namespace used by this guide.

The C# favors explicit methods and blocks over `=>` shorthand to make the
examples and implementation easier for students to follow.

## How does it work?

1. Your code supplies an `ImageFrame`: raw pixels, their dimensions, pixel format,
   row stride, and any rotation needed to make the image upright.
2. The face detector searches the image for face regions.
3. The landmark model examines each selected region and estimates **478 points**
   per face, including points around the irises.
4. If enabled, further processing returns **52 blendshape scores** and an estimated
   head pose and transformation matrix.
5. Your code reads the results and decides how to display or use them. The library
   itself does not open a camera, decode JPEG files, or draw an overlay.

`Detect` runs the detector for each unrelated still image. `DetectForVideo` can
track a face across frames and runs the detector again when it needs more faces.
The results can be wrong or empty: lighting, occlusion, face size, orientation, and
camera quality all matter. The photo sample also searches overlapping regions for
smaller faces; that is sample-app logic, not automatic behavior of `Detect`.

## Try the sample app

From the `FaceMeshDotnet` folder, install the .NET 10 SDK and MAUI workload
and follow the platform prerequisites in the [MAUI setup guide](https://learn.microsoft.com/dotnet/maui/get-started/installation).
On Windows, run:

```powershell
dotnet run --project .\FaceMesh.Maui\FaceMesh.Maui.csproj -f net10.0-windows10.0.19041.0
```

Choose a photo, or select a camera and click **Start webcam**. See the
[sample README](../../README.md) for other platforms. Only use images of people
who have given permission, and be careful with saved images and landmark data.

## Use the API with a photo

The following is a small console example. It decodes a photo with SkiaSharp,
copies its pixels into an RGBA buffer, and prints one landmark from each detected
face. It does not apply EXIF orientation; use an upright image, or see
`FaceMeshPhotoService` in the MAUI app for orientation handling.

From the `FaceMeshDotnet` folder, create a console project next to the library:

```powershell
dotnet new console -f net10.0 -o StudentDemo
dotnet add .\StudentDemo\StudentDemo.csproj reference .\src\FaceMesh.Net\FaceMesh.Net.csproj
dotnet add .\StudentDemo\StudentDemo.csproj package SkiaSharp
```

Replace `StudentDemo\Program.cs` with:

```csharp
using System.Runtime.InteropServices;
using FaceMesh;
using SkiaSharp;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: StudentDemo <photo path>");
    return;
}

using var source = SKBitmap.Decode(args[0])
    ?? throw new InvalidOperationException("The image could not be decoded.");
using var bitmap = new SKBitmap(new SKImageInfo(
    source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
using (var canvas = new SKCanvas(bitmap))
{
    canvas.Clear(SKColors.White);
    canvas.DrawBitmap(source, 0, 0);
    canvas.Flush();
}

var pixels = new byte[checked(bitmap.RowBytes * bitmap.Height)];
Marshal.Copy(bitmap.GetPixels(), pixels, 0, pixels.Length);

using var landmarker = FaceLandmarker.Create(new FaceLandmarkerOptions
{
    NumFaces = 3
});
var frame = new ImageFrame(pixels, bitmap.Width, bitmap.Height,
    PixelFormat.Rgba32, bitmap.RowBytes);
var result = landmarker.Detect(frame);

Console.WriteLine($"Faces found: {result.Faces.Count}");
foreach (var face in result.Faces)
{
    var point = face.Landmarks[0];
    Console.WriteLine($"Landmark 0: x={point.X:F3}, y={point.Y:F3}");
    Console.WriteLine($"Presence score: {face.PresenceScore:F2}");
}
```

Run it with `dotnet run --project .\StudentDemo -- "C:\path\to\photo.jpg"`.
An empty result is normal when no face is detected; try a clear, well-lit,
close-up photo. `NumFaces` is the maximum number returned, not a guarantee.

### Reading the results

`result.Faces` is an empty list if no face is found, otherwise it contains faces
in descending confidence order. Each face has `Landmarks`, `PresenceScore`, and
optional `Blendshapes`, `HeadPose`, and `TransformationMatrix` properties.
Blendshapes are scores for movements such as an eye blink or jaw opening; they
are not emotion labels. Optional outputs can be disabled in
`FaceLandmarkerOptions`.

A landmark's `X` and `Y` are normalized relative to the upright image: roughly
0 at the left or top and 1 at the right or bottom. Convert to image pixels with
`point.ToPixels(result.ImageWidth, result.ImageHeight)`. `Z` is relative depth,
not a measured distance in centimeters. A point can fall outside the image.
For a mirrored selfie preview, mirror the **drawing**, for example with
`point.Mirrored()`, and keep the input frame unmirrored.

## Use the API with a camera

The camera is platform-specific; the sample uses native Windows, Android, and
Apple capture APIs. Once you have a raw frame, use the same landmarker for
successive frames:

```csharp
using var landmarker = FaceLandmarker.Create(new FaceLandmarkerOptions
{
    SmoothLandmarks = true
});
var clock = System.Diagnostics.Stopwatch.StartNew();
long lastTimestamp = -1;

void ProcessFrame(byte[] pixels, int width, int height, int rowStride)
{
    var frame = new ImageFrame(pixels, width, height, PixelFormat.Bgra32, rowStride);
    long timestamp = Math.Max(clock.ElapsedMilliseconds, lastTimestamp + 1);
    lastTimestamp = timestamp;
    var result = landmarker.DetectForVideo(frame, timestamp);
    Console.WriteLine($"Faces: {result.Faces.Count}");
}
```

This example assumes packed BGRA pixels in an already-upright frame. Actual camera
formats, row strides, rotation, and buffer lifetimes vary; specify the correct
format and `ImageRotation`, or use `ImageFrame.FromYuv420` for Android YUV
planes. Call `Reset()` before reusing a landmarker for a new camera or stream,
including when timestamps restart. A landmarker is **not thread-safe**: process
frames one at a time. Create it off the UI thread, reuse it, and dispose it when
finished. `ImageFrame` wraps existing memory, so keep that memory valid until
the detection call returns.

In the MAUI sample, `MainViewModel` controls capture, platform webcam services
feed frames to FaceMesh, and `MainPage.xaml` layers a shared `GraphicsView`
over a native `CameraPreview`. The preview remains live independently of
inference; the overlay must match its aspect ratio, crop, rotation, and mirroring.
