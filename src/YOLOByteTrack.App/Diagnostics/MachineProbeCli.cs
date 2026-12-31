using System.Text.Json;
using YOLOByteTrack.App.Configuration;

namespace YOLOByteTrack.App.Diagnostics;

/// <summary>In trạng thái máy (--machine) hoặc chạy đo nhanh các thiết bị (--probe) ra console.</summary>
public static class MachineProbeCli
{
    public static int Run(
        AppSettings settings,
        IReadOnlyList<ModelCatalogEntry> catalog,
        IReadOnlyList<ComputeDeviceInfo> devices,
        string? modelArg,
        bool benchmark,
        int runs,
        bool json,
        TextWriter? output = null)
    {
        output ??= Console.Out;
        var entry = ResolveEntry(settings, catalog, modelArg, out string? error);
        if (entry is null)
        {
            Console.Error.WriteLine($"[ERROR] {error}");
            return 1;
        }

        var report = MachineInspector.Inspect(settings, devices);

        if (!benchmark)
        {
            if (json)
            {
                output.WriteLine(JsonSerializer.Serialize(report, JsonOptions));
            }
            else
            {
                PrintMachineReport(output, report);
            }

            return 0;
        }

        output.WriteLine($"[PROBE] Model: {entry.Name} ({entry.Path}) · backend {ComputeDeviceCatalog.BackendName}");
        var probe = InferenceProbe.Run(
            settings,
            entry,
            devices,
            runs: runs,
            progress: msg => output.WriteLine($"[PROBE] {msg}"));

        if (json)
        {
            output.WriteLine(JsonSerializer.Serialize(new { machine = report, probe }, JsonOptions));
            return 0;
        }

        PrintMachineReport(output, report);
        output.WriteLine();
        output.WriteLine("== Kết quả đo nhanh (Detect) ==");
        foreach (var r in probe.Devices)
        {
            if (r.Ok)
            {
                output.WriteLine(
                    $"  {r.RequestedDeviceId,-5} {r.DeviceName} | {r.Provider} | " +
                    $"tb {r.AvgDetectMs,6:F2} ms | nhanh nhất {r.MinDetectMs,6:F2} ms | ~{r.Fps,5:F1} FPS | input {r.InputSize}px");
            }
            else
            {
                output.WriteLine($"  {r.RequestedDeviceId,-5} {r.DeviceName} | LỖI: {r.Error}");
            }
        }

        if (probe.CpuThreads.Count > 0)
        {
            output.WriteLine("== Quét IntraOpThreads (CPU) ==");
            foreach (var t in probe.CpuThreads)
            {
                output.WriteLine($"  {t.Threads,2} luồng | tb {t.AvgDetectMs,6:F2} ms | ~{t.Fps,5:F1} FPS");
            }
        }

        foreach (var note in probe.Notes)
        {
            output.WriteLine($"[PROBE] {note}");
        }

        output.WriteLine();
        output.WriteLine("== Gợi ý cấu hình (appsettings.json → mục Inference) ==");
        output.WriteLine($"  \"Device\": \"{probe.RecommendedDeviceId ?? "cpu"}\",");
        if (probe.RecommendedIntraOpThreads is int threads)
        {
            output.WriteLine($"  \"IntraOpThreads\": {threads},");
        }

        if (probe.RecommendedAvgDetectMs is double avg)
        {
            output.WriteLine($"  → dự kiến ~{avg:F2} ms/frame (~{(avg > 0 ? 1000.0 / avg : 0):F1} FPS) cho 1 camera.");
        }

        output.WriteLine("  Có thể ghi đè nhanh bằng biến môi trường mà không sửa file:");
        output.WriteLine($"    Inference__Device={probe.RecommendedDeviceId ?? "cpu"}");
        if (probe.RecommendedIntraOpThreads is int envThreads)
        {
            output.WriteLine($"    Inference__IntraOpThreads={envThreads}");
        }

        return 0;
    }

    public static void PrintMachineReport(TextWriter output, MachineReport report)
    {
        output.WriteLine("== Trạng thái máy ==");
        output.WriteLine($"  OS          : {report.Os}");
        output.WriteLine($"  CPU         : {report.CpuName} ({report.LogicalCores} luồng logic)");
        output.WriteLine($"  RAM         : {FormatBytes(report.TotalMemoryBytes)}");
        output.WriteLine($"  Backend ONNX: {report.Backend}");
        output.WriteLine("  Thiết bị    :");
        foreach (var d in report.Devices)
        {
            var state = d.Available ? $"sẵn sàng ({d.Detail})" : $"không khả dụng ({d.UnavailableReason})";
            output.WriteLine($"    - {d.Id,-5} [{d.Label}] {d.Name} — {state}");
        }

        var inf = report.Inference;
        output.WriteLine("  Cấu hình suy luận hiện tại:");
        output.WriteLine($"    Device          = {(string.IsNullOrWhiteSpace(inf.Device) ? "(trống → cpu)" : inf.Device)}");
        output.WriteLine($"    OpenVinoDevice  = {(string.IsNullOrWhiteSpace(inf.OpenVinoDevice) ? "(tự suy ra)" : inf.OpenVinoDevice)}");
        output.WriteLine($"    IntraOpThreads  = {inf.IntraOpThreads}/{inf.LogicalCores} ({inf.ThreadSource})");
        output.WriteLine($"    InterOpThreads  = {inf.InterOpThreads}");
        output.WriteLine($"    GraphOptimization = {inf.GraphOptimization}");
        if (!string.IsNullOrWhiteSpace(report.ActiveDeviceId))
        {
            output.WriteLine($"  Đang chạy   : {report.ActiveDeviceId} · {report.ActiveProvider}");
        }

        if (report.Recommendations.Count > 0)
        {
            output.WriteLine("  Gợi ý:");
            foreach (var tip in report.Recommendations)
            {
                output.WriteLine($"    - {tip}");
            }
        }
    }

    private static ModelCatalogEntry? ResolveEntry(
        AppSettings settings,
        IReadOnlyList<ModelCatalogEntry> catalog,
        string? modelArg,
        out string? error)
    {
        error = null;
        if (!string.IsNullOrWhiteSpace(modelArg))
        {
            var byId = catalog.FirstOrDefault(m => string.Equals(m.Id, modelArg.Trim(), StringComparison.OrdinalIgnoreCase));
            if (byId is not null)
            {
                return byId;
            }

            var path = ModelCatalog.ResolvePath(modelArg.Trim(), settings.Model.OnnxPath);
            if (File.Exists(path))
            {
                return new ModelCatalogEntry
                {
                    Id = Path.GetFileNameWithoutExtension(path),
                    Name = Path.GetFileName(path),
                    Path = path,
                    ClassNames = settings.Model.ClassNames,
                };
            }

            error = $"Không tìm thấy model '{modelArg}' trong danh mục hoặc đường dẫn file.";
            return null;
        }

        var initial = ModelCatalog.ResolveInitial(catalog, RuntimeModelStore.Load(), settings.Model);
        if (!File.Exists(initial.Path))
        {
            var resolved = ModelCatalog.ResolvePath(initial.Path, settings.Model.OnnxPath);
            if (!File.Exists(resolved))
            {
                error = $"Không tìm thấy file model '{initial.Path}'. Dùng --probe-model <id|duong-dan> để chọn model khác.";
                return null;
            }

            initial.Path = resolved;
        }

        return initial;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "không đọc được";
        }

        const double gib = 1024.0 * 1024.0 * 1024.0;
        return bytes >= gib ? $"{bytes / gib:F1} GB" : $"{bytes / (1024.0 * 1024.0):F0} MB";
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
