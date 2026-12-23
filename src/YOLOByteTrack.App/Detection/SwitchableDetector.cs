using OpenCvSharp;
using YOLOByteTrack.App.Configuration;

namespace YOLOByteTrack.App.Detection;

/// <summary>Kết quả đổi model ONNX từ dashboard.</summary>
public sealed record DetectorSwitchResult(bool Ok, string? Error = null, string? ModelName = null, string? ModelId = null);

/// <summary>
/// Bọc detector hiện tại và cho phép đổi model ONNX ngay lúc đang chạy (chọn từ dashboard).
/// Model mới được nạp thử trước; chỉ khi nạp thành công mới hoán đổi, nếu lỗi thì
/// model cũ tiếp tục chạy bình thường.
/// </summary>
public sealed class SwitchableDetector : IDisposable
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _switchLock = new(1, 1);
    private readonly ModelSettings _settings;
    private YoloOnnxDetector _current;
    private ModelCatalogEntry _entry;

    public SwitchableDetector(ModelSettings settings, ModelCatalogEntry entry)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _entry = entry ?? throw new ArgumentNullException(nameof(entry));
        _current = new YoloOnnxDetector(ModelCatalog.ToSettings(settings, entry));
    }

    /// <summary>Model đang chạy (id, tên, mô tả...).</summary>
    public ModelCatalogEntry CurrentEntry
    {
        get
        {
            lock (_gate)
            {
                return _entry;
            }
        }
    }

    /// <summary>Kích thước cạnh vuông mà model hiện tại mong đợi (px).</summary>
    public int InputSize
    {
        get
        {
            lock (_gate)
            {
                return _current.InputSize;
            }
        }
    }

    /// <summary>Định dạng output đã nhận diện của model hiện tại ("yolox" / "yolov8").</summary>
    public string FormatName
    {
        get
        {
            lock (_gate)
            {
                return _current.FormatName;
            }
        }
    }

    /// <summary>Ngưỡng tin cậy tối thiểu; chỉnh được lúc đang chạy từ dashboard.</summary>
    public float ConfidenceThreshold
    {
        get
        {
            lock (_gate)
            {
                return _current.ConfidenceThreshold;
            }
        }
        set
        {
            lock (_gate)
            {
                _current.ConfidenceThreshold = value;
            }
        }
    }

    /// <summary>Ngưỡng IoU cho NMS; chỉnh được lúc đang chạy từ dashboard.</summary>
    public float IouThreshold
    {
        get
        {
            lock (_gate)
            {
                return _current.IouThreshold;
            }
        }
        set
        {
            lock (_gate)
            {
                _current.IouThreshold = value;
            }
        }
    }

    /// <summary>Các box bị lọc ở lần <see cref="Detect"/> gần nhất (để dashboard vẽ màu cam khi cần).</summary>
    public IReadOnlyList<DetectionResult> LastSuppressedDetections
    {
        get
        {
            lock (_gate)
            {
                return _current.LastSuppressedDetections;
            }
        }
    }

    public List<DetectionResult> Detect(Mat frame)
    {
        lock (_gate)
        {
            return _current.Detect(frame);
        }
    }

    /// <summary>
    /// Nạp model mới rồi thay thế model đang chạy. Nạp ngoài khóa để vòng lặp đọc
    /// vẫn chạy với model cũ trong lúc chờ; chỉ khóa lúc hoán đổi.
    /// </summary>
    public async Task<DetectorSwitchResult> SwitchAsync(ModelCatalogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        await _switchLock.WaitAsync().ConfigureAwait(false);
        try
        {
            YoloOnnxDetector candidate;
            try
            {
                var candidateSettings = ModelCatalog.ToSettings(_settings, entry);
                candidate = await Task.Run(() => new YoloOnnxDetector(candidateSettings)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return new DetectorSwitchResult(false, $"Không nạp được model '{entry.Name}': {ex.Message}");
            }

            YoloOnnxDetector old;
            lock (_gate)
            {
                old = _current;
                _current = candidate;
                _entry = entry;
            }

            // Chỉ đóng model cũ sau khi đã hoán đổi xong; lúc này không còn ai dùng nó.
            try
            {
                old.Dispose();
            }
            catch
            {
                // Bỏ qua lỗi khi đóng model cũ.
            }

            return new DetectorSwitchResult(true, null, entry.Name, entry.Id);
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
}
