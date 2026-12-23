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
using YOLOByteTrack.App.Detection;
using YOLOByteTrack.App.VideoSources;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace YOLOByteTrack.App.Web;

/// <summary>Body của POST /api/source để đổi link RTSP.</summary>
public sealed record SourceChangeRequest(string? RtspUrl);

/// <summary>Body của POST /api/models để đổi model ONNX đang chạy.</summary>
public sealed record ModelSwitchRequest(string? Id);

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
    private readonly ILogger<DashboardServer> _logger;

    public string Url { get; }

    private DashboardServer(WebApplication app, DashboardState state, RuntimeSettings runtime, Action resetCounter,
        Func<string, Task<VideoSourceSwitchResult>> switchRtsp,
        Func<string, Task<DetectorSwitchResult>> switchModel,
        IReadOnlyList<ModelCatalogEntry> catalog,
        ILogger<DashboardServer> logger, string url)
    {
        _app = app;
        _state = state;
        _runtime = runtime;
        _resetCounter = resetCounter;
        _switchRtsp = switchRtsp;
        _switchModel = switchModel;
        _catalog = catalog;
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
        CancellationToken ct)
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
        var server = new DashboardServer(app, state, runtime, resetCounter, switchRtsp, switchModel, catalog, logger, url);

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

        app.MapGet("/snapshot.jpg", () =>
        {
            var jpeg = state.CurrentJpeg();
            return jpeg is null
                ? Results.NotFound(new { error = "chưa có khung hình" })
                : Results.File(jpeg, "image/jpeg");
        });

        app.MapGet("/stream.mjpg", server.StreamMjpegAsync);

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
