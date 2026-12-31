using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Counting;
using YOLOByteTrack.App.Detection;
using YOLOByteTrack.App.Diagnostics;
using YOLOByteTrack.App.VideoSources;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace YOLOByteTrack.App.Web;

/// <summary>Body của POST /api/source để đổi link RTSP.</summary>
public sealed record SourceChangeRequest(string? RtspUrl);

/// <summary>Body của POST /api/models để đổi model ONNX đang chạy.</summary>
public sealed record ModelSwitchRequest(string? Id);

/// <summary>Body của POST /api/devices để đổi thiết bị suy luận (CPU / VGA / iGPU).</summary>
public sealed record DeviceSwitchRequest(string? Id);

/// <summary>Body của POST /api/mode để chuyển giữa Video Benchmark đồng bộ và RTSP Live.</summary>
public sealed record ModeSwitchRequest(string? Mode, bool? RealTimePacing = null);

/// <summary>Kết quả chuyển chế độ Video Benchmark / Demo Chai Vuông / RTSP Live.</summary>
public sealed record ModeSwitchResult(bool Ok, string Mode, string? Error = null, string? SourceName = null, bool RealTimePacing = true, string? Warning = null);

/// <summary>
/// Web server nhẹ (Kestrel) phục vụ dashboard giám sát dây chuyền:
///   GET  /              -> trang HTML
///   GET  /stream.mjpg   -> luồng MJPEG (khung hình đã vẽ bounding box + vạch đếm)
///   GET  /snapshot.jpg  -> ảnh JPEG mới nhất
///   GET  /api/stats     -> JSON thống kê
///   POST /api/reset     -> đặt lại bộ đếm
///   GET  /api/source    -> nguồn video hiện tại (loại nguồn + link RTSP)
///   POST /api/source    -> đổi link RTSP đang chạy (không cần khởi động lại)
///   GET  /api/models    -> danh sách model ONNX chọn được (kèm mô tả) + model đang chạy
///   POST /api/models    -> đổi model ONNX đang chạy (không cần khởi động lại)
///   GET  /api/devices   -> danh sách thiết bị tính toán (CPU / VGA / iGPU) tự phát hiện + thiết bị đang chạy
///   POST /api/devices   -> đổi thiết bị suy luận đang chạy (không cần khởi động lại)
///   GET  /api/machine   -> trạng thái máy hiện tại (CPU/RAM/GPU/backend) + cấu hình suy luận + gợi ý tối ưu
///   GET  /api/config    -> cấu hình demo đang chạy (conf, IoU, box, tail, box bị lọc, ...)
///   POST /api/config    -> chỉnh cấu hình demo lúc đang chạy (chỉ gửi trường cần đổi)
///   POST /api/config/reset -> đưa cấu hình demo về mặc định trong appsettings.json
///   GET  /view?src=...  -> trang xem stream thô từ một link (không nhận diện/đếm)
///   GET  /raw.mjpg?src=... -> luồng MJPEG chuyển tiếp nguyên bản từ link đó
/// </summary>
public sealed class DashboardServer : IAsyncDisposable
{
    /// <summary>Header để script/native client xác nhận đây đúng là dashboard của YOLOByteTrack (tránh nhầm với server khác cùng cổng).</summary>
    public const string ServerHeader = "X-YOLOByteTrack-Dashboard";

    private readonly WebApplication _app;
    private readonly DashboardState _state;
    private readonly RuntimeSettings _runtime;
    private readonly Action _resetCounter;
    private readonly Func<string, Task<VideoSourceSwitchResult>> _switchRtsp;
    private readonly Func<string, Task<DetectorSwitchResult>> _switchModel;
    private readonly IReadOnlyList<ModelCatalogEntry> _catalog;
    private readonly Func<MachineReport>? _getMachineReport;
    private readonly ILogger<DashboardServer> _logger;

    public string Url { get; }

    private DashboardServer(WebApplication app, DashboardState state, RuntimeSettings runtime, Action resetCounter,
        Func<string, Task<VideoSourceSwitchResult>> switchRtsp,
        Func<string, Task<DetectorSwitchResult>> switchModel,
        IReadOnlyList<ModelCatalogEntry> catalog,
        Func<MachineReport>? getMachineReport,
        ILogger<DashboardServer> logger, string url)
    {
        _app = app;
        _state = state;
        _runtime = runtime;
        _resetCounter = resetCounter;
        _switchRtsp = switchRtsp;
        _switchModel = switchModel;
        _catalog = catalog;
        _getMachineReport = getMachineReport;
        _logger = logger;
        Url = url;
    }

    public static async Task<DashboardServer> StartAsync(
        DashboardSettings settings,
        DashboardState state,
        RuntimeSettings runtime,
        Action resetCounter,
        Func<string, Task<VideoSourceSwitchResult>> switchRtsp,
        Func<string, Task<DetectorSwitchResult>> switchModel,
        IReadOnlyList<ModelCatalogEntry> catalog,
        CancellationToken ct,
        Func<string, bool?, Task<ModeSwitchResult>>? switchMode = null,
        Func<GroundTruthSnapshot?>? getVideoGroundTruth = null,
        bool dualVideoAvailable = false,
        string? cam1VideoPath = null,
        string? cam2VideoPath = null,
        bool bottleVideoAvailable = false,
        string? bottleVideoPath = null,
        Func<GroundTruthSnapshot?>? getBottleGroundTruth = null,
        BenchmarkStore? benchmarkStore = null,
        BenchmarkBatchRunner? benchmarkRunner = null,
        IReadOnlyList<ComputeDeviceInfo>? devices = null,
        Func<string, Task<DeviceSwitchResult>>? switchDevice = null,
        Func<MachineReport>? getMachineReport = null)
    {
        string url = NormalizeUrl(settings.Url);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production,
        });

        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o =>
        {
            o.SingleLine = true;
            o.TimestampFormat = "HH:mm:ss ";
        });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.WebHost.UseUrls(url);
        builder.WebHost.ConfigureKestrel(o =>
        {
            // Không giới hạn body request: dashboard chỉ có ảnh MJPEG ở chiều response.
            o.Limits.MaxRequestBodySize = 1 * 1024 * 1024;
        });

        var app = builder.Build();
        var logger = app.Services.GetRequiredService<ILogger<DashboardServer>>();
        var server = new DashboardServer(app, state, runtime, resetCounter, switchRtsp, switchModel, catalog, getMachineReport, logger, url);

        // Gắn header nhận dạng để client/script phân biệt dashboard này với server
        // khác đang chiếm cùng cổng (ví dụ llama.cpp server cũng mặc định :8080).
        app.Use(async (context, next) =>
        {
            context.Response.Headers[ServerHeader] = "1";
            await next();
        });

        app.MapGet("/", () => Results.Content(DashboardPage.Html, "text/html; charset=utf-8"));
        app.MapGet("/dashboard", () => Results.Content(DashboardPage.Html, "text/html; charset=utf-8"));
        app.MapGet("/healthz", () => Results.Text("ok"));

        app.MapGet("/api/stats", () => Results.Json(state.Snapshot()));

        app.MapPost("/api/reset", () =>
        {
            server._resetCounter();
            state.Reset();
            logger.LogInformation("Bộ đếm đã được reset từ dashboard");
            return Results.Json(new { ok = true });
        });

        app.MapGet("/api/config", () => Results.Json(runtime.Snapshot()));

        app.MapPost("/api/config", async (HttpContext context) =>
        {
            RuntimeConfigUpdate? request;
            try
            {
                request = await context.Request.ReadFromJsonAsync<RuntimeConfigUpdate>(context.RequestAborted);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { ok = false, error = "Dữ liệu gửi lên không phải JSON hợp lệ." });
            }
            catch (InvalidOperationException)
            {
                return Results.BadRequest(new { ok = false, error = "Thiếu nội dung yêu cầu." });
            }

            if (request is null)
            {
                return Results.BadRequest(new { ok = false, error = "Thiếu nội dung yêu cầu." });
            }

            var config = runtime.Apply(request);
            return Results.Json(new { ok = true, config });
        });

        app.MapPost("/api/config/reset", () =>
        {
            var config = runtime.Reset();
            return Results.Json(new { ok = true, config });
        });

        app.MapGet("/api/source", () =>
        {
            var snapshot = state.Snapshot();
            return Results.Json(new
            {
                ok = true,
                type = snapshot.SourceType,
                rtspUrl = snapshot.RtspUrl,
                source = snapshot.Source,
            });
        });

        app.MapPost("/api/source", async (HttpContext context) =>
        {
            SourceChangeRequest? request;
            try
            {
                request = await context.Request.ReadFromJsonAsync<SourceChangeRequest>(context.RequestAborted);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { ok = false, error = "Dữ liệu gửi lên không phải JSON hợp lệ." });
            }
            catch (InvalidOperationException)
            {
                return Results.BadRequest(new { ok = false, error = "Thiếu nội dung yêu cầu." });
            }

            var url = request?.RtspUrl?.Trim();
            if (string.IsNullOrWhiteSpace(url))
            {
                return Results.BadRequest(new { ok = false, error = "Link RTSP không được để trống." });
            }

            if (url.Any(char.IsWhiteSpace))
            {
                return Results.BadRequest(new { ok = false, error = "Link RTSP không được chứa khoảng trắng." });
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (!string.Equals(uri.Scheme, "rtsp", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(uri.Scheme, "rtsps", StringComparison.OrdinalIgnoreCase)))
            {
                return Results.BadRequest(new { ok = false, error = "Link RTSP phải có dạng rtsp://... hoặc rtsps://..." });
            }

            logger.LogInformation("Yêu cầu đổi link RTSP từ dashboard: {RtspUrl}", url);
            var result = await server._switchRtsp(url);
            if (!result.Ok)
            {
                return Results.Json(new { ok = false, error = result.Error ?? "Không thể đổi link RTSP." }, statusCode: 400);
            }

            return Results.Json(new { ok = true, source = result.SourceName, rtspUrl = url });
        });

        app.MapGet("/api/models", () =>
        {
            var current = state.Snapshot().ModelId;
            return Results.Json(new
            {
                ok = true,
                current,
                models = catalog.Select(m => new
                {
                    id = m.Id,
                    name = m.Name,
                    description = m.Description,
                    path = m.Path,
                    classCount = m.ClassNames.Length,
                }),
            });
        });

        app.MapPost("/api/models", async (HttpContext context) =>
        {
            ModelSwitchRequest? request;
            try
            {
                request = await context.Request.ReadFromJsonAsync<ModelSwitchRequest>(context.RequestAborted);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { ok = false, error = "Dữ liệu gửi lên không phải JSON hợp lệ." });
            }
            catch (InvalidOperationException)
            {
                return Results.BadRequest(new { ok = false, error = "Thiếu nội dung yêu cầu." });
            }

            var id = request?.Id?.Trim();
            if (string.IsNullOrWhiteSpace(id))
            {
                return Results.BadRequest(new { ok = false, error = "Thiếu id model cần chọn." });
            }

            logger.LogInformation("Yêu cầu đổi model từ dashboard: {ModelId}", id);
            var result = await switchModel(id);
            if (!result.Ok)
            {
                return Results.Json(
                    new { ok = false, error = result.Error ?? "Không thể đổi model." },
                    statusCode: 400);
            }

            return Results.Json(new { ok = true, id = result.ModelId, model = result.ModelName });
        });

        var store = benchmarkStore ?? new BenchmarkStore();
        var runner = benchmarkRunner ?? new BenchmarkBatchRunner(store);
        var deviceList = devices ?? ComputeDeviceCatalog.DetectDevices();

        app.MapGet("/api/machine", () =>
        {
            var snap = state.Snapshot();
            MachineReport? report = server._getMachineReport?.Invoke();
            if (report is null)
            {
                return Results.Json(new { ok = false, error = "Chức năng kiểm tra máy chưa được bật." }, statusCode: 503);
            }

            return Results.Json(new
            {
                ok = true,
                machine = report,
                current = new
                {
                    modelId = snap.ModelId,
                    modelName = snap.ModelName,
                    deviceId = snap.DeviceId,
                    deviceKind = snap.DeviceKind,
                    deviceName = snap.DeviceName,
                    provider = snap.DeviceProvider,
                    backend = snap.BackendName,
                },
            });
        });

        app.MapGet("/api/devices", () =>
        {
            var snap = state.Snapshot();
            return Results.Json(new
            {
                ok = true,
                backend = snap.BackendName,
                current = snap.DeviceId,
                currentKind = snap.DeviceKind,
                currentName = snap.DeviceName,
                provider = snap.DeviceProvider,
                devices = deviceList.Select(d => new
                {
                    id = d.Id,
                    kind = d.Kind,
                    label = d.Label,
                    name = d.Name,
                    available = d.Available,
                    adapterIndex = d.AdapterIndex,
                    vendor = d.Vendor,
                    dedicatedMemoryMb = d.DedicatedMemoryMb,
                    sharedMemoryMb = d.SharedMemoryMb,
                    detail = d.Detail,
                    unavailableReason = d.UnavailableReason,
                }),
            });
        });

        app.MapPost("/api/devices", async (HttpContext context) =>
        {
            if (switchDevice is null)
            {
                return Results.Json(new { ok = false, error = "Chức năng đổi thiết bị chưa được bật." }, statusCode: 400);
            }

            if (runner.IsRunning)
            {
                return Results.Json(new { ok = false, error = "Đang chạy Benchmark All, vui lòng dừng trước khi đổi thiết bị." }, statusCode: 409);
            }

            DeviceSwitchRequest? request;
            try
            {
                request = await context.Request.ReadFromJsonAsync<DeviceSwitchRequest>(context.RequestAborted);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { ok = false, error = "Dữ liệu gửi lên không phải JSON hợp lệ." });
            }
            catch (InvalidOperationException)
            {
                return Results.BadRequest(new { ok = false, error = "Thiếu nội dung yêu cầu." });
            }

            var id = ComputeDeviceCatalog.NormalizeDeviceId(request?.Id);
            if (string.IsNullOrWhiteSpace(id))
            {
                return Results.BadRequest(new { ok = false, error = "Thiếu id thiết bị cần chọn (cpu / vga / igpu)." });
            }

            logger.LogInformation("Yêu cầu đổi thiết bị suy luận từ dashboard: {DeviceId}", id);
            var result = await switchDevice(id);
            if (!result.Ok)
            {
                return Results.Json(
                    new { ok = false, error = result.Error ?? "Không thể đổi thiết bị suy luận." },
                    statusCode: 400);
            }

            return Results.Json(new
            {
                ok = true,
                id = result.DeviceId,
                kind = result.DeviceKind,
                name = result.DeviceName,
                provider = result.Provider,
                fellBackToCpu = result.FellBackToCpu,
                warning = result.FellBackToCpu ? result.Error : null,
            });
        });
        object gtLock = new();
        int groundTruthCount = 0;
        int groundTruthClusters = 0;
        int groundTruthClusterSize = 8;
        double groundTruthSimTime = 0;
        Dictionary<string, int> groundTruthByClass = new(StringComparer.OrdinalIgnoreCase);

        string cam1Url = "rtsp://admin:123456@127.0.0.1:554/front_line";
        string cam2Url = "rtsp://admin:123456@127.0.0.1:554/front_line_close";

        app.MapGet("/api/mode", () =>
        {
            var snap = state.Snapshot();
            return Results.Json(new
            {
                ok = true,
                mode = snap.Mode,
                realTimePacing = snap.RealTimePacing,
                dualVideoAvailable,
                bottleVideoAvailable,
                cam1Video = cam1VideoPath is null ? null : Path.GetFileName(cam1VideoPath),
                cam2Video = cam2VideoPath is null ? null : Path.GetFileName(cam2VideoPath),
                bottleVideo = bottleVideoPath is null ? null : Path.GetFileName(bottleVideoPath),
                direction = snap.Direction,
                frameIdx = snap.FrameIdx,
                totalFrames = snap.TotalFrames,
                loopCount = snap.LoopCount,
                simTimeSec = snap.SimTimeSec,
                videoFps = snap.VideoFps,
                processedFrames = snap.ProcessedFrames,
                skippedFrames = snap.SkippedFrames,
                skipPct = snap.SkipPct,
                avgInferMs = snap.AvgInferMs,
            });
        });

        app.MapPost("/api/mode", async (HttpContext context) =>
        {
            if (switchMode is null)
            {
                return Results.Json(new { ok = false, error = "Chức năng đổi chế độ chưa được bật." }, statusCode: 400);
            }

            ModeSwitchRequest? request;
            try
            {
                request = await context.Request.ReadFromJsonAsync<ModeSwitchRequest>(context.RequestAborted);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { ok = false, error = "Dữ liệu gửi lên không phải JSON hợp lệ." });
            }

            var requestedMode = request?.Mode?.Trim().ToLowerInvariant();
            if (requestedMode is not ("video" or "rtsp" or "bottle"))
            {
                return Results.BadRequest(new { ok = false, error = "Mode chỉ hỗ trợ 'video', 'bottle' hoặc 'rtsp'." });
            }

            if (runner.IsRunning)
            {
                return Results.Json(new { ok = false, error = "Đang chạy Benchmark All, vui lòng dừng trước khi đổi chế độ." }, statusCode: 409);
            }

            logger.LogInformation("Yêu cầu đổi chế độ từ dashboard: {Mode} (realTimePacing={RealTime})", requestedMode, request?.RealTimePacing);
            var result = await switchMode(requestedMode, request?.RealTimePacing);
            if (!result.Ok)
            {
                return Results.Json(new { ok = false, error = result.Error ?? "Không thể đổi chế độ." }, statusCode: 400);
            }

            return Results.Json(new { ok = true, mode = result.Mode, source = result.SourceName, realTimePacing = result.RealTimePacing, warning = result.Warning });
        });

        app.MapGet("/api/benchmarks", () => Results.Json(store.LoadAll()));

        app.MapPost("/api/benchmarks/clear", () =>
        {
            store.Clear();
            return Results.Json(new { ok = true });
        });

        app.MapGet("/api/benchmarks/export.csv", () =>
        {
            var csv = store.ExportCsv();
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
            return Results.File(bytes, "text/csv; charset=utf-8", $"benchmarks_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        });

        app.MapGet("/api/benchmark/status", () => Results.Json(runner.GetStatus()));

        app.MapPost("/api/benchmark/all", async (HttpContext context) =>
        {
            if (!dualVideoAvailable || switchMode is null)
            {
                return Results.Json(new
                {
                    ok = false,
                    error = "Cần cặp video đồng bộ cam1/cam2 trong data/ để chạy Benchmark All có Ground Truth."
                }, statusCode: 400);
            }

            BenchmarkAllRequest? req = null;
            try
            {
                req = await context.Request.ReadFromJsonAsync<BenchmarkAllRequest>(context.RequestAborted);
            }
            catch
            {
            }

            var originalModelId = state.Snapshot().ModelId;
            bool started = runner.TryStart(
                catalog,
                originalModelId,
                req,
                switchModelAsync: async modelId =>
                {
                    var swRes = await switchModel(modelId);
                    return (swRes.Ok, swRes.Error);
                },
                prepareVideoModeAsync: async rtPacing =>
                {
                    var mRes = await switchMode("video", rtPacing);
                    return (mRes.Ok, mRes.Error);
                },
                resetForNextModel: () =>
                {
                    server._resetCounter();
                },
                out var err);

            if (!started)
            {
                return Results.Json(new { ok = false, error = err }, statusCode: 409);
            }

            return Results.Json(new { ok = true, status = runner.GetStatus() });
        });

        app.MapPost("/api/benchmark/stop", () =>
        {
            bool stopped = runner.RequestStop();
            return Results.Json(new { ok = stopped, status = runner.GetStatus() });
        });

        app.MapPost("/api/benchmark", async (HttpContext context) =>
        {
            Dictionary<string, System.Text.Json.JsonElement>? body = null;
            try
            {
                body = await context.Request.ReadFromJsonAsync<Dictionary<string, System.Text.Json.JsonElement>>();
            }
            catch
            {
            }

            var snap = state.Snapshot();
            int currentGt;
            GroundTruthSnapshot? videoGt = string.Equals(snap.Mode, "video", StringComparison.OrdinalIgnoreCase)
                ? getVideoGroundTruth?.Invoke()
                : string.Equals(snap.Mode, "bottle", StringComparison.OrdinalIgnoreCase)
                    ? getBottleGroundTruth?.Invoke()
                    : null;
            if (videoGt is not null)
            {
                currentGt = videoGt.GroundTruth;
            }
            else
            {
                lock (gtLock) { currentGt = groundTruthCount; }
            }

            var gt = body is not null && body.TryGetValue("groundTruth", out var gtEl) && gtEl.TryGetInt32(out var gtVal) && gtVal > 0
                ? gtVal
                : currentGt;
            var notes = body is not null && body.TryGetValue("notes", out var nEl) ? nEl.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(notes))
            {
                var devLabel = string.IsNullOrWhiteSpace(snap.DeviceId) || snap.DeviceId == "-" ? "" : $"{snap.DeviceId.ToUpperInvariant()} · ";
                notes = string.Equals(snap.Mode, "video", StringComparison.OrdinalIgnoreCase)
                    ? $"manual · {devLabel}{(snap.RealTimePacing ? "RT-skip" : "seq")} · Vòng {snap.LoopCount} · {snap.ConveyorElapsedSec:F0}s · skip {snap.SkipPct:F1}%"
                    : $"rtsp · {devLabel}{snap.DeviceProvider}";
            }

            var counted = string.Equals(snap.Mode, "video", StringComparison.OrdinalIgnoreCase) && snap.FusionTotal > 0
                ? snap.FusionTotal
                : snap.Total;
            var acc = gt > 0 ? Math.Round(Math.Max(0, 1.0 - Math.Abs(counted - gt) / (double)gt) * 100.0, 2) : 0.0;
            var gtByClass = videoGt?.ByClass;
            if (gtByClass is null)
            {
                lock (gtLock) { gtByClass = new Dictionary<string, int>(groundTruthByClass, StringComparer.OrdinalIgnoreCase); }
            }
            var predByClass = string.Equals(snap.Mode, "video", StringComparison.OrdinalIgnoreCase) && snap.FusionByClass.Count > 0
                ? snap.FusionByClass
                : snap.ByClass;
            double perClassAcc = ComputePerClassAccuracy(predByClass, gtByClass);

            var modelId = string.IsNullOrWhiteSpace(snap.ModelId) ? "default" : snap.ModelId;
            var modelName = catalog.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase))?.Name ?? modelId;
            var rec = store.Add(new BenchmarkRecord(
                modelId,
                modelName,
                Math.Round(snap.Fps, 2),
                counted,
                gt,
                acc,
                notes,
                DateTimeOffset.UtcNow,
                Cam1Count: snap.Cam1Total > 0 ? snap.Cam1Total : snap.Total,
                Cam2Count: snap.Cam2Total,
                TotalTrackIds: snap.Cam1Ids + snap.Cam2Ids,
                PerClassAccuracyPct: perClassAcc,
                Mode: snap.Mode,
                DurationSec: Math.Round(snap.ConveyorElapsedSec, 1),
                ProcessedFrames: snap.ProcessedFrames,
                SkippedFrames: snap.SkippedFrames,
                SkipPct: snap.SkipPct,
                AvgInferMs: snap.AvgInferMs,
                TotalDetections: snap.Detections,
                RealTimePacing: snap.RealTimePacing,
                Status: "ok",
                Cam1ByClass: new Dictionary<string, int>(snap.Cam1ByClass, StringComparer.OrdinalIgnoreCase),
                Cam2ByClass: new Dictionary<string, int>(snap.Cam2ByClass, StringComparer.OrdinalIgnoreCase),
                FusionByClass: new Dictionary<string, int>(predByClass, StringComparer.OrdinalIgnoreCase),
                GroundTruthByClass: new Dictionary<string, int>(gtByClass, StringComparer.OrdinalIgnoreCase),
                Device: snap.DeviceId,
                Provider: snap.DeviceProvider));
            return Results.Json(rec);
        });

        app.MapGet("/api/ground-truth", () =>
        {
            var snap = state.Snapshot();
            if (string.Equals(snap.Mode, "video", StringComparison.OrdinalIgnoreCase) && getVideoGroundTruth is not null)
            {
                var vgt = getVideoGroundTruth();
                if (vgt is not null)
                {
                    return Results.Json(new
                    {
                        groundTruth = vgt.GroundTruth,
                        clusters = vgt.Clusters,
                        clusterSize = vgt.ClusterSize,
                        simTimeSec = vgt.SimTimeSec,
                        frameIdx = vgt.FrameIdx,
                        totalFrames = vgt.TotalFrames,
                        loopCount = vgt.LoopCount,
                        videoFps = vgt.VideoFps,
                        source = vgt.Source,
                        byClass = vgt.ByClass,
                    });
                }
            }

            if (string.Equals(snap.Mode, "bottle", StringComparison.OrdinalIgnoreCase) && getBottleGroundTruth is not null)
            {
                var bgt = getBottleGroundTruth();
                if (bgt is not null)
                {
                    return Results.Json(new
                    {
                        groundTruth = bgt.GroundTruth,
                        clusters = bgt.Clusters,
                        clusterSize = bgt.ClusterSize,
                        simTimeSec = bgt.SimTimeSec,
                        frameIdx = bgt.FrameIdx,
                        totalFrames = bgt.TotalFrames,
                        loopCount = bgt.LoopCount,
                        videoFps = bgt.VideoFps,
                        source = bgt.Source,
                        byClass = bgt.ByClass,
                    });
                }
            }

            lock (gtLock)
            {
                return Results.Json(new
                {
                    groundTruth = groundTruthCount,
                    clusters = groundTruthClusters,
                    clusterSize = groundTruthClusterSize,
                    simTimeSec = groundTruthSimTime,
                    frameIdx = 0L,
                    totalFrames = 0L,
                    loopCount = 1L,
                    videoFps = 0.0,
                    source = "rtsp-external",
                    byClass = new Dictionary<string, int>(groundTruthByClass),
                });
            }
        });

        app.MapPost("/api/ground-truth", async (HttpContext context) =>
        {
            var body = await context.Request.ReadFromJsonAsync<Dictionary<string, System.Text.Json.JsonElement>>();
            if (body is not null)
            {
                lock (gtLock)
                {
                    if (body.TryGetValue("groundTruth", out var gtEl) && gtEl.TryGetInt32(out var gt))
                        groundTruthCount = gt;
                    if (body.TryGetValue("clusters", out var clEl) && clEl.TryGetInt32(out var cl))
                        groundTruthClusters = cl;
                    if (body.TryGetValue("clusterSize", out var csEl) && csEl.TryGetInt32(out var cs))
                        groundTruthClusterSize = cs;
                    if (body.TryGetValue("simTimeSec", out var tEl) && tEl.TryGetDouble(out var simT))
                        groundTruthSimTime = simT;
                    if (body.TryGetValue("byClass", out var bcEl) && bcEl.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        groundTruthByClass.Clear();
                        foreach (var prop in bcEl.EnumerateObject())
                        {
                            if (prop.Value.TryGetInt32(out var v))
                                groundTruthByClass[prop.Name] = v;
                        }
                    }
                }
            }
            lock (gtLock)
            {
                return Results.Json(new { ok = true, groundTruth = groundTruthCount, clusters = groundTruthClusters });
            }
        });

        app.MapGet("/api/dual-cam", () => Results.Json(new
        {
            cam1Url,
            cam2Url,
            cam1Label = "Cam 1 · front_line (Detect + ByteTrack)",
            cam2Label = "Cam 2 · front_line_close (Đối diện)",
        }));

        app.MapPost("/api/dual-cam", async (HttpContext context) =>
        {
            var body = await context.Request.ReadFromJsonAsync<Dictionary<string, string>>();
            if (body is not null && body.TryGetValue("cam2Url", out var nextCam2) && !string.IsNullOrWhiteSpace(nextCam2))
            {
                if (!StreamUrl.TryNormalize(nextCam2, out var normalized, out var err))
                {
                    return Results.Json(new { ok = false, error = err }, statusCode: 400);
                }
                cam2Url = normalized;
            }
            return Results.Json(new { ok = true, cam1Url, cam2Url });
        });

        app.MapGet("/snapshot.jpg", () =>
        {
            var jpeg = state.CurrentJpeg();
            return jpeg is null
                ? Results.NotFound(new { error = "chưa có khung hình" })
                : Results.File(jpeg, "image/jpeg");
        });

        app.MapGet("/stream.mjpg", server.StreamMjpegAsync);
        app.MapGet("/cam2.mjpg", server.StreamCam2MjpegAsync);

        // Xem stream "thô" từ một link bất kỳ: không chạy YOLO/ByteTrack/LineCounter,
        // không vẽ bounding box hay vạch đếm, chỉ chuyển tiếp hình.
        app.MapGet("/view", () => Results.Content(RawStreamPage.Html, "text/html; charset=utf-8"));
        app.MapGet("/raw.mjpg", (HttpContext context) =>
            server.StreamRawMjpegAsync(context, settings.PreviewWidth, settings.JpegQuality));

        await app.StartAsync(ct);
        return server;
    }

    private async Task StreamMjpegAsync(HttpContext context)
    {
        var ct = context.RequestAborted;
        context.Response.ContentType = "multipart/x-mixed-replace; boundary=frame";
        context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers["X-Accel-Buffering"] = "no";

        long sequence = 0;
        _state.EnterCam1Viewer();
        try
        {
            await context.Response.Body.FlushAsync(ct);

            while (!ct.IsCancellationRequested)
            {
                var (jpeg, newSequence) = _state.WaitForJpeg(sequence, 5000, ct);
                if (jpeg is null)
                {
                    continue;
                }

                sequence = newSequence;
                var header = Encoding.ASCII.GetBytes(
                    $"\r\n--frame\r\nContent-Type: image/jpeg\r\nContent-Length: {jpeg.Length}\r\n\r\n");

                await context.Response.Body.WriteAsync(header, ct);
                await context.Response.Body.WriteAsync(jpeg, ct);
                await context.Response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Trình duyệt đóng kết nối
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            _state.ExitCam1Viewer();
        }
    }

    private async Task StreamCam2MjpegAsync(HttpContext context)
    {
        var ct = context.RequestAborted;
        context.Response.ContentType = "multipart/x-mixed-replace; boundary=frame";
        context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers["X-Accel-Buffering"] = "no";

        long sequence = 0;
        _state.EnterCam2Viewer();
        try
        {
            await context.Response.Body.FlushAsync(ct);

            while (!ct.IsCancellationRequested)
            {
                var (jpeg, newSequence) = _state.WaitForCam2Jpeg(sequence, 5000, ct);
                if (jpeg is null)
                {
                    continue;
                }

                sequence = newSequence;
                var header = Encoding.ASCII.GetBytes(
                    $"\r\n--frame\r\nContent-Type: image/jpeg\r\nContent-Length: {jpeg.Length}\r\n\r\n");

                await context.Response.Body.WriteAsync(header, ct);
                await context.Response.Body.WriteAsync(jpeg, ct);
                await context.Response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            _state.ExitCam2Viewer();
        }
    }

    /// <summary>
    /// Chuyển tiếp link stream người dùng nhập thành luồng MJPEG cho trình duyệt.
    /// Đường đi của hình chỉ là đọc khung hình và nén JPEG: không nhận diện, không tracking,
    /// không đếm sản phẩm và không vẽ gì lên khung hình.
    /// </summary>
    private async Task StreamRawMjpegAsync(HttpContext context, int maxWidth, int jpegQuality)
    {
        var ct = context.RequestAborted;
        if (!StreamUrl.TryNormalize(context.Request.Query["src"].ToString(), out var url, out var error))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync(error, ct);
            return;
        }

        context.Response.ContentType = "multipart/x-mixed-replace; boundary=frame";
        context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers["X-Accel-Buffering"] = "no";

        VideoCapture? capture = null;
        try
        {
            await context.Response.Body.FlushAsync(ct);
            _logger.LogInformation("Mở stream thô: {Url}", url);

            var frameClock = Stopwatch.StartNew();
            int frameDelayMs = 0;

            while (!ct.IsCancellationRequested)
            {
                if (capture is null)
                {
                    capture = OpenRawCapture(url);
                    if (capture is null)
                    {
                        // Link chưa mở được (camera chưa lên / sai mật khẩu): thử lại đến khi client đóng.
                        await Task.Delay(1000, ct);
                        continue;
                    }

                    var fps = capture.Fps;
                    frameDelayMs = fps is > 0 and <= 120 ? (int)(1000 / fps) : 40;
                }

                using var frame = new Mat();
                if (!capture.Read(frame) || frame.Empty())
                {
                    // Mất tín hiệu: đóng rồi mở lại sau một nhịp.
                    capture.Dispose();
                    capture = null;
                    await Task.Delay(500, ct);
                    continue;
                }

                var jpeg = EncodeRawJpeg(frame, maxWidth, jpegQuality);
                var header = Encoding.ASCII.GetBytes(
                    $"\r\n--frame\r\nContent-Type: image/jpeg\r\nContent-Length: {jpeg.Length}\r\n\r\n");

                await context.Response.Body.WriteAsync(header, ct);
                await context.Response.Body.WriteAsync(jpeg, ct);
                await context.Response.Body.FlushAsync(ct);

                // File/nguồn đọc nhanh hơn FPS thật thì chờ cho đúng nhịp; RTSP vốn đã block theo frame.
                int remaining = frameDelayMs - (int)frameClock.ElapsedMilliseconds;
                if (remaining > 0)
                {
                    await Task.Delay(remaining, ct);
                }

                frameClock.Restart();
            }
        }
        catch (OperationCanceledException)
        {
            // Trình duyệt đóng kết nối
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            capture?.Dispose();
        }
    }

    private static VideoCapture? OpenRawCapture(string url)
    {
        try
        {
            var capture = new VideoCapture(url, VideoCaptureAPIs.FFMPEG);
            if (capture.IsOpened())
            {
                // Giữ 1 frame trong buffer để hình không bị trễ khi xem live.
                capture.Set(VideoCaptureProperties.BufferSize, 1);
                return capture;
            }

            capture.Dispose();
        }
        catch
        {
            // Link sai hoặc mạng lỗi: vòng lặp phía trên sẽ thử lại.
        }

        return null;
    }

    private static byte[] EncodeRawJpeg(Mat frame, int maxWidth, int quality)
    {
        Mat? resized = null;
        try
        {
            Mat source = frame;
            if (maxWidth > 0 && frame.Width > maxWidth)
            {
                resized = new Mat();
                int height = (int)Math.Round(frame.Height * (maxWidth / (double)frame.Width));
                Cv2.Resize(frame, resized, new Size(maxWidth, height), 0, 0, InterpolationFlags.Area);
                source = resized;
            }

            Cv2.ImEncode(".jpg", source, out byte[] buffer,
                new ImageEncodingParam(ImwriteFlags.JpegQuality, Math.Clamp(quality, 1, 100)));
            return buffer;
        }
        finally
        {
            resized?.Dispose();
        }
    }

    private static double ComputePerClassAccuracy(IReadOnlyDictionary<string, int> pred, IReadOnlyDictionary<string, int> gt)
    {
        var expectedClasses = gt.Where(kv => kv.Value > 0).ToList();
        if (expectedClasses.Count == 0) return 0.0;
        double sum = 0.0;
        foreach (var (cls, expected) in expectedClasses)
        {
            int actual = pred.TryGetValue(cls, out var v) ? v : 0;
            sum += Math.Max(0.0, 1.0 - Math.Abs(actual - expected) / (double)expected);
        }

        return Math.Round((sum / expectedClasses.Count) * 100.0, 2);
    }

    private static string NormalizeUrl(string? url)
    {
        var value = string.IsNullOrWhiteSpace(url) ? "http://127.0.0.1:8090/" : url.Trim();
        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "http://" + value;
        }

        return value.EndsWith('/') ? value : value + "/";
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _app.StopAsync(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Bỏ qua lỗi khi tắt nhanh
        }

        await _app.DisposeAsync();
    }
}
