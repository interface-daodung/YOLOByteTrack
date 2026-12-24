using System.Text.Json;

namespace YOLOByteTrack.App.Configuration;

/// <summary>
/// Lưu thiết bị suy luận (CPU / VGA / iGPU) người dùng chọn trên dashboard
/// để lần khởi động sau vẫn dùng đúng thiết bị đó mà không sửa appsettings.json.
/// </summary>
public static class RuntimeDeviceStore
{
    private const string FileName = "device-selection.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, FileName);

    public static string? Load() => LoadFrom(FilePath);

    public static void Save(string id) => SaveTo(FilePath, id);

    public static void Clear() => ClearFile(FilePath);

    public static string? LoadFrom(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var data = JsonSerializer.Deserialize<StoredDevice>(File.ReadAllText(path), JsonOptions);
            var id = data?.Id?.Trim();
            return string.IsNullOrWhiteSpace(id) ? null : id;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[WARN] Không đọc được thiết bị đã lưu ({path}): {ex.Message}");
            return null;
        }
    }

    public static void SaveTo(string path, string id)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var data = new StoredDevice { Id = id };
        File.WriteAllText(path, JsonSerializer.Serialize(data, JsonOptions));
    }

    public static void ClearFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Bỏ qua: chỉ là dọn file cấu hình runtime.
        }
    }

    private sealed class StoredDevice
    {
        public string? Id { get; set; }
    }
}
