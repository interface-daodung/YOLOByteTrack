using OpenCvSharp;

namespace YOLOByteTrack.App.VideoSources;

/// <summary>
/// Nguồn đầu vào từ Camera IP (RTSP).
/// Đọc khung hình trên luồng nền để luôn giữ frame mới nhất (giảm trễ) và tự động kết nối lại khi mất tín hiệu.
/// </summary>
public sealed class RtspSource : IVideoSource
{
    private readonly string _rtspUrl;
    private readonly int _reconnectDelayMs;
    private readonly object _frameLock = new();
    private readonly object _captureLock = new();

    private VideoCapture? _capture;
    private CancellationTokenSource? _cts;
    private Task? _readerTask;
    private Mat? _latestFrame;
    private volatile bool _isOpened;

    public RtspSource(string rtspUrl, int reconnectDelayMs = 2000)
    {
        if (string.IsNullOrWhiteSpace(rtspUrl))
        {
            throw new ArgumentException("RTSP URL không được để trống.", nameof(rtspUrl));
        }

        _rtspUrl = rtspUrl;
        _reconnectDelayMs = Math.Max(500, reconnectDelayMs);
    }

    public string SourceName => $"RTSP ({_rtspUrl})";
    public bool IsOpened => _isOpened;

    public double Fps
    {
        get
        {
            try
            {
                lock (_captureLock)
                {
                    return _capture is { IsDisposed: false } cap && cap.Fps > 0 ? cap.Fps : 25.0;
                }
            }
            catch
            {
                return 25.0;
            }
        }
    }

    public bool Open()
    {
        Close();

        var capture = CreateCapture();
        _isOpened = capture.IsOpened();
        if (!_isOpened)
        {
            capture.Dispose();
            return false;
        }

        lock (_captureLock)
        {
            _capture = capture;
        }

        _cts = new CancellationTokenSource();
        _readerTask = Task.Run(() => ReadLoopAsync(_cts.Token));
        return true;
    }

    private VideoCapture CreateCapture()
    {
        var cap = new VideoCapture(_rtspUrl, VideoCaptureAPIs.FFMPEG);
        cap.Set(VideoCaptureProperties.BufferSize, 1);
        return cap;
    }

    /// <summary>Thay capture hiện tại bằng capture mới. Trả về false nếu không mở được luồng.</summary>
    private bool ResetCapture()
    {
        lock (_captureLock)
        {
            var old = _capture;
            _capture = null;
            try
            {
                old?.Release();
                old?.Dispose();
            }
            catch
            {
                // Đọc luồng có thể ném lỗi khi camera/mạng vừa mất.
            }

            var fresh = CreateCapture();
            bool opened = fresh.IsOpened();
            if (!opened)
            {
                fresh.Dispose();
                _isOpened = false;
                return false;
            }

            _capture = fresh;
            _isOpened = true;
            return true;
        }
    }

    private async Task ReadLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                VideoCapture? capture;
                lock (_captureLock)
                {
                    capture = _capture;
                }

                if (capture is null)
                {
                    _isOpened = false;
                    await Task.Delay(_reconnectDelayMs, token).ConfigureAwait(false);
                    ResetCapture();
                    continue;
                }

                using var buffer = new Mat();
                if (capture.Read(buffer) && !buffer.Empty())
                {
                    var clone = buffer.Clone();
                    lock (_frameLock)
                    {
                        _latestFrame?.Dispose();
                        _latestFrame = clone;
                    }
                }
                else
                {
                    // Hết frame / mất kết nối: đóng và mở lại sau một nhịp.
                    _isOpened = false;
                    await Task.Delay(_reconnectDelayMs, token).ConfigureAwait(false);
                    ResetCapture();
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[WARN] Lỗi đọc RTSP, thử kết nối lại: {ex.Message}");
                _isOpened = false;
                try
                {
                    await Task.Delay(_reconnectDelayMs, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    public bool TryReadFrame(out Mat frame)
    {
        lock (_frameLock)
        {
            if (_latestFrame is null || _latestFrame.Empty())
            {
                frame = new Mat();
                return false;
            }

            frame = _latestFrame;
            _latestFrame = null;
            return true;
        }
    }

    public void Close()
    {
        _cts?.Cancel();
        try
        {
            _readerTask?.Wait(1500);
        }
        catch (AggregateException)
        {
            // Ignore cancellation exceptions on shutdown
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _readerTask = null;
        }

        lock (_frameLock)
        {
            _latestFrame?.Dispose();
            _latestFrame = null;
        }

        lock (_captureLock)
        {
            var capture = _capture;
            _capture = null;
            try
            {
                capture?.Release();
                capture?.Dispose();
            }
            catch
            {
            }
        }

        _isOpened = false;
    }

    public void Dispose() => Close();
}
