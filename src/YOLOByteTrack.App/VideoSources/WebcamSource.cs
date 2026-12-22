using OpenCvSharp;

namespace YOLOByteTrack.App.VideoSources;

/// <summary>
/// Nguồn đầu vào từ Webcam USB.
/// </summary>
public sealed class WebcamSource : IVideoSource
{
    private readonly int _cameraIndex;
    private readonly int _width;
    private readonly int _height;
    private VideoCapture? _capture;

    public WebcamSource(int cameraIndex = 0, int width = 1280, int height = 720)
    {
        _cameraIndex = cameraIndex;
        _width = width;
        _height = height;
    }

    public string SourceName => $"Webcam USB #{_cameraIndex}";
    public bool IsOpened => _capture is { IsDisposed: false } && _capture.IsOpened();
    public double Fps => IsOpened && _capture!.Fps > 0 ? _capture.Fps : 30.0;

    public bool Open()
    {
        Close();

        // Ưu tiên DirectShow trên Windows để mở cam nhanh, fallback về Any nếu cần
        _capture = new VideoCapture(_cameraIndex, VideoCaptureAPIs.DSHOW);
        if (!_capture.IsOpened())
        {
            _capture.Dispose();
            _capture = new VideoCapture(_cameraIndex, VideoCaptureAPIs.ANY);
        }

        if (!_capture.IsOpened())
        {
            return false;
        }

        _capture.Set(VideoCaptureProperties.FrameWidth, _width);
        _capture.Set(VideoCaptureProperties.FrameHeight, _height);
        return true;
    }

    public bool TryReadFrame(out Mat frame)
    {
        frame = new Mat();
        if (!IsOpened)
        {
            return false;
        }

        if (!_capture!.Read(frame) || frame.Empty())
        {
            frame.Dispose();
            frame = new Mat();
            return false;
        }

        return true;
    }

    public void Close()
    {
        if (_capture is not null)
        {
            _capture.Release();
            _capture.Dispose();
            _capture = null;
        }
    }

    public void Dispose() => Close();
}
