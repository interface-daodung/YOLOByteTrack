using OpenCvSharp;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Detection;

namespace YOLOByteTrack.App.Tracking;

/// <summary>
/// Động cơ ByteTrack thuần C#: khớp 2 vòng (High-confidence & Low-confidence detections) dựa trên IoU.
/// </summary>
public sealed class ByteTracker
{
    private readonly float _highThreshold;
    private readonly float _lowThreshold;
    private readonly float _matchThreshold;
    private readonly int _maxTimeLost;

    private readonly List<STrack> _trackedTracks = [];
    private readonly List<STrack> _lostTracks = [];

    private int _frameId;
    private int _nextTrackId = 1;

    /// <summary>Tổng số TrackId đã được sinh ra kể từ lần Reset gần nhất (chỉ số đo nhảy ID / đếm trùng).</summary>
    public int TotalIdsCreated => Math.Max(0, _nextTrackId - 1);

    public ByteTracker(TrackerSettings settings)
    {
        _highThreshold = settings.HighThreshold;
        _lowThreshold = settings.LowThreshold;
        _matchThreshold = settings.MatchThreshold;
        _maxTimeLost = settings.MaxTimeLost;
    }

    /// <summary>Đặt lại toàn bộ trạng thái track (khi Reset bộ đếm hoặc đổi chế độ Video/RTSP).</summary>
    public void Reset()
    {
        _trackedTracks.Clear();
        _lostTracks.Clear();
        _frameId = 0;
        _nextTrackId = 1;
    }

    public List<STrack> Update(IReadOnlyList<DetectionResult> detections, int frameStep = 1)
    {
        int step = Math.Clamp(frameStep, 1, 10);
        _frameId += step;

        var highDets = new List<DetectionResult>();
        var lowDets = new List<DetectionResult>();

        foreach (var det in detections)
        {
            if (det.Confidence >= _highThreshold)
            {
                highDets.Add(det);
            }
            else if (det.Confidence >= _lowThreshold)
            {
                lowDets.Add(det);
            }
        }

        var trackPool = new List<STrack>(_trackedTracks.Count + _lostTracks.Count);
        trackPool.AddRange(_trackedTracks);
        trackPool.AddRange(_lostTracks);

        foreach (var track in trackPool)
        {
            track.Predict(step);
        }

        // Vòng 1: Khớp các track hiện có với High-confidence detections
        var (matched1, unmatchedTracks1, unmatchedHighDets) =
            AssociateByIoU(trackPool, highDets, _matchThreshold);

        // Vòng 1b: các track/detection còn lại thử khớp theo khoảng cách tâm.
        // Lon chạy đều trên băng tải nên tâm rất gần nhau giữa 2 frame; nếu chỉ dùng IoU
        // thì một lần mất detect là track bị tách ID mới (gây đếm trùng).
        var leftoverTracks = unmatchedTracks1.Select(i => trackPool[i]).ToList();
        var leftoverDets = unmatchedHighDets.Select(i => highDets[i]).ToList();
        var (matchedByDist, leftoverTracksUnmatched, leftoverDetsUnmatched) =
            AssociateByCenterDistance(leftoverTracks, leftoverDets, step);

        var pairs1 = new List<(STrack Track, DetectionResult Det)>();
        foreach (var (trackIdx, detIdx) in matched1)
        {
            pairs1.Add((trackPool[trackIdx], highDets[detIdx]));
        }
        foreach (var (trackIdx, detIdx) in matchedByDist)
        {
            pairs1.Add((leftoverTracks[trackIdx], leftoverDets[detIdx]));
        }

        var nextTracked = new List<STrack>();
        var nextLost = new List<STrack>();

        foreach (var (track, det) in pairs1)
        {
            track.Update(det.BoundingBox, det.Confidence, det.ClassId, det.ClassName, _frameId);
            nextTracked.Add(track);
        }

        // Vòng 2: Khớp các track chưa match (đang Tracked) với Low-confidence detections
        var remainingTracked = leftoverTracksUnmatched
            .Select(idx => leftoverTracks[idx])
            .Where(t => t.State == TrackState.Tracked)
            .ToList();

        var (matched2, unmatchedTracks2, _) =
            AssociateByIoU(remainingTracked, lowDets, 0.5f);

        foreach (var (trackIdx, detIdx) in matched2)
        {
            var track = remainingTracked[trackIdx];
            var det = lowDets[detIdx];
            track.Update(det.BoundingBox, det.Confidence, det.ClassId, det.ClassName, _frameId);
            nextTracked.Add(track);
        }

        // Đánh dấu Lost cho các track không match ở vòng 2
        foreach (int trackIdx in unmatchedTracks2)
        {
            var track = remainingTracked[trackIdx];
            track.MarkLost();
            nextLost.Add(track);
        }

        // Giữ lại các Lost track chưa quá hạn MaxTimeLost
        foreach (int idx in leftoverTracksUnmatched)
        {
            var track = leftoverTracks[idx];
            if (track.State == TrackState.Lost)
            {
                if (_frameId - track.FrameId <= _maxTimeLost)
                {
                    nextLost.Add(track);
                }
                else
                {
                    track.MarkRemoved();
                }
            }
        }

        // Khởi tạo Track mới cho các High-confidence detections chưa được gán
        foreach (int detIdx in leftoverDetsUnmatched)
        {
            var det = leftoverDets[detIdx];
            var newTrack = new STrack(det.BoundingBox, det.Confidence, det.ClassId, det.ClassName);
            newTrack.Activate(_nextTrackId++, _frameId);
            nextTracked.Add(newTrack);
        }

        _trackedTracks.Clear();
        _trackedTracks.AddRange(nextTracked);
        _lostTracks.Clear();
        _lostTracks.AddRange(nextLost);

        return nextTracked;
    }

    private static (List<(int TrackIdx, int DetIdx)> Matched, List<int> UnmatchedTracks, List<int> UnmatchedDets)
        AssociateByIoU(IReadOnlyList<STrack> tracks, IReadOnlyList<DetectionResult> detections, float iouCostLimit)
    {
        var matched = new List<(int, int)>();
        if (tracks.Count == 0 || detections.Count == 0)
        {
            return (
                matched,
                Enumerable.Range(0, tracks.Count).ToList(),
                Enumerable.Range(0, detections.Count).ToList());
        }

        var candidates = new List<(int TrackIdx, int DetIdx, float Cost)>();
        for (int t = 0; t < tracks.Count; t++)
        {
            for (int d = 0; d < detections.Count; d++)
            {
                float iou = ComputeIoU(tracks[t].BoundingBox, detections[d].BoundingBox);
                float cost = 1f - iou;
                if (cost <= iouCostLimit)
                {
                    candidates.Add((t, d, cost));
                }
            }
        }

        candidates.Sort((a, b) => a.Cost.CompareTo(b.Cost));

        var usedTracks = new HashSet<int>();
        var usedDets = new HashSet<int>();

        foreach (var (t, d, _) in candidates)
        {
            if (usedTracks.Add(t) && usedDets.Add(d))
            {
                matched.Add((t, d));
            }
        }

        var unmatchedTracks = Enumerable.Range(0, tracks.Count).Where(i => !usedTracks.Contains(i)).ToList();
        var unmatchedDets = Enumerable.Range(0, detections.Count).Where(i => !usedDets.Contains(i)).ToList();
        return (matched, unmatchedTracks, unmatchedDets);
    }

    private static (List<(int TrackIdx, int DetIdx)> Matched, List<int> UnmatchedTracks, List<int> UnmatchedDets)
        AssociateByCenterDistance(IReadOnlyList<STrack> tracks, IReadOnlyList<DetectionResult> detections, int frameStep = 1)
    {
        var matched = new List<(int, int)>();
        if (tracks.Count == 0 || detections.Count == 0)
        {
            return (
                matched,
                Enumerable.Range(0, tracks.Count).ToList(),
                Enumerable.Range(0, detections.Count).ToList());
        }

        var candidates = new List<(int TrackIdx, int DetIdx, float Distance)>();
        for (int t = 0; t < tracks.Count; t++)
        {
            var a = tracks[t].BoundingBox;
            var ac = tracks[t].Center;
            // Siết ngưỡng khoảng cách cho Track đang hoạt động (0.65) và nới nhẹ cho Lost track (0.78)
            // + bù nhẹ theo số frame skip (RT-skip) để chống đứt ID khi rớt frame mà vẫn bắt buộc cùng lớp.
            float skipBonus = Math.Min(0.28f, (Math.Clamp(frameStep, 1, 10) - 1) * 0.05f);
            float mult = (tracks[t].State == TrackState.Lost ? 0.78f : 0.65f) + skipBonus;
            float tolerance = Math.Max(a.Width, a.Height) * mult;

            for (int d = 0; d < detections.Count; d++)
            {
                if (tracks[t].ClassId != detections[d].ClassId
                    && tracks[t].VotedClassId != detections[d].ClassId)
                {
                    continue;
                }

                var b = detections[d].BoundingBox;
                if (b.Width <= 0f || b.Height <= 0f)
                {
                    continue;
                }

                // Kích thước phải tương đồng, tránh gán nhầm 2 linh kiện khác cỡ.
                float sizeRatio = Math.Min(
                    (a.Width * a.Height) / Math.Max(1f, b.Width * b.Height),
                    (b.Width * b.Height) / Math.Max(1f, a.Width * a.Height));
                if (sizeRatio < 0.65f)
                {
                    continue;
                }

                float dx = ac.X - (b.X + b.Width / 2f);
                float dy = ac.Y - (b.Y + b.Height / 2f);
                float distance = MathF.Sqrt(dx * dx + dy * dy);
                if (distance <= tolerance)
                {
                    candidates.Add((t, d, distance));
                }
            }
        }

        candidates.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        var usedTracks = new HashSet<int>();
        var usedDets = new HashSet<int>();
        foreach (var (t, d, _) in candidates)
        {
            if (usedTracks.Add(t) && usedDets.Add(d))
            {
                matched.Add((t, d));
            }
        }

        var unmatchedTracks = Enumerable.Range(0, tracks.Count).Where(i => !usedTracks.Contains(i)).ToList();
        var unmatchedDets = Enumerable.Range(0, detections.Count).Where(i => !usedDets.Contains(i)).ToList();
        return (matched, unmatchedTracks, unmatchedDets);
    }

    private static float ComputeIoU(Rect2f a, Rect2f b)
    {
        float x1 = Math.Max(a.X, b.X);
        float y1 = Math.Max(a.Y, b.Y);
        float x2 = Math.Min(a.X + a.Width, b.X + b.Width);
        float y2 = Math.Min(a.Y + a.Height, b.Y + b.Height);

        float interW = Math.Max(0f, x2 - x1);
        float interH = Math.Max(0f, y2 - y1);
        float interArea = interW * interH;
        if (interArea <= 0f)
        {
            return 0f;
        }

        float unionArea = a.Width * a.Height + b.Width * b.Height - interArea;
        return unionArea > 0f ? interArea / unionArea : 0f;
    }
}
