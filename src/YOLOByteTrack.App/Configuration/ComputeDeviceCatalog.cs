using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace YOLOByteTrack.App.Configuration;

/// <summary>Thông tin phần cứng DXGI thô trước khi phân loại thành VGA hoặc iGPU.</summary>
public sealed record GpuAdapterInfo(
    int AdapterIndex,
    string Name,
    uint VendorId,
    uint DeviceId,
    long DedicatedVideoMemoryBytes,
    long SharedSystemMemoryBytes,
    long AdapterLuid,
    bool IsSoftware);

/// <summary>
/// Một thiết bị tính toán (CPU, VGA rời hoặc iGPU tích hợp) hiển thị trên bảng điều khiển.
/// </summary>
public sealed record ComputeDeviceInfo(
    string Id,
    string Kind,
    string Label,
    string Name,
    bool Available,
    int AdapterIndex = -1,
    string Vendor = "",
    long DedicatedMemoryMb = 0,
    long SharedMemoryMb = 0,
    string Detail = "",
    string UnavailableReason = "");

/// <summary>
/// Tự động phát hiện CPU, VGA rời (dGPU: NVIDIA / AMD / Intel Arc) và iGPU tích hợp
/// (Intel UHD / Iris Xe / AMD Radeon Graphics) thông qua Windows DXGI.
/// Index của DXGI adapter khớp trực tiếp với <c>deviceId</c> của DirectML Execution Provider.
/// </summary>
public static class ComputeDeviceCatalog
{
    public const string CpuId = "cpu";
    public const string VgaId = "vga";
    public const string IgpuId = "igpu";

    public const uint VendorIntel = 0x8086;
    public const uint VendorNvidia = 0x10DE;
    public const uint VendorAmd = 0x1002;
    public const uint VendorMicrosoft = 0x1414;

    private const uint DxgiAdapterFlagSoftware = 2;
    private const long DiscreteVramThresholdBytes = 1024L * 1024L * 1024L; // 1 GiB

    public static string BackendName =>
#if ONNXRUNTIME_DIRECTML
        "DirectML";
#elif ONNXRUNTIME_OPENVINO
        "OpenVINO";
#else
        "CPU";
#endif

    public static string GetCpuName()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var value = Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                    "ProcessorNameString",
                    null) as string;
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value.Trim();
                }
            }
            catch
            {
                // Bỏ qua nếu không đọc được Registry.
            }
        }

        return $"{Environment.ProcessorCount} logical cores";
    }

    /// <summary>Liệt kê toàn bộ adapter DXGI (đã tự động lọc lỗi/trùng lặp khi dùng BuildCatalog).</summary>
    public static IReadOnlyList<GpuAdapterInfo> EnumerateDxgiAdapters()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var result = new List<GpuAdapterInfo>();
        try
        {
            var factoryIid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
            if (CreateDXGIFactory1(ref factoryIid, out IntPtr factory) != 0 || factory == IntPtr.Zero)
            {
                return result;
            }

            try
            {
                IntPtr factoryVtbl = Marshal.ReadIntPtr(factory);
                var enumAdapters1 = Marshal.GetDelegateForFunctionPointer<EnumAdapters1Delegate>(
                    Marshal.ReadIntPtr(factoryVtbl, 12 * IntPtr.Size));

                for (uint i = 0; i < 32; i++)
                {
                    int hr = enumAdapters1(factory, i, out IntPtr adapter);
                    if (hr != 0 || adapter == IntPtr.Zero)
                    {
                        break;
                    }

                    try
                    {
                        IntPtr adapterVtbl = Marshal.ReadIntPtr(adapter);
                        var getDesc1 = Marshal.GetDelegateForFunctionPointer<GetDesc1Delegate>(
                            Marshal.ReadIntPtr(adapterVtbl, 10 * IntPtr.Size));

                        if (getDesc1(adapter, out var desc) == 0)
                        {
                            result.Add(new GpuAdapterInfo(
                                AdapterIndex: (int)i,
                                Name: (desc.Description ?? string.Empty).Trim(),
                                VendorId: desc.VendorId,
                                DeviceId: desc.DeviceId,
                                DedicatedVideoMemoryBytes: unchecked((long)desc.DedicatedVideoMemory),
                                SharedSystemMemoryBytes: unchecked((long)desc.SharedSystemMemory),
                                AdapterLuid: desc.AdapterLuid,
                                IsSoftware: (desc.Flags & DxgiAdapterFlagSoftware) != 0
                                    || desc.VendorId == VendorMicrosoft));
                        }
                    }
                    finally
                    {
                        Marshal.Release(adapter);
                    }
                }
            }
            finally
            {
                Marshal.Release(factory);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[WARN] Không thể dò adapter GPU qua DXGI: {ex.Message}");
        }

        return result;
    }

    public static IReadOnlyList<ComputeDeviceInfo> DetectDevices()
    {
        var cpuName = GetCpuName();
        var adapters = EnumerateDxgiAdapters();
        return BuildCatalog(cpuName, Environment.ProcessorCount, adapters, BackendName);
    }

    /// <summary>
    /// Chuẩn hóa danh sách thiết bị CPU / VGA / iGPU từ kết quả dò DXGI.
    /// Tách riêng thành hàm thuần để dễ viết unit test cho nhiều cấu hình máy khác nhau.
    /// </summary>
    public static IReadOnlyList<ComputeDeviceInfo> BuildCatalog(
        string cpuName,
        int logicalCores,
        IEnumerable<GpuAdapterInfo> rawAdapters,
        string backendName = "DirectML")
    {
        var devices = new List<ComputeDeviceInfo>
        {
            new(
                Id: CpuId,
                Kind: CpuId,
                Label: "CPU",
                Name: string.IsNullOrWhiteSpace(cpuName) ? "CPU" : cpuName.Trim(),
                Available: true,
                AdapterIndex: -1,
                Vendor: DetectCpuVendor(cpuName),
                Detail: $"{Math.Max(1, logicalCores)} luồng · {(string.Equals(backendName, "OpenVINO", StringComparison.OrdinalIgnoreCase) ? "OpenVINO CPU" : "ORT CPU")}")
        };

        var uniqueHardware = DeduplicateHardwareAdapters(rawAdapters);
        var dgpuList = new List<GpuAdapterInfo>();
        var igpuList = new List<GpuAdapterInfo>();

        foreach (var adapter in uniqueHardware)
        {
            if (IsDiscreteGpu(adapter))
            {
                dgpuList.Add(adapter);
            }
            else
            {
                igpuList.Add(adapter);
            }
        }

        bool isOpenVino = string.Equals(backendName, "OpenVINO", StringComparison.OrdinalIgnoreCase);

        if (dgpuList.Count > 0)
        {
            for (int i = 0; i < dgpuList.Count; i++)
            {
                var a = dgpuList[i];
                var id = i == 0 ? VgaId : $"{VgaId}:{i}";
                var label = dgpuList.Count == 1 ? "VGA" : $"VGA {i + 1}";
                var vramMb = a.DedicatedVideoMemoryBytes / (1024 * 1024);
                var sharedMb = a.SharedSystemMemoryBytes / (1024 * 1024);
                bool supportedByBackend = !isOpenVino || a.VendorId == VendorIntel;
                string unavailableReason = supportedByBackend
                    ? string.Empty
                    : "Bản build OpenVINO chỉ hỗ trợ GPU Intel; hãy dùng bản build DirectML để chạy VGA NVIDIA/AMD.";

                devices.Add(new ComputeDeviceInfo(
                    Id: id,
                    Kind: VgaId,
                    Label: label,
                    Name: a.Name,
                    Available: supportedByBackend,
                    AdapterIndex: a.AdapterIndex,
                    Vendor: VendorName(a.VendorId),
                    DedicatedMemoryMb: vramMb,
                    SharedMemoryMb: sharedMb,
                    Detail: $"{FormatMemory(vramMb)} VRAM · DXGI #{a.AdapterIndex} · {(isOpenVino ? "OpenVINO GPU" : "DirectML")}",
                    UnavailableReason: unavailableReason));
            }
        }
        else
        {
            devices.Add(new ComputeDeviceInfo(
                Id: VgaId,
                Kind: VgaId,
                Label: "VGA",
                Name: "Không phát hiện VGA rời",
                Available: false,
                UnavailableReason: "Không tìm thấy card đồ họa rời (NVIDIA / AMD / Intel Arc) trên máy này."));
        }

        if (igpuList.Count > 0)
        {
            for (int i = 0; i < igpuList.Count; i++)
            {
                var a = igpuList[i];
                var id = i == 0 ? IgpuId : $"{IgpuId}:{i}";
                var label = igpuList.Count == 1 ? "iGPU" : $"iGPU {i + 1}";
                var vramMb = a.DedicatedVideoMemoryBytes / (1024 * 1024);
                var sharedMb = a.SharedSystemMemoryBytes / (1024 * 1024);
                bool supportedByBackend = !isOpenVino || a.VendorId == VendorIntel;
                string unavailableReason = supportedByBackend
                    ? string.Empty
                    : "Bản build OpenVINO chỉ hỗ trợ iGPU Intel; hãy dùng bản build DirectML để chạy iGPU AMD.";

                var memDetail = sharedMb > 0 ? $"Shared {FormatMemory(sharedMb)}" : FormatMemory(vramMb);
                devices.Add(new ComputeDeviceInfo(
                    Id: id,
                    Kind: IgpuId,
                    Label: label,
                    Name: a.Name,
                    Available: supportedByBackend,
                    AdapterIndex: a.AdapterIndex,
                    Vendor: VendorName(a.VendorId),
                    DedicatedMemoryMb: vramMb,
                    SharedMemoryMb: sharedMb,
                    Detail: $"{memDetail} · DXGI #{a.AdapterIndex} · {(isOpenVino ? "OpenVINO GPU" : "DirectML")}",
                    UnavailableReason: unavailableReason));
            }
        }
        else
        {
            devices.Add(new ComputeDeviceInfo(
                Id: IgpuId,
                Kind: IgpuId,
                Label: "iGPU",
                Name: "Không phát hiện iGPU",
                Available: false,
                UnavailableReason: "Máy không có GPU tích hợp (ví dụ CPU Intel dòng -F) hoặc iGPU đã bị tắt trong BIOS."));
        }

        return devices;
    }

    public static IReadOnlyList<GpuAdapterInfo> DeduplicateHardwareAdapters(IEnumerable<GpuAdapterInfo> rawAdapters)
    {
        var seenLuid = new HashSet<long>();
        var seenSignature = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<GpuAdapterInfo>();

        foreach (var a in rawAdapters.OrderBy(x => x.AdapterIndex))
        {
            if (a.IsSoftware || string.IsNullOrWhiteSpace(a.Name))
            {
                continue;
            }

            if (a.Name.Contains("Basic Render", StringComparison.OrdinalIgnoreCase)
                || a.Name.Contains("Remote Display", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (a.AdapterLuid != 0 && !seenLuid.Add(a.AdapterLuid))
            {
                continue;
            }

            // Một số phiên Remote Desktop / Display mirror tạo hai entry cùng GPU khác LUID:
            // khử trùng lặp theo (VendorId, DeviceId, Name, DedicatedVRAM) và giữ index DXGI nhỏ nhất.
            var sig = $"{a.VendorId:X4}:{a.DeviceId:X4}:{a.Name.Trim()}:{a.DedicatedVideoMemoryBytes}";
            if (!seenSignature.Add(sig))
            {
                continue;
            }

            result.Add(a);
        }

        return result;
    }

    public static bool IsDiscreteGpu(GpuAdapterInfo adapter)
    {
        var name = adapter.Name ?? string.Empty;

        // NVIDIA GeForce / RTX / GTX / Quadro / Tesla / TITAN hầu như luôn là VGA rời.
        if (adapter.VendorId == VendorNvidia)
        {
            return true;
        }

        // Intel Arc là VGA rời; Intel UHD / Iris / HD Graphics là iGPU.
        if (adapter.VendorId == VendorIntel)
        {
            if (name.Contains("Arc", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return adapter.DedicatedVideoMemoryBytes >= DiscreteVramThresholdBytes;
        }

        // AMD: Radeon RX / Pro / Fury / VII / Wxxxx hoặc VRAM riêng >= 1 GiB -> VGA rời.
        if (adapter.VendorId == VendorAmd)
        {
            if (adapter.DedicatedVideoMemoryBytes >= DiscreteVramThresholdBytes)
            {
                return true;
            }

            if (name.Contains("RX ", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Radeon Pro", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Radeon VII", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Fury", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        return adapter.DedicatedVideoMemoryBytes >= DiscreteVramThresholdBytes;
    }

    public static ComputeDeviceInfo ResolveInitial(
        IReadOnlyList<ComputeDeviceInfo> devices,
        string? storedId,
        ModelSettings settings) =>
        ResolveInitial(devices, storedId, settings, null);

    public static ComputeDeviceInfo ResolveInitial(
        IReadOnlyList<ComputeDeviceInfo> devices,
        string? storedId,
        ModelSettings settings,
        InferenceSettings? inference)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(settings);

        var cpu = devices.FirstOrDefault(d => d.Id.Equals(CpuId, StringComparison.OrdinalIgnoreCase))
            ?? new ComputeDeviceInfo(CpuId, CpuId, "CPU", "CPU", true);

        // 1. Ưu tiên lựa chọn người dùng đã đổi từ dashboard.
        var storedMatch = FindAvailable(devices, storedId);
        if (storedMatch is not null)
        {
            return storedMatch;
        }

        // 2. Sau đó xét cấu hình Inference:Device (hoặc Model:Device cũ).
        var effective = InferenceSettings.Resolve(settings, inference);
        var configured = NormalizeDeviceId(effective.Device);
        if (!string.IsNullOrEmpty(configured))
        {
            if (configured == "auto")
            {
                return devices.FirstOrDefault(d => d.Kind == VgaId && d.Available)
                    ?? devices.FirstOrDefault(d => d.Kind == IgpuId && d.Available)
                    ?? cpu;
            }

            var cfgMatch = FindAvailable(devices, configured);
            if (cfgMatch is not null)
            {
                return cfgMatch;
            }
        }

        // 3. Tương thích ngược với OpenVinoDevice=GPU (UseGpu đã được gộp thành "auto" ở trên).
        if (string.Equals(effective.OpenVinoDevice, "GPU", StringComparison.OrdinalIgnoreCase))
        {
            return devices.FirstOrDefault(d => d.Kind == IgpuId && d.Available)
                ?? devices.FirstOrDefault(d => d.Kind == VgaId && d.Available)
                ?? cpu;
        }

        return cpu;
    }

    public static string NormalizeDeviceId(string? id)
    {
        var raw = (id ?? string.Empty).Trim().ToLowerInvariant();
        return raw switch
        {
            "gpu" or "dgpu" or "discrete" => VgaId,
            "integrated" or "intel-gpu" => IgpuId,
            _ => raw,
        };
    }

    private static ComputeDeviceInfo? FindAvailable(IReadOnlyList<ComputeDeviceInfo> devices, string? id)
    {
        var normalized = NormalizeDeviceId(id);
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        return devices.FirstOrDefault(d =>
            d.Available && string.Equals(d.Id, normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static string VendorName(uint vendorId) => vendorId switch
    {
        VendorNvidia => "NVIDIA",
        VendorIntel => "Intel",
        VendorAmd => "AMD",
        VendorMicrosoft => "Microsoft",
        _ => $"0x{vendorId:X4}",
    };

    private static string DetectCpuVendor(string? cpuName)
    {
        if (string.IsNullOrWhiteSpace(cpuName)) return string.Empty;
        if (cpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return "Intel";
        if (cpuName.Contains("AMD", StringComparison.OrdinalIgnoreCase) || cpuName.Contains("Ryzen", StringComparison.OrdinalIgnoreCase)) return "AMD";
        return string.Empty;
    }

    private static string FormatMemory(long mb)
    {
        if (mb >= 1024)
        {
            return $"{mb / 1024.0:F1} GB";
        }

        return mb > 0 ? $"{mb} MB" : "0 MB";
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DxgiAdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1Delegate(IntPtr factory, uint index, out IntPtr ppAdapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1Delegate(IntPtr adapter, out DxgiAdapterDesc1 pDesc);
}
