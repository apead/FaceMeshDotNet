# Model notice

The files in this folder are derived from Google's **MediaPipe Face Landmarker** model bundle
(`face_landmarker.task`, float16, downloaded 2026-12-09 from
`https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/float16/latest/face_landmarker.task`).

| File | Derived from | Change |
|---|---|---|
| `face_detector.onnx` | `face_detector.tflite` (BlazeFace short range) | Converted to ONNX with tf2onnx; float16 weights stored as float32 |
| `face_landmarks_detector.onnx` | `face_landmarks_detector.tflite` | Same |
| `face_blendshapes.onnx` | `face_blendshapes.tflite` | Same |
| `face_geometry.json` | `geometry_pipeline_metadata_landmarks.binarypb` | Canonical face mesh vertices and Procrustes weights extracted to JSON |

MediaPipe and its models are licensed under the Apache License 2.0
(<https://github.com/google-ai-edge/mediapipe/blob/master/LICENSE>). Copyright Google LLC.
The model cards describe the intended use and known limitations of each model:
<https://ai.google.dev/edge/mediapipe/solutions/vision/face_landmarker#models>.

The original project's `tools/convert_models.ps1` was used to generate these files and check the ONNX
models against the TFLite originals. That conversion tool is not included in this standalone sample.
