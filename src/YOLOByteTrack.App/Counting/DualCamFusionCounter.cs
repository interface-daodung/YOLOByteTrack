using YOLOByteTrack.App.Counting;

namespace YOLOByteTrack.App.Counting;

public sealed record FusionSnapshot(
    int Cam1Total,
    int Cam2Total,
    int FusionTotal,
    int ClustersFused,
    Dictionary<string, int> Cam1ByClass,
    Dictionary<string, int> Cam2ByClass,
    Dictionary<string, int> FusionByClass);

public sealed record FusionClusterEvent(
    long StartFrame,
    long EndFrame,
    int UpperCam1,
    int UpperCam2,
    int LowerCam1,
    int LowerCam2,
    int FusedCount,
    string WinningClass,
    IReadOnlyDictionary<string, int> Votes)
{
    public bool HasMismatch => UpperCam1 != UpperCam2 || LowerCam1 != LowerCam2;
}

/// <summary>
/// Hợp nhất kết quả đếm từ 2 mắt camera đối diện (Cam 1: front_line, Cam 2: front_line_close)
/// theo từng chùm (cluster) và từng tầng (Upper/Lower).
/// - Gom các lần cắt vạch của 2 cam trong cùng cửa sổ chùm (mặc định 52/24 frame cho video 55s / 22 chùm,
///   và tự co giãn theo thời lượng video qua <see cref="ComputeWindowForVideo"/>).
/// - Chế độ đồng thuận (useConsensus = true, mặc định):
///   + Khi cả 2 cam đều thấy chùm: lấy min(Cam1, Cam2) theo từng tầng để triệt tiêu cả
///     duplicate track lẫn false-positive ghost chỉ xuất hiện trên 1 cam (hoạt động độc lập
///     với số lượng linh kiện 0..N trên mỗi chùm).
///   + Khi 1 cam hoàn toàn không có sự kiện trong chùm (mất tín hiệu/che khuất toàn bộ):
///     fallback sang cam còn lại (max) để không mất cả chùm.
/// - Chế độ hợp (useConsensus = false): lấy max(Cam1, Cam2) theo từng tầng để ưu tiên không đếm thiếu khi che khuất nặng.
/// - Lớp của cả chùm được chốt theo đa số phiếu (majority vote) từ cả 2 cam.
/// </summary>
public sealed class DualCamFusionCounter
{
    public const long DefaultClusterWindowFrames = 52;
    public const long DefaultIdleGapFrames = 24;
    // Tỉ lệ tham chiếu trên video gốc (1650 frame / 22 chùm = 75 frame/chùm).
    private const double ReferenceFramesPerCluster = 75.0;

    private readonly object _gate = new();
    private long _clusterWindowFrames;
    private long _idleGapFrames;
    private readonly bool _useConsensus;
    private readonly Dictionary<string, int> _cam1ByClass = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _cam2ByClass = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _fusionByClass = new(StringComparer.OrdinalIgnoreCase);

    private int _cam1Total;
    private int _cam2Total;
    private int _committedFusionTotal;
    private int _clustersFused;

    // Cửa sổ chùm đang mở
    private bool _hasActive;
    private long _activeStartFrame;
    private long _activeLastFrame;
    private int _activeUpperCam1;
    private int _activeUpperCam2;
    private int _activeLowerCam1;
    private int _activeLowerCam2;
    private readonly Dictionary<string, int> _activeVotes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Phát ra mỗi khi một cửa sổ chùm được chốt (gọi ngoài lock để an toàn khi ghi log).</summary>
    public event Action<FusionClusterEvent>? ClusterCommitted;

    public long ClusterWindowFrames { get { lock (_gate) { return _clusterWindowFrames; } } }
    public long IdleGapFrames { get { lock (_gate) { return _idleGapFrames; } } }

    public DualCamFusionCounter(
        long clusterWindowFrames = DefaultClusterWindowFrames,
        long idleGapFrames = DefaultIdleGapFrames,
        bool useConsensus = true)
    {
        ConfigureWindow(clusterWindowFrames, idleGapFrames);
        _useConsensus = useConsensus;
    }

    /// <summary>
    /// Tính động kích thước cửa sổ chùm và khoảng nghỉ theo tổng số frame của 1 vòng video và số chùm.
    /// Ví dụ: 1650 frame / 22 chùm -> (52, 24); 44000 frame / 22 chùm -> (1387, 640).
    /// </summary>
    public static (long ClusterWindowFrames, long IdleGapFrames) ComputeWindowForVideo(
        long totalFramesPerLoop,
        int numClusters)
    {
        if (totalFramesPerLoop <= 0 || numClusters <= 0)
        {
            return (DefaultClusterWindowFrames, DefaultIdleGapFrames);
        }

        double framesPerCluster = totalFramesPerLoop / (double)numClusters;
        long clusterWindow = Math.Max(5, (long)Math.Round(framesPerCluster * (DefaultClusterWindowFrames / ReferenceFramesPerCluster)));
        long idleGap = Math.Max(4, (long)Math.Round(framesPerCluster * (DefaultIdleGapFrames / ReferenceFramesPerCluster)));
        if (idleGap > clusterWindow)
        {
            idleGap = clusterWindow;
        }

        return (clusterWindow, idleGap);
    }

    public void ConfigureWindow(long clusterWindowFrames, long idleGapFrames)
    {
        lock (_gate)
        {
            _clusterWindowFrames = Math.Max(5, clusterWindowFrames);
            _idleGapFrames = Math.Clamp(idleGapFrames, 4, _clusterWindowFrames);
        }
    }

    public void AddEvent(int camIndex, long frameIdx, float normalizedY, string className)
    {
        FusionClusterEvent? committed = null;
        lock (_gate)
        {
            if (_hasActive && ShouldCommitUnsafe(frameIdx))
            {
                committed = CommitActiveUnsafe();
            }

            if (!_hasActive)
            {
                _hasActive = true;
                _activeStartFrame = frameIdx;
                _activeLastFrame = frameIdx;
                _activeUpperCam1 = _activeUpperCam2 = _activeLowerCam1 = _activeLowerCam2 = 0;
                _activeVotes.Clear();
            }
            else if (frameIdx > _activeLastFrame)
            {
                _activeLastFrame = frameIdx;
            }

            bool isUpper = normalizedY < 0.5f;
            if (camIndex == 1)
            {
                _cam1Total++;
                _cam1ByClass[className] = _cam1ByClass.GetValueOrDefault(className) + 1;
                if (isUpper) _activeUpperCam1++; else _activeLowerCam1++;
            }
            else
            {
                _cam2Total++;
                _cam2ByClass[className] = _cam2ByClass.GetValueOrDefault(className) + 1;
                if (isUpper) _activeUpperCam2++; else _activeLowerCam2++;
            }

            _activeVotes[className] = _activeVotes.GetValueOrDefault(className) + 1;
        }

        if (committed is not null)
        {
            ClusterCommitted?.Invoke(committed);
        }
    }

    public void AdvanceFrame(long frameIdx)
    {
        FusionClusterEvent? committed = null;
        lock (_gate)
        {
            if (_hasActive && ShouldCommitUnsafe(frameIdx))
            {
                committed = CommitActiveUnsafe();
            }
        }

        if (committed is not null)
        {
            ClusterCommitted?.Invoke(committed);
        }
    }

    private bool ShouldCommitUnsafe(long frameIdx)
        => frameIdx - _activeStartFrame > _clusterWindowFrames
        || frameIdx - _activeLastFrame > _idleGapFrames;

    public void Flush()
    {
        FusionClusterEvent? committed = null;
        lock (_gate)
        {
            if (_hasActive)
            {
                committed = CommitActiveUnsafe();
            }
        }

        if (committed is not null)
        {
            ClusterCommitted?.Invoke(committed);
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _cam1Total = 0;
            _cam2Total = 0;
            _committedFusionTotal = 0;
            _clustersFused = 0;
            _cam1ByClass.Clear();
            _cam2ByClass.Clear();
            _fusionByClass.Clear();
            _hasActive = false;
            _activeStartFrame = 0;
            _activeLastFrame = 0;
            _activeUpperCam1 = _activeUpperCam2 = _activeLowerCam1 = _activeLowerCam2 = 0;
            _activeVotes.Clear();
        }
    }

    private int ComputeActiveFusedUnsafe()
    {
        int c1Cluster = _activeUpperCam1 + _activeLowerCam1;
        int c2Cluster = _activeUpperCam2 + _activeLowerCam2;
        if (_useConsensus && c1Cluster > 0 && c2Cluster > 0)
        {
            return Math.Min(_activeUpperCam1, _activeUpperCam2)
                 + Math.Min(_activeLowerCam1, _activeLowerCam2);
        }

        return Math.Max(_activeUpperCam1, _activeUpperCam2)
             + Math.Max(_activeLowerCam1, _activeLowerCam2);
    }

    public FusionSnapshot Snapshot()
    {
        lock (_gate)
        {
            int liveTotal = _hasActive ? ComputeActiveFusedUnsafe() : 0;

            var byClass = new Dictionary<string, int>(_fusionByClass, StringComparer.OrdinalIgnoreCase);
            if (_hasActive && liveTotal > 0)
            {
                string winner = GetWinningClassUnsafe();
                if (winner.Length > 0)
                {
                    byClass[winner] = byClass.GetValueOrDefault(winner) + liveTotal;
                }
            }

            return new FusionSnapshot(
                _cam1Total,
                _cam2Total,
                _committedFusionTotal + liveTotal,
                _clustersFused + (_hasActive && liveTotal > 0 ? 1 : 0),
                new Dictionary<string, int>(_cam1ByClass, StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, int>(_cam2ByClass, StringComparer.OrdinalIgnoreCase),
                byClass);
        }
    }

    private FusionClusterEvent? CommitActiveUnsafe()
    {
        FusionClusterEvent? ev = null;
        int fused = ComputeActiveFusedUnsafe();
        if (fused > 0)
        {
            _committedFusionTotal += fused;
            _clustersFused++;
            string winner = _activeVotes.Count > 0 ? GetWinningClassUnsafe() : string.Empty;
            if (winner.Length > 0)
            {
                _fusionByClass[winner] = _fusionByClass.GetValueOrDefault(winner) + fused;
            }

            ev = new FusionClusterEvent(
                _activeStartFrame,
                _activeLastFrame,
                _activeUpperCam1,
                _activeUpperCam2,
                _activeLowerCam1,
                _activeLowerCam2,
                fused,
                winner,
                new Dictionary<string, int>(_activeVotes, StringComparer.OrdinalIgnoreCase));
        }

        _hasActive = false;
        _activeStartFrame = 0;
        _activeLastFrame = 0;
        _activeUpperCam1 = _activeUpperCam2 = _activeLowerCam1 = _activeLowerCam2 = 0;
        _activeVotes.Clear();
        return ev;
    }

    private string GetWinningClassUnsafe()
    {
        string bestKey = string.Empty;
        int bestVotes = -1;
        foreach (var kv in _activeVotes)
        {
            if (kv.Value > bestVotes || (kv.Value == bestVotes && string.CompareOrdinal(kv.Key, bestKey) < 0))
            {
                bestVotes = kv.Value;
                bestKey = kv.Key;
            }
        }
        return bestKey;
    }
}
