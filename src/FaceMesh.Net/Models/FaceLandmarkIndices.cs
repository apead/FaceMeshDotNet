namespace FaceMesh;

public static class FaceLandmarkIndices
{

    public static IReadOnlyList<int> RightEyeEar { get; } = [33, 160, 158, 133, 153, 144];

    public static IReadOnlyList<int> LeftEyeEar { get; } = [362, 385, 387, 263, 373, 380];

    public static IReadOnlyList<int> RightEyeContour { get; } =
        [33, 246, 161, 160, 159, 158, 157, 173, 133, 155, 154, 153, 145, 144, 163, 7];

    public static IReadOnlyList<int> LeftEyeContour { get; } =
        [263, 466, 388, 387, 386, 385, 384, 398, 362, 382, 381, 380, 374, 373, 390, 249];

    public static IReadOnlyList<int> LipsOuter { get; } =
        [61, 185, 40, 39, 37, 0, 267, 269, 270, 409, 291, 375, 321, 405, 314, 17, 84, 181, 91, 146];

    public static IReadOnlyList<int> LipsInner { get; } =
        [78, 191, 80, 81, 82, 13, 312, 311, 310, 415, 308, 324, 318, 402, 317, 14, 87, 178, 88, 95];

    public static IReadOnlyList<int> MouthAspect { get; } = [78, 308, 13, 14];

    public const int RightIrisCenter = 468, LeftIrisCenter = 473;

    public const int NoseTip = 1, Chin = 152, Forehead = 10;
}
