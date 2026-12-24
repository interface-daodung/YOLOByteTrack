using OpenCvSharp;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Counting;
using YOLOByteTrack.App.Detection;
using YOLOByteTrack.App.Tracking;
using YOLOByteTrack.App.Web;

namespace YOLOByteTrack.App.Visualization;

/// <summary>Gói dữ liệu bất biến bàn giao từ vòng lặp suy luận sang luồng vẽ &amp; nén JPEG.</summary>
public sealed class PreviewRenderJob : IDisposable
{
    public Mat? Cam1Frame { get; init; }
    public Mat? Cam2Frame { get; init; }
    public required TrackRenderSnapshot[] Cam1Tracks { get; init; }
    public TrackRenderSnapshot[]? Cam2Tracks { get; init; }
    public required IReadOnlyList<TrackTrail> Cam1Trails { get; init; }
    public IReadOnlyList<TrackTrail>? Cam2Trails { get; init; }
    public required CounterSettings Cam1CounterSettings { get; init; }
    public CounterSettings? Cam2CounterSettings { get; init; }
    public required TrailSettings TrailSettings { get; init; }
    public required RuntimeConfigDto Config { get; init; }
    public IReadOnlyList<DetectionResult>? FilteredDetections { get; init; }
    public int Cam1Total { get; init; }
    public int Cam2Total { get; init; }
    public int FusionTotal { get; init; }
    public double Fps { get; init; }
    public GroundTruthSnapshot? GroundTruth { get; init; }

    public void Dispose()
    {
        Cam1Frame?.Dispose();
        Cam2Frame?.Dispose();
    }
}

/// <summary>
/// Luồng nền chuyên vẽ Bounding Box/Trail/HUD và nén JPEG MJPEG (1 slot, tự bỏ frame cũ khi bận).
/// Tách hoàn toàn ~12-19 ms/cặp của Resize + ImEncode khỏi vòng lặp inference trên CPU/VGA/iGPU.
/// </summary>
public sealed class PreviewEncoderWorker : IDisposable
{
    private readonly DashboardState _state;
    private readonly int _previewWidth;
    private readonly int _jpegQuality;
    private readonly object _gate = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _thread;
    private PreviewRenderJob? _pending;
    private volatile bool _busy;
    private volatile bool _disposed;

    public PreviewEncoderWorker(DashboardState state, int previewWidth, int jpegQuality)
    {
        _state = state;
        _previewWidth = previewWidth;
        _jpegQuality = Math.Clamp(jpegQuality, 1, 100);
        _thread = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "PreviewEncoderWorker",
        };
        _thread.Start();
    }

    /// <summary>
    /// True khi worker đang rảnh và sẵn sàng nhận frame mới (tránh clone/snapshot khi worker còn bận).
    /// </summary>
    public bool CanAccept
    {
        get
        {
            if (_disposed || _busy) return false;
            lock (_gate)
            {
                return _pending is null;
            }
        }
    }

    public bool TryEnqueue(PreviewRenderJob job)
    {
        if (_disposed)
        {
            job.Dispose();
            return false;
        }

        lock (_gate)
        {
            if (_pending is not null)
            {
                job.Dispose();
                return false;
            }

            _pending = job;
        }

        _signal.Set();
        return true;
    }

    private void WorkerLoop()
    {
        using var resizeBuf1 = new Mat();
        using var resizeBuf2 = new Mat();
        var encParams = new[] { new ImageEncodingParam(ImwriteFlags.JpegQuality, _jpegQuality) };

        while (!_disposed)
        {
            _signal.WaitOne(100);
            PreviewRenderJob? job;
            lock (_gate)
            {
                job = _pending;
                _pending = null;
                if (job is null)
                {
                    continue;
                }

                _busy = true;
            }

            try
            {
                using (job)
                {
                    byte[]? cam1Jpeg = null;
                    byte[]? cam2Jpeg = null;

                    bool hasCam1 = job.Cam1Frame is not null && !job.Cam1Frame.Empty();
                    bool hasCam2 = job.Cam2Frame is not null && !job.Cam2Frame.Empty()
                        && job.Cam2Tracks is not null && job.Cam2CounterSettings is not null;

                    if (hasCam1 && hasCam2)
                    {
                        // Vẽ + nén song song 2 cam để giảm thêm độ trễ hiển thị dashboard.
                        Parallel.Invoke(
                            () => cam1Jpeg = RenderAndEncodeCam1(job, resizeBuf1, encParams),
                            () => cam2Jpeg = RenderAndEncodeCam2(job, resizeBuf2, encParams));
                    }
                    else if (hasCam1)
                    {
                        cam1Jpeg = RenderAndEncodeCam1(job, resizeBuf1, encParams);
                    }
                    else if (hasCam2)
                    {
                        cam2Jpeg = RenderAndEncodeCam2(job, resizeBuf2, encParams);
                    }

                    if (cam1Jpeg is not null)
                    {
                        _state.PublishPreviewJpeg(cam1Jpeg);
                    }

                    if (cam2Jpeg is not null)
                    {
                        _state.PublishCam2Frame(cam2Jpeg);
                    }
                }
            }
            catch
            {
                // Không để lỗi nén ảnh làm gián đoạn vòng lặp đếm.
            }
            finally
            {
                _busy = false;
            }
        }
    }

    private byte[]? RenderAndEncodeCam1(PreviewRenderJob job, Mat resizeBuf, ImageEncodingParam[] encParams)
    {
        var frame = job.Cam1Frame!;
        FrameRenderer.DrawSnapshots(
            frame,
            job.Cam1Tracks,
            job.Cam1Total,
            job.Cam1CounterSettings,
            job.Fps,
            job.Cam1Trails,
            job.TrailSettings,
            new RenderOptions
            {
                ShowBoxes = job.Config.ShowBoxes,
                ShowLine = job.Config.ShowLine,
                ShowHud = job.Config.ShowHud,
                ShowFiltered = job.Config.ShowFiltered,
                FilteredDetections = job.FilteredDetections,
            });
        return Encode(frame, resizeBuf, encParams);
    }

    private byte[]? RenderAndEncodeCam2(PreviewRenderJob job, Mat resizeBuf, ImageEncodingParam[] encParams)
    {
        var frame = job.Cam2Frame!;
        FrameRenderer.DrawSnapshots(
            frame,
            job.Cam2Tracks!,
            job.Cam2Total,
            job.Cam2CounterSettings!,
            job.Fps,
            job.Cam2Trails,
            job.TrailSettings,
            new RenderOptions
            {
                ShowBoxes = job.Config.ShowBoxes,
                ShowLine = job.Config.ShowLine,
                ShowHud = false,
                ShowFiltered = false,
            });
        DrawCam2Overlay(frame, job.GroundTruth, job.Cam2Total, job.FusionTotal);
        return Encode(frame, resizeBuf, encParams);
    }

    private byte[] Encode(Mat frame, Mat resizeBuf, ImageEncodingParam[] encParams)
    {
        Mat source = frame;
        if (_previewWidth > 0 && frame.Width > _previewWidth)
        {
            int height = (int)Math.Round(frame.Height * (_previewWidth / (double)frame.Width));
            Cv2.Resize(frame, resizeBuf, new Size(_previewWidth, height), 0, 0, InterpolationFlags.Linear);
            source = resizeBuf;
        }

        Cv2.ImEncode(".jpg", source, out byte[] buffer, encParams);
        return buffer;
    }

    private static void DrawCam2Overlay(Mat cam2, GroundTruthSnapshot? gt, int cam2Count, int fusionCount)
    {
        if (gt is null) return;
        Cv2.Rectangle(cam2, new Rect(10, 10, 355, 76), new Scalar(0, 0, 0), -1);
        Cv2.PutText(
            cam2,
            $"C2: {cam2Count} | Fusion: {fusionCount} | GT: {gt.GroundTruth}",
            new Point(18, 36),
            HersheyFonts.HersheySimplex,
            0.58,
            new Scalar(153, 211, 52),
            2);
        Cv2.PutText(
            cam2,
            $"Cum: {gt.Clusters} | Frame {gt.FrameIdx % Math.Max(1, gt.TotalFrames)}/{gt.TotalFrames} | L{gt.LoopCount} | {gt.SimTimeSec:F1}s",
            new Point(18, 66),
            HersheyFonts.HersheySimplex,
            0.46,
            new Scalar(255, 255, 255),
            1);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _signal.Set();
        try
        {
            _thread.Join(1000);
        }
        catch
        {
        }

        lock (_gate)
        {
            _pending?.Dispose();
            _pending = null;
        }

        _signal.Dispose();
    }
}
