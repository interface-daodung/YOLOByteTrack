using System.Text.Json;

namespace YOLOByteTrack.App.Configuration;

/// <summary>
/// Lưu link RTSP người dùng đổi từ dashboard để lần khởi động sau vẫn dùng link mới.
/// File nằm cạnh file thực thi (bin/...), không sửa appsettings.json gốc của dự án.
/// </summary>
public static class RuntimeRtspStore
{
    private const string FileName = "rtsp-source.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, FileName);

    public static string? Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return null;
            }

            var data = JsonSerializer.Deserialize<StoredRtsp>(File.ReadAllText(FilePath), JsonOptions);
            var url = data?.RtspUrl?.Trim();
            return string.IsNullOrWhiteSpace(url) ? null : url;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[WARN] Không đọc được link RTSP đã lưu ({FilePath}): {ex.Message}");
            return null;
        }
    }

    public static void Save(string rtspUrl)
    {
        var data = new StoredRtsp { RtspUrl = rtspUrl };
        File.WriteAllText(FilePath, JsonSerializer.Serialize(data, JsonOptions));
    }

    public static void Clear()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                File.Delete(FilePath);
            }
        }
        catch
        {
            // Bỏ qua: chỉ là dọn file cấu hình runtime.
        }
    }

    private sealed class StoredRtsp
    {
        public string? RtspUrl { get; set; }
    }
}
