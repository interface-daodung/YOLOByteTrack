using System.Net.NetworkInformation;

namespace YOLOByteTrack.App.VideoSources;

/// <summary>
/// Ping định kỳ tới host của camera (RTSP) để biết camera còn phản hồi hay không.
/// Kết quả được báo qua callback (ok, độ trễ ms, host). Nguồn cục bộ như webcam /
/// video file không có host để ping nên callback nhận ok = null.
/// </summary>
public sealed class CameraReachabilityMonitor : IDisposable
{
    private readonly Action<bool?, int?, string?> _onResult;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private string? _target;

    public CameraReachabilityMonitor(Action<bool?, int?, string?> onResult, int intervalMs = 2000, int timeoutMs = 1000)
    {
        _onResult = onResult ?? throw new ArgumentNullException(nameof(onResult));
        IntervalMs = Math.Max(500, intervalMs);
        TimeoutMs = Math.Max(200, timeoutMs);
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    public int IntervalMs { get; }
    public int TimeoutMs { get; }

    public void SetTarget(string? host)
    {
        string? next = string.IsNullOrWhiteSpace(host) ? null : host.Trim();
        bool changed;
        lock (_gate)
        {
            changed = !string.Equals(_target, next, StringComparison.OrdinalIgnoreCase);
            _target = next;
        }

        if (changed)
        {
            // Chưa có kết quả ping cho host mới.
            _onResult(null, null, next);
        }
    }

    /// <summary>Lấy hostname/IP từ link RTSP để ping (bỏ phần user:pass và đường dẫn).</summary>
    public static string? ExtractHost(string? rtspUrl)
    {
        if (string.IsNullOrWhiteSpace(rtspUrl))
        {
            return null;
        }

        return Uri.TryCreate(rtspUrl.Trim(), UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host)
            ? uri.DnsSafeHost
            : null;
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            string? target;
            lock (_gate)
            {
                target = _target;
            }

            if (target is null)
            {
                try
                {
                    await Task.Delay(500, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                continue;
            }

            bool ok = false;
            int? latencyMs = null;
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(target, TimeoutMs).WaitAsync(ct).ConfigureAwait(false);
                ok = reply.Status == IPStatus.Success;
                if (ok)
                {
                    latencyMs = (int)Math.Round((double)reply.RoundtripTime);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Host không phân giải được / không có mạng: coi như không ping được.
                ok = false;
            }

            bool stillCurrent;
            lock (_gate)
            {
                stillCurrent = string.Equals(_target, target, StringComparison.OrdinalIgnoreCase);
            }

            if (stillCurrent)
            {
                _onResult(ok, latencyMs, target);
            }

            try
            {
                await Task.Delay(IntervalMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            _loop.Wait(500);
        }
        catch
        {
            // Bỏ qua lỗi khi tắt nhanh
        }

        _cts.Dispose();
    }
}
