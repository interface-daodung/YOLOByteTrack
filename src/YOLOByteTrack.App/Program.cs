using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using OpenCvSharp;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Counting;
using YOLOByteTrack.App.Detection;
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
        case "--help" or "-h":
            Console.WriteLine("""
                Cách dùng: YOLOByteTrack.App [--web] [--no-window] [--mode video|rtsp]

                  --web        bật web dashboard (MJPEG + API thống kê)
                  --no-window  không mở cửa sổ OpenCV (dùng khi chạy như service)
                  --mode       chọn chế độ khởi động: video (Dual MP4 đồng bộ) hoặc rtsp

                Có thể ghi đè appsettings.json bằng biến môi trường, ví dụ:
                  VideoSource__Mode=video
                  VideoSource__Type=RTSP
                  VideoSource__RtspUrl=rtsp://admin:123456@192.168.1.100:554/stream
                  Dashboard__Enabled=true
                """);
            return;
    }
}

var (cam1VideoPath, cam2VideoPath) = DualVideoFileSource.FindDefaultVideos(
    Directory.GetCurrentDirectory(),
    AppContext.BaseDirectory,
    Path.GetDirectoryName(settings.VideoSource.FilePath));
bool dualVideoAvailable = cam1VideoPath is not null && cam2VideoPath is not null;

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
using var detector = OpenInitialDetector(settings, catalog, out var initialModel);
Console.WriteLine($"[INFO] Model: {initialModel.Name} ({initialModel.Path})");

// cam1 (front_line: z = -1.963 < 0) => PHẢI sang TRÁI (RightToLeft).
// cam2 (front_line_close: z = +1.9 > 0) => TRÁI sang PHẢI (LeftToRight).
const string VideoBenchmarkDirection = "RightToLeft";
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
    LogCsvPath = settings.Counter.LogCsvPath,
};
var tracker2 = new ByteTracker(settings.Tracker);
var trailStore2 = new TrackTrailStore(settings.Trail);
var counter2 = new LineCounter(cam2CounterSettings);
var fusionCounter = new DualCamFusionCounter(clusterWindowFrames: 52, idleGapFrames: 24);

var logger = new ProductLogService(settings.Counter.LogCsvPath);

var state = new DashboardState();
state.AttachRuntime(runtime);
state.SetModel(initialModel.Id, initialModel.Name);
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
        processedFrames = 0;
        skippedFrames = 0;
        sumInferMs = 0;
        runDetections = 0;
        lastProcessedFrameIdx = -1;
        conveyorClock.Restart();
        if (activeMode == "video" && dualVideo is not null)
        {
            dualVideo.ResetToStart();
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
            return new ModeSwitchResult(false, activeMode, "Chưa có cặp file data/paint_conveyor_cam1.mp4 và cam2.mp4.");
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
    if (!benchmarkRunner.IsRunning && string.Equals(activeMode, "video", StringComparison.OrdinalIgnoreCase))
    {
        // Đảm bảo đổi model thủ công ở chế độ Video Benchmark luôn bắt đầu lại từ frame 0 để GT và bộ đếm khớp pha 100%.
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
            benchmarkStore: benchmarkStore,
            benchmarkRunner: benchmarkRunner);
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
                    // Chạy nhanh hơn tốc độ dây chuyền thật: nghỉ nhẹ chờ tới frame kế tiếp.
                    Thread.Sleep(4);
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
        else
        {
            if (!videoSource.TryReadFrame(out var f1))
            {
                Thread.Sleep(5);
                continue;
            }

            frame = f1;
        }

        using (frame)
        using (cam2Frame)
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

                int frameStep = modeSnapshot == "video" && lastProcessedFrameIdx >= 0
                    ? (int)Math.Clamp(frameIdx - lastProcessedFrameIdx, 1, 10)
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

                double currentVideoFps = modeSnapshot == "video" && dualVideo is not null && dualVideo.Fps > 0 ? dualVideo.Fps : 30.0;
                long counterFrameIdx = modeSnapshot == "video" ? frameIdx : -1;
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

                byte[]? previewJpeg = null;
                byte[]? cam2Jpeg = null;
                // Tối ưu CPU: bỏ qua encode JPEG khi không có trình duyệt đang xem (vẫn cập nhật mỗi 15 frame cho /snapshot.jpg).
                bool encodeCam1 = settings.Dashboard.Enabled && (state.HasCam1Viewers || frameIdx % 15 == 0);
                bool encodeCam2 = settings.Dashboard.Enabled && cam2Frame is not null && (state.HasCam2Viewers || frameIdx == 0);

                if (showWindow || encodeCam1)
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

                if (encodeCam1)
                {
                    previewJpeg = EncodeJpeg(frame, settings.Dashboard.PreviewWidth, settings.Dashboard.JpegQuality);
                }

                if (encodeCam2 && cam2Frame is not null && tracks2 is not null)
                {
                    FrameRenderer.Draw(cam2Frame, tracks2, counter2, cam2CounterSettings, currentFps, trailStore2, trailSettings,
                        new RenderOptions
                        {
                            ShowBoxes = cfg.ShowBoxes,
                            ShowLine = cfg.ShowLine,
                            ShowHud = false,
                            ShowFiltered = false,
                        });
                    DrawCam2Overlay(cam2Frame, gtSnap, counter2.TotalCount, fusion.FusionTotal);
                    cam2Jpeg = EncodeJpeg(cam2Frame, settings.Dashboard.PreviewWidth, settings.Dashboard.JpegQuality);
                }

                state.PublishFrame(previewJpeg, currentFps, tracks.Count, detections.Count + (detections2?.Count ?? 0));
                if (cam2Jpeg is not null)
                {
                    state.PublishCam2Frame(cam2Jpeg);
                }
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
            GroundTruthByClass: gt.ByClass);
    }

    benchmarkRunner.CompleteCurrentModel(snapshot);
}

static void DrawCam2Overlay(Mat cam2, GroundTruthSnapshot? gt, int cam2Count, int fusionCount)
{
    if (gt is null) return;
    Cv2.Rectangle(cam2, new Rect(10, 10, 355, 76), new Scalar(0, 0, 0), -1);
    Cv2.PutText(
        cam2,
        $"C2: {cam2Count} | Fusion: {fusionCount} | GT: {gt.GroundTruth}",
        new Point(18, 36),
        HersheyFonts.HersheySimplex,
        0.58,
        new Scalar(153, 211, 52),
        2);
    Cv2.PutText(
        cam2,
        $"Cum: {gt.Clusters} | Frame {gt.FrameIdx % Math.Max(1, gt.TotalFrames)}/{gt.TotalFrames} | L{gt.LoopCount} | {gt.SimTimeSec:F1}s",
        new Point(18, 66),
        HersheyFonts.HersheySimplex,
        0.46,
        new Scalar(255, 255, 255),
        1);
}

static SwitchableDetector OpenInitialDetector(
    AppSettings settings,
    IReadOnlyList<ModelCatalogEntry> catalog,
    out ModelCatalogEntry model)
{
    model = ModelCatalog.ResolveInitial(catalog, RuntimeModelStore.Load(), settings.Model);
    try
    {
        return new SwitchableDetector(settings.Model, model);
    }
    catch (Exception ex) when (model.Id != ModelCatalog.ImplicitId)
    {
        Console.Error.WriteLine($"[WARN] Không nạp được model đã lưu '{model.Name}': {ex.Message} - dùng model mặc định.");
        RuntimeModelStore.Clear();
        model = ModelCatalog.ResolveInitial(catalog, null, settings.Model);
        return new SwitchableDetector(settings.Model, model);
    }
}

static byte[]? EncodeJpeg(Mat frame, int maxWidth, int quality)
{
    Mat? resized = null;
    try
    {
        Mat source = frame;
        if (maxWidth > 0 && frame.Width > maxWidth)
        {
            resized = new Mat();
            int height = (int)Math.Round(frame.Height * (maxWidth / (double)frame.Width));
            Cv2.Resize(frame, resized, new Size(maxWidth, height), 0, 0, InterpolationFlags.Linear);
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
