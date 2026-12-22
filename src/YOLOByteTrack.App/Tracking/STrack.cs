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

    // Vận tốc ước lượng (cx, cy, w, h) để dự đoán vị trí khi vật bị che khuất tạm thời
    private float _vx;
    private float _vy;
    private float _vw;
    private float _vh;

    public Point2f Center => new(
        BoundingBox.X + BoundingBox.Width / 2f,
        BoundingBox.Y + BoundingBox.Height / 2f);

    public STrack(Rect2f bbox, float confidence, int classId, string className)
    {
        BoundingBox = bbox;
        Confidence = confidence;
        ClassId = classId;
        ClassName = className;
    }

    public void Activate(int trackId, int frameId)
    {
        TrackId = trackId;
        FrameId = frameId;
        StartFrame = frameId;
        State = TrackState.Tracked;
        IsActivated = true;
        Hits = 1;
    }

    public void Predict()
    {
        if (State != TrackState.Tracked)
        {
            _vx *= 0.9f;
            _vy *= 0.9f;
        }

        BoundingBox = new Rect2f(
            BoundingBox.X + _vx,
            BoundingBox.Y + _vy,
            Math.Max(1f, BoundingBox.Width + _vw),
            Math.Max(1f, BoundingBox.Height + _vh));
    }

    public void Update(Rect2f newBox, float confidence, int classId, string className, int frameId)
    {
        const float alpha = 0.4f;
        float prevCx = BoundingBox.X + BoundingBox.Width / 2f;
        float prevCy = BoundingBox.Y + BoundingBox.Height / 2f;
        float newCx = newBox.X + newBox.Width / 2f;
        float newCy = newBox.Y + newBox.Height / 2f;

        _vx = alpha * (newCx - prevCx) + (1f - alpha) * _vx;
        _vy = alpha * (newCy - prevCy) + (1f - alpha) * _vy;
        _vw = alpha * (newBox.Width - BoundingBox.Width) + (1f - alpha) * _vw;
        _vh = alpha * (newBox.Height - BoundingBox.Height) + (1f - alpha) * _vh;

        BoundingBox = newBox;
        Confidence = confidence;
        ClassId = classId;
        ClassName = className;
        FrameId = frameId;
        State = TrackState.Tracked;
        IsActivated = true;
        Hits++;
    }

    public void MarkLost() => State = TrackState.Lost;
    public void MarkRemoved() => State = TrackState.Removed;
}
