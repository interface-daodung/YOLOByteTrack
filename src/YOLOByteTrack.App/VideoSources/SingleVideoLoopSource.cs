using OpenCvSharp;

namespace YOLOByteTrack.App.VideoSources;

/// <summary>
/// Đọc 1 file video lặp vô hạn theo chỉ số frame (<c>frameIdx</c>), hỗ trợ cả chế độ tuần tự
/// và chế độ thời gian thực (tự skip frame khi model nặng hơn tốc độ dây chuyền).
/// </summary>
public sealed class SingleVideoLoopSource : IDisposable
{
    private readonly object _gate = new();
    private readonly string _path;
    private VideoCapture? _cap;
    private long _frameCursor;
    private long _loopCount = 1;
    private long _totalFrames;
    private double _fps = 30.0;

    public SingleVideoLoopSource(string path)
    {
        _path = Path.GetFullPath(path);
    }

    public string FilePath => _path;
    public string SourceName => $"BottleDemo ({Path.GetFileName(_path)})";

    public bool IsOpened
    {
        get
        {
            lock (_gate)
            {
                return _cap is { IsDisposed: false } && _cap.IsOpened();
            }
        }
    }

    public double Fps
    {
        get
        {
            lock (_gate) return _fps;
        }
    }

    public long TotalFrames
    {
        get
        {
            lock (_gate) return _totalFrames;
        }
    }

    public bool Open()
    {
        lock (_gate)
        {
            CloseUnsafe();
            if (!File.Exists(_path)) return false;

            var cap = new VideoCapture(_path);
            if (!cap.IsOpened())
            {
                cap.Dispose();
                return false;
            }

            _cap = cap;
            double fps = cap.Fps;
            _fps = fps is > 1.0 and <= 120.0 ? fps : 30.0;
            _totalFrames = (long)Math.Round(cap.Get(VideoCaptureProperties.FrameCount));
            _frameCursor = 0;
            _loopCount = 1;
            return true;
        }
    }

    public bool TryRead(out Mat frame, out long frameIndex, out long loopCount)
    {
        frame = new Mat();
        frameIndex = 0;
        loopCount = 1;

        lock (_gate)
        {
            if (_cap is null || !_cap.IsOpened())
            {
                frame.Dispose();
                return false;
            }

            if (_totalFrames > 0 && _frameCursor > 0 && _frameCursor % _totalFrames == 0)
            {
                _cap.Set(VideoCaptureProperties.PosFrames, 0);
            }

            if (!_cap.Read(frame) || frame.Empty())
            {
                _cap.Set(VideoCaptureProperties.PosFrames, 0);
                if (_totalFrames > 0)
                {
                    long rem = _frameCursor % _totalFrames;
                    if (rem != 0) _frameCursor += _totalFrames - rem;
                }

                frame.Dispose();
                frame = new Mat();
                if (!_cap.Read(frame) || frame.Empty())
                {
                    frame.Dispose();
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

    public bool TryReadAtFrame(
        long targetFrameIndex,
        out Mat frame,
        out long actualFrameIndex,
        out long loopCount,
        out long skippedFrames)
    {
        frame = new Mat();
        actualFrameIndex = 0;
        loopCount = 1;
        skippedFrames = 0;

        lock (_gate)
        {
            if (_cap is null || !_cap.IsOpened())
            {
                frame.Dispose();
                return false;
            }

            if (targetFrameIndex < _frameCursor)
            {
                frame.Dispose();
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
                    _cap.Set(VideoCaptureProperties.PosFrames, targetInLoop);
                }
                else if (delta > 0)
                {
                    for (long i = 0; i < delta; i++) _cap.Grab();
                }
            }
            else if (delta > 0)
            {
                for (long i = 0; i < delta; i++) _cap.Grab();
            }

            if (!_cap.Read(frame) || frame.Empty())
            {
                if (_totalFrames > 0)
                {
                    _cap.Set(VideoCaptureProperties.PosFrames, targetFrameIndex % _totalFrames);
                    frame.Dispose();
                    frame = new Mat();
                    if (!_cap.Read(frame) || frame.Empty())
                    {
                        frame.Dispose();
                        return false;
                    }
                }
                else
                {
                    frame.Dispose();
                    return false;
                }
            }

            actualFrameIndex = targetFrameIndex;
            _frameCursor = targetFrameIndex + 1;
            _loopCount = _totalFrames > 0 ? (actualFrameIndex / _totalFrames) + 1 : 1;
            loopCount = _loopCount;
            return true;
        }
    }

    public void ResetToStart()
    {
        lock (_gate)
        {
            _frameCursor = 0;
            _loopCount = 1;
            if (_cap is { IsDisposed: false } && _cap.IsOpened())
            {
                _cap.Set(VideoCaptureProperties.PosFrames, 0);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate) CloseUnsafe();
    }

    private void CloseUnsafe()
    {
        _cap?.Dispose();
        _cap = null;
    }
}
