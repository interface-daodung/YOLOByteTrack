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
    .AddEnvironmentVariables()
    .Build();

var settings = config.Get<AppSettings>() ?? new AppSettings();
var runtime = new RuntimeSettings(settings);

bool showWindow = settings.Display.ShowWindow;
foreach (var arg in args)
{
    switch (arg.Trim().ToLowerInvariant())
    {
        case "--web":
            settings.Dashboard.Enabled = true;
            break;
        case "--no-window":
            showWindow = false;
            break;
        case "--help" or "-h":
            Console.WriteLine("""
                Cách dùng: YOLOByteTrack.App [--web] [--no-window]

                  --web        bật web dashboard (MJPEG + API thống kê)
                  --no-window  không mở cửa sổ OpenCV (dùng khi chạy như service)

                Có thể ghi đè appsettings.json bằng biến môi trường, ví dụ:
                  VideoSource__Type=RTSP
                  VideoSource__RtspUrl=rtsp://admin:123456@192.168.1.100:554/stream
                  Dashboard__Enabled=true
                """);
            return;
    }
}

var configuredType = settings.VideoSource.Type;
var configuredRtspUrl = settings.VideoSource.RtspUrl;

IVideoSource initialSource;
bool sourceOpened;
var storedRtspUrl = RuntimeRtspStore.Load();
if (!string.IsNullOrWhiteSpace(storedRtspUrl))
{
    // Ưu tiên link RTSP người dùng đã đổi từ dashboard ở lần chạy trước.
    settings.VideoSource.Type = "RTSP";
    settings.VideoSource.RtspUrl = storedRtspUrl;
    Console.WriteLine($"[INFO] Dùng link RTSP đã lưu: {storedRtspUrl}");
    initialSource = VideoSourceFactory.Create(settings.VideoSource);
    sourceOpened = initialSource.Open();
    if (!sourceOpened)
    {
        Console.Error.WriteLine("[WARN] Không mở được link RTSP đã lưu, quay lại cấu hình mặc định.");
        initialSource.Dispose();
        RuntimeRtspStore.Clear();
        settings.VideoSource.Type = configuredType;
        settings.VideoSource.RtspUrl = configuredRtspUrl;
        initialSource = VideoSourceFactory.Create(settings.VideoSource);
        sourceOpened = initialSource.Open();
    }
}
else
{
    initialSource = VideoSourceFactory.Create(settings.VideoSource);
    sourceOpened = initialSource.Open();
}

if (!sourceOpened)
{
    Console.Error.WriteLine($"[ERROR] Không thể mở nguồn video: {initialSource.SourceName}");
    initialSource.Dispose();
    return;
}

using var videoSource = new SwitchableVideoSource(initialSource, settings.VideoSource);
Console.WriteLine($"[INFO] Đã kết nối nguồn: {videoSource.SourceName}");

var catalog = ModelCatalog.Normalize(settings.Model.Catalog);
using var detector = OpenInitialDetector(settings, catalog, out var initialModel);
Console.WriteLine($"[INFO] Model: {initialModel.Name} ({initialModel.Path})");
var tracker = new ByteTracker(settings.Tracker);
var trailStore = new TrackTrailStore(settings.Trail);
var counter = new LineCounter(settings.Counter);
var logger = new ProductLogService(settings.Counter.LogCsvPath);

var state = new DashboardState();
state.AttachRuntime(runtime);
state.SetModel(initialModel.Id, initialModel.Name);
state.SetSource(
    videoSource.SourceName,
    settings.VideoSource.Type,
    string.Equals(settings.VideoSource.Type, "RTSP", StringComparison.OrdinalIgnoreCase)
        ? settings.VideoSource.RtspUrl
        : null);

// Ping định kỳ tới host camera để dashboard biết camera còn sống hay không (đổi badge LIVE/OFFLINE).
using var cameraReachability = new CameraReachabilityMonitor(
    (ok, ms, host) => state.SetCameraPing(ok, ms, host));
cameraReachability.SetTarget(
    string.Equals(settings.VideoSource.Type, "RTSP", StringComparison.OrdinalIgnoreCase)
        ? CameraReachabilityMonitor.ExtractHost(settings.VideoSource.RtspUrl)
        : null);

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

    settings.VideoSource.Type = "RTSP";
    settings.VideoSource.RtspUrl = rtspUrl;
    state.SetSource(videoSource.SourceName, "RTSP", rtspUrl);
    cameraReachability.SetTarget(CameraReachabilityMonitor.ExtractHost(rtspUrl));
    try
    {
        RuntimeRtspStore.Save(rtspUrl);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[WARN] Không lưu được link RTSP mới: {ex.Message}");
    }

    Console.WriteLine($"[INFO] Đã đổi nguồn video: {videoSource.SourceName}");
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
    try
    {
        // Nhớ lựa chọn để lần khởi động sau dùng lại, giống link RTSP đã đổi.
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

// Ghi log lỗi không bắt được ra file để tiện chẩn đoán khi chạy ẩn (Hidden window).
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    try
    {
        var path = Path.Combine(AppContext.BaseDirectory, "crash.log");
        File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.ExceptionObject}{Environment.NewLine}");
    }
    catch
    {
        // Không làm gì thêm được khi tiến trình đang chết.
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
        dashboard = await DashboardServer.StartAsync(settings.Dashboard, state, runtime, counter.Reset, SwitchRtspAsync, SwitchModelAsync, catalog, cts.Token);
        Console.WriteLine($"[INFO] Dashboard: {dashboard.Url}");
        Console.WriteLine($"[INFO] MJPEG stream: {dashboard.Url.TrimEnd('/')}/stream.mjpg");
    }
    catch (Exception ex)
    {
        // Dashboard bị yêu cầu bật mà không khởi động được (thường do cổng đã bị
        // chương trình khác chiếm, vd llama.cpp server ở :8080) => thoát hẳn,
        // không chạy tiếp ở chế độ không có UI để tránh tưởng nhầm là đã sẵn sàng.
        Console.Error.WriteLine($"[ERROR] Không khởi động được web dashboard: {ex.Message}");
        Console.Error.WriteLine("[ERROR] Cổng Dashboard__Url đã bị chương trình khác chiếm (8080 thường là llama.cpp server). Dùng cổng khác, ví dụ: make up DASHBOARD_URL=http://127.0.0.1:9000/");
        Environment.ExitCode = 2;
        return;
    }
}

Console.WriteLine("[INFO] Hệ thống bắt đầu chạy. Nhấn Ctrl+C để dừng.");

var sw = Stopwatch.StartNew();
int frameCount = 0;
double currentFps = 0;

try
{
    while (!cts.Token.IsCancellationRequested)
    {
        if (!videoSource.TryReadFrame(out var frame))
        {
            Thread.Sleep(5);
            continue;
        }

        using (frame)
        {
            // Đọc cấu hình demo mới nhất mỗi frame để slider/bật tắt trên dashboard có hiệu lực ngay.
            var cfg = runtime.Snapshot();
            detector.ConfidenceThreshold = cfg.ConfidenceThreshold;
            detector.IouThreshold = cfg.IouThreshold;

            var detections = detector.Detect(frame);
            var tracks = tracker.Update(detections);
            var trailSettings = new TrailSettings
            {
                Enabled = cfg.TrailsEnabled,
                MaxPoints = cfg.TrailLength,
                Thickness = settings.Trail.Thickness,
                ShowDistance = settings.Trail.ShowDistance,
                KeepLostFrames = settings.Trail.KeepLostFrames,
            };
            trailStore.MaxPoints = cfg.TrailLength;
            if (cfg.TrailsEnabled)
            {
                // Ghi lại tâm sản phẩm mỗi frame để vẽ vệt di chuyển và tính quãng đường.
                trailStore.Update(tracks);
            }
            else
            {
                // Tắt tail: xoá vệt cũ để khi bật lại không nối nhầm với vị trí cũ.
                trailStore.Clear();
            }

            var events = counter.Update(tracks, frame.Width, frame.Height);

            if (events.Count > 0)
            {
                logger.LogEvents(events);
                foreach (var ev in events)
                {
                    state.AddCount(ev);
                    Console.WriteLine($"[COUNT] {ev.Timestamp:HH:mm:ss} | ID #{ev.TrackId} ({ev.ClassName}) | Tổng: {ev.TotalCount}");
                }
            }

            frameCount++;
            if (sw.ElapsedMilliseconds >= 1000)
            {
                currentFps = frameCount * 1000.0 / sw.ElapsedMilliseconds;
                frameCount = 0;
                sw.Restart();
            }

            byte[]? previewJpeg = null;
            if (showWindow || settings.Dashboard.Enabled)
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

            if (settings.Dashboard.Enabled)
            {
                previewJpeg = EncodeJpeg(frame, settings.Dashboard.PreviewWidth, settings.Dashboard.JpegQuality);
            }

            state.PublishFrame(previewJpeg, currentFps, tracks.Count, detections.Count);

            if (showWindow)
            {
                Cv2.ImShow(settings.Display.WindowName, frame);
                int key = Cv2.WaitKey(1);
                if (key == 'q' || key == 'Q' || key == 27)
                {
                    break;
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
        // Model đã lưu từ dashboard bị hỏng/thiếu file: quay lại model mặc định.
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
