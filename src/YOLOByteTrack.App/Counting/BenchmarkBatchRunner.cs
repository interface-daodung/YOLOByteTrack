using YOLOByteTrack.App.Configuration;

namespace YOLOByteTrack.App.Counting;

public sealed record BenchmarkAllRequest(
    double? DurationSec = null,
    bool? RealTimePacing = null,
    string[]? ModelIds = null,
    bool? RestoreOriginal = null);

public sealed record BenchmarkBatchStatus(
    bool Running,
    string Phase,
    string RunId,
    int CurrentIndex,
    int TotalModels,
    string CurrentModelId,
    string CurrentModelName,
    double DurationSec,
    double ElapsedSec,
    double RemainingSec,
    double OverallProgressPct,
    bool RealTimePacing,
    long ProcessedFrames,
    long SkippedFrames,
    double SkipPct,
    double CurrentFps,
    double AvgInferMs,
    string BestModelId,
    string BestModelName,
    string Message,
    string BenchmarksFilePath,
    IReadOnlyList<BenchmarkRecord> Results);

public sealed record BenchmarkMetricsSnapshot(
    double WallElapsedSec,
    double ConveyorElapsedSec,
    long ProcessedFrames,
    long SkippedFrames,
    double AvgInferMs,
    long TotalDetections,
    int Cam1Count,
    int Cam2Count,
    int FusionCount,
    int TotalTrackIds,
    int GroundTruth,
    Dictionary<string, int> Cam1ByClass,
    Dictionary<string, int> Cam2ByClass,
    Dictionary<string, int> FusionByClass,
    Dictionary<string, int> GroundTruthByClass,
    string Device = "",
    string Provider = "");

/// <summary>
/// Điều phối chạy Benchmark tuần tự tất cả model trong models/model.json trên cùng thời lượng
/// dây chuyền thực tế (hỗ trợ skip frame khi model nặng), tự động lưu kết quả từng model và
/// chỉ ra model tốt nhất.
/// </summary>
public sealed class BenchmarkBatchRunner
{
    public const double DefaultDurationSec = 120.0;
    public const double MinDurationSec = 15.0;
    public const double MaxDurationSec = 1800.0;

    private readonly object _gate = new();
    private readonly BenchmarkStore _store;
    private List<ModelCatalogEntry> _queue = [];
    private readonly List<BenchmarkRecord> _results = [];

    private bool _running;
    private bool _stopRequested;
    private bool _restoreOriginal = true;
    private bool _realTimePacing = true;
    private string _phase = "idle";
    private string _runId = string.Empty;
    private int _currentIndex = -1;
    private string _currentModelId = string.Empty;
    private string _currentModelName = string.Empty;
    private string _originalModelId = string.Empty;
    private double _durationSec = DefaultDurationSec;
    private double _elapsedSec;
    private long _processedFrames;
    private long _skippedFrames;
    private double _currentFps;
    private double _avgInferMs;
    private string _bestModelId = string.Empty;
    private string _bestModelName = string.Empty;
    private string _message = string.Empty;

    private TaskCompletionSource<BenchmarkMetricsSnapshot>? _currentRunTcs;
    private bool _warmupDone;

    public BenchmarkBatchRunner(BenchmarkStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public bool IsRunning
    {
        get { lock (_gate) { return _running; } }
    }

    /// <summary>True trong lúc đang nạp model hoặc kết thúc batch: vòng lặp chính tạm dừng xử lý frame.</summary>
    public bool ShouldPausePipelineLoop
    {
        get
        {
            lock (_gate)
            {
                return _running && _phase is "switching" or "restoring";
            }
        }
    }

    /// <summary>True khi batch đang ở pha warmup 1 frame ngay sau khi nạp model mới.</summary>
    public bool NeedsWarmupFrame
    {
        get
        {
            lock (_gate)
            {
                return _running && _phase == "warmup" && !_warmupDone;
            }
        }
    }

    /// <summary>True khi batch đang đo thời gian thật cho model hiện tại.</summary>
    public bool IsMeasuringCurrentModel
    {
        get
        {
            lock (_gate)
            {
                return _running && _phase == "running";
            }
        }
    }

    public double CurrentDurationSec
    {
        get { lock (_gate) { return _durationSec; } }
    }

    public bool CurrentRealTimePacing
    {
        get { lock (_gate) { return _realTimePacing; } }
    }

    public bool TryStart(
        IReadOnlyList<ModelCatalogEntry> catalog,
        string originalModelId,
        BenchmarkAllRequest? request,
        Func<string, Task<(bool Ok, string? Error)>> switchModelAsync,
        Func<bool, Task<(bool Ok, string? Error)>> prepareVideoModeAsync,
        Action resetForNextModel,
        out string error)
    {
        error = string.Empty;
        if (catalog.Count == 0)
        {
            error = "Danh mục model trống.";
            return false;
        }

        double durationSec = Math.Clamp(request?.DurationSec ?? DefaultDurationSec, MinDurationSec, MaxDurationSec);
        bool realTimePacing = request?.RealTimePacing ?? true;
        bool restoreOriginal = request?.RestoreOriginal ?? true;
        var selected = SelectModels(catalog, request?.ModelIds);
        if (selected.Count == 0)
        {
            error = "Không có model nào được chọn để benchmark.";
            return false;
        }

        lock (_gate)
        {
            if (_running)
            {
                error = "Đang có một đợt Benchmark All khác đang chạy.";
                return false;
            }

            _running = true;
            _stopRequested = false;
            _restoreOriginal = restoreOriginal;
            _realTimePacing = realTimePacing;
            _durationSec = durationSec;
            _originalModelId = originalModelId;
            _queue = selected;
            _results.Clear();
            _runId = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
            _currentIndex = -1;
            _currentModelId = string.Empty;
            _currentModelName = string.Empty;
            _elapsedSec = 0;
            _processedFrames = 0;
            _skippedFrames = 0;
            _currentFps = 0;
            _avgInferMs = 0;
            _bestModelId = string.Empty;
            _bestModelName = string.Empty;
            _phase = "switching";
            _warmupDone = false;
            _message = $"Chuẩn bị benchmark {selected.Count} model ({durationSec:F0}s/model, {(realTimePacing ? "skip frame theo dây chuyền thật" : "chạy tuần tự không skip")})…";
        }

        _ = Task.Run(() => RunBatchAsync(switchModelAsync, prepareVideoModeAsync, resetForNextModel));
        return true;
    }

    public bool RequestStop()
    {
        TaskCompletionSource<BenchmarkMetricsSnapshot>? tcs;
        lock (_gate)
        {
            if (!_running)
            {
                return false;
            }

            _stopRequested = true;
            _message = "Đang dừng Benchmark All…";
            tcs = _currentRunTcs;
        }

        tcs?.TrySetCanceled();
        return true;
    }

    public void NotifyWarmupComplete(Action resetForNextModel)
    {
        lock (_gate)
        {
            if (!_running || _phase != "warmup")
            {
                return;
            }

            _warmupDone = true;
            _elapsedSec = 0;
            _processedFrames = 0;
            _skippedFrames = 0;
            _currentFps = 0;
            _avgInferMs = 0;
            _phase = "running";
            _message = $"Đang đo [{_currentIndex + 1}/{_queue.Count}] {_currentModelName}…";
        }

        resetForNextModel();
    }

    public void ReportProgress(double conveyorElapsedSec, long processedFrames, long skippedFrames, double currentFps, double avgInferMs)
    {
        lock (_gate)
        {
            if (!_running || _phase != "running")
            {
                return;
            }

            _elapsedSec = conveyorElapsedSec;
            _processedFrames = processedFrames;
            _skippedFrames = skippedFrames;
            _currentFps = currentFps;
            _avgInferMs = avgInferMs;
        }
    }

    public void CompleteCurrentModel(BenchmarkMetricsSnapshot metrics)
    {
        TaskCompletionSource<BenchmarkMetricsSnapshot>? tcs;
        lock (_gate)
        {
            if (!_running || _phase != "running")
            {
                return;
            }

            tcs = _currentRunTcs;
        }

        tcs?.TrySetResult(metrics);
    }

    public BenchmarkBatchStatus GetStatus()
    {
        lock (_gate)
        {
            int total = _queue.Count;
            double modelFrac = _durationSec > 0 ? Math.Clamp(_elapsedSec / _durationSec, 0.0, 1.0) : 0.0;
            double completedModels = _phase is "done" ? total : Math.Max(0, _currentIndex);
            double overallPct = total > 0
                ? Math.Clamp(((completedModels + (_phase == "running" ? modelFrac : 0.0)) / total) * 100.0, 0.0, 100.0)
                : 0.0;
            double remaining = _phase == "running" ? Math.Max(0.0, _durationSec - _elapsedSec) : 0.0;
            long denom = _processedFrames + _skippedFrames;
            double skipPct = denom > 0 ? Math.Round(_skippedFrames * 100.0 / denom, 1) : 0.0;

            return new BenchmarkBatchStatus(
                _running,
                _phase,
                _runId,
                _currentIndex >= 0 ? _currentIndex + 1 : 0,
                total,
                _currentModelId,
                _currentModelName,
                _durationSec,
                Math.Round(_elapsedSec, 1),
                Math.Round(remaining, 1),
                Math.Round(overallPct, 1),
                _realTimePacing,
                _processedFrames,
                _skippedFrames,
                skipPct,
                Math.Round(_currentFps, 1),
                Math.Round(_avgInferMs, 1),
                _bestModelId,
                _bestModelName,
                _message,
                _store.FilePath,
                _results.ToArray());
        }
    }

    private async Task RunBatchAsync(
        Func<string, Task<(bool Ok, string? Error)>> switchModelAsync,
        Func<bool, Task<(bool Ok, string? Error)>> prepareVideoModeAsync,
        Action resetForNextModel)
    {
        bool stopped = false;
        string runId;
        double durationSec;
        bool realTimePacing;
        bool restoreOriginal;
        string originalModelId;
        List<ModelCatalogEntry> queue;

        lock (_gate)
        {
            runId = _runId;
            durationSec = _durationSec;
            realTimePacing = _realTimePacing;
            restoreOriginal = _restoreOriginal;
            originalModelId = _originalModelId;
            queue = _queue.ToList();
        }

        try
        {
            var prep = await prepareVideoModeAsync(realTimePacing).ConfigureAwait(false);
            if (!prep.Ok)
            {
                lock (_gate)
                {
                    _phase = "error";
                    _message = prep.Error ?? "Không thể chuyển sang chế độ Video Benchmark.";
                    _running = false;
                }
                return;
            }

            for (int i = 0; i < queue.Count; i++)
            {
                if (IsStopRequested())
                {
                    stopped = true;
                    break;
                }

                var entry = queue[i];
                var tcs = new TaskCompletionSource<BenchmarkMetricsSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (_gate)
                {
                    _currentIndex = i;
                    _currentModelId = entry.Id;
                    _currentModelName = entry.Name;
                    _phase = "switching";
                    _warmupDone = false;
                    _elapsedSec = 0;
                    _processedFrames = 0;
                    _skippedFrames = 0;
                    _currentFps = 0;
                    _avgInferMs = 0;
                    _currentRunTcs = tcs;
                    _message = $"Đang nạp [{i + 1}/{queue.Count}] {entry.Name}…";
                }

                var swRes = await switchModelAsync(entry.Id).ConfigureAwait(false);
                if (!swRes.Ok)
                {
                    var errRec = new BenchmarkRecord(
                        entry.Id,
                        entry.Name,
                        0,
                        0,
                        0,
                        0,
                        $"batch:{runId} · lỗi nạp: {swRes.Error}",
                        DateTimeOffset.UtcNow,
                        Mode: "video",
                        DurationSec: durationSec,
                        RealTimePacing: realTimePacing,
                        Status: "error",
                        RunId: runId);
                    _store.Add(errRec);
                    lock (_gate)
                    {
                        _results.Add(errRec);
                        _message = $"Bỏ qua {entry.Name} do lỗi nạp: {swRes.Error}";
                    }
                    continue;
                }

                if (IsStopRequested())
                {
                    stopped = true;
                    break;
                }

                // Reset pipeline và chạy 1 frame warmup trước khi bắt đầu đếm thời gian dây chuyền.
                resetForNextModel();
                lock (_gate)
                {
                    _phase = "warmup";
                    _warmupDone = false;
                    _message = $"Đang khởi động (warmup) [{i + 1}/{queue.Count}] {entry.Name}…";
                }

                BenchmarkMetricsSnapshot metrics;
                try
                {
                    metrics = await tcs.Task.ConfigureAwait(false);
                }
                catch (TaskCanceledException)
                {
                    stopped = true;
                    break;
                }

                var record = BuildRecord(entry, metrics, durationSec, realTimePacing, runId);
                _store.Add(record);

                lock (_gate)
                {
                    _results.Add(record);
                    var best = PickBest(_results);
                    _bestModelId = best?.ModelId ?? string.Empty;
                    _bestModelName = best?.ModelName ?? string.Empty;
                }
            }

            if (restoreOriginal && !string.IsNullOrWhiteSpace(originalModelId) && originalModelId != "-")
            {
                lock (_gate)
                {
                    _phase = "restoring";
                    _message = "Đang khôi phục model ban đầu…";
                }

                await switchModelAsync(originalModelId).ConfigureAwait(false);
                resetForNextModel();
            }

            lock (_gate)
            {
                var best = PickBest(_results);
                _bestModelId = best?.ModelId ?? string.Empty;
                _bestModelName = best?.ModelName ?? string.Empty;
                _phase = stopped ? "stopped" : "done";
                _elapsedSec = stopped ? _elapsedSec : _durationSec;
                _message = stopped
                    ? $"Đã dừng sau {_results.Count}/{queue.Count} model. Kết quả đã lưu."
                    : best is not null
                        ? $"Hoàn tất {queue.Count} model! Tốt nhất: {best.ModelName} (Tổng {best.AccuracyPct:F1}% · Lớp {best.PerClassAccuracyPct:F1}% · {best.Fps:F1} FPS · skip {best.SkipPct:F1}%)."
                        : $"Hoàn tất {queue.Count} model. Đã lưu kết quả vào benchmarks.json.";
                _running = false;
                _currentRunTcs = null;
            }
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _phase = "error";
                _message = $"Lỗi Benchmark All: {ex.Message}";
                _running = false;
                _currentRunTcs = null;
            }
        }
    }

    private bool IsStopRequested()
    {
        lock (_gate) { return _stopRequested; }
    }

    public static List<ModelCatalogEntry> SelectModels(IReadOnlyList<ModelCatalogEntry> catalog, string[]? modelIds)
    {
        if (modelIds is null || modelIds.Length == 0)
        {
            return catalog.ToList();
        }

        var wanted = new HashSet<string>(modelIds.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()),
            StringComparer.OrdinalIgnoreCase);
        return catalog.Where(m => wanted.Contains(m.Id)).ToList();
    }

    public static BenchmarkRecord BuildRecord(
        ModelCatalogEntry entry,
        BenchmarkMetricsSnapshot m,
        double targetDurationSec,
        bool realTimePacing,
        string runId)
    {
        double avgFps = m.WallElapsedSec > 0.05 ? Math.Round(m.ProcessedFrames / m.WallElapsedSec, 2) : 0.0;
        long totalFramesSpan = m.ProcessedFrames + m.SkippedFrames;
        double skipPct = totalFramesSpan > 0 ? Math.Round(m.SkippedFrames * 100.0 / totalFramesSpan, 2) : 0.0;
        double acc = ComputeAccuracyPct(m.FusionCount, m.GroundTruth);
        double perClassAcc = ComputePerClassAccuracy(m.FusionByClass, m.GroundTruthByClass);
        string pacingLabel = realTimePacing ? "RT-skip" : "seq";
        string devTag = string.IsNullOrWhiteSpace(m.Device) ? "" : $"{m.Device.ToUpperInvariant()} · ";
        string notes = $"batch · {devTag}{pacingLabel} · {m.ConveyorElapsedSec:F0}s (wall {m.WallElapsedSec:F0}s) · skip {skipPct:F1}%";

        return new BenchmarkRecord(
            entry.Id,
            entry.Name,
            avgFps,
            m.FusionCount,
            m.GroundTruth,
            acc,
            notes,
            DateTimeOffset.UtcNow,
            Cam1Count: m.Cam1Count,
            Cam2Count: m.Cam2Count,
            TotalTrackIds: m.TotalTrackIds,
            PerClassAccuracyPct: perClassAcc,
            Mode: "video",
            DurationSec: Math.Round(m.ConveyorElapsedSec > 0 ? m.ConveyorElapsedSec : targetDurationSec, 1),
            ProcessedFrames: m.ProcessedFrames,
            SkippedFrames: m.SkippedFrames,
            SkipPct: skipPct,
            AvgInferMs: Math.Round(m.AvgInferMs, 1),
            TotalDetections: m.TotalDetections,
            RealTimePacing: realTimePacing,
            Status: "ok",
            RunId: runId,
            Cam1ByClass: new Dictionary<string, int>(m.Cam1ByClass, StringComparer.OrdinalIgnoreCase),
            Cam2ByClass: new Dictionary<string, int>(m.Cam2ByClass, StringComparer.OrdinalIgnoreCase),
            FusionByClass: new Dictionary<string, int>(m.FusionByClass, StringComparer.OrdinalIgnoreCase),
            GroundTruthByClass: new Dictionary<string, int>(m.GroundTruthByClass, StringComparer.OrdinalIgnoreCase),
            Device: m.Device,
            Provider: m.Provider);
    }

    public static double ComputeAccuracyPct(int counted, int groundTruth)
    {
        if (groundTruth <= 0)
        {
            return 0.0;
        }

        return Math.Round(Math.Max(0.0, 1.0 - Math.Abs(counted - groundTruth) / (double)groundTruth) * 100.0, 2);
    }

    public static double ComputePerClassAccuracy(IReadOnlyDictionary<string, int> pred, IReadOnlyDictionary<string, int> gt)
    {
        var expectedClasses = gt.Where(kv => kv.Value > 0).ToList();
        if (expectedClasses.Count == 0)
        {
            return 0.0;
        }

        double sum = 0.0;
        foreach (var (cls, expected) in expectedClasses)
        {
            int actual = pred.TryGetValue(cls, out var v) ? v : 0;
            sum += Math.Max(0.0, 1.0 - Math.Abs(actual - expected) / (double)expected);
        }

        return Math.Round((sum / expectedClasses.Count) * 100.0, 2);
    }

    /// <summary>Chọn model tốt nhất: ưu tiên độ chính xác theo lớp, sau đó độ chính xác tổng, cuối cùng FPS.</summary>
    public static BenchmarkRecord? PickBest(IEnumerable<BenchmarkRecord> records)
    {
        return records
            .Where(r => string.Equals(r.Status, "ok", StringComparison.OrdinalIgnoreCase) && r.GroundTruth > 0)
            .OrderByDescending(r => r.PerClassAccuracyPct)
            .ThenByDescending(r => r.AccuracyPct)
            .ThenByDescending(r => r.Fps)
            .FirstOrDefault();
    }
}
