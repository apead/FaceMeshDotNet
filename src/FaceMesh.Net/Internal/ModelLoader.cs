using System.Reflection;
using Microsoft.ML.OnnxRuntime;

namespace FaceMesh.Internal;

internal static class ModelLoader
{
    public const string Detector = "face_detector.onnx";
    public const string Landmarks = "face_landmarks_detector.onnx";
    public const string BlendshapeModel = "face_blendshapes.onnx";
    public const string Geometry = "face_geometry.json";

    public static byte[] ReadModel(string name, string? directory)
    {
        if (directory is not null)
        {
            string path = Path.Combine(directory, name);
            if (!File.Exists(path)) throw new FileNotFoundException($"Model file not found: {path}", path);
            return File.ReadAllBytes(path);
        }
        return ReadEmbedded(name);
    }

    public static byte[] ReadEmbedded(string name)
    {
        var asm = typeof(ModelLoader).Assembly;
        using var stream = asm.GetManifestResourceStream("FaceMesh.Models." + name)
            ?? throw new InvalidOperationException($"Embedded model '{name}' is missing from {asm.GetName().Name}.");
        using var ms = new MemoryStream((int)stream.Length);
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    public static InferenceSession CreateSession(byte[] model, FaceLandmarkerOptions options, out ExecutionProvider active)
    {
        if (options.ExecutionProvider != ExecutionProvider.Cpu)
        {
            SessionOptions? so = null;
            try
            {
                so = BuildOptions(options, options.ExecutionProvider);
                active = options.ExecutionProvider;
                return new InferenceSession(model, so);
            }
            catch (Exception ex) when (ex is NotSupportedException or OnnxRuntimeException)
            {
                so?.Dispose();
            }
        }
        active = ExecutionProvider.Cpu;
        return new InferenceSession(model, BuildOptions(options, ExecutionProvider.Cpu));
    }

    private static SessionOptions BuildOptions(FaceLandmarkerOptions options, ExecutionProvider provider)
    {
        var so = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
        if (options.IntraOpNumThreads > 0) so.IntraOpNumThreads = options.IntraOpNumThreads;
        try
        {
            switch (provider)
            {
                case ExecutionProvider.Xnnpack:

                    var cfg = new Dictionary<string, string>();
                    if (options.IntraOpNumThreads > 0) cfg["intra_op_num_threads"] = options.IntraOpNumThreads.ToString();
                    so.AppendExecutionProvider("XNNPACK", cfg);
                    so.IntraOpNumThreads = 1;
                    so.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
                    break;
                case ExecutionProvider.CoreMl:
                    so.AppendExecutionProvider_CoreML();
                    break;
                case ExecutionProvider.Nnapi:
                    so.AppendExecutionProvider_Nnapi();
                    break;
            }
        }
        catch (Exception ex) when (ex is OnnxRuntimeException or EntryPointNotFoundException or NotSupportedException or TargetInvocationException)
        {
            so.Dispose();
            if (provider == ExecutionProvider.Cpu) throw;
            throw new NotSupportedException($"{provider} is not available in this ONNX Runtime build.", ex);
        }
        options.ConfigureSession?.Invoke(so);
        return so;
    }
}
