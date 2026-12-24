using OpenCvSharp;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Counting;
using YOLOByteTrack.App.Detection;
using YOLOByteTrack.App.Tracking;

namespace YOLOByteTrack.App.Visualization;

/// <summary>Tùy chọn hiển thị trên khung hình, chỉnh được lúc đang chạy từ dashboard.</summary>
public sealed class RenderOptions
{
    public bool ShowBoxes { get; init; } = true;
    public bool ShowLine { get; init; } = true;
    public bool ShowHud { get; init; } = true;

    /// <summary>Hiển thị các detection bị lọc (box nhỏ lồng trong box lớn) để chẩn đoán.</summary>
    public bool ShowFiltered { get; init; }

    public IReadOnlyList<DetectionResult>? FilteredDetections { get; init; }

    /// <summary>Tỉ lệ scale tọa độ (previewWidth / origWidth) khi vẽ trên ảnh đã thu nhỏ để giảm tải CPU.</summary>
    public float CoordScale { get; init; } = 1f;
}

/// <summary>Bản sao bất biến của thông tin track dùng để vẽ trên luồng render nền.</summary>
public readonly record struct TrackRenderSnapshot(
    int TrackId,
    string ClassName,
    float Confidence,
    Rect2f BoundingBox,
    Point2f Center);

/// <summary>
/// Vẽ Bounding Box, Track ID, vạch đếm, vệt di chuyển (tâm sản phẩm qua các frame)
/// và thông số FPS/tổng số sản phẩm lên khung hình.
/// </summary>
public static class FrameRenderer
{
    // Bảng màu BGR cho vệt từng track (mỗi TrackId một màu cố định để dễ theo dõi).
    private static readonly (double B, double G, double R)[] TrailPalette =
    [
        (0, 165, 255),   // cam
        (255, 255, 0),   // cyan
        (255, 0, 255),   // magenta
        (0, 255, 255),   // vàng
        (255, 128, 0),   // xanh dương
        (128, 0, 255),   // đỏ hồng
        (255, 0, 128),   // tím
        (0, 200, 255),   // vàng cam
        (200, 255, 0),   // xanh lơ
        (180, 105, 255), // hồng
    ];

    public static void Draw(
        Mat frame,
        IReadOnlyList<STrack> tracks,
        LineCounter counter,
        CounterSettings counterSettings,
        double fps,
        TrackTrailStore? trails = null,
        TrailSettings? trailSettings = null,
        RenderOptions? options = null)
    {
        var trackSnapshots = new TrackRenderSnapshot[tracks.Count];
        for (int i = 0; i < tracks.Count; i++)
        {
            var t = tracks[i];
            trackSnapshots[i] = new TrackRenderSnapshot(t.TrackId, t.ClassName, t.Confidence, t.BoundingBox, t.Center);
        }

        IReadOnlyList<TrackTrail> trailList = trails?.Snapshot() ?? [];
        DrawSnapshots(frame, trackSnapshots, counter.TotalCount, counterSettings, fps, trailList, trailSettings, options);
    }

    public static void DrawSnapshots(
        Mat frame,
        IReadOnlyList<TrackRenderSnapshot> tracks,
        int totalCount,
        CounterSettings counterSettings,
        double fps,
        IReadOnlyList<TrackTrail>? trailList = null,
        TrailSettings? trailSettings = null,
        RenderOptions? options = null)
    {
        options ??= new RenderOptions();
        trailList ??= [];
        float s = options.CoordScale > 0f ? options.CoordScale : 1f;

        // Vẽ vạch đếm ảo
        if (options.ShowLine)
        {
            bool isVertical = counterSettings.LineOrientation.Equals("Vertical", StringComparison.OrdinalIgnoreCase);
            if (isVertical)
            {
                int x = (int)(frame.Width * counterSettings.LinePositionRatio);
                Cv2.Line(frame, new Point(x, 0), new Point(x, frame.Height), new Scalar(0, 255, 255), 2);
            }
            else
            {
                int y = (int)(frame.Height * counterSettings.LinePositionRatio);
                Cv2.Line(frame, new Point(0, y), new Point(frame.Width, y), new Scalar(0, 255, 255), 2);
            }
        }

        // Vẽ vệt di chuyển (tail) từ tâm các lần detect, trước khi vẽ box để box nằm đè lên trên.
        bool trailEnabled = trailSettings?.Enabled ?? true;
        if (trailEnabled)
        {
            int thickness = Math.Max(1, trailSettings?.Thickness ?? 2);
            foreach (var trail in trailList)
            {
                DrawTrail(frame, trail, thickness, s);
            }
        }

        // Detection bị lọc (nằm lọt trong box lớn): vẽ màu cam để chẩn đoán khi bật tùy chọn.
        if (options.ShowFiltered && options.FilteredDetections is { Count: > 0 } filtered)
        {
            DrawFiltered(frame, filtered, s);
        }

        var distanceById = trailEnabled && (trailSettings?.ShowDistance ?? true)
            ? trailList.ToDictionary(t => t.TrackId, t => t.Distance)
            : null;

        // Vẽ từng sản phẩm đang được theo dõi
        if (options.ShowBoxes)
        {
            foreach (var track in tracks)
            {
                var box = track.BoundingBox;
                var rect = new Rect((int)(box.X * s), (int)(box.Y * s), Math.Max(1, (int)(box.Width * s)), Math.Max(1, (int)(box.Height * s)));
                var color = new Scalar(0, 220, 0);

                Cv2.Rectangle(frame, rect, color, 2);
                Cv2.Circle(frame, new Point((int)(track.Center.X * s), (int)(track.Center.Y * s)), 3, new Scalar(0, 0, 255), -1);

                string label = $"#{track.TrackId} {track.ClassName} {track.Confidence:P0}";
                if (distanceById is not null && distanceById.TryGetValue(track.TrackId, out double distance))
                {
                    label += $" | {distance:F0}px";
                }

                Cv2.PutText(
                    frame,
                    label,
                    new Point(rect.X, Math.Max(16, rect.Y - 6)),
                    HersheyFonts.HersheySimplex,
                    s < 0.8f ? 0.42 : 0.55,
                    color,
                    s < 0.8f ? 1 : 2);
            }
        }

        // Vẽ bảng thông số góc trên bên trái
        if (options.ShowHud)
        {
            Cv2.Rectangle(frame, new Rect(10, 10, 270, 70), new Scalar(0, 0, 0), -1);
            Cv2.PutText(
                frame,
                $"Total Count: {totalCount}",
                new Point(20, 40),
                HersheyFonts.HersheySimplex,
                0.85,
                new Scalar(0, 255, 255),
                2);
            Cv2.PutText(
                frame,
                $"FPS: {fps:F1} | Active: {tracks.Count}",
                new Point(20, 68),
                HersheyFonts.HersheySimplex,
                0.55,
                new Scalar(255, 255, 255),
                1);
        }
    }

    /// <summary>Vẽ các box bị lọc (nằm lọt trong box lớn) bằng nét cam, nhãn "LOC".</summary>
    private static void DrawFiltered(Mat frame, IReadOnlyList<DetectionResult> filtered, float s)
    {
        var color = new Scalar(0, 165, 255);
        foreach (var det in filtered)
        {
            var box = det.BoundingBox;
            var rect = new Rect((int)(box.X * s), (int)(box.Y * s), Math.Max(1, (int)(box.Width * s)), Math.Max(1, (int)(box.Height * s)));
            Cv2.Rectangle(frame, rect, color, 1, LineTypes.Link8);
            Cv2.PutText(
                frame,
                $"LOC {det.ClassName} {det.Confidence:P0}",
                new Point(rect.X, Math.Max(14, rect.Y - 4)),
                HersheyFonts.HersheySimplex,
                0.38,
                color,
                1,
                LineTypes.Link8);
        }
    }

    private static void DrawTrail(Mat frame, TrackTrail trail, int thickness, float s)
    {
        var points = trail.Points;
        if (points.Count < 2)
        {
            return;
        }

        var (b, g, r) = TrailPalette[(Math.Max(1, trail.TrackId) - 1) % TrailPalette.Length];
        int count = points.Count;

        for (int i = 1; i < count; i++)
        {
            // Đoạn cũ mờ dần, đoạn mới đậm và dày hơn để thấy rõ chiều di chuyển.
            double t = i / (double)(count - 1);
            double fade = 0.35 + 0.65 * t;
            var color = new Scalar(b * fade, g * fade, r * fade);
            int segmentThickness = t > 0.7 ? thickness + 1 : thickness;
            Cv2.Line(frame, ToPoint(points[i - 1], s), ToPoint(points[i], s), color, segmentThickness, LineTypes.Link8);
        }

        // Đánh dấu điểm bắt đầu của vệt.
        Cv2.Circle(frame, ToPoint(points[0], s), 2, new Scalar(b, g, r), -1, LineTypes.Link8);
    }

    private static Point ToPoint(Point2f p, float s) => new((int)Math.Round(p.X * s), (int)Math.Round(p.Y * s));
}
