namespace YOLOByteTrack.App.Configuration;

/// <summary>Cấu hình demo có thể chỉnh trực tiếp trên dashboard (trả về cho trình duyệt).</summary>
public sealed record RuntimeConfigDto(
    float ConfidenceThreshold,
    float IouThreshold,
    bool ShowBoxes,
    bool TrailsEnabled,
    int TrailLength,
    bool ShowFiltered,
    bool ShowLine,
    bool ShowHud);

/// <summary>Body của POST /api/config: chỉ gửi các trường cần đổi.</summary>
public sealed record RuntimeConfigUpdate(
    float? ConfidenceThreshold = null,
    float? IouThreshold = null,
    bool? ShowBoxes = null,
    bool? TrailsEnabled = null,
    int? TrailLength = null,
    bool? ShowFiltered = null,
    bool? ShowLine = null,
    bool? ShowHud = null);

/// <summary>
/// Các tham số có thể thay đổi lúc đang chạy từ dashboard mà không cần khởi động lại app.
/// An toàn đa luồng: vòng lặp chính đọc mỗi frame, web server ghi khi người dùng kéo slider/bật tắt.
/// </summary>
public sealed class RuntimeSettings
{
    public const float MinConfidence = 0.05f;
    public const float MaxConfidence = 0.95f;
    public const float MinIou = 0.05f;
    public const float MaxIou = 0.95f;
    public const int MinTrailLength = 2;
    public const int MaxTrailLength = 200;

    private readonly object _gate = new();

    private readonly float _defaultConfidence;
    private readonly float _defaultIou;
    private readonly bool _defaultTrailsEnabled;
    private readonly int _defaultTrailLength;

    private float _confidence;
    private float _iou;
    private bool _showBoxes = true;
    private bool _trailsEnabled;
    private int _trailLength;
    private bool _showFiltered;
    private bool _showLine = true;
    private bool _showHud = true;

    public RuntimeSettings(ModelSettings model, TrailSettings trail)
    {
        _defaultConfidence = ClampConfidence(model.ConfidenceThreshold);
        _defaultIou = ClampIou(model.IouThreshold);
        _defaultTrailsEnabled = trail.Enabled;
        _defaultTrailLength = ClampTrailLength(trail.MaxPoints);

        _confidence = _defaultConfidence;
        _iou = _defaultIou;
        _trailsEnabled = _defaultTrailsEnabled;
        _trailLength = _defaultTrailLength;
    }

    public RuntimeSettings(AppSettings settings)
        : this(settings.Model, settings.Trail)
    {
    }

    public float ConfidenceThreshold
    {
        get { lock (_gate) return _confidence; }
        set { lock (_gate) _confidence = ClampConfidence(value); }
    }

    public float IouThreshold
    {
        get { lock (_gate) return _iou; }
        set { lock (_gate) _iou = ClampIou(value); }
    }

    public bool ShowBoxes
    {
        get { lock (_gate) return _showBoxes; }
        set { lock (_gate) _showBoxes = value; }
    }

    public bool TrailsEnabled
    {
        get { lock (_gate) return _trailsEnabled; }
        set { lock (_gate) _trailsEnabled = value; }
    }

    public int TrailLength
    {
        get { lock (_gate) return _trailLength; }
        set { lock (_gate) _trailLength = ClampTrailLength(value); }
    }

    public bool ShowFiltered
    {
        get { lock (_gate) return _showFiltered; }
        set { lock (_gate) _showFiltered = value; }
    }

    public bool ShowLine
    {
        get { lock (_gate) return _showLine; }
        set { lock (_gate) _showLine = value; }
    }

    public bool ShowHud
    {
        get { lock (_gate) return _showHud; }
        set { lock (_gate) _showHud = value; }
    }

    /// <summary>Áp dụng cập nhật một phần; trường nào null thì giữ nguyên.</summary>
    public RuntimeConfigDto Apply(RuntimeConfigUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);

        lock (_gate)
        {
            if (update.ConfidenceThreshold is float conf && !float.IsNaN(conf))
            {
                _confidence = ClampConfidence(conf);
            }

            if (update.IouThreshold is float iou && !float.IsNaN(iou))
            {
                _iou = ClampIou(iou);
            }

            if (update.ShowBoxes is bool showBoxes)
            {
                _showBoxes = showBoxes;
            }

            if (update.TrailsEnabled is bool trailsEnabled)
            {
                _trailsEnabled = trailsEnabled;
            }

            if (update.TrailLength is int trailLength)
            {
                _trailLength = ClampTrailLength(trailLength);
            }

            if (update.ShowFiltered is bool showFiltered)
            {
                _showFiltered = showFiltered;
            }

            if (update.ShowLine is bool showLine)
            {
                _showLine = showLine;
            }

            if (update.ShowHud is bool showHud)
            {
                _showHud = showHud;
            }

            return SnapshotUnsafe();
        }
    }

    /// <summary>Đưa mọi tham số về giá trị trong appsettings.json.</summary>
    public RuntimeConfigDto Reset()
    {
        lock (_gate)
        {
            _confidence = _defaultConfidence;
            _iou = _defaultIou;
            _showBoxes = true;
            _trailsEnabled = _defaultTrailsEnabled;
            _trailLength = _defaultTrailLength;
            _showFiltered = false;
            _showLine = true;
            _showHud = true;
            return SnapshotUnsafe();
        }
    }

    public RuntimeConfigDto Snapshot()
    {
        lock (_gate)
        {
            return SnapshotUnsafe();
        }
    }

    private RuntimeConfigDto SnapshotUnsafe() => new(
        _confidence,
        _iou,
        _showBoxes,
        _trailsEnabled,
        _trailLength,
        _showFiltered,
        _showLine,
        _showHud);

    private static float ClampConfidence(float value) =>
        float.IsNaN(value) ? MinConfidence : Math.Clamp(value, MinConfidence, MaxConfidence);

    private static float ClampIou(float value) =>
        float.IsNaN(value) ? MinIou : Math.Clamp(value, MinIou, MaxIou);

    private static int ClampTrailLength(int value) => Math.Clamp(value, MinTrailLength, MaxTrailLength);
}
