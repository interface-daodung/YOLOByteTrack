using OpenCvSharp;
using YOLOByteTrack.App.Configuration;

namespace YOLOByteTrack.App.VideoSources;

public sealed record VideoSourceSwitchResult(bool Ok, string? Error = null, string? SourceName = null);

/// <summary>
/// Bọc nguồn video hiện tại và cho phép thay nguồn (vd đổi link RTSP) ngay lúc đang chạy.
/// Nguồn mới được mở thử trước; chỉ khi mở thành công mới hoán đổi, nếu lỗi thì giữ nguyên nguồn cũ.
/// </summary>
public sealed class SwitchableVideoSource : IVideoSource
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _switchLock = new(1, 1);
    private IVideoSource _current;
    private VideoSourceSettings _settings;

    public SwitchableVideoSource(IVideoSource initial, VideoSourceSettings settings)
    {
        _current = initial ?? throw new ArgumentNullException(nameof(initial));
        _settings = Clone(settings ?? throw new ArgumentNullException(nameof(settings)));
    }

    public string SourceName
    {
        get
        {
            lock (_gate)
            {
                return _current.SourceName;
            }
        }
    }

    public bool IsOpened
    {
        get
        {
            lock (_gate)
            {
                return _current.IsOpened;
            }
        }
    }

    public double Fps
    {
        get
        {
            lock (_gate)
            {
                return _current.Fps;
            }
        }
    }

    public VideoSourceSettings CurrentSettings
    {
        get
        {
            lock (_gate)
            {
                return Clone(_settings);
            }
        }
    }

    public bool Open()
    {
        lock (_gate)
        {
            return _current.Open();
        }
    }

    public bool TryReadFrame(out Mat frame)
    {
        lock (_gate)
        {
            return _current.TryReadFrame(out frame);
        }
    }

    public void Close()
    {
        lock (_gate)
        {
            _current.Close();
        }
    }

    /// <summary>
    /// Mở nguồn mới theo <paramref name="newSettings"/> rồi thay thế nguồn đang chạy.
    /// Nếu không mở được nguồn mới, nguồn cũ vẫn tiếp tục chạy bình thường.
    /// </summary>
    public async Task<VideoSourceSwitchResult> SwitchAsync(VideoSourceSettings newSettings)
    {
        ArgumentNullException.ThrowIfNull(newSettings);
        var snapshot = Clone(newSettings);

        await _switchLock.WaitAsync().ConfigureAwait(false);
        try
        {
            IVideoSource candidate;
            try
            {
                candidate = VideoSourceFactory.Create(snapshot);
            }
            catch (Exception ex)
            {
                return new VideoSourceSwitchResult(false, $"Cấu hình nguồn video không hợp lệ: {ex.Message}");
            }

            bool opened;
            try
            {
                // Mở kết nối ngoài khóa _gate để vòng lặp đọc vẫn chạy với nguồn cũ trong lúc chờ.
                opened = await Task.Run(candidate.Open).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                candidate.Dispose();
                return new VideoSourceSwitchResult(false, $"Không thể kết nối tới nguồn video mới: {ex.Message}");
            }

            if (!opened)
            {
                candidate.Dispose();
                return new VideoSourceSwitchResult(
                    false,
                    "Không thể kết nối tới link RTSP mới. Kiểm tra lại địa chỉ, tài khoản/mật khẩu và mạng.");
            }

            IVideoSource old;
            string sourceName;
            lock (_gate)
            {
                old = _current;
                _current = candidate;
                _settings = snapshot;
                sourceName = candidate.SourceName;
            }

            // Chỉ đóng nguồn cũ sau khi đã hoán đổi xong, ngoài khóa để không chặn vòng lặp đọc.
            try
            {
                old.Dispose();
            }
            catch
            {
                // Bỏ qua lỗi khi đóng nguồn cũ.
            }

            return new VideoSourceSwitchResult(true, null, sourceName);
        }
        finally
        {
            _switchLock.Release();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _current.Dispose();
        }

        _switchLock.Dispose();
    }

    private static VideoSourceSettings Clone(VideoSourceSettings s) => new()
    {
        Type = s.Type,
        WebcamIndex = s.WebcamIndex,
        FrameWidth = s.FrameWidth,
        FrameHeight = s.FrameHeight,
        RtspUrl = s.RtspUrl,
        RtspReconnectDelayMs = s.RtspReconnectDelayMs,
        FilePath = s.FilePath,
        LoopVideo = s.LoopVideo,
    };
}
