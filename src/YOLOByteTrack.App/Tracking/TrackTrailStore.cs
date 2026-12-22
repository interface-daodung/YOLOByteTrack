using OpenCvSharp;
using YOLOByteTrack.App.Configuration;

namespace YOLOByteTrack.App.Tracking;

/// <summary>Vệt di chuyển của một track: danh sách tâm (cũ → mới) và tổng quãng đường đã đi (pixel).</summary>
public sealed record TrackTrail(
    int TrackId,
    string ClassName,
    IReadOnlyList<Point2f> Points,
    double Distance);

/// <summary>
/// Ghi lại vị trí tâm của từng sản phẩm được detect qua các frame để vẽ vệt di chuyển
/// và tính quãng đường đã đi. Mỗi track giữ tối đa <see cref="TrailSettings.MaxPoints"/> điểm gần nhất.
/// </summary>
public sealed class TrackTrailStore
{
    // Bỏ qua dịch chuyển nhỏ hơn ngưỡng này để tâm dao động vài phần mười pixel không làm dày vệt.
    private const float MinStepPixels = 0.5f;

    private sealed class Entry
    {
        public List<Point2f> Points { get; } = [];
        public double Distance { get; set; }
        public string ClassName { get; set; } = string.Empty;
        public long LastSeenFrame { get; set; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<int, Entry> _entries = [];
    private int _maxPoints;
    private readonly int _keepLostFrames;
    private long _frame;

    public TrackTrailStore(TrailSettings settings)
    {
        _maxPoints = Math.Clamp(settings.MaxPoints, 2, 500);
        _keepLostFrames = Math.Max(0, settings.KeepLostFrames);
    }

    /// <summary>
    /// Số điểm gần nhất giữ lại cho mỗi vệt. Có thể đổi lúc đang chạy (dashboard kéo slider
    /// "độ dài tail"); vệt đang dài hơn sẽ được cắt bớt ngay.
    /// </summary>
    public int MaxPoints
    {
        get
        {
            lock (_gate)
            {
                return _maxPoints;
            }
        }
        set
        {
            int next = Math.Clamp(value, 2, 500);
            lock (_gate)
            {
                if (next == _maxPoints)
                {
                    return;
                }

                _maxPoints = next;
                foreach (var entry in _entries.Values)
                {
                    if (entry.Points.Count > next)
                    {
                        entry.Points.RemoveRange(0, entry.Points.Count - next);
                    }
                }
            }
        }
    }

    /// <summary>Gọi mỗi frame với danh sách track đang được theo dõi (đã khớp detection).</summary>
    public void Update(IReadOnlyList<STrack> tracks)
    {
        lock (_gate)
        {
            _frame++;

            foreach (var track in tracks)
            {
                if (track.TrackId <= 0)
                {
                    continue;
                }

                if (!_entries.TryGetValue(track.TrackId, out var entry))
                {
                    entry = new Entry();
                    _entries[track.TrackId] = entry;
                }

                entry.LastSeenFrame = _frame;
                entry.ClassName = track.ClassName;

                var center = track.Center;
                if (entry.Points.Count == 0)
                {
                    entry.Points.Add(center);
                    continue;
                }

                var last = entry.Points[^1];
                float dx = center.X - last.X;
                float dy = center.Y - last.Y;
                float step = MathF.Sqrt(dx * dx + dy * dy);
                if (step < MinStepPixels)
                {
                    continue;
                }

                entry.Distance += step;
                entry.Points.Add(center);
                if (entry.Points.Count > _maxPoints)
                {
                    entry.Points.RemoveRange(0, entry.Points.Count - _maxPoints);
                }
            }

            // Xoá vệt của các track đã biến mất quá lâu để bộ nhớ không tăng vô hạn.
            List<int>? stale = null;
            foreach (var (id, entry) in _entries)
            {
                if (_frame - entry.LastSeenFrame > _keepLostFrames)
                {
                    (stale ??= []).Add(id);
                }
            }

            if (stale is not null)
            {
                foreach (int id in stale)
                {
                    _entries.Remove(id);
                }
            }
        }
    }

    /// <summary>Bản sao danh sách vệt tại thời điểm hiện tại (an toàn để vẽ trong lúc vòng lặp chính cập nhật).</summary>
    public IReadOnlyList<TrackTrail> Snapshot()
    {
        lock (_gate)
        {
            return _entries
                .OrderBy(kv => kv.Key)
                .Select(kv => new TrackTrail(kv.Key, kv.Value.ClassName, kv.Value.Points.ToArray(), kv.Value.Distance))
                .ToList();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            _frame = 0;
        }
    }
}
