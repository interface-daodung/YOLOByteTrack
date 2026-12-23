using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Counting;

namespace YOLOByteTrack.App.Web;

public sealed record RecentCountDto(string Time, int TrackId, string ClassName, int Total);

public sealed class DashboardSnapshot
{
    public int Total { get; init; }
    public Dictionary<string, int> ByClass { get; init; } = [];
    public double Fps { get; init; }
    public int ActiveTracks { get; init; }
    public long Detections { get; init; }
    public long Frames { get; init; }
    public string Source { get; init; } = "-";
    public string SourceType { get; init; } = "-";
    public string? RtspUrl { get; init; }
    public string ModelId { get; init; } = "-";
    public string ModelName { get; init; } = "-";
    public bool Connected { get; init; }
    /// <summary>Camera còn sống: vừa có khung hình mới và không bị ping thất bại kéo dài.</summary>
    public bool CameraOnline { get; init; }
    public bool? PingOk { get; init; }
    public int? PingMs { get; init; }
    public string? PingTarget { get; init; }
    public RuntimeConfigDto? Config { get; init; }
    public int UptimeSeconds { get; init; }
    public string? LastFrameAge { get; init; }
    public string StartedAt { get; init; } = string.Empty;
    public IReadOnlyList<RecentCountDto> Recent { get; init; } = [];
}

/// <summary>
/// Trạng thái runtime dùng chung giữa vòng lặp đếm (thread chính) và web dashboard.
/// Mọi truy cập đều được khóa để an toàn đa luồng.
/// </summary>
public sealed class DashboardState
{
    private const int MaxRecent = 40;

    private readonly object _gate = new();
    private readonly Dictionary<string, int> _byClass = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RecentCountDto> _recent = [];

    private byte[]? _jpeg;
    private long _sequence;
    private string _source = "-";
    private string _sourceType = "-";
    private string? _rtspUrl;
    private DateTime _startedAt = DateTime.Now;
    private DateTime? _lastFrameAt;
    private double _fps;
    private int _activeTracks;
    private long _detections;
    private long _frames;
    private int _total;
    private bool? _pingOk;
    private int? _pingMs;
    private string? _pingTarget;
    private string _modelId = "-";
    private string _modelName = "-";
    private RuntimeSettings? _runtime;

    /// <summary>Gắn cấu hình runtime để /api/stats trả kèm trạng thái các nút điều khiển demo.</summary>
    public void AttachRuntime(RuntimeSettings runtime)
    {
        lock (_gate)
        {
            _runtime = runtime;
        }
    }

    /// <summary>Cập nhật kết quả ping camera gần nhất (ok = null: chưa có / nguồn cục bộ).</summary>
    public void SetCameraPing(bool? ok, int? latencyMs, string? target)
    {
        lock (_gate)
        {
            _pingOk = ok;
            _pingMs = latencyMs;
            _pingTarget = target;
        }
    }

    public void SetSource(string sourceName, string? sourceType = null, string? rtspUrl = null)
    {
        lock (_gate)
        {
            _source = sourceName;
            if (!string.IsNullOrWhiteSpace(sourceType))
            {
                _sourceType = sourceType;
            }

            _rtspUrl = string.IsNullOrWhiteSpace(rtspUrl) ? null : rtspUrl;
        }
    }

    /// <summary>Cập nhật model ONNX đang chạy (đổi từ dashboard hoặc lúc khởi động).</summary>
    public void SetModel(string id, string name)
    {
        lock (_gate)
        {
            _modelId = id;
            _modelName = name;
        }
    }

    /// <summary>Đặt lại số đếm và thời điểm bắt đầu (nút Reset trên dashboard).</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _total = 0;
            _frames = 0;
            _detections = 0;
            _byClass.Clear();
            _recent.Clear();
            _startedAt = DateTime.Now;
            _fps = 0;
            _activeTracks = 0;
        }
    }

    public void PublishFrame(byte[]? jpeg, double fps, int activeTracks, int detected)
    {
        lock (_gate)
        {
            if (jpeg is not null)
            {
                _jpeg = jpeg;
                _sequence++;
            }

            _fps = fps;
            _activeTracks = activeTracks;
            _detections += detected;
            _frames++;
            _lastFrameAt = DateTime.Now;

            Monitor.PulseAll(_gate);
        }
    }

    public void AddCount(CountEvent ev)
    {
        lock (_gate)
        {
            _total = ev.TotalCount;
            _byClass[ev.ClassName] = _byClass.GetValueOrDefault(ev.ClassName) + 1;
            _recent.Insert(0, new RecentCountDto(
                ev.Timestamp.ToString("HH:mm:ss"),
                ev.TrackId,
                ev.ClassName,
                ev.TotalCount));

            if (_recent.Count > MaxRecent)
            {
                _recent.RemoveRange(MaxRecent, _recent.Count - MaxRecent);
            }
        }
    }

    public byte[]? CurrentJpeg()
    {
        lock (_gate)
        {
            return _jpeg;
        }
    }

    /// <summary>
    /// Chờ khung hình mới hơn <paramref name="lastSequence"/>. Trả về null nếu hết thời gian chờ
    /// (client MJPEG sẽ tiếp tục chờ thay vì gửi lặp lại cùng một ảnh).
    /// </summary>
    public (byte[]? Jpeg, long Sequence) WaitForJpeg(long lastSequence, int timeoutMs, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_sequence != lastSequence)
            {
                return (_jpeg, _sequence);
            }

            long deadline = Environment.TickCount64 + timeoutMs;
            while (!ct.IsCancellationRequested)
            {
                long remaining = deadline - Environment.TickCount64;
                if (remaining <= 0)
                {
                    break;
                }

                Monitor.Wait(_gate, (int)Math.Min(remaining, 250));
                if (_sequence != lastSequence)
                {
                    return (_jpeg, _sequence);
                }
            }

            return (null, _sequence);
        }
    }

    public DashboardSnapshot Snapshot()
    {
        lock (_gate)
        {
            var now = DateTime.Now;
            double? frameAge = _lastFrameAt is null ? null : (now - _lastFrameAt.Value).TotalSeconds;
            bool connected = frameAge is < 4.0;
            // Ping thất bại + khung hình cũ => camera mất kết nối. Nếu khung hình vẫn về đều
            // (vd mạng chặn ICMP) thì vẫn coi là camera đang sống.
            bool cameraOnline = connected && (_pingOk != false || frameAge < 2.0);

            return new DashboardSnapshot
            {
                Total = _total,
                ByClass = new Dictionary<string, int>(_byClass),
                Fps = Math.Round(_fps, 1),
                ActiveTracks = _activeTracks,
                Detections = _detections,
                Frames = _frames,
                Source = _source,
                SourceType = _sourceType,
                RtspUrl = _rtspUrl,
                ModelId = _modelId,
                ModelName = _modelName,
                Connected = connected,
                CameraOnline = cameraOnline,
                PingOk = _pingOk,
                PingMs = _pingMs,
                PingTarget = _pingTarget,
                Config = _runtime?.Snapshot(),
                UptimeSeconds = (int)Math.Max(0, (now - _startedAt).TotalSeconds),
                LastFrameAge = frameAge is null ? null : $"{frameAge.Value:F1}s",
                StartedAt = _startedAt.ToString("yyyy-MM-dd HH:mm:ss"),
                Recent = _recent.ToArray(),
            };
        }
    }
}
