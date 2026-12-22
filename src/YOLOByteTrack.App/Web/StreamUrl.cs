namespace YOLOByteTrack.App.Web;

/// <summary>
/// Kiểm tra &amp; chuẩn hoá link stream người dùng nhập cho trang xem stream thô (/view).
/// Chỉ chấp nhận các giao thức OpenCV/FFmpeg đọc được qua mạng:
/// rtsp, rtsps, http, https (không nhận đường dẫn file cục bộ).
/// </summary>
public static class StreamUrl
{
    private static readonly string[] AllowedSchemes = ["rtsp", "rtsps", "http", "https"];

    public static bool TryNormalize(string? input, out string url, out string error)
    {
        url = string.Empty;
        error = string.Empty;

        var value = input?.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            error = "Link stream không được để trống.";
            return false;
        }

        if (value.Any(char.IsWhiteSpace))
        {
            error = "Link stream không được chứa khoảng trắng.";
            return false;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            error = "Link stream không hợp lệ.";
            return false;
        }

        if (!AllowedSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase))
        {
            error = "Link stream phải bắt đầu bằng rtsp://, rtsps://, http:// hoặc https://";
            return false;
        }

        url = value;
        return true;
    }
}
