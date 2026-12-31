namespace YOLOByteTrack.App.Configuration;

public sealed class AppSettings
{
    public VideoSourceSettings VideoSource { get; set; } = new();
    public ModelSettings Model { get; set; } = new();
    public InferenceSettings Inference { get; set; } = new();
    public TrackerSettings Tracker { get; set; } = new();
    public CounterSettings Counter { get; set; } = new();
    public DisplaySettings Display { get; set; } = new();
    public TrailSettings Trail { get; set; } = new();
    public DashboardSettings Dashboard { get; set; } = new();
}

public sealed class VideoSourceSettings
{
    /// <summary>
    /// Supported values: "Webcam", "RTSP", "VideoFile"
    /// </summary>
    public string Type { get; set; } = "Webcam";
    public int WebcamIndex { get; set; } = 0;
    public int FrameWidth { get; set; } = 1280;
    public int FrameHeight { get; set; } = 720;
    public string RtspUrl { get; set; } = string.Empty;
    public int RtspReconnectDelayMs { get; set; } = 2000;
    public string FilePath { get; set; } = string.Empty;
    public bool LoopVideo { get; set; } = true;
}

public sealed class ModelSettings
{
    public string OnnxPath { get; set; } = "../../models/yoloSmoto.onnx";

    /// <summary>
    /// Định dạng output của model ONNX: "auto", "yolov8" (YOLOv8/YOLO11) hoặc "yolox".
    /// "auto" nhận diện theo shape output: YOLOX có objectness nên [1, anchors, 5 + numClasses].
    /// </summary>
    public string Format { get; set; } = "auto";
    public int InputSize { get; set; } = 640;
    public float ConfidenceThreshold { get; set; } = 0.3f;
    public float IouThreshold { get; set; } = 0.45f;
    /// <summary>
    /// [Tương thích ngược] Cấu hình thiết bị / số luồng suy luận nên đặt trong mục "Inference"
    /// (xem <see cref="InferenceSettings"/>). Các trường dưới đây vẫn được đọc nếu mục Inference để trống.
    /// </summary>
    public bool UseGpu { get; set; } = false;

    /// <summary>[Tương thích ngược] Xem <see cref="InferenceSettings.Device"/>.</summary>
    public string Device { get; set; } = string.Empty;

    /// <summary>[Tương thích ngược] Xem <see cref="InferenceSettings.OpenVinoDevice"/>.</summary>
    public string OpenVinoDevice { get; set; } = string.Empty;
    public string[] ClassNames { get; set; } =
    [
        "COVER_HANDLE_FRONT", "OVER_HEAD_LIGHT", "COVER_MASK", "COVER_FRONT_SHIELD", "FENDER_FRONT",
        "COVER_SIDE_UPR_LH", "COVER_SIDE_UPR_RH", "COVER_BODY_LH", "COVER_BODY_RH", "COVER_CENTER", "COVER_TAIL_LIGHT"
    ];

    /// <summary>
    /// Loại bỏ detection có tỉ lệ cao/rộng nhỏ hơn ngưỡng này (0 = tắt).
    /// Sản phẩm đứng trên băng tải thường cao hơn rộng, còn vùng băng tải bị nhận nhầm thì bẹt ngang.
    /// </summary>
    public float MinAspectRatio { get; set; } = 0f;

    /// <summary>Loại bỏ detection có diện tích lớn hơn tỉ lệ này so với khung hình (0 = tắt).</summary>
    public float MaxAreaRatio { get; set; } = 0f;

    /// <summary>
    /// Box nhỏ bị box lớn hơn bao phủ với tỉ lệ này thì bị loại (0 = tắt).
    /// Dùng để dẹp box "ma" lồng trong lon hoặc box bao trùm cả cụm lon.
    /// </summary>
    public float ContainmentSuppressionRatio { get; set; } = 0f;

    /// <summary>
    /// Chỉ lọc box lồng nhau khi box lớn có diện tích ≥ ngưỡng này lần box nhỏ
    /// (tránh xoá mất lon thật khi hai lon cùng cỡ chồng nhau một phần).
    /// </summary>
    public float ContainmentMinGrowth { get; set; } = 1.5f;

    /// <summary>Danh sách model ONNX có thể chọn từ dashboard (kèm mô tả để phân biệt).</summary>
    public List<ModelCatalogEntry> Catalog { get; set; } = [];

    public ModelSettings Clone() => new()
    {
        OnnxPath = OnnxPath,
        Format = Format,
        InputSize = InputSize,
        ConfidenceThreshold = ConfidenceThreshold,
        IouThreshold = IouThreshold,
        UseGpu = UseGpu,
        Device = Device,
        OpenVinoDevice = OpenVinoDevice,
        ClassNames = ClassNames,
        MinAspectRatio = MinAspectRatio,
        MaxAreaRatio = MaxAreaRatio,
        ContainmentSuppressionRatio = ContainmentSuppressionRatio,
        ContainmentMinGrowth = ContainmentMinGrowth,
        Catalog = Catalog,
    };
}

/// <summary>
/// Một model ONNX người dùng có thể chọn trên dashboard, kèm mô tả ngắn
/// (số lớp, độ chính xác, tốc độ...) để phân biệt các model với nhau.
/// </summary>
public sealed class ModelCatalogEntry
{
    /// <summary>Mã ổn định dùng trong API (rỗng = lấy theo tên file).</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Tên hiển thị trên dashboard.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Đường dẫn file ONNX (tương đối theo thư mục chạy, giống Model:OnnxPath).</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Mô tả để phân biệt model: số lớp, mAP, FPS, mục đích dùng.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Tên các lớp của model (rỗng = dùng Model:ClassNames trong appsettings.json).</summary>
    public string[] ClassNames { get; set; } = [];
}

public sealed class TrackerSettings
{
    public float HighThreshold { get; set; } = 0.5f;
    public float LowThreshold { get; set; } = 0.1f;
    public float MatchThreshold { get; set; } = 0.8f;
    public int MaxTimeLost { get; set; } = 30;
}

public sealed class CounterSettings
{
    /// <summary>
    /// "Vertical" or "Horizontal"
    /// </summary>
    public string LineOrientation { get; set; } = "Vertical";
    /// <summary>
    /// Normalized position (0.0 to 1.0) across frame width (Vertical) or height (Horizontal).
    /// </summary>
    public double LinePositionRatio { get; set; } = 0.5;
    /// <summary>
    /// "LeftToRight", "RightToLeft", "TopToBottom", "BottomToTop", or "Any"
    /// </summary>
    public string Direction { get; set; } = "LeftToRight";
    /// <summary>
    /// Số frame liên tiếp tối thiểu track phải được quan sát trước khi được phép đếm khi cắt vạch
    /// (lọc track ảo/nhảy ID sống ngắn 1-3 frame ngay trên vạch).
    /// </summary>
    public int MinTrackHits { get; set; } = 1;
    public string LogCsvPath { get; set; } = "../../data/logs/counts.csv";
}

public sealed class DisplaySettings
{
    public bool ShowWindow { get; set; } = true;
    public string WindowName { get; set; } = "YOLOByteTrack - Conveyor Counter";
}

/// <summary>
/// Vệt di chuyển ("tail") của từng sản phẩm: ghi lại vị trí tâm qua các frame
/// để xác nhận quãng đường và hướng di chuyển trên băng tải.
/// </summary>
public sealed class TrailSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Số điểm tâm gần nhất được giữ lại cho mỗi track (độ dài vệt vẽ trên hình).</summary>
    public int MaxPoints { get; set; } = 60;

    /// <summary>Độ dày nét vẽ vệt (pixel).</summary>
    public int Thickness { get; set; } = 2;

    /// <summary>Hiển thị quãng đường đã đi (pixel) cạnh nhãn của track.</summary>
    public bool ShowDistance { get; set; } = true;

    /// <summary>Số frame giữ lại vệt của track đã mất trước khi xoá khỏi bộ nhớ.</summary>
    public int KeepLostFrames { get; set; } = 30;
}

/// <summary>
/// Web dashboard xem trực tiếp luồng camera + số lượng đếm được (MJPEG + REST API).
/// </summary>
public sealed class DashboardSettings
{
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// Địa chỉ lắng nghe, ví dụ "http://127.0.0.1:8090/" hoặc "http://0.0.0.0:8090/"
    /// để truy cập từ máy khác trong LAN.
    /// Lưu ý: 8080 là cổng mặc định của llama.cpp server nên không dùng làm mặc định ở đây.
    /// </summary>
    public string Url { get; set; } = "http://127.0.0.1:8090/";

    /// <summary>Chiều rộng ảnh preview gửi xuống trình duyệt (0 = giữ nguyên khung hình gốc).</summary>
    public int PreviewWidth { get; set; } = 960;

    /// <summary>Chất lượng JPEG của luồng MJPEG (1-100).</summary>
    public int JpegQuality { get; set; } = 70;
}
