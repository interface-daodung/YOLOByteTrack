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

/// <summary>
/// Hợp nhất kết quả đếm từ 2 mắt camera đối diện (Cam 1: front_line, Cam 2: front_line_close)
/// theo từng chùm (cluster) và từng tầng (Upper/Lower).
/// Vì 2 camera nằm đối diện qua tâm x=0 nên cùng thấy 2 linh kiện bên mép và che khuất nửa kia.
/// - Gom các lần cắt vạch của 2 cam trong cùng cửa sổ chùm (~1.25s / 38 frame ở 30 FPS).
/// - Với mỗi tầng (Upper: y &lt; 0.5, Lower: y &gt;= 0.5): lấy max(Cam1, Cam2) để vừa chống đếm thiếu do che khuất
///   vừa tránh đếm x2 các linh kiện mà cả 2 cam cùng nhìn thấy.
/// - Lớp của cả chùm được chốt theo đa số phiếu (majority vote) từ cả 2 cam.
/// </summary>
public sealed class DualCamFusionCounter
{
    private readonly object _gate = new();
    private readonly long _clusterWindowFrames;
    private readonly long _idleGapFrames;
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

    public DualCamFusionCounter(long clusterWindowFrames = 52, long idleGapFrames = 24)
    {
        _clusterWindowFrames = Math.Max(5, clusterWindowFrames);
        _idleGapFrames = Math.Max(4, idleGapFrames);
    }

    public void AddEvent(int camIndex, long frameIdx, float normalizedY, string className)
    {
        lock (_gate)
        {
            if (_hasActive && ShouldCommitUnsafe(frameIdx))
            {
                CommitActiveUnsafe();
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
    }

    public void AdvanceFrame(long frameIdx)
    {
        lock (_gate)
        {
            if (_hasActive && ShouldCommitUnsafe(frameIdx))
            {
                CommitActiveUnsafe();
            }
        }
    }

    private bool ShouldCommitUnsafe(long frameIdx)
        => frameIdx - _activeStartFrame > _clusterWindowFrames
        || frameIdx - _activeLastFrame > _idleGapFrames;

    public void Flush()
    {
        lock (_gate)
        {
            if (_hasActive)
            {
                CommitActiveUnsafe();
            }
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

    public FusionSnapshot Snapshot()
    {
        lock (_gate)
        {
            int liveUpper = _hasActive ? Math.Max(_activeUpperCam1, _activeUpperCam2) : 0;
            int liveLower = _hasActive ? Math.Max(_activeLowerCam1, _activeLowerCam2) : 0;
            int liveTotal = liveUpper + liveLower;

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

    private void CommitActiveUnsafe()
    {
        int fused = Math.Max(_activeUpperCam1, _activeUpperCam2) + Math.Max(_activeLowerCam1, _activeLowerCam2);
        if (fused > 0)
        {
            _committedFusionTotal += fused;
            _clustersFused++;
            if (_activeVotes.Count > 0)
            {
                string winner = GetWinningClassUnsafe();
                if (winner.Length > 0)
                {
                    _fusionByClass[winner] = _fusionByClass.GetValueOrDefault(winner) + fused;
                }
            }
        }

        _hasActive = false;
        _activeStartFrame = 0;
        _activeLastFrame = 0;
        _activeUpperCam1 = _activeUpperCam2 = _activeLowerCam1 = _activeLowerCam2 = 0;
        _activeVotes.Clear();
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
