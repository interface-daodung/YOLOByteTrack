using OpenCvSharp;

namespace YOLOByteTrack.App.VideoSources;

/// <summary>
/// Đọc đồng bộ 2 file video (2 góc cam đối diện trên dây chuyền) theo cùng một frameIdx.
/// Không bao giờ bỏ sót frame khi tốc độ detect thấp hơn FPS gốc của video; khi chạm cuối video
/// cả 2 file tự động quay về frame 0 cùng lúc để lặp khép kín.
/// </summary>
public sealed class DualVideoFileSource : IDisposable
{
    private readonly object _gate = new();
    private readonly string _cam1Path;
    private readonly string _cam2Path;
    private VideoCapture? _cap1;
    private VideoCapture? _cap2;
    private long _frameCursor;
    private long _loopCount = 1;
    private long _totalFrames;
    private double _fps = 30.0;

    public DualVideoFileSource(string cam1Path, string cam2Path)
    {
        _cam1Path = Path.GetFullPath(cam1Path);
        _cam2Path = Path.GetFullPath(cam2Path);
    }

    public string Cam1Path => _cam1Path;
    public string Cam2Path => _cam2Path;
    public string SourceName => $"DualVideo ({Path.GetFileName(_cam1Path)} + {Path.GetFileName(_cam2Path)})";

    public bool IsOpened
    {
        get
        {
            lock (_gate)
            {
                return _cap1 is { IsDisposed: false } && _cap1.IsOpened()
                    && _cap2 is { IsDisposed: false } && _cap2.IsOpened();
            }
        }
    }

    public double Fps
    {
        get
        {
            lock (_gate)
            {
                return _fps;
            }
        }
    }

    public long TotalFrames
    {
        get
        {
            lock (_gate)
            {
                return _totalFrames;
            }
        }
    }

    public long CurrentFrameIndex
    {
        get
        {
            lock (_gate)
            {
                return _frameCursor;
            }
        }
    }

    public long LoopCount
    {
        get
        {
            lock (_gate)
            {
                return _loopCount;
            }
        }
    }

    public bool Open()
    {
        lock (_gate)
        {
            CloseUnsafe();
            if (!File.Exists(_cam1Path) || !File.Exists(_cam2Path))
            {
                return false;
            }

            var cap1 = new VideoCapture(_cam1Path);
            var cap2 = new VideoCapture(_cam2Path);
            if (!cap1.IsOpened() || !cap2.IsOpened())
            {
                cap1.Dispose();
                cap2.Dispose();
                return false;
            }

            _cap1 = cap1;
            _cap2 = cap2;

            double fps1 = cap1.Fps;
            _fps = fps1 is > 1.0 and <= 120.0 ? fps1 : 30.0;

            long frames1 = (long)Math.Round(cap1.Get(VideoCaptureProperties.FrameCount));
            long frames2 = (long)Math.Round(cap2.Get(VideoCaptureProperties.FrameCount));
            _totalFrames = frames1 > 0 && frames2 > 0
                ? Math.Min(frames1, frames2)
                : Math.Max(frames1, frames2);

            _frameCursor = 0;
            _loopCount = 1;
            return true;
        }
    }

    /// <summary>
    /// Đọc cặp frame tiếp theo tại đúng cùng một chỉ số <paramref name="frameIndex"/>.
    /// Khi kết thúc vòng, cả 2 video đều quay lại frame 0 cùng lúc.
    /// </summary>
    public bool TryReadPair(out Mat cam1Frame, out Mat cam2Frame, out long frameIndex, out long loopCount)
    {
        cam1Frame = new Mat();
        cam2Frame = new Mat();
        frameIndex = 0;
        loopCount = 1;

        lock (_gate)
        {
            if (_cap1 is null || _cap2 is null || !_cap1.IsOpened() || !_cap2.IsOpened())
            {
                cam1Frame.Dispose();
                cam2Frame.Dispose();
                return false;
            }

            if (_totalFrames > 0 && _frameCursor > 0 && _frameCursor % _totalFrames == 0)
            {
                _cap1.Set(VideoCaptureProperties.PosFrames, 0);
                _cap2.Set(VideoCaptureProperties.PosFrames, 0);
            }

            bool ok1 = false, ok2 = false;
            var f1 = cam1Frame;
            var f2 = cam2Frame;
            Parallel.Invoke(
                () => ok1 = _cap1.Read(f1) && !f1.Empty(),
                () => ok2 = _cap2.Read(f2) && !f2.Empty());

            if (!ok1 || !ok2)
            {
                // Một trong 2 file chạm cuối: tua cả 2 về frame 0 đồng bộ.
                Parallel.Invoke(
                    () => _cap1.Set(VideoCaptureProperties.PosFrames, 0),
                    () => _cap2.Set(VideoCaptureProperties.PosFrames, 0));

                // Cập nhật _frameCursor lên bội số kế tiếp của _totalFrames nếu biết tổng số frame.
                if (_totalFrames > 0)
                {
                    long remainder = _frameCursor % _totalFrames;
                    if (remainder != 0)
                    {
                        _frameCursor += _totalFrames - remainder;
                    }
                }

                cam1Frame.Dispose();
                cam2Frame.Dispose();
                cam1Frame = new Mat();
                cam2Frame = new Mat();

                var rf1 = cam1Frame;
                var rf2 = cam2Frame;
                Parallel.Invoke(
                    () => ok1 = _cap1.Read(rf1) && !rf1.Empty(),
                    () => ok2 = _cap2.Read(rf2) && !rf2.Empty());
                if (!ok1 || !ok2)
                {
                    cam1Frame.Dispose();
                    cam2Frame.Dispose();
                    return false;
                }
            }

            frameIndex = _frameCursor;
            _loopCount = _totalFrames > 0 ? (frameIndex / _totalFrames) + 1 : 1;
            loopCount = _loopCount;
            _frameCursor++;
            return true;
        }
    }

    /// <summary>
    /// Đọc cặp frame ứng với chỉ số thời gian thực của băng chuyền <paramref name="targetFrameIndex"/>.
    /// Nếu model chạy chậm hơn FPS gốc của video, các frame ở giữa sẽ được bỏ qua (skip) để
    /// giữ đúng tốc độ dây chuyền thực tế; nếu chạy nhanh hơn, trả về <c>false</c> để caller chờ.
    /// </summary>
    public bool TryReadPairAtFrame(
        long targetFrameIndex,
        out Mat cam1Frame,
        out Mat cam2Frame,
        out long actualFrameIndex,
        out long loopCount,
        out long skippedFrames)
    {
        cam1Frame = new Mat();
        cam2Frame = new Mat();
        actualFrameIndex = 0;
        loopCount = 1;
        skippedFrames = 0;

        lock (_gate)
        {
            if (_cap1 is null || _cap2 is null || !_cap1.IsOpened() || !_cap2.IsOpened())
            {
                cam1Frame.Dispose();
                cam2Frame.Dispose();
                return false;
            }

            if (targetFrameIndex < _frameCursor)
            {
                cam1Frame.Dispose();
                cam2Frame.Dispose();
                return false;
            }

            long delta = targetFrameIndex - _frameCursor;
            skippedFrames = delta;

            if (_totalFrames > 0)
            {
                long cursorInLoop = _frameCursor % _totalFrames;
                long targetInLoop = targetFrameIndex % _totalFrames;
                bool crossesWrap = (targetFrameIndex / _totalFrames) != (_frameCursor / _totalFrames)
                    || (_frameCursor > 0 && cursorInLoop == 0);

                if (crossesWrap || delta > 60)
                {
                    Parallel.Invoke(
                        () => _cap1.Set(VideoCaptureProperties.PosFrames, targetInLoop),
                        () => _cap2.Set(VideoCaptureProperties.PosFrames, targetInLoop));
                }
                else if (delta > 0)
                {
                    bool g1 = true, g2 = true;
                    Parallel.Invoke(
                        () =>
                        {
                            for (long i = 0; i < delta; i++)
                            {
                                if (!_cap1.Grab()) { g1 = false; break; }
                            }
                        },
                        () =>
                        {
                            for (long i = 0; i < delta; i++)
                            {
                                if (!_cap2.Grab()) { g2 = false; break; }
                            }
                        });

                    if (!g1 || !g2)
                    {
                        Parallel.Invoke(
                            () => _cap1.Set(VideoCaptureProperties.PosFrames, targetInLoop),
                            () => _cap2.Set(VideoCaptureProperties.PosFrames, targetInLoop));
                    }
                }
            }
            else if (delta > 0)
            {
                Parallel.Invoke(
                    () =>
                    {
                        for (long i = 0; i < delta; i++)
                        {
                            if (!_cap1.Grab()) break;
                        }
                    },
                    () =>
                    {
                        for (long i = 0; i < delta; i++)
                        {
                            if (!_cap2.Grab()) break;
                        }
                    });
            }

            bool ok1 = false, ok2 = false;
            var f1 = cam1Frame;
            var f2 = cam2Frame;
            Parallel.Invoke(
                () => ok1 = _cap1.Read(f1) && !f1.Empty(),
                () => ok2 = _cap2.Read(f2) && !f2.Empty());

            if (!ok1 || !ok2)
            {
                long fallbackPos = _totalFrames > 0 ? targetFrameIndex % _totalFrames : 0;
                Parallel.Invoke(
                    () => _cap1.Set(VideoCaptureProperties.PosFrames, fallbackPos),
                    () => _cap2.Set(VideoCaptureProperties.PosFrames, fallbackPos));

                cam1Frame.Dispose();
                cam2Frame.Dispose();
                cam1Frame = new Mat();
                cam2Frame = new Mat();

                var rf1 = cam1Frame;
                var rf2 = cam2Frame;
                Parallel.Invoke(
                    () => ok1 = _cap1.Read(rf1) && !rf1.Empty(),
                    () => ok2 = _cap2.Read(rf2) && !rf2.Empty());
                if (!ok1 || !ok2)
                {
                    cam1Frame.Dispose();
                    cam2Frame.Dispose();
                    return false;
                }
            }

            actualFrameIndex = targetFrameIndex;
            _loopCount = _totalFrames > 0 ? (actualFrameIndex / _totalFrames) + 1 : 1;
            loopCount = _loopCount;
            _frameCursor = targetFrameIndex + 1;
            return true;
        }
    }

    /// <summary>Đưa cả 2 video về frame 0 và đặt lại bộ đếm vòng lặp.</summary>
    public void ResetToStart()
    {
        lock (_gate)
        {
            if (_cap1 is { IsDisposed: false } && _cap1.IsOpened())
            {
                _cap1.Set(VideoCaptureProperties.PosFrames, 0);
            }

            if (_cap2 is { IsDisposed: false } && _cap2.IsOpened())
            {
                _cap2.Set(VideoCaptureProperties.PosFrames, 0);
            }

            _frameCursor = 0;
            _loopCount = 1;
        }
    }

    public static (string? Cam1Path, string? Cam2Path) FindDefaultVideos(params string?[] startDirs)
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
                // Ưu tiên cặp video irregular (số lượng/vị trí không đồng nhất), rồi tới bản real, rồi bản cũ.
                string[][] pairs =
                [
                    ["paint_conveyor_irregular_cam1.mp4", "paint_conveyor_irregular_cam2.mp4"],
                    ["paint_conveyor_real_cam1.mp4", "paint_conveyor_real_cam2.mp4"],
                    ["paint_conveyor_cam1.mp4", "paint_conveyor_cam2.mp4"],
                ];
                foreach (var pair in pairs)
                {
                    var c1 = Path.Combine(dir.FullName, "data", pair[0]);
                    var c2 = Path.Combine(dir.FullName, "data", pair[1]);
                    if (File.Exists(c1) && File.Exists(c2))
                    {
                        return (c1, c2);
                    }
                }
            }
        }

        return (null, null);
    }

    public void Close()
    {
        lock (_gate)
        {
            CloseUnsafe();
        }
    }

    private void CloseUnsafe()
    {
        if (_cap1 is not null)
        {
            _cap1.Release();
            _cap1.Dispose();
            _cap1 = null;
        }

        if (_cap2 is not null)
        {
            _cap2.Release();
            _cap2.Dispose();
            _cap2 = null;
        }
    }

    public void Dispose() => Close();
}
