using System.Text.RegularExpressions;

namespace YOLOByteTrack.App.Counting;

public sealed record GroundTruthSnapshot(
    int GroundTruth,
    int Clusters,
    int ClusterSize,
    double SimTimeSec,
    long FrameIdx,
    long TotalFrames,
    long LoopCount,
    double VideoFps,
    string Source,
    Dictionary<string, int> ByClass);

/// <summary>
/// Tính đáp án chính xác (Ground Truth) theo đúng phương trình chuyển động xác định trong
/// tools/paintline3d/scene.js dựa trên chỉ số frame (frameIdx / videoFps), không phụ thuộc
/// đồng hồ thực (wall-clock) nên không bao giờ lệch pha khi model chạy chậm hay nhanh.
/// </summary>
public sealed partial class PaintlineGroundTruth
{
    private sealed class RackState(string className, double baseX)
    {
        public string ClassName { get; } = className;
        public double BaseX { get; } = baseX;
        public double? PrevX { get; set; }
        public bool PendingInitialHalf { get; set; }
    }

    private static readonly string[] DefaultPartNames =
    [
        "COVER_HANDLE_FRONT", "OVER_HEAD_LIGHT", "COVER_MASK", "COVER_FRONT_SHIELD", "FENDER_FRONT",
        "COVER_SIDE_UPR_LH", "COVER_SIDE_UPR_RH", "COVER_BODY_LH", "COVER_BODY_RH", "COVER_CENTER", "COVER_TAIL_LIGHT",
    ];

    private readonly object _gate = new();
    private readonly int _clusterSize;
    private readonly double _wrap;
    private readonly double _duration;
    private readonly RackState[] _racks;
    private readonly Dictionary<string, int> _byClass = new(StringComparer.OrdinalIgnoreCase);

    private int _groundTruth;
    private int _clustersPassed;
    private double _simTimeSec;
    private long _frameIdx;
    private long _totalFrames;
    private long _loopCount = 1;
    private double _videoFps = 30.0;
    private bool _initialized;

    public PaintlineGroundTruth(
        string[]? partNames = null,
        int partsPerTier = 4,
        int clusterTiers = 2,
        int clustersPerType = 2,
        double rackSpacing = 1.5,
        double secondsPerCluster = 2.5)
    {
        var names = partNames is { Length: > 0 } ? partNames : DefaultPartNames;
        _clusterSize = partsPerTier * clusterTiers;
        int numClusters = names.Length * clustersPerType;
        _wrap = rackSpacing * numClusters;
        _duration = numClusters * secondsPerCluster;

        _racks = new RackState[numClusters];
        for (int i = 0; i < numClusters; i++)
        {
            _racks[i] = new RackState(names[i % names.Length], -_wrap / 2.0 + i * rackSpacing);
        }
    }

    /// <summary>Đọc tham số trực tiếp từ tools/paintline3d/scene.js (single source of truth).</summary>
    public static PaintlineGroundTruth LoadFromSceneOrDefault(params string?[] startDirs)
    {
        var scenePath = FindSceneJs(startDirs);
        if (scenePath is null)
        {
            return new PaintlineGroundTruth();
        }

        try
        {
            string src = File.ReadAllText(scenePath);
            int partsPerTier = (int)ReadConst(src, "PARTS_PER_TIER", 4);
            int clusterTiers = (int)ReadConst(src, "CLUSTER_TIERS", 2);
            int clustersPerType = (int)ReadConst(src, "CLUSTERS_PER_TYPE", 2);
            double rackSpacing = ReadConst(src, "RACK_SPACING", 1.5);
            double secondsPerCluster = ReadConst(src, "SECONDS_PER_CLUSTER", 2.5);

            var names = PartNameRegex().Matches(src).Select(m => m.Groups[1].Value).ToArray();
            return new PaintlineGroundTruth(
                names.Length > 0 ? names : DefaultPartNames,
                partsPerTier,
                clusterTiers,
                clustersPerType,
                rackSpacing,
                secondsPerCluster);
        }
        catch
        {
            return new PaintlineGroundTruth();
        }
    }

    public int ClusterSize => _clusterSize;
    public int NumClusters => _racks.Length;
    public double Duration => _duration;

    /// <summary>
    /// Cập nhật đáp án chính xác theo chỉ số frame liên tục <paramref name="frameIdx"/>.
    /// Ví dụ với 30 FPS và duration 55s (1650 frame), loop time t = (frameIdx % 1650) / 30.
    /// </summary>
    public GroundTruthSnapshot UpdateForFrame(long frameIdx, double videoFps, long totalFrames)
    {
        lock (_gate)
        {
            double fps = videoFps is > 0.1 and <= 240.0 ? videoFps : 30.0;
            long framesPerLoop = totalFrames > 0 ? totalFrames : (long)Math.Round(_duration * fps);
            long frameInLoop = framesPerLoop > 0 ? frameIdx % framesPerLoop : 0;
            double t = frameInLoop / fps;
            if (framesPerLoop > 0)
            {
                // Chuẩn hóa thời gian vòng lặp khớp [0, DURATION) ngay cả khi video khác nhẹ 30 FPS.
                t = (frameInLoop / (double)framesPerLoop) * _duration;
            }

            double travel = ((t % _duration) / _duration) * _wrap;
            int halfCluster = _clusterSize / 2;
            foreach (var rack in _racks)
            {
                double raw = rack.BaseX + travel + _wrap / 2.0;
                double wrapped = ((raw % _wrap) + _wrap) % _wrap;
                double x = wrapped - _wrap / 2.0;

                if (!_initialized)
                {
                    // Ở t=0 trong scene.js, rack[11] (COVER_HANDLE_FRONT) nằm đúng tâm x=0 nên
                    // nửa sau (4 linh kiện) đang nằm sau vạch và thực sự cắt qua vạch ở frame 1..12.
                    double zeroRaw = rack.BaseX + _wrap / 2.0;
                    double zeroWrapped = ((zeroRaw % _wrap) + _wrap) % _wrap;
                    double zeroX = zeroWrapped - _wrap / 2.0;
                    if (Math.Abs(zeroX) < 1e-6)
                    {
                        if (frameIdx > 0 && x > 0.0 && x < _wrap / 4.0)
                        {
                            _groundTruth += halfCluster;
                            _byClass[rack.ClassName] = _byClass.GetValueOrDefault(rack.ClassName) + halfCluster;
                        }
                        else if (frameIdx == 0)
                        {
                            rack.PendingInitialHalf = true;
                        }
                    }
                }
                else if (rack.PendingInitialHalf && x > 0.0)
                {
                    rack.PendingInitialHalf = false;
                    _groundTruth += halfCluster;
                    _byClass[rack.ClassName] = _byClass.GetValueOrDefault(rack.ClassName) + halfCluster;
                }

                if (rack.PrevX is double prevX
                    && prevX < 0.0
                    && x >= 0.0
                    && Math.Abs(x - prevX) < _wrap / 2.0)
                {
                    _groundTruth += _clusterSize;
                    _clustersPassed++;
                    _byClass[rack.ClassName] = _byClass.GetValueOrDefault(rack.ClassName) + _clusterSize;
                }

                rack.PrevX = x;
            }

            _initialized = true;

            _frameIdx = frameIdx;
            _totalFrames = framesPerLoop;
            _loopCount = framesPerLoop > 0 ? (frameIdx / framesPerLoop) + 1 : 1;
            _simTimeSec = Math.Round(t, 2);
            _videoFps = Math.Round(fps, 2);

            return SnapshotUnsafe("video-loop");
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _groundTruth = 0;
            _clustersPassed = 0;
            _simTimeSec = 0;
            _frameIdx = 0;
            _loopCount = 1;
            _initialized = false;
            _byClass.Clear();
            foreach (var rack in _racks)
            {
                rack.PrevX = null;
                rack.PendingInitialHalf = false;
            }
        }
    }

    public GroundTruthSnapshot Snapshot(string source = "video-loop")
    {
        lock (_gate)
        {
            return SnapshotUnsafe(source);
        }
    }

    private GroundTruthSnapshot SnapshotUnsafe(string source) => new(
        _groundTruth,
        _clustersPassed,
        _clusterSize,
        _simTimeSec,
        _frameIdx,
        _totalFrames,
        _loopCount,
        _videoFps,
        source,
        new Dictionary<string, int>(_byClass, StringComparer.OrdinalIgnoreCase));

    private static double ReadConst(string src, string name, double fallback)
    {
        var m = Regex.Match(src, $@"export\s+const\s+{Regex.Escape(name)}\s*=\s*([0-9.]+)");
        return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? v
            : fallback;
    }

    private static string? FindSceneJs(params string?[] startDirs)
    {
        foreach (var start in startDirs)
        {
            if (string.IsNullOrWhiteSpace(start))
            {
                continue;
            }

            DirectoryInfo? dir;
            try
            {
                dir = new DirectoryInfo(Path.GetFullPath(start));
            }
            catch
            {
                continue;
            }

            for (int depth = 0; depth < 8 && dir is not null; depth++, dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "tools", "paintline3d", "scene.js");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    [GeneratedRegex(@"name:\s*'([A-Z0-9_]+)'")]
    private static partial Regex PartNameRegex();
}
