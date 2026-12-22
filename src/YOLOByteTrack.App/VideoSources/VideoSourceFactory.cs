using YOLOByteTrack.App.Configuration;

namespace YOLOByteTrack.App.VideoSources;

/// <summary>
/// Factory khởi tạo nguồn video dựa trên cấu hình appsettings.json.
/// </summary>
public static class VideoSourceFactory
{
    public static IVideoSource Create(VideoSourceSettings settings)
    {
        return settings.Type.Trim().ToLowerInvariant() switch
        {
            "webcam" or "usb" => new WebcamSource(
                settings.WebcamIndex,
                settings.FrameWidth,
                settings.FrameHeight),

            "rtsp" => new RtspSource(
                settings.RtspUrl,
                settings.RtspReconnectDelayMs),

            "videofile" or "file" => new VideoFileSource(
                settings.FilePath,
                settings.LoopVideo),

            _ => throw new NotSupportedException(
                $"Loại nguồn video '{settings.Type}' chưa được hỗ trợ. Hỗ trợ: Webcam, RTSP, VideoFile.")
        };
    }
}
