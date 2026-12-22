using OpenCvSharp;

namespace YOLOByteTrack.App.VideoSources;

/// <summary>
/// Chuẩn giao tiếp chung cho mọi nguồn đầu vào video (Webcam USB, RTSP, Video File).
/// Giúp động cơ chính dễ dàng thay đổi nguồn đầu vào mà không cần sửa code xử lý.
/// </summary>
public interface IVideoSource : IDisposable
{
    string SourceName { get; }
    bool IsOpened { get; }
    double Fps { get; }

    bool Open();
    bool TryReadFrame(out Mat frame);
    void Close();
}
