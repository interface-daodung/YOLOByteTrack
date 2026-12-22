using OpenCvSharp;

namespace YOLOByteTrack.App.VideoSources;

/// <summary>
/// Nguồn đầu vào từ file video (.mp4, .avi...) dùng để test offline hoặc giả lập băng chuyền.
/// </summary>
public sealed class VideoFileSource : IVideoSource
{
    private readonly string _filePath;
    private readonly bool _loop;
    private VideoCapture? _capture;

    public VideoFileSource(string filePath, bool loop = true)
    {
        _filePath = Path.GetFullPath(filePath);
        _loop = loop;
    }

    public string SourceName => $"VideoFile ({Path.GetFileName(_filePath)})";
    public bool IsOpened => _capture is { IsDisposed: false } && _capture.IsOpened();
    public double Fps => IsOpened && _capture!.Fps > 0 ? _capture.Fps : 30.0;

    public bool Open()
    {
        Close();

        if (!File.Exists(_filePath))
        {
            return false;
        }

        _capture = new VideoCapture(_filePath);
        return _capture.IsOpened();
    }

    public bool TryReadFrame(out Mat frame)
    {
        frame = new Mat();
        if (!IsOpened)
        {
            return false;
        }

        if (_capture!.Read(frame) && !frame.Empty())
        {
            return true;
        }

        if (_loop)
        {
            _capture.Set(VideoCaptureProperties.PosFrames, 0);
            if (_capture.Read(frame) && !frame.Empty())
            {
                return true;
            }
        }

        frame.Dispose();
        frame = new Mat();
        return false;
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
