using OpenCvSharp;
using YOLOByteTrack.App.Configuration;

namespace YOLOByteTrack.App.Detection;

/// <summary>Kết quả đổi model ONNX từ dashboard.</summary>
public sealed record DetectorSwitchResult(bool Ok, string? Error = null, string? ModelName = null, string? ModelId = null);

/// <summary>Kết quả đổi thiết bị suy luận (CPU / VGA / iGPU) từ dashboard.</summary>
public sealed record DeviceSwitchResult(
    bool Ok,
    string? Error = null,
    string? DeviceId = null,
    string? DeviceKind = null,
    string? DeviceName = null,
    string? Provider = null,
    bool FellBackToCpu = false);

/// <summary>
/// Bọc detector hiện tại và cho phép đổi model ONNX hoặc thiết bị suy luận (CPU / VGA / iGPU)
/// ngay lúc đang chạy (chọn từ dashboard). Model/session mới được nạp thử trước; chỉ khi nạp
/// thành công mới hoán đổi, nếu lỗi thì session cũ tiếp tục chạy bình thường.
/// </summary>
public sealed class SwitchableDetector : IDisposable
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _switchLock = new(1, 1);
    private readonly ModelSettings _settings;
    private readonly InferenceSettings _inference;
    private YoloOnnxDetector _current;
    private ModelCatalogEntry _entry;
    private ComputeDeviceInfo? _device;

    public SwitchableDetector(
        ModelSettings settings,
        ModelCatalogEntry entry,
        ComputeDeviceInfo? device = null,
        InferenceSettings? inference = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _inference = inference ?? new InferenceSettings();
        _entry = entry ?? throw new ArgumentNullException(nameof(entry));
        _device = device;
        _current = new YoloOnnxDetector(ModelCatalog.ToSettings(settings, entry), _inference, device);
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

    /// <summary>Id thiết bị thực tế đang chạy (vd "cpu", "vga", "igpu").</summary>
    public string ActiveDeviceId
    {
        get
        {
            lock (_gate)
            {
                return _current.ActiveDeviceId;
            }
        }
    }

    /// <summary>Loại thiết bị thực tế đang chạy ("cpu", "vga", "igpu").</summary>
    public string ActiveDeviceKind
    {
        get
        {
            lock (_gate)
            {
                return _current.ActiveDeviceKind;
            }
        }
    }

    /// <summary>Tên phần cứng thực tế đang chạy.</summary>
    public string ActiveDeviceName
    {
        get
        {
            lock (_gate)
            {
                return _current.ActiveDeviceName;
            }
        }
    }

    /// <summary>Execution Provider thực tế đang chạy.</summary>
    public string ActiveProvider
    {
        get
        {
            lock (_gate)
            {
                return _current.ActiveProvider;
            }
        }
    }

    /// <summary>Thông số suy luận đã chuẩn hoá đang áp dụng.</summary>
    public EffectiveInferenceSettings EffectiveInference
    {
        get
        {
            lock (_gate)
            {
                return _current.EffectiveInference;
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
    /// Nạp model mới trên thiết bị hiện tại rồi thay thế model đang chạy.
    /// </summary>
    public async Task<DetectorSwitchResult> SwitchAsync(ModelCatalogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        await _switchLock.WaitAsync().ConfigureAwait(false);
        try
        {
            ComputeDeviceInfo? activeDevice;
            lock (_gate)
            {
                activeDevice = _device;
            }

            YoloOnnxDetector candidate;
            try
            {
                var candidateSettings = ModelCatalog.ToSettings(_settings, entry);
                candidate = await Task.Run(() => new YoloOnnxDetector(candidateSettings, _inference, activeDevice)).ConfigureAwait(false);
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

    /// <summary>
    /// Nạp lại model hiện tại trên thiết bị mới (CPU / VGA / iGPU) và hoán đổi mượt mà.
    /// </summary>
    public async Task<DeviceSwitchResult> SwitchDeviceAsync(ComputeDeviceInfo targetDevice)
    {
        ArgumentNullException.ThrowIfNull(targetDevice);

        if (!targetDevice.Available)
        {
            return new DeviceSwitchResult(false,
                string.IsNullOrWhiteSpace(targetDevice.UnavailableReason)
                    ? $"Thiết bị '{targetDevice.Label}' không khả dụng trên máy này."
                    : targetDevice.UnavailableReason);
        }

        await _switchLock.WaitAsync().ConfigureAwait(false);
        try
        {
            ModelCatalogEntry currentEntry;
            lock (_gate)
            {
                currentEntry = _entry;
            }

            YoloOnnxDetector candidate;
            try
            {
                var candidateSettings = ModelCatalog.ToSettings(_settings, currentEntry);
                candidate = await Task.Run(() => new YoloOnnxDetector(candidateSettings, _inference, targetDevice)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return new DeviceSwitchResult(false, $"Không khởi tạo được '{targetDevice.Label} · {targetDevice.Name}': {ex.Message}");
            }

            bool fellBack = !string.Equals(candidate.ActiveDeviceId, targetDevice.Id, StringComparison.OrdinalIgnoreCase);

            YoloOnnxDetector old;
            lock (_gate)
            {
                old = _current;
                _current = candidate;
                _device = fellBack ? null : targetDevice;
            }

            try
            {
                old.Dispose();
            }
            catch
            {
                // Bỏ qua lỗi khi đóng session cũ.
            }

            return new DeviceSwitchResult(
                Ok: true,
                Error: fellBack
                    ? $"Không chạy được trên {targetDevice.Label} ({targetDevice.Name}), đã tự động chuyển về {candidate.ActiveProvider}."
                    : null,
                DeviceId: candidate.ActiveDeviceId,
                DeviceKind: candidate.ActiveDeviceKind,
                DeviceName: candidate.ActiveDeviceName,
                Provider: candidate.ActiveProvider,
                FellBackToCpu: fellBack);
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
