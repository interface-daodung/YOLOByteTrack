namespace YOLOByteTrack.App.Configuration;

/// <summary>
/// Cấu hình cho phần chạy suy luận ONNX (thiết bị, số luồng CPU, tối ưu đồ thị).
/// Nằm riêng trong mục <c>"Inference"</c> của appsettings.json để dễ chỉnh mà không
/// phải sửa cấu hình model. Có thể ghi đè bằng biến môi trường, ví dụ:
/// <c>Inference__Device=igpu</c>, <c>Inference__IntraOpThreads=12</c>.
/// </summary>
public sealed class InferenceSettings
{
    /// <summary>
    /// Thiết bị suy luận: "cpu", "vga", "igpu", "auto" hoặc rỗng để tương thích ngược
    /// (khi đó dùng Model:Device / Model:UseGpu / Model:OpenVinoDevice cũ nếu có).
    /// "auto" ưu tiên VGA rời, sau đó iGPU, cuối cùng là CPU.
    /// </summary>
    public string Device { get; set; } = string.Empty;

    /// <summary>
    /// Thiết bị cho OpenVINO Execution Provider: "CPU", "GPU", "AUTO", ... (rỗng = tự suy ra
    /// từ <see cref="Device"/>). Chỉ áp dụng khi build với -p:OnnxBackend=OpenVINO.
    /// </summary>
    public string OpenVinoDevice { get; set; } = string.Empty;

    /// <summary>
    /// Số luồng nội bộ của ONNX Runtime CPU. 0 = tự động theo số luồng logic của máy.
    /// </summary>
    public int IntraOpThreads { get; set; } = 0;

    /// <summary>Số luồng chạy song song giữa các node (mặc định 1 là tốt nhất cho model tuần tự).</summary>
    public int InterOpThreads { get; set; } = 1;

    /// <summary>Bật CPU memory arena của ONNX Runtime (giảm cấp phát khi inference).</summary>
    public bool EnableCpuMemArena { get; set; } = true;

    /// <summary>Bật memory pattern optimization của ONNX Runtime.</summary>
    public bool EnableMemoryPattern { get; set; } = true;

    /// <summary>Mức tối ưu đồ thị ONNX Runtime: "disable", "basic", "extended" hoặc "all".</summary>
    public string GraphOptimization { get; set; } = "all";

    public InferenceSettings Clone() => new()
    {
        Device = Device,
        OpenVinoDevice = OpenVinoDevice,
        IntraOpThreads = IntraOpThreads,
        InterOpThreads = InterOpThreads,
        EnableCpuMemArena = EnableCpuMemArena,
        EnableMemoryPattern = EnableMemoryPattern,
        GraphOptimization = GraphOptimization,
    };

    /// <summary>
    /// Gộp cấu hình mới (Inference) và các trường cũ trong Model (UseGpu/Device/OpenVinoDevice)
    /// thành một bộ giá trị hiệu lực duy nhất, đã chuẩn hoá.
    /// </summary>
    public static EffectiveInferenceSettings Resolve(
        ModelSettings? model,
        InferenceSettings? inference,
        int? logicalCores = null)
    {
        int cores = Math.Max(1, logicalCores ?? Environment.ProcessorCount);
        int autoThreads = ComputeOptimalCpuThreads(cores);

        // Ưu tiên mục Inference; nếu để trống thì lùi về trường cũ trong Model.
        string configuredDevice = (inference?.Device ?? string.Empty).Trim();
        string legacyDevice = (model?.Device ?? string.Empty).Trim();
        string device = string.IsNullOrEmpty(configuredDevice) ? legacyDevice : configuredDevice;
        if (string.IsNullOrEmpty(device) && model?.UseGpu == true)
        {
            // Tương thích Model:UseGpu=true cũ: chọn GPU nếu có, không thì CPU.
            device = "auto";
        }

        device = ComputeDeviceCatalog.NormalizeDeviceId(device);

        string openVinoDevice = (inference?.OpenVinoDevice ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(openVinoDevice))
        {
            openVinoDevice = (model?.OpenVinoDevice ?? string.Empty).Trim();
        }

        int intra = inference?.IntraOpThreads ?? 0;
        int inter = inference?.InterOpThreads ?? 1;
        string graph = (inference?.GraphOptimization ?? "all").Trim().ToLowerInvariant();
        if (graph is not ("disable" or "basic" or "extended" or "all"))
        {
            graph = "all";
        }

        return new EffectiveInferenceSettings(
            Device: device,
            OpenVinoDevice: openVinoDevice,
            ConfiguredIntraOpThreads: Math.Max(0, intra),
            IntraOpThreads: intra > 0 ? Math.Min(intra, cores) : autoThreads,
            AutoIntraOpThreads: autoThreads,
            InterOpThreads: Math.Max(1, inter),
            EnableCpuMemArena: inference?.EnableCpuMemArena ?? true,
            EnableMemoryPattern: inference?.EnableMemoryPattern ?? true,
            GraphOptimization: graph,
            LogicalCores: cores);
    }

    /// <summary>
    /// Số luồng nội bộ mặc định cho ORT CPU: chừa lại ~1/3 luồng HyperThreading để tránh tranh chấp
    /// với luồng decode video, render MJPEG và Kestrel (đo thực tế trên i5-12400F: 8T nhanh hơn 12T ~20%).
    /// </summary>
    public static int ComputeOptimalCpuThreads(int? logicalCores = null)
    {
        int cores = Math.Max(1, logicalCores ?? Environment.ProcessorCount);
        if (cores <= 4)
        {
            return cores;
        }

        return Math.Clamp((int)Math.Round(cores * 0.67), 2, Math.Max(2, cores - 1));
    }
}

/// <summary>Bộ thông số suy luận đã chuẩn hoá, dùng chung cho detector và báo cáo chẩn đoán.</summary>
public sealed record EffectiveInferenceSettings(
    string Device,
    string OpenVinoDevice,
    int ConfiguredIntraOpThreads,
    int IntraOpThreads,
    int AutoIntraOpThreads,
    int InterOpThreads,
    bool EnableCpuMemArena,
    bool EnableMemoryPattern,
    string GraphOptimization,
    int LogicalCores)
{
    /// <summary>True khi số luồng đang lấy tự động (không cấu hình Inference:IntraOpThreads).</summary>
    public bool UsesAutoThreads => ConfiguredIntraOpThreads <= 0;

    /// <summary>Nguồn của số luồng: "auto" hoặc "config".</summary>
    public string ThreadSource => UsesAutoThreads ? "auto" : "config";
}
