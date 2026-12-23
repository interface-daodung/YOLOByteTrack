using OpenCvSharp;

namespace YOLOByteTrack.App.Tracking;

public enum TrackState
{
    New = 0,
    Tracked = 1,
    Lost = 2,
    Removed = 3
}

public sealed class STrack
{
    public int TrackId { get; private set; }
    public Rect2f BoundingBox { get; private set; }
    public float Confidence { get; private set; }
    public int ClassId { get; private set; }
    public string ClassName { get; private set; }
    public TrackState State { get; set; } = TrackState.New;
    public bool IsActivated { get; private set; }
    public int FrameId { get; private set; }
    public int StartFrame { get; private set; }

    /// <summary>
    /// Số frame liên tiếp track này khớp được với detection.
    /// Track mới chỉ có Hits = 1; dùng để loại box nhấp nháy 1-2 frame (false positive).
    /// </summary>
    public int Hits { get; private set; }

    // Vận tốc ước lượng (cx, cy) dựa trên tâm quan sát thực tế để tránh trôi về 0 khi Predict() chạy trước Update().
    private float _vx;
    private float _vy;
    private Point2f _lastObservedCenter;
    private int _lastObservedFrame;

    // Bỏ phiếu lớp theo độ tin cậy trong toàn bộ vòng đời track để triệt tiêu lỗi nhảy nhãn 1-2 frame (vd LH <-> RH).
    private readonly Dictionary<int, (string Name, float Score)> _classVotes = [];

    public int VotedClassId { get; private set; }
    public string VotedClassName { get; private set; }

    public Point2f Center => new(
        BoundingBox.X + BoundingBox.Width / 2f,
        BoundingBox.Y + BoundingBox.Height / 2f);

    public STrack(Rect2f bbox, float confidence, int classId, string className)
    {
        BoundingBox = bbox;
        Confidence = confidence;
        ClassId = classId;
        ClassName = className;
        VotedClassId = classId;
        VotedClassName = className;
        RecordVote(classId, className, confidence);
    }

    public void Activate(int trackId, int frameId)
    {
        TrackId = trackId;
        FrameId = frameId;
        StartFrame = frameId;
        _lastObservedFrame = frameId;
        _lastObservedCenter = Center;
        State = TrackState.Tracked;
        IsActivated = true;
        Hits = 1;
    }

    public void Predict(int steps = 1)
    {
        int n = Math.Clamp(steps, 1, 10);
        if (State != TrackState.Tracked)
        {
            float decay = MathF.Pow(0.92f, n);
            _vx *= decay;
            _vy *= decay;
        }

        // Chỉ dịch chuyển tâm theo vận tốc nhân số frame nhảy (hỗ trợ RT-skip),
        // giữ nguyên kích thước box để tránh méo/phình box khi track bị Lost.
        BoundingBox = new Rect2f(
            BoundingBox.X + _vx * n,
            BoundingBox.Y + _vy * n,
            BoundingBox.Width,
            BoundingBox.Height);
    }

    public void Update(Rect2f newBox, float confidence, int classId, string className, int frameId)
    {
        const float alpha = 0.45f;
        float newCx = newBox.X + newBox.Width / 2f;
        float newCy = newBox.Y + newBox.Height / 2f;

        int dt = Math.Max(1, frameId - _lastObservedFrame);
        float instVx = (newCx - _lastObservedCenter.X) / dt;
        float instVy = (newCy - _lastObservedCenter.Y) / dt;
        _vx = _lastObservedFrame > 0
            ? alpha * instVx + (1f - alpha) * _vx
            : instVx;
        _vy = _lastObservedFrame > 0
            ? alpha * instVy + (1f - alpha) * _vy
            : instVy;
        _lastObservedCenter = new Point2f(newCx, newCy);
        _lastObservedFrame = frameId;

        BoundingBox = newBox;
        Confidence = confidence;
        ClassId = classId;
        ClassName = className;
        RecordVote(classId, className, confidence);
        FrameId = frameId;
        State = TrackState.Tracked;
        IsActivated = true;
        Hits++;
    }

    private void RecordVote(int classId, string className, float confidence)
    {
        float weight = Math.Clamp(confidence, 0.05f, 1.0f);
        if (_classVotes.TryGetValue(classId, out var existing))
        {
            _classVotes[classId] = (className, existing.Score + weight);
        }
        else
        {
            _classVotes[classId] = (className, weight);
        }

        int bestId = classId;
        string bestName = className;
        float bestScore = -1f;
        foreach (var kv in _classVotes)
        {
            if (kv.Value.Score > bestScore)
            {
                bestScore = kv.Value.Score;
                bestId = kv.Key;
                bestName = kv.Value.Name;
            }
        }

        VotedClassId = bestId;
        VotedClassName = bestName;
    }

    public void MarkLost() => State = TrackState.Lost;
    public void MarkRemoved() => State = TrackState.Removed;
}
