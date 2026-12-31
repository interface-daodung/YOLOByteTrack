using System.Diagnostics;
using OpenCvSharp;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Detection;

namespace YOLOByteTrack.App.Diagnostics;

/// <summary>Kết quả đo nhanh một thiết bị bằng model hiện tại.</summary>
public sealed record ProbeDeviceResult(
    string RequestedDeviceId,
    string DeviceId,
    string DeviceKind,
    string DeviceName,
    string Provider,
    bool Ok,
    double AvgDetectMs,
    double MinDetectMs,
    double Fps,
    int InputSize,
    string? Error = null);

/// <summary>Kết quả quét thử các mức IntraOpThreads trên CPU.</summary>
public sealed record ProbeThreadResult(int Threads, double AvgDetectMs, double MinDetectMs, double Fps);

/// <summary>Toàn bộ kết quả probe + khuyến nghị cấu hình.</summary>
public sealed record ProbeReport(
    string ModelId,
    string ModelName,
    string ModelPath,
    string Backend,
    int WarmupRuns,
    int MeasuredRuns,
    IReadOnlyList<ProbeDeviceResult> Devices,
    IReadOnlyList<ProbeThreadResult> CpuThreads,
    string? RecommendedDeviceId,
    int? RecommendedIntraOpThreads,
    double? RecommendedAvgDetectMs,
    IReadOnlyList<string> Notes);

/// <summary>
/// Đo thời gian Detect() thực tế của model trên từng thiết bị khả dụng (CPU / VGA / iGPU)
/// vài frame để chọn lại thiết bị + số luồng CPU phù hợp với máy hiện tại.
/// Không can thiệp vào detector đang chạy của app; dùng session tạm rồi giải phóng.
/// </summary>
public static class InferenceProbe
{
    public static ProbeReport Run(
        AppSettings settings,
        ModelCatalogEntry entry,
        IReadOnlyList<ComputeDeviceInfo> devices,
        int runs = 8,
        int warmup = 3,
        bool sweepCpuThreads = true,
        Action<string>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(devices);

        runs = Math.Clamp(runs, 1, 100);
        warmup = Math.Clamp(warmup, 0, 20);

        var baseModelSettings = ModelCatalog.ToSettings(settings.Model, entry);
        var notes = new List<string>();
        var results = new List<ProbeDeviceResult>();
        var threadResults = new List<ProbeThreadResult>();
        int inputSize = baseModelSettings.InputSize;

        using var frame = new Mat(720, 1280, MatType.CV_8UC3, new Scalar(110, 120, 130));

        foreach (var device in devices.Where(d => d.Available))
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke($"Đang đo {device.Label} · {device.Name} ...");

            try
            {
                using var detector = new YoloOnnxDetector(baseModelSettings, settings.Inference, device);
                inputSize = detector.InputSize;

                for (int i = 0; i < warmup; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    detector.Detect(frame);
                }

                var sw = new Stopwatch();
                double totalMs = 0;
                double minMs = double.MaxValue;
                for (int i = 0; i < runs; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    sw.Restart();
                    detector.Detect(frame);
                    sw.Stop();
                    double ms = sw.Elapsed.TotalMilliseconds;
                    totalMs += ms;
                    if (ms < minMs)
                    {
                        minMs = ms;
                    }
                }

                double avg = totalMs / runs;
                results.Add(new ProbeDeviceResult(
                    RequestedDeviceId: device.Id,
                    DeviceId: detector.ActiveDeviceId,
                    DeviceKind: detector.ActiveDeviceKind,
                    DeviceName: detector.ActiveDeviceName,
                    Provider: detector.ActiveProvider,
                    Ok: true,
                    AvgDetectMs: Math.Round(avg, 2),
                    MinDetectMs: Math.Round(minMs, 2),
                    Fps: Math.Round(avg > 0 ? 1000.0 / avg : 0, 1),
                    InputSize: detector.InputSize));
            }
            catch (Exception ex)
            {
                results.Add(new ProbeDeviceResult(
                    RequestedDeviceId: device.Id,
                    DeviceId: device.Id,
                    DeviceKind: device.Kind,
                    DeviceName: device.Name,
                    Provider: "-",
                    Ok: false,
                    AvgDetectMs: 0,
                    MinDetectMs: 0,
                    Fps: 0,
                    InputSize: inputSize,
                    Error: ex.Message));
            }
        }

        // Quét số luồng CPU chỉ có ý nghĩa với ORT CPU (OpenVINO EP tự quản lý luồng).
        var cpuDevice = devices.FirstOrDefault(d => d.Available && d.Kind == ComputeDeviceCatalog.CpuId);
        bool openVino = string.Equals(ComputeDeviceCatalog.BackendName, "OpenVINO", StringComparison.OrdinalIgnoreCase);
        if (sweepCpuThreads && !openVino && cpuDevice is not null)
        {
            int cores = Math.Max(1, Environment.ProcessorCount);
            var baseInference = settings.Inference.Clone();
            baseInference.Device = ComputeDeviceCatalog.CpuId;
            baseInference.OpenVinoDevice = string.Empty;

            var autoEffective = InferenceSettings.Resolve(settings.Model, baseInference, cores);
            var candidates = new List<int> { autoEffective.IntraOpThreads };
            foreach (int candidate in new[]
                     {
                         Math.Max(1, cores - 2),
                         Math.Max(1, (int)Math.Round(cores * 0.75)),
                         Math.Max(1, cores / 2),
                     })
            {
                if (candidate <= cores && !candidates.Contains(candidate))
                {
                    candidates.Add(candidate);
                }
            }

            foreach (int threads in candidates)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Invoke($"Đang thử CPU với {threads}/{cores} luồng ...");

                try
                {
                    var candidateInference = baseInference.Clone();
                    candidateInference.IntraOpThreads = threads;
                    using var detector = new YoloOnnxDetector(baseModelSettings, candidateInference, cpuDevice);

                    for (int i = 0; i < warmup; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        detector.Detect(frame);
                    }

                    var sw = new Stopwatch();
                    double totalMs = 0;
                    double minMs = double.MaxValue;
                    for (int i = 0; i < runs; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        sw.Restart();
                        detector.Detect(frame);
                        sw.Stop();
                        double ms = sw.Elapsed.TotalMilliseconds;
                        totalMs += ms;
                        if (ms < minMs)
                        {
                            minMs = ms;
                        }
                    }

                    double avg = totalMs / runs;
                    threadResults.Add(new ProbeThreadResult(
                        Threads: threads,
                        AvgDetectMs: Math.Round(avg, 2),
                        MinDetectMs: Math.Round(minMs, 2),
                        Fps: Math.Round(avg > 0 ? 1000.0 / avg : 0, 1)));
                }
                catch (Exception ex)
                {
                    notes.Add($"Không đo được CPU {threads} luồng: {ex.Message}");
                }
            }
        }

        var bestDevice = results
            .Where(r => r.Ok)
            .OrderBy(r => r.AvgDetectMs)
            .FirstOrDefault();

        int? recommendedThreads = null;
        double? recommendedAvg = bestDevice?.AvgDetectMs;
        string? recommendedDevice = bestDevice?.RequestedDeviceId;

        if (threadResults.Count > 0)
        {
            var bestThread = threadResults.OrderBy(t => t.AvgDetectMs).First();
            // Đề xuất CPU nếu bản quét luồng tối ưu còn nhanh hơn thiết bị dẫn đầu.
            if (bestDevice is null || bestThread.AvgDetectMs < bestDevice.AvgDetectMs)
            {
                recommendedDevice = ComputeDeviceCatalog.CpuId;
                recommendedThreads = bestThread.Threads;
                recommendedAvg = bestThread.AvgDetectMs;
            }
        }

        if (results.Count == 0)
        {
            notes.Add("Không có thiết bị khả dụng nào để đo.");
        }
        else if (bestDevice is not null)
        {
            notes.Add($"Thiết bị nhanh nhất khi chạy cấu hình hiện tại: {bestDevice.RequestedDeviceId} · {bestDevice.DeviceName} " +
                      $"({bestDevice.Provider}) ≈ {bestDevice.AvgDetectMs:F2} ms/frame ~ {bestDevice.Fps:F1} FPS.");
        }

        if (recommendedDevice == ComputeDeviceCatalog.CpuId && recommendedThreads is int bestThreads)
        {
            notes.Add($"Kết hợp nhanh nhất: CPU với {bestThreads}/{Environment.ProcessorCount} luồng ≈ {recommendedAvg:F2} ms/frame.");
        }

        return new ProbeReport(
            ModelId: entry.Id,
            ModelName: entry.Name,
            ModelPath: baseModelSettings.OnnxPath,
            Backend: ComputeDeviceCatalog.BackendName,
            WarmupRuns: warmup,
            MeasuredRuns: runs,
            Devices: results,
            CpuThreads: threadResults,
            RecommendedDeviceId: recommendedDevice,
            RecommendedIntraOpThreads: recommendedThreads,
            RecommendedAvgDetectMs: recommendedAvg is null ? null : Math.Round(recommendedAvg.Value, 2),
            Notes: notes);
    }
}
