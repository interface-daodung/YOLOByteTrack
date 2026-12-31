using System.Text.Json;

namespace YOLOByteTrack.App.Counting;

/// <summary>
/// Tính đáp án chính xác (Ground Truth) cho video demo dây chuyền chai vuông
/// (<c>data/bottle_conveyor.mp4</c>) dựa trên <c>data/bottle_video_labels.json</c>.
/// Đếm theo đúng số chai có tâm X cắt qua vạch giữa (<c>width / 2</c>) từ trái sang phải.
/// </summary>
public sealed class BottleGroundTruth
{
    private readonly object _gate = new();
    private readonly string _className;
    private readonly int[] _crossingFrames;
    private readonly long _totalFrames;
    private readonly double _fps;

    private int _groundTruth;
    private long _frameIdx;
    private long _loopCount = 1;
    private double _simTimeSec;

    public BottleGroundTruth(string className, int[] crossingFrames, long totalFrames, double fps)
    {
        _className = string.IsNullOrWhiteSpace(className) ? "rounded_bottle" : className;
        _crossingFrames = crossingFrames.OrderBy(f => f).ToArray();
        _totalFrames = totalFrames > 0 ? totalFrames : 360;
        _fps = fps is > 0.1 and <= 240.0 ? fps : 30.0;
    }

    public int CountPerLoop => _crossingFrames.Length;
    public long TotalFrames => _totalFrames;
    public double Fps => _fps;
    public string ClassName => _className;

    public static (string? VideoPath, string? LabelsPath) FindDefaultFiles(params string?[] startDirs)
    {
        string? videoPath = null;
        string? labelsPath = null;

        foreach (var start in startDirs)
        {
            if (string.IsNullOrWhiteSpace(start)) continue;

            DirectoryInfo? dir;
            try
            {
                dir = new DirectoryInfo(Path.GetFullPath(start));
            }
            catch
            {
                continue;
            }

            while (dir is not null)
            {
                if (videoPath is null)
                {
                    var candidate = Path.Combine(dir.FullName, "data", "bottle_conveyor.mp4");
                    if (File.Exists(candidate)) videoPath = candidate;
                }

                if (labelsPath is null)
                {
                    var candidate = Path.Combine(dir.FullName, "data", "bottle_video_labels.json");
                    if (File.Exists(candidate)) labelsPath = candidate;
                }

                if (videoPath is not null && labelsPath is not null)
                {
                    return (videoPath, labelsPath);
                }

                dir = dir.Parent;
            }
        }

        return (videoPath, labelsPath);
    }

    public static BottleGroundTruth LoadFromLabelsOrDefault(string? labelsPath)
    {
        if (string.IsNullOrWhiteSpace(labelsPath) || !File.Exists(labelsPath))
        {
            return new BottleGroundTruth("rounded_bottle", [], 360, 30.0);
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(labelsPath));
            var root = doc.RootElement;

            int width = root.TryGetProperty("width", out var wEl) ? wEl.GetInt32() : 1280;
            double fps = root.TryGetProperty("fps", out var fpsEl) ? fpsEl.GetDouble() : 30.0;
            long totalFrames = root.TryGetProperty("totalFrames", out var tfEl) ? tfEl.GetInt64() : 360;
            string className = root.TryGetProperty("className", out var cnEl)
                ? (cnEl.GetString() ?? "rounded_bottle")
                : "rounded_bottle";

            double midX = width / 2.0;
            var prevX = new Dictionary<int, double>();
            var crossings = new List<int>();

            if (root.TryGetProperty("frames", out var framesEl) && framesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var frameEl in framesEl.EnumerateArray())
                {
                    int frameNum = frameEl.TryGetProperty("frame", out var fEl) ? fEl.GetInt32() : 0;
                    if (!frameEl.TryGetProperty("boxes", out var boxesEl) || boxesEl.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (var boxEl in boxesEl.EnumerateArray())
                    {
                        int id = boxEl.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : 0;
                        double x0 = boxEl.TryGetProperty("x0", out var x0El) ? x0El.GetDouble() : 0;
                        double x1 = boxEl.TryGetProperty("x1", out var x1El) ? x1El.GetDouble() : 0;
                        double cx = (x0 + x1) / 2.0;

                        if (prevX.TryGetValue(id, out double oldX) && oldX < midX && cx >= midX)
                        {
                            crossings.Add(frameNum);
                        }

                        prevX[id] = cx;
                    }
                }
            }

            return new BottleGroundTruth(className, crossings.ToArray(), totalFrames, fps);
        }
        catch
        {
            return new BottleGroundTruth("rounded_bottle", [], 360, 30.0);
        }
    }

    public GroundTruthSnapshot UpdateForFrame(long frameIdx, double videoFps, long totalFrames)
    {
        lock (_gate)
        {
            double fps = videoFps is > 0.1 and <= 240.0 ? videoFps : _fps;
            long framesPerLoop = totalFrames > 0 ? totalFrames : _totalFrames;
            long loopsCompleted = framesPerLoop > 0 ? frameIdx / framesPerLoop : 0;
            long frameInLoop = framesPerLoop > 0 ? frameIdx % framesPerLoop : 0;

            int crossedInCurrentLoop = 0;
            for (int i = 0; i < _crossingFrames.Length; i++)
            {
                if (_crossingFrames[i] <= frameInLoop) crossedInCurrentLoop++;
                else break;
            }

            _groundTruth = (int)(loopsCompleted * _crossingFrames.Length + crossedInCurrentLoop);
            _frameIdx = frameIdx;
            _loopCount = loopsCompleted + 1;
            _simTimeSec = Math.Round(frameInLoop / fps, 2);

            return SnapshotUnsafe("bottle-labels");
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _groundTruth = 0;
            _frameIdx = 0;
            _loopCount = 1;
            _simTimeSec = 0;
        }
    }

    public GroundTruthSnapshot Snapshot(string source = "bottle-labels")
    {
        lock (_gate)
        {
            return SnapshotUnsafe(source);
        }
    }

    private GroundTruthSnapshot SnapshotUnsafe(string source)
    {
        var byClass = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (_groundTruth > 0)
        {
            byClass[_className] = _groundTruth;
        }

        return new GroundTruthSnapshot(
            _groundTruth,
            _groundTruth,
            1,
            _simTimeSec,
            _frameIdx,
            _totalFrames,
            _loopCount,
            Math.Round(_fps, 2),
            source,
            byClass);
    }
}
