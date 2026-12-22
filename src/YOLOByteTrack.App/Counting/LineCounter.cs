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
    // Hai lần cắt vạch gần nhau (cùng thời điểm + cùng vị trí dọc theo vạch) được coi là
    // cùng một sản phẩm bị tách track, tránh đếm trùng khi tracker đổi ID.
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMilliseconds(1200);
    private const float DuplicateDistanceRatio = 0.08f;

    private readonly CounterSettings _settings;
    private readonly object _gate = new();
    private readonly Dictionary<int, Point2f> _previousCenters = [];
    private readonly HashSet<int> _countedIds = [];
    private readonly Dictionary<string, int> _countsByClass = [];
    private readonly List<(DateTime Time, float Along)> _recentCrossings = [];

    public int TotalCount { get; private set; }
    public IReadOnlyDictionary<string, int> CountsByClass => _countsByClass;

    public LineCounter(CounterSettings settings)
    {
        _settings = settings;
    }

    public List<CountEvent> Update(IReadOnlyList<STrack> tracks, int frameWidth, int frameHeight)
    {
        lock (_gate)
        {
            var events = new List<CountEvent>();
            bool isVertical = _settings.LineOrientation.Equals("Vertical", StringComparison.OrdinalIgnoreCase);
            float linePos = isVertical
                ? (float)(frameWidth * _settings.LinePositionRatio)
                : (float)(frameHeight * _settings.LinePositionRatio);

            foreach (var track in tracks)
            {
                var currentCenter = track.Center;
                if (_previousCenters.TryGetValue(track.TrackId, out var prevCenter) &&
                    !_countedIds.Contains(track.TrackId))
                {
                    bool crossed = isVertical
                        ? CheckCrossed(prevCenter.X, currentCenter.X, linePos, _settings.Direction, isVertical: true)
                        : CheckCrossed(prevCenter.Y, currentCenter.Y, linePos, _settings.Direction, isVertical: false);

                    if (crossed)
                    {
                        var now = DateTime.Now;
                        float along = isVertical ? currentCenter.Y : currentCenter.X;
                        float maxDistance = (isVertical ? frameHeight : frameWidth) * DuplicateDistanceRatio;

                        _recentCrossings.RemoveAll(entry => now - entry.Time > DuplicateWindow);
                        bool duplicate = _recentCrossings.Any(entry => Math.Abs(entry.Along - along) <= maxDistance);

                        _countedIds.Add(track.TrackId);
                        if (!duplicate)
                        {
                            _recentCrossings.Add((now, along));
                            TotalCount++;
                            _countsByClass[track.ClassName] = _countsByClass.GetValueOrDefault(track.ClassName) + 1;
                            events.Add(new CountEvent(now, track.TrackId, track.ClassName, TotalCount));
                        }
                    }
                }

                _previousCenters[track.TrackId] = currentCenter;
            }

            // Dọn bớt TrackId cũ khỏi bộ nhớ nếu số lượng lớn
            if (_previousCenters.Count > 2000)
            {
                var activeIds = tracks.Select(t => t.TrackId).ToHashSet();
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
