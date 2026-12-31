using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using OpenCvSharp;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Counting;
using YOLOByteTrack.App.Detection;
using YOLOByteTrack.App.Diagnostics;
using YOLOByteTrack.App.Tracking;
using YOLOByteTrack.App.VideoSources;
using YOLOByteTrack.App.Visualization;
using YOLOByteTrack.App.Web;

var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    // Cho phép ghi đè cấu hình bằng biến môi trường, ví dụ:
    //   VideoSource__Type=RTSP  VideoSource__RtspUrl=rtsp://...
    //   VideoSource__Mode=video|rtsp
    .AddEnvironmentVariables()
    .Build();

var settings = config.Get<AppSettings>() ?? new AppSettings();
var runtime = new RuntimeSettings(settings);
var rtspDefaultDirection = settings.Counter.Direction;

bool showWindow = settings.Display.ShowWindow;
string? requestedStartupMode = Environment.GetEnvironmentVariable("VideoSource__Mode");
bool inspectMachine = false;
bool runProbe = false;
bool probeJson = false;
int probeRuns = 8;
string? probeModel = null;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i].Trim().ToLowerInvariant())
    {
        case "--web":
            settings.Dashboard.Enabled = true;
            break;
        case "--no-window":
            showWindow = false;
            break;
        case "--mode" when i + 1 < args.Length:
            requestedStartupMode = args[++i].Trim().ToLowerInvariant();
            break;
        case "--machine" or "--probe-machine":
            inspectMachine = true;
            break;
        case "--probe":
            runProbe = true;
            break;
        case "--probe-json":
            runProbe = true;
            probeJson = true;
            break;
        case "--probe-model" when i + 1 < args.Length:
            probeModel = args[++i].Trim();
            break;
        case "--probe-runs" when i + 1 < args.Length:
            if (int.TryParse(args[++i], out int parsedRuns))
            {
                probeRuns = parsedRuns;
            }
            break;
        case "--help" or "-h":
            Console.WriteLine("""
                Cách dùng: YOLOByteTrack.App [--web] [--no-window] [--mode video|rtsp]
                          YOLOByteTrack.App --machine [--probe-json]
                          YOLOByteTrack.App --probe [--probe-model <id|file.onnx>] [--probe-runs N] [--probe-json]

                  --web          bật web dashboard (MJPEG + API thống kê)
                  --no-window    không mở cửa sổ OpenCV (dùng khi chạy như service)
                  --mode         chọn chế độ khởi động: video (Dual MP4 đồng bộ) hoặc rtsp
                  --machine      chỉ in trạng thái máy (CPU/RAM/GPU/backend) và gợi ý rồi thoát
                  --probe        đo nhanh thời gian Detect trên từng thiết bị + quét số luồng CPU
                  --probe-model  model dùng để đo (id trong catalog hoặc đường dẫn file .onnx)
                  --probe-runs   số lần đo mỗi thiết bị (mặc định 8)
                  --probe-json   in kết quả dạng JSON

                Có thể ghi đè appsettings.json bằng biến môi trường, ví dụ:
                  VideoSource__Mode=video
                  VideoSource__Type=RTSP
                  VideoSource__RtspUrl=rtsp://admin:123456@192.168.1.100:554/stream
                  Inference__Device=igpu
                  Inference__IntraOpThreads=12
                  Dashboard__Enabled=true
                """);
            return;
    }
}

var catalogJsonPath = ModelCatalog.FindCatalogJson(
    AppContext.BaseDirectory,
    Directory.GetCurrentDirectory(),
    Path.GetDirectoryName(settings.Model.OnnxPath));
var jsonCatalog = ModelCatalog.LoadFromJsonFile(catalogJsonPath);
if (catalogJsonPath is not null)
{
    Console.WriteLine($"[INFO] Nạp danh mục model từ: {catalogJsonPath} ({jsonCatalog.Count} model)");
}
var catalog = jsonCatalog.Count > 0 ? jsonCatalog : ModelCatalog.Normalize(settings.Model.Catalog);
var devices = ComputeDeviceCatalog.DetectDevices();

if (inspectMachine || runProbe)
{
    Environment.ExitCode = MachineProbeCli.Run(
        settings,
        catalog,
        devices,
        probeModel,
        benchmark: runProbe,
        runs: probeRuns,
        json: probeJson);
    return;
}

var (cam1VideoPath, cam2VideoPath) = DualVideoFileSource.FindDefaultVideos(
    Directory.GetCurrentDirectory(),
    AppContext.BaseDirectory,
    Path.GetDirectoryName(settings.VideoSource.FilePath));
bool dualVideoAvailable = cam1VideoPath is not null && cam2VideoPath is not null;

var (bottleVideoPath, bottleLabelsPath) = BottleGroundTruth.FindDefaultFiles(
    Directory.GetCurrentDirectory(),
    AppContext.BaseDirectory,
    Path.GetDirectoryName(settings.VideoSource.FilePath));
bool bottleVideoAvailable = bottleVideoPath is not null;
using var bottleVideo = bottleVideoAvailable ? new SingleVideoLoopSource(bottleVideoPath!) : null;
var bottleGt = BottleGroundTruth.LoadFromLabelsOrDefault(bottleLabelsPath);
if (bottleVideoAvailable)
{
    Console.WriteLine($"[INFO] Video demo chai vuông: {bottleVideoPath} (GT: {bottleGt.CountPerLoop} {bottleGt.ClassName}/vòng)");
}

string initialMode = requestedStartupMode?.Trim().ToLowerInvariant() switch
{
    "video" when dualVideoAvailable => "video",
    "rtsp" => "rtsp",
    _ => dualVideoAvailable ? "video" : "rtsp",
};

var configuredType = settings.VideoSource.Type;
var configuredRtspUrl = settings.VideoSource.RtspUrl;
var storedRtspUrl = RuntimeRtspStore.Load();
if (!string.IsNullOrWhiteSpace(storedRtspUrl))
{
    settings.VideoSource.Type = "RTSP";
    settings.VideoSource.RtspUrl = storedRtspUrl;
}

DualVideoFileSource? dualVideo = dualVideoAvailable
    ? new DualVideoFileSource(cam1VideoPath!, cam2VideoPath!)
    : null;
var paintlineGt = PaintlineGroundTruth.LoadFromSceneOrDefault(
    videoPath: cam1VideoPath,
    Directory.GetCurrentDirectory(),
    AppContext.BaseDirectory,
    cam1VideoPath is null ? null : Path.GetDirectoryName(cam1VideoPath));

IVideoSource initialRtspSource;
bool rtspOpened = false;
if (initialMode == "video")
{
    if (!dualVideo!.Open())
    {
        Console.Error.WriteLine("[WARN] Không mở được cặp video đồng bộ, chuyển sang RTSP.");
        initialMode = "rtsp";
    }
    else
    {
        Console.WriteLine($"[INFO] Chế độ Video Benchmark đồng bộ: {dualVideo.SourceName} ({dualVideo.TotalFrames} frame @ {dualVideo.Fps:F1} FPS)");
    }
}

if (initialMode == "rtsp")
{
    initialRtspSource = VideoSourceFactory.Create(settings.VideoSource);
    rtspOpened = initialRtspSource.Open();
    if (!rtspOpened && !string.IsNullOrWhiteSpace(storedRtspUrl))
    {
        Console.Error.WriteLine("[WARN] Không mở được link RTSP đã lưu, quay lại cấu hình mặc định.");
        initialRtspSource.Dispose();
        RuntimeRtspStore.Clear();
        settings.VideoSource.Type = configuredType;
        settings.VideoSource.RtspUrl = configuredRtspUrl;
        initialRtspSource = VideoSourceFactory.Create(settings.VideoSource);
        rtspOpened = initialRtspSource.Open();
    }

    if (!rtspOpened && !dualVideoAvailable)
    {
        Console.Error.WriteLine($"[ERROR] Không thể mở nguồn video: {initialRtspSource.SourceName}");
        initialRtspSource.Dispose();
        return;
    }

    if (!rtspOpened && dualVideo is not null && dualVideo.Open())
    {
        Console.Error.WriteLine("[WARN] RTSP chưa sẵn sàng, tạm mở chế độ Video Benchmark đồng bộ.");
        initialMode = "video";
    }
}
else
{
    // Giữ nguồn RTSP dự phòng ở trạng thái chưa mở để chuyển đổi mượt mà từ dashboard.
    initialRtspSource = VideoSourceFactory.Create(settings.VideoSource);
}

using var _dualVideoGuard = dualVideo;
using var videoSource = new SwitchableVideoSource(initialRtspSource, settings.VideoSource);

if (initialMode == "rtsp")
{
    Console.WriteLine($"[INFO] Đã kết nối nguồn RTSP: {videoSource.SourceName}");
}

Console.WriteLine($"[INFO] Backend suy luận: {ComputeDeviceCatalog.BackendName}");
foreach (var dev in devices)
{
    var status = dev.Available ? $"Sẵn sàng ({dev.Detail})" : $"Không khả dụng ({dev.UnavailableReason})";
    Console.WriteLine($"[INFO] Thiết bị [{dev.Label}]: {dev.Name} — {status}");
}
var initialDevice = ComputeDeviceCatalog.ResolveInitial(devices, RuntimeDeviceStore.Load(), settings.Model, settings.Inference);
using var detector = OpenInitialDetector(settings, catalog, initialDevice, out var initialModel);
Console.WriteLine($"[INFO] Model: {initialModel.Name} ({initialModel.Path})");
var effectiveInference = detector.EffectiveInference;
Console.WriteLine($"[INFO] Cấu hình suy luận: device={(!string.IsNullOrWhiteSpace(effectiveInference.Device) ? effectiveInference.Device : "cpu")}, threads={effectiveInference.IntraOpThreads}/{effectiveInference.LogicalCores} ({effectiveInference.ThreadSource}), interOp={effectiveInference.InterOpThreads}, graph={effectiveInference.GraphOptimization}");
Console.WriteLine($"[INFO] Đang chạy trên: {detector.ActiveDeviceId.ToUpperInvariant()} · {detector.ActiveDeviceName} ({detector.ActiveProvider})");

// cam1 (front_line: z = -1.963 < 0) => PHẢI sang TRÁI (RightToLeft).
// cam2 (front_line_close: z = +1.9 > 0) => TRÁI sang PHẢI (LeftToRight).
// bottle_conveyor.mp4 => TRÁI sang PHẢI (LeftToRight).
const string VideoBenchmarkDirection = "RightToLeft";
const string BottleVideoDirection = "LeftToRight";
const string Cam2VideoDirection = "LeftToRight";
string activeMode = initialMode;
bool realTimePacing = true;
object pipelineLock = new();
var conveyorClock = Stopwatch.StartNew();
long processedFrames = 0;
long skippedFrames = 0;
double sumInferMs = 0;
long runDetections = 0;
long lastProcessedFrameIdx = -1;

var benchmarkStore = new BenchmarkStore();
var benchmarkRunner = new BenchmarkBatchRunner(benchmarkStore);
Console.WriteLine($"[INFO] File lưu benchmark: {benchmarkStore.FilePath}");

var tracker = new ByteTracker(settings.Tracker);
var trailStore = new TrackTrailStore(settings.Trail);
var counter = new LineCounter(settings.Counter);
counter.SetDirection(activeMode == "video" ? VideoBenchmarkDirection : rtspDefaultDirection);

var cam2CounterSettings = new CounterSettings
{
    LineOrientation = settings.Counter.LineOrientation,
    LinePositionRatio = settings.Counter.LinePositionRatio,
    Direction = Cam2VideoDirection,
    MinTrackHits = settings.Counter.MinTrackHits,
    LogCsvPath = settings.Counter.LogCsvPath,
};
var tracker2 = new ByteTracker(settings.Tracker);
var trailStore2 = new TrackTrailStore(settings.Trail);
var counter2 = new LineCounter(cam2CounterSettings);
var fusionCounter = new DualCamFusionCounter();
fusionCounter.ClusterCommitted += ev =>
{
    if (!ev.HasMismatch) return;
    var voteText = string.Join(", ", ev.Votes.Select(kv => $"{kv.Key}:{kv.Value}"));
    Console.WriteLine(
        $"[FUSION MISMATCH] frames {ev.StartFrame}..{ev.EndFrame} ({ev.WinningClass}) | " +
        $"U: C1={ev.UpperCam1}/C2={ev.UpperCam2} | L: C1={ev.LowerCam1}/C2={ev.LowerCam2} | " +
        $"fused={ev.FusedCount} | votes=[{voteText}]");
};
void ConfigureFusionWindowForVideo()
{
    if (dualVideo is null || dualVideo.TotalFrames <= 0)
    {
        fusionCounter.ConfigureWindow(
            DualCamFusionCounter.DefaultClusterWindowFrames,
            DualCamFusionCounter.DefaultIdleGapFrames);
        return;
    }

    var (windowFrames, idleGapFrames) = DualCamFusionCounter.ComputeWindowForVideo(
        dualVideo.TotalFrames,
        paintlineGt.NumClusters);
    fusionCounter.ConfigureWindow(windowFrames, idleGapFrames);
    double fps = dualVideo.Fps > 0 ? dualVideo.Fps : 30.0;
    Console.WriteLine(
        $"[INFO] Fusion window: {windowFrames} frames ({windowFrames / fps:F1}s), " +
        $"idleGap: {idleGapFrames} frames ({idleGapFrames / fps:F1}s) " +
        $"({dualVideo.TotalFrames} frames / {paintlineGt.NumClusters} chùm)");
}
if (activeMode == "video" && dualVideo is not null)
{
    ConfigureFusionWindowForVideo();
}

var logger = new ProductLogService(settings.Counter.LogCsvPath);

var state = new DashboardState();
state.AttachRuntime(runtime);
state.SetModel(initialModel.Id, initialModel.Name);
state.SetDevice(detector.ActiveDeviceId, detector.ActiveDeviceKind, detector.ActiveDeviceName, detector.ActiveProvider);
state.SetMode(activeMode, counter.Direction);
ApplySourceState(activeMode);

// Ping định kỳ tới host camera (chỉ bật khi ở chế độ RTSP).
using var cameraReachability = new CameraReachabilityMonitor(
    (ok, ms, host) => state.SetCameraPing(ok, ms, host));
UpdatePingTarget(activeMode);

void ApplySourceState(string mode)
{
    if (mode == "video" && dualVideo is not null)
    {
        state.SetSource(dualVideo.SourceName, "VIDEO", settings.VideoSource.RtspUrl);
    }
    else if (mode == "bottle" && bottleVideo is not null)
    {
        state.SetSource(bottleVideo.SourceName, "BOTTLE", settings.VideoSource.RtspUrl);
    }
    else
    {
        state.SetSource(
            videoSource.SourceName,
            settings.VideoSource.Type,
            string.Equals(settings.VideoSource.Type, "RTSP", StringComparison.OrdinalIgnoreCase)
                ? settings.VideoSource.RtspUrl
                : null);
    }
}

void UpdatePingTarget(string mode)
{
    if (mode == "rtsp" && string.Equals(settings.VideoSource.Type, "RTSP", StringComparison.OrdinalIgnoreCase))
    {
        cameraReachability.SetTarget(CameraReachabilityMonitor.ExtractHost(settings.VideoSource.RtspUrl));
    }
    else
    {
        cameraReachability.SetTarget(null);
        state.SetCameraPing(null, null, null);
    }
}

void ResetPipelineState()
{
    lock (pipelineLock)
    {
        counter.Reset();
        tracker.Reset();
        trailStore.Clear();
        counter2.Reset();
        tracker2.Reset();
        trailStore2.Clear();
        fusionCounter.Reset();
        paintlineGt.Reset();
        bottleGt.Reset();
        processedFrames = 0;
        skippedFrames = 0;
        sumInferMs = 0;
        runDetections = 0;
        lastProcessedFrameIdx = -1;
        conveyorClock.Restart();
        if (activeMode == "video" && dualVideo is not null)
        {
            dualVideo.ResetToStart();
            ConfigureFusionWindowForVideo();
        }
        else if (activeMode == "bottle" && bottleVideo is not null)
        {
            bottleVideo.ResetToStart();
        }
        state.Reset();
        state.SetMode(activeMode, counter.Direction);
        state.SetPacingMetrics(realTimePacing, 0, 0, 0, 0);
    }
}

async Task<ModeSwitchResult> SwitchModeAsync(string targetMode, bool? nextRealTimePacing = null)
{
    var mode = targetMode.Trim().ToLowerInvariant();
    if (mode == "video")
    {
        if (dualVideo is null)
        {
            return new ModeSwitchResult(false, activeMode, "Chưa có cặp file video đồng bộ cam1/cam2 trong data/.");
        }

        lock (pipelineLock)
        {
            if (!dualVideo.IsOpened && !dualVideo.Open())
            {
                return new ModeSwitchResult(false, activeMode, "Không mở được cặp file video đồng bộ.");
            }

            activeMode = "video";
            if (nextRealTimePacing.HasValue)
            {
                realTimePacing = nextRealTimePacing.Value;
            }

            counter.SetDirection(VideoBenchmarkDirection);
            counter.Reset();
            tracker.Reset();
            trailStore.Clear();
            counter2.Reset();
            tracker2.Reset();
            trailStore2.Clear();
            fusionCounter.Reset();
            paintlineGt.Reset();
            dualVideo.ResetToStart();
            ConfigureFusionWindowForVideo();
            processedFrames = 0;
            skippedFrames = 0;
            sumInferMs = 0;
            runDetections = 0;
            conveyorClock.Restart();
            state.Reset();
            state.SetMode("video", counter.Direction);
            state.SetPacingMetrics(realTimePacing, 0, 0, 0, 0);
            ApplySourceState("video");
            UpdatePingTarget("video");
        }

        Console.WriteLine($"[INFO] Đã chuyển sang chế độ Video Benchmark đồng bộ (direction={counter.Direction}, realTimeSkip={realTimePacing})");
        return new ModeSwitchResult(true, "video", null, dualVideo.SourceName, realTimePacing);
    }

    if (mode == "bottle")
    {
        if (bottleVideo is null)
        {
            return new ModeSwitchResult(false, activeMode, "Chưa có file data/bottle_conveyor.mp4 để chạy demo chai vuông.");
        }

        string? warning = null;
        var bottleModel = catalog.FirstOrDefault(m =>
            m.Id.Contains("bottle", StringComparison.OrdinalIgnoreCase)
            || m.Path.Contains("bottle", StringComparison.OrdinalIgnoreCase));
        if (bottleModel is not null && !string.Equals(state.Snapshot().ModelId, bottleModel.Id, StringComparison.OrdinalIgnoreCase))
        {
            var swRes = await detector.SwitchAsync(bottleModel);
            if (swRes.Ok)
            {
                state.SetModel(bottleModel.Id, bottleModel.Name);
                Console.WriteLine($"[INFO] Tự động đổi sang model chai vuông: {bottleModel.Name}");
            }
            else
            {
                warning = $"Không nạp được model {bottleModel.Name}: {swRes.Error}";
            }
        }
        else if (bottleModel is null)
        {
            warning = "Chưa có model yolox_tiny_bottle.onnx trong models/model.json — đang chạy với model hiện tại (chưa nhận diện đúng lớp rounded_bottle).";
        }

        lock (pipelineLock)
        {
            if (!bottleVideo.IsOpened && !bottleVideo.Open())
            {
                return new ModeSwitchResult(false, activeMode, "Không mở được file video data/bottle_conveyor.mp4.");
            }

            activeMode = "bottle";
            if (nextRealTimePacing.HasValue)
            {
                realTimePacing = nextRealTimePacing.Value;
            }

            counter.SetDirection(BottleVideoDirection);
            counter.Reset();
            tracker.Reset();
            trailStore.Clear();
            counter2.Reset();
            tracker2.Reset();
            trailStore2.Clear();
            fusionCounter.Reset();
            paintlineGt.Reset();
            bottleGt.Reset();
            bottleVideo.ResetToStart();
            processedFrames = 0;
            skippedFrames = 0;
            sumInferMs = 0;
            runDetections = 0;
            lastProcessedFrameIdx = -1;
            conveyorClock.Restart();
            state.Reset();
            state.SetMode("bottle", counter.Direction);
            state.SetPacingMetrics(realTimePacing, 0, 0, 0, 0);
            ApplySourceState("bottle");
            UpdatePingTarget("bottle");
        }

        Console.WriteLine($"[INFO] Đã chuyển sang chế độ Demo Chai Vuông (direction={counter.Direction}, GT={bottleGt.CountPerLoop}/vòng, realTimeSkip={realTimePacing})");
        return new ModeSwitchResult(true, "bottle", null, bottleVideo.SourceName, realTimePacing, warning);
    }

    if (mode == "rtsp")
    {
        var nextSettings = videoSource.CurrentSettings;
        nextSettings.Type = "RTSP";
        if (string.IsNullOrWhiteSpace(nextSettings.RtspUrl))
        {
            nextSettings.RtspUrl = "rtsp://admin:123456@127.0.0.1:554/front_line";
        }

        var res = await videoSource.SwitchAsync(nextSettings);
        if (!res.Ok)
        {
            return new ModeSwitchResult(false, activeMode, res.Error ?? "Không thể kết nối RTSP.");
        }

        lock (pipelineLock)
        {
            settings.VideoSource.Type = "RTSP";
            settings.VideoSource.RtspUrl = nextSettings.RtspUrl;
            activeMode = "rtsp";
            counter.SetDirection(rtspDefaultDirection);
            counter.Reset();
            tracker.Reset();
            trailStore.Clear();
            counter2.Reset();
            tracker2.Reset();
            trailStore2.Clear();
            fusionCounter.Reset();
            paintlineGt.Reset();
            processedFrames = 0;
            skippedFrames = 0;
            sumInferMs = 0;
            runDetections = 0;
            conveyorClock.Restart();
            state.Reset();
            state.SetMode("rtsp", counter.Direction);
            state.SetPacingMetrics(false, 0, 0, 0, 0);
            ApplySourceState("rtsp");
            UpdatePingTarget("rtsp");
        }

        Console.WriteLine($"[INFO] Đã chuyển sang chế độ RTSP Live: {videoSource.SourceName} (direction={counter.Direction})");
        return new ModeSwitchResult(true, "rtsp", null, videoSource.SourceName, false);
    }

    return new ModeSwitchResult(false, activeMode, $"Chế độ không hợp lệ: {targetMode}");
}

async Task<VideoSourceSwitchResult> SwitchRtspAsync(string rtspUrl)
{
    var nextSettings = videoSource.CurrentSettings;
    nextSettings.Type = "RTSP";
    nextSettings.RtspUrl = rtspUrl;

    var result = await videoSource.SwitchAsync(nextSettings);
    if (!result.Ok)
    {
        Console.Error.WriteLine($"[WARN] Đổi link RTSP thất bại ({rtspUrl}): {result.Error}");
        return result;
    }

    lock (pipelineLock)
    {
        settings.VideoSource.Type = "RTSP";
        settings.VideoSource.RtspUrl = rtspUrl;
        activeMode = "rtsp";
        counter.SetDirection(rtspDefaultDirection);
        state.SetMode("rtsp", counter.Direction);
        ApplySourceState("rtsp");
        UpdatePingTarget("rtsp");
    }

    try
    {
        RuntimeRtspStore.Save(rtspUrl);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[WARN] Không lưu được link RTSP mới: {ex.Message}");
    }

    Console.WriteLine($"[INFO] Đã đổi nguồn video RTSP: {videoSource.SourceName}");
    return result;
}

async Task<DetectorSwitchResult> SwitchModelAsync(string modelId)
{
    var entry = catalog.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
    if (entry is null)
    {
        return new DetectorSwitchResult(false, $"Không có model '{modelId}' trong danh mục.");
    }

    var result = await detector.SwitchAsync(entry);
    if (!result.Ok)
    {
        Console.Error.WriteLine($"[WARN] Đổi model thất bại ({entry.Name}): {result.Error}");
        return result;
    }

    state.SetModel(entry.Id, entry.Name);
    if (!benchmarkRunner.IsRunning && activeMode is "video" or "bottle")
    {
        // Đảm bảo đổi model thủ công ở chế độ Video Benchmark / Demo Chai Vuông luôn bắt đầu lại từ frame 0 để GT và bộ đếm khớp pha 100%.
        ResetPipelineState();
    }
    try
    {
        RuntimeModelStore.Save(entry.Id);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[WARN] Không lưu được lựa chọn model: {ex.Message}");
    }

    Console.WriteLine($"[INFO] Đã đổi model: {entry.Name} ({entry.Path})");
    return result;
}

async Task<DeviceSwitchResult> SwitchDeviceAsync(string deviceId)
{
    var target = devices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
    if (target is null)
    {
        return new DeviceSwitchResult(false, $"Không tìm thấy thiết bị '{deviceId}'.");
    }

    if (!target.Available)
    {
        return new DeviceSwitchResult(false,
            string.IsNullOrWhiteSpace(target.UnavailableReason)
                ? $"Thiết bị '{target.Label}' không khả dụng trên máy này."
                : target.UnavailableReason);
    }

    var result = await detector.SwitchDeviceAsync(target);
    if (!result.Ok)
    {
        Console.Error.WriteLine($"[WARN] Đổi thiết bị thất bại ({target.Label}): {result.Error}");
        return result;
    }

    state.SetDevice(
        result.DeviceId ?? detector.ActiveDeviceId,
        result.DeviceKind ?? detector.ActiveDeviceKind,
        result.DeviceName ?? detector.ActiveDeviceName,
        result.Provider ?? detector.ActiveProvider);

    if (!benchmarkRunner.IsRunning && activeMode is "video" or "bottle")
    {
        // Reset pipeline để FPS / Infer ms / GT phản ánh sạch sẽ thiết bị mới.
        ResetPipelineState();
    }

    if (!result.FellBackToCpu)
    {
        try
        {
            RuntimeDeviceStore.Save(target.Id);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[WARN] Không lưu được lựa chọn thiết bị: {ex.Message}");
        }
    }

    Console.WriteLine($"[INFO] Đã đổi thiết bị: {result.DeviceKind?.ToUpperInvariant()} · {result.DeviceName} ({result.Provider})");
    return result;
}

var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    try
    {
        var path = Path.Combine(AppContext.BaseDirectory, "crash.log");
        File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.ExceptionObject}{Environment.NewLine}");
    }
    catch
    {
    }
};

TaskScheduler.UnobservedTaskException += (_, e) =>
{
    try
    {
        var path = Path.Combine(AppContext.BaseDirectory, "crash.log");
        File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] (task) {e.Exception}{Environment.NewLine}");
    }
    catch
    {
    }

    e.SetObserved();
};

DashboardServer? dashboard = null;
using PreviewEncoderWorker? previewEncoder = settings.Dashboard.Enabled
    ? new PreviewEncoderWorker(state, settings.Dashboard.PreviewWidth, settings.Dashboard.JpegQuality)
    : null;
if (settings.Dashboard.Enabled)
{
    try
    {
        dashboard = await DashboardServer.StartAsync(
            settings.Dashboard,
            state,
            runtime,
            ResetPipelineState,
            SwitchRtspAsync,
            SwitchModelAsync,
            catalog,
            cts.Token,
            switchMode: SwitchModeAsync,
            getVideoGroundTruth: () => paintlineGt.Snapshot("video-loop"),
            dualVideoAvailable: dualVideoAvailable,
            cam1VideoPath: cam1VideoPath,
            cam2VideoPath: cam2VideoPath,
            bottleVideoAvailable: bottleVideoAvailable,
            bottleVideoPath: bottleVideoPath,
            getBottleGroundTruth: () => bottleGt.Snapshot("bottle-labels"),
            benchmarkStore: benchmarkStore,
            benchmarkRunner: benchmarkRunner,
            devices: devices,
            switchDevice: SwitchDeviceAsync,
            getMachineReport: () =>
            {
                var snap = state.Snapshot();
                return MachineInspector.Inspect(settings, devices, snap.DeviceId, snap.DeviceProvider);
            });
        Console.WriteLine($"[INFO] Dashboard: {dashboard.Url}");
        Console.WriteLine($"[INFO] MJPEG Cam1: {dashboard.Url.TrimEnd('/')}/stream.mjpg");
        Console.WriteLine($"[INFO] MJPEG Cam2: {dashboard.Url.TrimEnd('/')}/cam2.mjpg");
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[ERROR] Không khởi động được web dashboard: {ex.Message}");
        Console.Error.WriteLine("[ERROR] Cổng Dashboard__Url đã bị chương trình khác chiếm. Dùng cổng khác, ví dụ: make up DASHBOARD_URL=http://127.0.0.1:9000/");
        Environment.ExitCode = 2;
        return;
    }
}

Console.WriteLine($"[INFO] Hệ thống bắt đầu chạy (mode={activeMode}, direction={counter.Direction}). Nhấn Ctrl+C để dừng.");

var sw = Stopwatch.StartNew();
var frameTimer = Stopwatch.StartNew();
var inferSw = new Stopwatch();
int frameCount = 0;
double currentFps = 0;
conveyorClock.Restart();

try
{
    while (!cts.Token.IsCancellationRequested)
    {
        // Khi Benchmark All đang nạp model hoặc khôi phục model ban đầu: tạm dừng xử lý frame để tránh tranh chấp detector.
        if (benchmarkRunner.ShouldPausePipelineLoop)
        {
            Thread.Sleep(25);
            continue;
        }

        // Warmup 1 cặp frame sau khi nạp model mới để chi phí biên dịch đồ thị (OpenVINO/ORT) không làm sai lệch số liệu.
        if (benchmarkRunner.NeedsWarmupFrame && dualVideo is not null)
        {
            if (dualVideo.TryReadPair(out var wf1, out var wf2, out _, out _))
            {
                using (wf1)
                using (wf2)
                {
                    var wcfg = runtime.Snapshot();
                    detector.ConfidenceThreshold = wcfg.ConfidenceThreshold;
                    detector.IouThreshold = wcfg.IouThreshold;
                    _ = detector.Detect(wf1);
                    _ = detector.Detect(wf2);
                }
            }

            frameCount = 0;
            currentFps = 0;
            sw.Restart();
            benchmarkRunner.NotifyWarmupComplete(ResetPipelineState);
            continue;
        }

        frameTimer.Restart();
        string modeSnapshot;
        bool rtPacingSnapshot;
        lock (pipelineLock)
        {
            modeSnapshot = activeMode;
            rtPacingSnapshot = benchmarkRunner.IsMeasuringCurrentModel
                ? benchmarkRunner.CurrentRealTimePacing
                : realTimePacing;
        }

        Mat? frame = null;
        Mat? cam2Frame = null;
        long frameIdx = 0;
        long loopCount = 1;
        long frameSkipped = 0;
        double targetFrameMs = 0;

        if (modeSnapshot == "video" && dualVideo is not null)
        {
            double videoFps = dualVideo.Fps > 0 ? dualVideo.Fps : 30.0;
            if (rtPacingSnapshot)
            {
                double elapsedSec;
                lock (pipelineLock)
                {
                    elapsedSec = conveyorClock.Elapsed.TotalSeconds;
                }

                // Kiểm tra kết thúc thời lượng benchmark theo đồng hồ dây chuyền thực tế.
                if (benchmarkRunner.IsMeasuringCurrentModel && elapsedSec >= benchmarkRunner.CurrentDurationSec)
                {
                    CompleteCurrentBenchmark(elapsedSec);
                    continue;
                }

                long targetFrameIdx = (long)Math.Floor(elapsedSec * videoFps);
                if (!dualVideo.TryReadPairAtFrame(targetFrameIdx, out var f1, out var f2, out frameIdx, out loopCount, out frameSkipped))
                {
                    // Chạy nhanh hơn tốc độ dây chuyền thật: nghỉ 1ms để tránh timer Windows làm trễ >15ms.
                    Thread.Sleep(1);
                    continue;
                }

                frame = f1;
                cam2Frame = f2;
            }
            else
            {
                if (!dualVideo.TryReadPair(out var f1, out var f2, out frameIdx, out loopCount))
                {
                    Thread.Sleep(20);
                    continue;
                }

                frame = f1;
                cam2Frame = f2;
                targetFrameMs = 1000.0 / videoFps;
            }
        }
        else if (modeSnapshot == "bottle" && bottleVideo is not null)
        {
            double videoFps = bottleVideo.Fps > 0 ? bottleVideo.Fps : 30.0;
            if (rtPacingSnapshot)
            {
                double elapsedSec;
                lock (pipelineLock)
                {
                    elapsedSec = conveyorClock.Elapsed.TotalSeconds;
                }

                long targetFrameIdx = (long)Math.Floor(elapsedSec * videoFps);
                if (!bottleVideo.TryReadAtFrame(targetFrameIdx, out var f1, out frameIdx, out loopCount, out frameSkipped))
                {
                    Thread.Sleep(1);
                    continue;
                }

                frame = f1;
            }
            else
            {
                if (!bottleVideo.TryRead(out var f1, out frameIdx, out loopCount))
                {
                    Thread.Sleep(20);
                    continue;
                }

                frame = f1;
                targetFrameMs = 1000.0 / videoFps;
            }
        }
        else
        {
            if (!videoSource.TryReadFrame(out var f1))
            {
                Thread.Sleep(5);
                continue;
            }

            frame = f1;
        }

        Mat? frameToDispose = frame;
        Mat? cam2ToDispose = cam2Frame;
        try
        {
            var cfg = runtime.Snapshot();
            detector.ConfidenceThreshold = cfg.ConfidenceThreshold;
            detector.IouThreshold = cfg.IouThreshold;

            inferSw.Restart();
            var detections = detector.Detect(frame);
            var detections2 = cam2Frame is not null ? detector.Detect(cam2Frame) : null;
            inferSw.Stop();
            double lastInferMs = inferSw.Elapsed.TotalMilliseconds;

            List<STrack> tracks;
            List<STrack>? tracks2 = null;
            List<CountEvent> events;
            GroundTruthSnapshot? gtSnap = null;
            bool shouldCompleteBench = false;
            double benchConveyorElapsed = 0;

            lock (pipelineLock)
            {
                // Bỏ qua nếu chế độ vừa bị đổi trong lúc inference frame cũ.
                if (activeMode != modeSnapshot)
                {
                    continue;
                }

                processedFrames++;
                skippedFrames += frameSkipped;
                sumInferMs += lastInferMs;
                runDetections += detections.Count + (detections2?.Count ?? 0);

                int frameStep = modeSnapshot is "video" or "bottle" && lastProcessedFrameIdx >= 0
                    ? (int)Math.Clamp(frameIdx - lastProcessedFrameIdx, 1, 30)
                    : 1;
                lastProcessedFrameIdx = frameIdx;

                tracks = tracker.Update(detections, frameStep);
                var trailSettings = new TrailSettings
                {
                    Enabled = cfg.TrailsEnabled,
                    MaxPoints = cfg.TrailLength,
                    Thickness = settings.Trail.Thickness,
                    ShowDistance = settings.Trail.ShowDistance,
                    KeepLostFrames = settings.Trail.KeepLostFrames,
                };
                trailStore.MaxPoints = cfg.TrailLength;
                trailStore2.MaxPoints = cfg.TrailLength;
                if (cfg.TrailsEnabled)
                {
                    trailStore.Update(tracks);
                }
                else
                {
                    trailStore.Clear();
                    trailStore2.Clear();
                }

                double currentVideoFps = modeSnapshot == "video" && dualVideo is not null && dualVideo.Fps > 0
                    ? dualVideo.Fps
                    : modeSnapshot == "bottle" && bottleVideo is not null && bottleVideo.Fps > 0
                        ? bottleVideo.Fps
                        : 30.0;
                long counterFrameIdx = modeSnapshot is "video" or "bottle" ? frameIdx : -1;
                events = counter.Update(tracks, frame.Width, frame.Height, counterFrameIdx, currentVideoFps);
                if (events.Count > 0)
                {
                    logger.LogEvents(events);
                    var trackMap1 = tracks.ToDictionary(t => t.TrackId);
                    foreach (var ev in events)
                    {
                        state.AddCount(ev);
                        float normY = trackMap1.TryGetValue(ev.TrackId, out var tr)
                            ? tr.Center.Y / Math.Max(1f, frame.Height)
                            : 0.5f;
                        fusionCounter.AddEvent(1, frameIdx, normY, ev.ClassName);
                        Console.WriteLine($"[COUNT C1] {ev.Timestamp:HH:mm:ss} | ID #{ev.TrackId} ({ev.ClassName}) | Tổng C1: {ev.TotalCount}");
                    }
                }

                if (cam2Frame is not null && detections2 is not null)
                {
                    tracks2 = tracker2.Update(detections2, frameStep);
                    if (cfg.TrailsEnabled)
                    {
                        trailStore2.Update(tracks2);
                    }

                    var events2 = counter2.Update(tracks2, cam2Frame.Width, cam2Frame.Height, counterFrameIdx, currentVideoFps);
                    if (events2.Count > 0)
                    {
                        var trackMap2 = tracks2.ToDictionary(t => t.TrackId);
                        foreach (var ev2 in events2)
                        {
                            float normY2 = trackMap2.TryGetValue(ev2.TrackId, out var tr2)
                                ? tr2.Center.Y / Math.Max(1f, cam2Frame.Height)
                                : 0.5f;
                            fusionCounter.AddEvent(2, frameIdx, normY2, ev2.ClassName);
                        }
                    }

                    fusionCounter.AdvanceFrame(frameIdx);
                }

                double conveyorElapsedSec = conveyorClock.Elapsed.TotalSeconds;
                if (modeSnapshot == "video" && dualVideo is not null)
                {
                    gtSnap = paintlineGt.UpdateForFrame(frameIdx, dualVideo.Fps, dualVideo.TotalFrames);
                    state.SetLoopProgress(gtSnap.FrameIdx, gtSnap.TotalFrames, gtSnap.LoopCount, gtSnap.SimTimeSec, gtSnap.VideoFps);
                    state.SetGroundTruth(gtSnap.GroundTruth, gtSnap.Clusters, gtSnap.ByClass);
                    if (!rtPacingSnapshot && dualVideo.Fps > 0)
                    {
                        conveyorElapsedSec = frameIdx / dualVideo.Fps;
                    }
                }
                else if (modeSnapshot == "bottle" && bottleVideo is not null)
                {
                    gtSnap = bottleGt.UpdateForFrame(frameIdx, bottleVideo.Fps, bottleVideo.TotalFrames);
                    state.SetLoopProgress(gtSnap.FrameIdx, gtSnap.TotalFrames, gtSnap.LoopCount, gtSnap.SimTimeSec, gtSnap.VideoFps);
                    state.SetGroundTruth(gtSnap.GroundTruth, gtSnap.Clusters, gtSnap.ByClass);
                    if (!rtPacingSnapshot && bottleVideo.Fps > 0)
                    {
                        conveyorElapsedSec = frameIdx / bottleVideo.Fps;
                    }
                }

                double avgInferMs = processedFrames > 0 ? sumInferMs / processedFrames : 0;
                state.SetPacingMetrics(rtPacingSnapshot, processedFrames, skippedFrames, avgInferMs, conveyorElapsedSec);

                var fusion = fusionCounter.Snapshot();
                state.SetDualCamMetrics(
                    counter.TotalCount,
                    counter2.TotalCount,
                    modeSnapshot == "video" ? fusion.FusionTotal : counter.TotalCount,
                    tracker.TotalIdsCreated,
                    tracker2.TotalIdsCreated,
                    tracks2?.Count ?? 0,
                    fusion.Cam1ByClass,
                    fusion.Cam2ByClass,
                    fusion.FusionByClass);

                frameCount++;
                if (sw.ElapsedMilliseconds >= 1000)
                {
                    currentFps = frameCount * 1000.0 / sw.ElapsedMilliseconds;
                    frameCount = 0;
                    sw.Restart();
                }

                if (benchmarkRunner.IsMeasuringCurrentModel)
                {
                    double wallSec = conveyorClock.Elapsed.TotalSeconds;
                    double liveFps = currentFps > 0 ? currentFps : (wallSec > 0.2 ? processedFrames / wallSec : 0);
                    benchmarkRunner.ReportProgress(conveyorElapsedSec, processedFrames, skippedFrames, liveFps, avgInferMs);
                    if (conveyorElapsedSec >= benchmarkRunner.CurrentDurationSec)
                    {
                        shouldCompleteBench = true;
                        benchConveyorElapsed = conveyorElapsedSec;
                    }
                }

                // Tách toàn bộ vẽ box/trail/HUD và nén JPEG sang luồng nền (không chặn vòng lặp inference CPU/VGA/iGPU).
                bool encodeCam1 = settings.Dashboard.Enabled && (state.HasCam1Viewers || frameIdx % 15 == 0);
                bool encodeCam2 = settings.Dashboard.Enabled && cam2Frame is not null && (state.HasCam2Viewers || frameIdx == 0);

                if (previewEncoder is not null && (encodeCam1 || encodeCam2) && previewEncoder.CanAccept)
                {
                    var t1Snap = new TrackRenderSnapshot[tracks.Count];
                    for (int i = 0; i < tracks.Count; i++)
                    {
                        var t = tracks[i];
                        t1Snap[i] = new TrackRenderSnapshot(t.TrackId, t.ClassName, t.Confidence, t.BoundingBox, t.Center);
                    }

                    TrackRenderSnapshot[]? t2Snap = null;
                    if (encodeCam2 && tracks2 is not null)
                    {
                        t2Snap = new TrackRenderSnapshot[tracks2.Count];
                        for (int i = 0; i < tracks2.Count; i++)
                        {
                            var t = tracks2[i];
                            t2Snap[i] = new TrackRenderSnapshot(t.TrackId, t.ClassName, t.Confidence, t.BoundingBox, t.Center);
                        }
                    }

                    Mat? handoff1 = null;
                    if (encodeCam1)
                    {
                        if (showWindow)
                        {
                            handoff1 = frame.Clone();
                        }
                        else
                        {
                            handoff1 = frame;
                            frameToDispose = null;
                        }
                    }

                    Mat? handoff2 = null;
                    if (encodeCam2 && cam2Frame is not null && t2Snap is not null)
                    {
                        handoff2 = cam2Frame;
                        cam2ToDispose = null;
                    }

                    previewEncoder.TryEnqueue(new PreviewRenderJob
                    {
                        Cam1Frame = handoff1,
                        Cam2Frame = handoff2,
                        Cam1Tracks = t1Snap,
                        Cam2Tracks = t2Snap,
                        Cam1Trails = encodeCam1 && cfg.TrailsEnabled ? trailStore.Snapshot() : [],
                        Cam2Trails = encodeCam2 && cfg.TrailsEnabled ? trailStore2.Snapshot() : null,
                        Cam1CounterSettings = settings.Counter,
                        Cam2CounterSettings = cam2CounterSettings,
                        TrailSettings = trailSettings,
                        Config = cfg,
                        FilteredDetections = cfg.ShowFiltered ? detector.LastSuppressedDetections : null,
                        Cam1Total = counter.TotalCount,
                        Cam2Total = counter2.TotalCount,
                        FusionTotal = fusion.FusionTotal,
                        Fps = currentFps,
                        GroundTruth = gtSnap,
                    });
                }

                if (showWindow)
                {
                    FrameRenderer.Draw(frame, tracks, counter, settings.Counter, currentFps, trailStore, trailSettings,
                        new RenderOptions
                        {
                            ShowBoxes = cfg.ShowBoxes,
                            ShowLine = cfg.ShowLine,
                            ShowHud = cfg.ShowHud,
                            ShowFiltered = cfg.ShowFiltered,
                            FilteredDetections = detector.LastSuppressedDetections,
                        });
                }

                state.PublishFrame(null, currentFps, tracks.Count, detections.Count + (detections2?.Count ?? 0));
            }

            if (shouldCompleteBench)
            {
                CompleteCurrentBenchmark(benchConveyorElapsed);
                continue;
            }

            if (showWindow)
            {
                Cv2.ImShow(settings.Display.WindowName, frame);
                int key = Cv2.WaitKey(1);
                if (key == 'q' || key == 'Q' || key == 27)
                {
                    break;
                }
            }

            // Chỉ sleep khi ở chế độ tuần tự (không skip) và chạy nhanh hơn FPS gốc của video.
            if (!rtPacingSnapshot && targetFrameMs > 0)
            {
                double remainMs = targetFrameMs - frameTimer.Elapsed.TotalMilliseconds;
                if (remainMs >= 2)
                {
                    Thread.Sleep((int)remainMs);
                }
            }
        }
        finally
        {
            frameToDispose?.Dispose();
            cam2ToDispose?.Dispose();
        }
    }
}
finally
{
    if (showWindow)
    {
        Cv2.DestroyAllWindows();
    }

    if (dashboard is not null)
    {
        await dashboard.DisposeAsync();
    }
}

Console.WriteLine($"[INFO] Đã dừng. Tổng sản phẩm đếm được: {counter.TotalCount}");

void CompleteCurrentBenchmark(double conveyorElapsedSec)
{
    BenchmarkMetricsSnapshot snapshot;
    lock (pipelineLock)
    {
        fusionCounter.Flush();
        var fusion = fusionCounter.Snapshot();
        var gt = paintlineGt.Snapshot("video-loop");
        double wallElapsed = conveyorClock.Elapsed.TotalSeconds;
        double avgInfer = processedFrames > 0 ? sumInferMs / processedFrames : 0;
        snapshot = new BenchmarkMetricsSnapshot(
            WallElapsedSec: wallElapsed,
            ConveyorElapsedSec: conveyorElapsedSec,
            ProcessedFrames: processedFrames,
            SkippedFrames: skippedFrames,
            AvgInferMs: avgInfer,
            TotalDetections: runDetections,
            Cam1Count: fusion.Cam1Total > 0 ? fusion.Cam1Total : counter.TotalCount,
            Cam2Count: fusion.Cam2Total,
            FusionCount: fusion.FusionTotal,
            TotalTrackIds: tracker.TotalIdsCreated + tracker2.TotalIdsCreated,
            GroundTruth: gt.GroundTruth,
            Cam1ByClass: fusion.Cam1ByClass,
            Cam2ByClass: fusion.Cam2ByClass,
            FusionByClass: fusion.FusionByClass,
            GroundTruthByClass: gt.ByClass,
            Device: detector.ActiveDeviceId,
            Provider: detector.ActiveProvider);
    }

    benchmarkRunner.CompleteCurrentModel(snapshot);
}

static SwitchableDetector OpenInitialDetector(
    AppSettings settings,
    IReadOnlyList<ModelCatalogEntry> catalog,
    ComputeDeviceInfo initialDevice,
    out ModelCatalogEntry model)
{
    model = ModelCatalog.ResolveInitial(catalog, RuntimeModelStore.Load(), settings.Model);
    try
    {
        return new SwitchableDetector(settings.Model, model, initialDevice, settings.Inference);
    }
    catch (Exception ex) when (model.Id != ModelCatalog.ImplicitId)
    {
        Console.Error.WriteLine($"[WARN] Không nạp được model đã lưu '{model.Name}': {ex.Message} - dùng model mặc định.");
        RuntimeModelStore.Clear();
        model = ModelCatalog.ResolveInitial(catalog, null, settings.Model);
        return new SwitchableDetector(settings.Model, model, initialDevice, settings.Inference);
    }
}
