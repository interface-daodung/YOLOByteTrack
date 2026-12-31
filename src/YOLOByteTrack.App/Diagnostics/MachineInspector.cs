using System.Runtime.InteropServices;
using YOLOByteTrack.App.Configuration;

namespace YOLOByteTrack.App.Diagnostics;

/// <summary>Báo cáo trạng thái máy + cấu hình suy luận đang áp dụng.</summary>
public sealed record MachineReport(
    string Os,
    string CpuName,
    int LogicalCores,
    long TotalMemoryBytes,
    string Backend,
    IReadOnlyList<ComputeDeviceInfo> Devices,
    EffectiveInferenceSettings Inference,
    string? ActiveDeviceId,
    string? ActiveProvider,
    IReadOnlyList<string> Recommendations);

/// <summary>
/// Dò trạng thái phần cứng hiện tại (CPU, RAM, GPU, backend) và đối chiếu với cấu hình
/// suy luận trong appsettings.json để đưa ra gợi ý tối ưu.
/// </summary>
public static class MachineInspector
{
    public static MachineReport Inspect(
        AppSettings settings,
        IReadOnlyList<ComputeDeviceInfo>? devices = null,
        string? activeDeviceId = null,
        string? activeProvider = null,
        int? logicalCores = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        int cores = Math.Max(1, logicalCores ?? Environment.ProcessorCount);
        var effective = InferenceSettings.Resolve(settings.Model, settings.Inference, cores);
        var deviceList = devices ?? ComputeDeviceCatalog.DetectDevices();
        string cpuName = ComputeDeviceCatalog.GetCpuName();

        return new MachineReport(
            Os: RuntimeInformation.OSDescription,
            CpuName: cpuName,
            LogicalCores: cores,
            TotalMemoryBytes: GetTotalPhysicalMemoryBytes(),
            Backend: ComputeDeviceCatalog.BackendName,
            Devices: deviceList,
            Inference: effective,
            ActiveDeviceId: activeDeviceId,
            ActiveProvider: activeProvider,
            Recommendations: BuildRecommendations(effective, deviceList, cores));
    }

    private static IReadOnlyList<string> BuildRecommendations(
        EffectiveInferenceSettings effective,
        IReadOnlyList<ComputeDeviceInfo> devices,
        int logicalCores)
    {
        var tips = new List<string>();
        var availableGpus = devices
            .Where(d => d.Available && d.Kind is ComputeDeviceCatalog.VgaId or ComputeDeviceCatalog.IgpuId)
            .ToList();

        string configuredDevice = string.IsNullOrWhiteSpace(effective.Device) ? ComputeDeviceCatalog.CpuId : effective.Device;

        if (availableGpus.Count > 0 && configuredDevice == ComputeDeviceCatalog.CpuId)
        {
            var gpuNames = string.Join(", ", availableGpus.Select(g => $"{g.Label} ({g.Name})"));
            tips.Add($"Máy có GPU khả dụng: {gpuNames}. Cấu hình đang ép chạy CPU; " +
                     "hãy chạy `--probe` để so sánh tốc độ thực tế trước khi đổi Inference:Device sang igpu/vga/auto.");
        }

        if (availableGpus.Count == 0)
        {
            tips.Add("Không phát hiện GPU rời/iGPU khả dụng — giữ Inference:Device = cpu.");
        }

        if (string.Equals(ComputeDeviceCatalog.BackendName, "OpenVINO", StringComparison.OrdinalIgnoreCase))
        {
            tips.Add("Backend OpenVINO: nên đặt Inference:Device thành cpu, igpu (hoặc auto); " +
                     "tránh đặt OpenVinoDevice = AUTO vì trên nhiều máy AUTO chậm hơn CPU/GPU riêng.");
        }
        else if (string.Equals(ComputeDeviceCatalog.BackendName, "DirectML", StringComparison.OrdinalIgnoreCase))
        {
            tips.Add("Backend DirectML: model nhỏ (Nano/Tiny) thường nhanh nhất trên CPU; " +
                     "GPU (VGA/iGPU) có lợi hơn với model nặng hoặc chạy song song nhiều camera.");
        }

        if (effective.UsesAutoThreads)
        {
            tips.Add($"IntraOpThreads đang tự động = {effective.IntraOpThreads}/{logicalCores} luồng " +
                     "(chừa ~1/3 luồng cho decode video / render MJPEG). Chạy `--probe` để kiểm tra lại theo CPU hiện tại.");
        }
        else
        {
            if (effective.ConfiguredIntraOpThreads > logicalCores)
            {
                tips.Add($"Inference:IntraOpThreads = {effective.ConfiguredIntraOpThreads} vượt quá {logicalCores} luồng logic — " +
                         $"đã bị giới hạn về {effective.IntraOpThreads}.");
            }
            else if (effective.ConfiguredIntraOpThreads == logicalCores && logicalCores > 4)
            {
                tips.Add($"Đang dùng toàn bộ {logicalCores} luồng cho inference; nếu chạy dashboard/2 camera, " +
                         "thường để trống (auto) hoặc ~2/3 số luồng sẽ ổn định FPS hơn.");
            }
            else
            {
                tips.Add($"Inference:IntraOpThreads đang đặt thủ công = {effective.IntraOpThreads}/{logicalCores} luồng. " +
                         "Chạy `--probe` để so sánh với mức tự động.");
            }
        }

        return tips;
    }

    private static long GetTotalPhysicalMemoryBytes()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
                if (GlobalMemoryStatusEx(ref status))
                {
                    return (long)status.ullTotalPhys;
                }
            }
            catch
            {
                // Bỏ qua, dùng ước lượng từ GC bên dưới.
            }
        }

        try
        {
            return GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        }
        catch
        {
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);
}
