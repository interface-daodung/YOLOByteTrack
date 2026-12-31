using OpenCvSharp;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Tracking;

namespace YOLOByteTrack.App.Counting;

public sealed record CountEvent(
    DateTime Timestamp,
    int TrackId,
    string ClassName,
    int TotalCount);

/// <summary>
/// Đếm sản phẩm khi tâm đối tượng cắt qua vạch ảo theo đúng chiều băng chuyền, chống đếm trùng theo TrackId.
/// </summary>
public sealed class LineCounter
{
    // Hai lần cắt vạch cực gần nhau (cùng lớp + gần như trùng hệt tọa độ dọc theo vạch trong thời gian rất ngắn)
    // được coi là một đối tượng bị nhảy TrackId ngay trên vạch.
    // Lưu ý: trên chùm treo 4 linh kiện cùng tầng (cùng độ cao Y), khoảng cách Y giữa các linh kiện có thể chỉ ~9-12px,
    // nên không được để DuplicateDistanceRatio quá lớn (0.025f = 18px cũ sẽ nuốt mất linh kiện hợp lệ!).
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMilliseconds(250);
    private const float DuplicateDistanceRatio = 0.008f;

    private readonly CounterSettings _settings;
    private readonly object _gate = new();
    private string _direction;
    private readonly Dictionary<int, Point2f> _previousCenters = [];
    private readonly HashSet<int> _countedIds = [];
    private readonly Dictionary<string, int> _countsByClass = [];
    private readonly List<(double TimeSec, float Along, string ClassName, int TrackId)> _recentCrossings = [];

    public int TotalCount { get; private set; }
    public string Direction
    {
        get { lock (_gate) { return _direction; } }
    }
    public IReadOnlyDictionary<string, int> CountsByClass => _countsByClass;

    public LineCounter(CounterSettings settings)
    {
        _settings = settings;
        _direction = settings.Direction;
    }

    public void SetDirection(string direction)
    {
        if (string.IsNullOrWhiteSpace(direction)) return;
        lock (_gate)
        {
            _direction = direction.Trim();
            _settings.Direction = _direction;
        }
    }

    public List<CountEvent> Update(
        IReadOnlyList<STrack> tracks,
        int frameWidth,
        int frameHeight,
        long frameIdx = -1,
        double videoFps = 30.0)
    {
        lock (_gate)
        {
            var events = new List<CountEvent>();
            bool isVertical = _settings.LineOrientation.Equals("Vertical", StringComparison.OrdinalIgnoreCase);
            float linePos = isVertical
                ? (float)(frameWidth * _settings.LinePositionRatio)
                : (float)(frameHeight * _settings.LinePositionRatio);
            double nowWallSec = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
            double simNowSec = frameIdx >= 0 && videoFps > 0.1
                ? frameIdx / videoFps
                : nowWallSec;
            double dupWindowSec = DuplicateWindow.TotalSeconds;
            int minHits = Math.Max(1, _settings.MinTrackHits);
            var activeIds = tracks.Select(t => t.TrackId).ToHashSet();

            foreach (var track in tracks)
            {
                var currentCenter = track.Center;
                if (_previousCenters.TryGetValue(track.TrackId, out var prevCenter) &&
                    !_countedIds.Contains(track.TrackId))
                {
                    bool crossed = isVertical
                        ? CheckCrossed(prevCenter.X, currentCenter.X, linePos, _direction, isVertical: true)
                        : CheckCrossed(prevCenter.Y, currentCenter.Y, linePos, _direction, isVertical: false);

                    bool startupWarmup = frameIdx >= 0 && frameIdx < minHits * 2;
                    if (crossed && (startupWarmup || track.Hits >= minHits))
                    {
                        var now = DateTime.Now;
                        string votedClass = string.IsNullOrWhiteSpace(track.VotedClassName)
                            ? track.ClassName
                            : track.VotedClassName;
                        float along = isVertical ? currentCenter.Y : currentCenter.X;
                        float maxDistance = (isVertical ? frameHeight : frameWidth) * DuplicateDistanceRatio;

                        _recentCrossings.RemoveAll(entry => simNowSec - entry.TimeSec > dupWindowSec);
                        // Chỉ coi là nhảy TrackId (trùng) khi track vừa cắt trước đó KHÔNG CÒN xuất hiện trong frame hiện tại.
                        // Nếu 2 track cùng tồn tại song song trong cùng frame thì chắc chắn là 2 linh kiện khác nhau dù Y sát nhau 1-3px!
                        bool duplicate = _recentCrossings.Any(entry =>
                            !activeIds.Contains(entry.TrackId) &&
                            string.Equals(entry.ClassName, votedClass, StringComparison.OrdinalIgnoreCase) &&
                            Math.Abs(entry.Along - along) <= maxDistance);

                        _countedIds.Add(track.TrackId);
                        if (!duplicate)
                        {
                            _recentCrossings.Add((simNowSec, along, votedClass, track.TrackId));
                            TotalCount++;
                            _countsByClass[votedClass] = _countsByClass.GetValueOrDefault(votedClass) + 1;
                            events.Add(new CountEvent(now, track.TrackId, votedClass, TotalCount));
                        }
                    }
                }

                _previousCenters[track.TrackId] = currentCenter;
            }

            // Dọn bớt TrackId cũ khỏi bộ nhớ nếu số lượng lớn
            if (_previousCenters.Count > 2000)
            {
                var staleIds = _previousCenters.Keys.Where(id => !activeIds.Contains(id)).ToList();
                foreach (int id in staleIds)
                {
                    _previousCenters.Remove(id);
                }
            }

            return events;
        }
    }

    /// <summary>Đặt lại toàn bộ bộ đếm (dùng cho nút Reset trên dashboard).</summary>
    public void Reset()
    {
        lock (_gate)
        {
            TotalCount = 0;
            _countedIds.Clear();
            _countsByClass.Clear();
            _previousCenters.Clear();
            _recentCrossings.Clear();
        }
    }

    private static bool CheckCrossed(float prev, float curr, float linePos, string direction, bool isVertical)
    {
        bool posToNeg = prev >= linePos && curr < linePos;
        bool negToPos = prev < linePos && curr >= linePos;

        return direction.Trim().ToLowerInvariant() switch
        {
            "lefttoright" when isVertical => negToPos,
            "righttoleft" when isVertical => posToNeg,
            "toptobottom" when !isVertical => negToPos,
            "bottomtotop" when !isVertical => posToNeg,
            "any" => posToNeg || negToPos,
            _ => posToNeg || negToPos
        };
    }
}
