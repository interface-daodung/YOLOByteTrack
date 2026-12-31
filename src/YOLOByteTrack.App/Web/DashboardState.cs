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
    public string DeviceId { get; init; } = "cpu";
    public string DeviceKind { get; init; } = "cpu";
    public string DeviceName { get; init; } = "-";
    public string DeviceProvider { get; init; } = "-";
    public string BackendName { get; init; } = ComputeDeviceCatalog.BackendName;
    public string Mode { get; init; } = "rtsp";
    public long FrameIdx { get; init; }
    public long TotalFrames { get; init; }
    public long LoopCount { get; init; } = 1;
    public double SimTimeSec { get; init; }
    public double VideoFps { get; init; }
    public bool RealTimePacing { get; init; }
    public long ProcessedFrames { get; init; }
    public long SkippedFrames { get; init; }
    public double SkipPct { get; init; }
    public double AvgInferMs { get; init; }
    public double ConveyorElapsedSec { get; init; }
    public string Direction { get; init; } = "-";
    public int Cam1Total { get; init; }
    public int Cam2Total { get; init; }
    public int FusionTotal { get; init; }
    public int Cam1Ids { get; init; }
    public int Cam2Ids { get; init; }
    public int Cam2ActiveTracks { get; init; }
    public Dictionary<string, int> Cam1ByClass { get; init; } = [];
    public Dictionary<string, int> Cam2ByClass { get; init; } = [];
    public Dictionary<string, int> FusionByClass { get; init; } = [];
    public int GroundTruth { get; init; }
    public int GroundTruthClusters { get; init; }
    public Dictionary<string, int> GroundTruthByClass { get; init; } = [];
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
    private byte[]? _cam2Jpeg;
    private long _cam2Sequence;
    private int _cam1Viewers;
    private int _cam2Viewers;
    private int _cam1Total;
    private int _cam2Total;
    private int _fusionTotal;
    private int _cam1Ids;
    private int _cam2Ids;
    private int _cam2ActiveTracks;
    private Dictionary<string, int> _cam1ByClass = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, int> _cam2ByClass = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, int> _fusionByClass = new(StringComparer.OrdinalIgnoreCase);
    private int _groundTruth;
    private int _groundTruthClusters;
    private Dictionary<string, int> _groundTruthByClass = new(StringComparer.OrdinalIgnoreCase);
    private string _source = "-";
    private string _sourceType = "-";
    private string? _rtspUrl;
    private string _mode = "rtsp";
    private long _frameIdx;
    private long _totalFrames;
    private long _loopCount = 1;
    private double _simTimeSec;
    private double _videoFps;
    private bool _realTimePacing = true;
    private long _processedFrames;
    private long _skippedFrames;
    private double _avgInferMs;
    private double _conveyorElapsedSec;
    private string _direction = "-";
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
    private string _deviceId = "cpu";
    private string _deviceKind = "cpu";
    private string _deviceName = "-";
    private string _deviceProvider = "-";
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

    /// <summary>Cập nhật thiết bị suy luận thực tế (CPU / VGA / iGPU) và provider đang chạy.</summary>
    public void SetDevice(string id, string kind, string name, string provider)
    {
        lock (_gate)
        {
            _deviceId = id;
            _deviceKind = kind;
            _deviceName = name;
            _deviceProvider = provider;
        }
    }

    public void SetMode(string mode, string direction)
    {
        lock (_gate)
        {
            _mode = mode;
            _direction = direction;
            if (!string.Equals(mode, "video", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(mode, "bottle", StringComparison.OrdinalIgnoreCase))
            {
                _frameIdx = 0;
                _totalFrames = 0;
                _loopCount = 1;
                _simTimeSec = 0;
                _videoFps = 0;
            }
        }
    }

    public void SetLoopProgress(long frameIdx, long totalFrames, long loopCount, double simTimeSec, double videoFps)
    {
        lock (_gate)
        {
            _frameIdx = frameIdx;
            _totalFrames = totalFrames;
            _loopCount = loopCount;
            _simTimeSec = simTimeSec;
            _videoFps = videoFps;
        }
    }

    public void SetPacingMetrics(bool realTimePacing, long processedFrames, long skippedFrames, double avgInferMs, double conveyorElapsedSec)
    {
        lock (_gate)
        {
            _realTimePacing = realTimePacing;
            _processedFrames = processedFrames;
            _skippedFrames = skippedFrames;
            _avgInferMs = avgInferMs;
            _conveyorElapsedSec = conveyorElapsedSec;
        }
    }

    public bool HasCam1Viewers => Volatile.Read(ref _cam1Viewers) > 0;
    public bool HasCam2Viewers => Volatile.Read(ref _cam2Viewers) > 0;

    public void EnterCam1Viewer() => Interlocked.Increment(ref _cam1Viewers);
    public void ExitCam1Viewer() => Interlocked.Decrement(ref _cam1Viewers);
    public void EnterCam2Viewer() => Interlocked.Increment(ref _cam2Viewers);
    public void ExitCam2Viewer() => Interlocked.Decrement(ref _cam2Viewers);

    public void SetGroundTruth(int groundTruth, int clusters, Dictionary<string, int>? byClass)
    {
        lock (_gate)
        {
            _groundTruth = groundTruth;
            _groundTruthClusters = clusters;
            if (byClass is not null)
            {
                _groundTruthByClass = new Dictionary<string, int>(byClass, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    public void SetDualCamMetrics(
        int cam1Total,
        int cam2Total,
        int fusionTotal,
        int cam1Ids,
        int cam2Ids,
        int cam2ActiveTracks,
        Dictionary<string, int>? cam1ByClass = null,
        Dictionary<string, int>? cam2ByClass = null,
        Dictionary<string, int>? fusionByClass = null)
    {
        lock (_gate)
        {
            _cam1Total = cam1Total;
            _cam2Total = cam2Total;
            _fusionTotal = fusionTotal;
            _cam1Ids = cam1Ids;
            _cam2Ids = cam2Ids;
            _cam2ActiveTracks = cam2ActiveTracks;
            if (cam1ByClass is not null) _cam1ByClass = new Dictionary<string, int>(cam1ByClass, StringComparer.OrdinalIgnoreCase);
            if (cam2ByClass is not null) _cam2ByClass = new Dictionary<string, int>(cam2ByClass, StringComparer.OrdinalIgnoreCase);
            if (fusionByClass is not null) _fusionByClass = new Dictionary<string, int>(fusionByClass, StringComparer.OrdinalIgnoreCase);
        }
    }

    public void PublishCam2Frame(byte[]? jpeg)
    {
        if (jpeg is null) return;
        lock (_gate)
        {
            _cam2Jpeg = jpeg;
            _cam2Sequence++;
            Monitor.PulseAll(_gate);
        }
    }

    public (byte[]? Jpeg, long Sequence) WaitForCam2Jpeg(long lastSequence, int timeoutMs, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_cam2Sequence != lastSequence)
            {
                return (_cam2Jpeg, _cam2Sequence);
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
                if (_cam2Sequence != lastSequence)
                {
                    return (_cam2Jpeg, _cam2Sequence);
                }
            }

            return (null, _cam2Sequence);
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
            _frameIdx = 0;
            _loopCount = 1;
            _simTimeSec = 0;
            _processedFrames = 0;
            _skippedFrames = 0;
            _avgInferMs = 0;
            _conveyorElapsedSec = 0;
            _cam1Total = 0;
            _cam2Total = 0;
            _fusionTotal = 0;
            _cam1Ids = 0;
            _cam2Ids = 0;
            _cam2ActiveTracks = 0;
            _cam1ByClass.Clear();
            _cam2ByClass.Clear();
            _fusionByClass.Clear();
            _groundTruth = 0;
            _groundTruthClusters = 0;
            _groundTruthByClass.Clear();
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

    /// <summary>Cập nhật ảnh JPEG preview cam 1 từ luồng render nền mà không làm lệch bộ đếm frame.</summary>
    public void PublishPreviewJpeg(byte[] jpeg)
    {
        lock (_gate)
        {
            _jpeg = jpeg;
            _sequence++;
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
                DeviceId = _deviceId,
                DeviceKind = _deviceKind,
                DeviceName = _deviceName,
                DeviceProvider = _deviceProvider,
                BackendName = ComputeDeviceCatalog.BackendName,
                Mode = _mode,
                FrameIdx = _frameIdx,
                TotalFrames = _totalFrames,
                LoopCount = _loopCount,
                SimTimeSec = Math.Round(_simTimeSec, 2),
                VideoFps = Math.Round(_videoFps, 2),
                RealTimePacing = _realTimePacing,
                ProcessedFrames = _processedFrames,
                SkippedFrames = _skippedFrames,
                SkipPct = (_processedFrames + _skippedFrames) > 0
                    ? Math.Round(_skippedFrames * 100.0 / (_processedFrames + _skippedFrames), 1)
                    : 0.0,
                AvgInferMs = Math.Round(_avgInferMs, 1),
                ConveyorElapsedSec = Math.Round(_conveyorElapsedSec, 1),
                Direction = _direction,
                Cam1Total = _cam1Total,
                Cam2Total = _cam2Total,
                FusionTotal = _fusionTotal,
                Cam1Ids = _cam1Ids,
                Cam2Ids = _cam2Ids,
                Cam2ActiveTracks = _cam2ActiveTracks,
                Cam1ByClass = new Dictionary<string, int>(_cam1ByClass),
                Cam2ByClass = new Dictionary<string, int>(_cam2ByClass),
                FusionByClass = new Dictionary<string, int>(_fusionByClass),
                GroundTruth = _groundTruth,
                GroundTruthClusters = _groundTruthClusters,
                GroundTruthByClass = new Dictionary<string, int>(_groundTruthByClass),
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
