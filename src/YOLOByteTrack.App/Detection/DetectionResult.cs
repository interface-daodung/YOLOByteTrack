using OpenCvSharp;

namespace YOLOByteTrack.App.Detection;

public sealed record DetectionResult(
    Rect2f BoundingBox,
    float Confidence,
    int ClassId,
    string ClassName);
