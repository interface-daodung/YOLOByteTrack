using System.Text.Json;

namespace YOLOByteTrack.App.Configuration;

/// <summary>
/// Lưu model người dùng chọn từ dashboard để lần khởi động sau vẫn dùng model đó.
/// File nằm cạnh file thực thi (bin/...), không sửa appsettings.json gốc của dự án.
/// </summary>
public static class RuntimeModelStore
{
    private const string FileName = "model-selection.json";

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

            var data = JsonSerializer.Deserialize<StoredModel>(File.ReadAllText(FilePath), JsonOptions);
            var id = data?.Id?.Trim();
            return string.IsNullOrWhiteSpace(id) ? null : id;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[WARN] Không đọc được model đã lưu ({FilePath}): {ex.Message}");
            return null;
        }
    }

    public static void Save(string id)
    {
        var data = new StoredModel { Id = id };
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

    private sealed class StoredModel
    {
        public string? Id { get; set; }
    }
}
