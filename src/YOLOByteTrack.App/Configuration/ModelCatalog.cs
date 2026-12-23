namespace YOLOByteTrack.App.Configuration;

/// <summary>
/// Tiện ích cho danh mục model ONNX chọn được từ dashboard:
/// chuẩn hoá danh sách, chọn model lúc khởi động và tạo cấu hình detector cho từng model.
/// </summary>
public static class ModelCatalog
{
    /// <summary>Id của model mặc định khi appsettings.json không khai báo danh mục.</summary>
    public const string ImplicitId = "default";

    /// <summary>Bỏ entry thiếu đường dẫn, tự đặt Id theo tên file, chống trùng Id.</summary>
    public static IReadOnlyList<ModelCatalogEntry> Normalize(IEnumerable<ModelCatalogEntry>? catalog)
    {
        if (catalog is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<ModelCatalogEntry>();
        foreach (var entry in catalog)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Path))
            {
                continue;
            }

            var id = string.IsNullOrWhiteSpace(entry.Id)
                ? Path.GetFileNameWithoutExtension(entry.Path.Trim())
                : entry.Id.Trim();
            if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
            {
                continue;
            }

            result.Add(new ModelCatalogEntry
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(entry.Name) ? id : entry.Name.Trim(),
                Path = entry.Path.Trim(),
                Description = entry.Description?.Trim() ?? string.Empty,
                ClassNames = entry.ClassNames ?? [],
            });
        }

        return result;
    }

    /// <summary>
    /// Model dùng lúc khởi động: ưu tiên lựa chọn đã lưu từ dashboard, sau đó entry
    /// trùng đường dẫn với Model:OnnxPath trong appsettings.json, cuối cùng là model mặc định.
    /// </summary>
    public static ModelCatalogEntry ResolveInitial(
        IReadOnlyList<ModelCatalogEntry> catalog,
        string? storedId,
        ModelSettings settings)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(settings);

        if (!string.IsNullOrWhiteSpace(storedId))
        {
            var stored = catalog.FirstOrDefault(
                e => string.Equals(e.Id, storedId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (stored is not null)
            {
                return stored;
            }
        }

        var configured = catalog.FirstOrDefault(e => SamePath(e.Path, settings.OnnxPath));
        if (configured is not null)
        {
            return configured;
        }

        return new ModelCatalogEntry
        {
            Id = ImplicitId,
            Name = Path.GetFileName(settings.OnnxPath),
            Path = settings.OnnxPath,
            Description = "Model mặc định trong appsettings.json.",
            ClassNames = settings.ClassNames,
        };
    }

    /// <summary>
    /// Cấu hình detector cho một model trong danh mục: giữ nguyên ngưỡng, thiết bị...
    /// của appsettings.json, chỉ thay đường dẫn ONNX và tên lớp.
    /// </summary>
    public static ModelSettings ToSettings(ModelSettings baseSettings, ModelCatalogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(baseSettings);
        ArgumentNullException.ThrowIfNull(entry);

        var clone = baseSettings.Clone();
        if (!string.IsNullOrWhiteSpace(entry.Path))
        {
            // Đường dẫn trong catalog là tương đối (giống Model:OnnxPath), nhưng thư mục chạy
            // có thể khác lúc viết appsettings.json, nên phân giải về file thật nếu tìm thấy.
            clone.OnnxPath = ResolvePath(entry.Path, baseSettings.OnnxPath);
        }

        if (entry.ClassNames.Length > 0)
        {
            clone.ClassNames = entry.ClassNames;
        }

        return clone;
    }

    /// <summary>
    /// Phân giải đường dẫn model: đường dẫn tuyệt đối giữ nguyên; đường dẫn tương đối
    /// được thử lần lượt theo thư mục chạy, thư mục chứa file thực thi, và cùng thư mục
    /// với <paramref name="hintPath"/> (model đang cấu hình) - trả về file đầu tiên tồn tại.
    /// Nếu không tìm thấy, giữ nguyên chuỗi gốc để thông báo lỗi dễ hiểu.
    /// </summary>
    public static string ResolvePath(string path, string? hintPath = null)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path))
        {
            return path;
        }

        foreach (var candidate in Candidates(path, hintPath))
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return path;
    }

    private static IEnumerable<string> Candidates(string path, string? hintPath)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in new[] { RelativeTo(null, path), RelativeTo(AppContext.BaseDirectory, path), RelativeToHint(hintPath, path) })
        {
            if (candidate is not null && seen.Add(candidate))
            {
                yield return candidate;
            }
        }
    }

    private static string? RelativeTo(string? baseDir, string path)
    {
        try
        {
            return string.IsNullOrWhiteSpace(baseDir) ? Path.GetFullPath(path) : Path.GetFullPath(path, baseDir);
        }
        catch
        {
            return null;
        }
    }

    private static string? RelativeToHint(string? hintPath, string path)
    {
        if (string.IsNullOrWhiteSpace(hintPath))
        {
            return null;
        }

        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(hintPath));
            return string.IsNullOrWhiteSpace(dir) ? null : Path.Combine(dir, Path.GetFileName(path));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Tìm file models/model.json bằng cách duyệt từ thư mục chạy/exe ngược lên thư mục gốc repo.</summary>
    public static string? FindCatalogJson(params string?[] startDirs)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in startDirs)
        {
            if (string.IsNullOrWhiteSpace(start))
            {
                continue;
            }

            DirectoryInfo? dir;
            try
            {
                dir = new DirectoryInfo(Path.GetFullPath(start));
            }
            catch
            {
                continue;
            }

            for (int depth = 0; depth < 8 && dir is not null; depth++, dir = dir.Parent)
            {
                if (!seen.Add(dir.FullName))
                {
                    continue;
                }

                var candidate = Path.Combine(dir.FullName, "models", "model.json");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>Đọc danh sách model từ file JSON (ví dụ models/model.json) nếu tồn tại, tự động phân giải đường dẫn tương đối.</summary>
    public static IReadOnlyList<ModelCatalogEntry> LoadFromJsonFile(string? jsonPath)
    {
        if (string.IsNullOrWhiteSpace(jsonPath) || !File.Exists(jsonPath))
        {
            return [];
        }

        try
        {
            var fullJsonPath = Path.GetFullPath(jsonPath);
            var jsonDir = Path.GetDirectoryName(fullJsonPath) ?? string.Empty;
            var repoRoot = Directory.GetParent(jsonDir)?.FullName ?? jsonDir;

            var json = File.ReadAllText(fullJsonPath);
            var rawEntries = System.Text.Json.JsonSerializer.Deserialize<List<ModelCatalogEntry>>(
                json,
                new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                });
            if (rawEntries is null)
            {
                return [];
            }

            foreach (var entry in rawEntries)
            {
                if (entry is null || string.IsNullOrWhiteSpace(entry.Path) || Path.IsPathRooted(entry.Path))
                {
                    continue;
                }

                var p = entry.Path.Trim();
                var inJsonDir = Path.GetFullPath(Path.Combine(jsonDir, p));
                var inRepoRoot = Path.GetFullPath(Path.Combine(repoRoot, p));
                if (File.Exists(inJsonDir))
                {
                    entry.Path = inJsonDir;
                }
                else if (File.Exists(inRepoRoot))
                {
                    entry.Path = inRepoRoot;
                }
            }

            return Normalize(rawEntries);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[WARN] Không đọc được {jsonPath}: {ex.Message}");
            return [];
        }
    }

    private static bool SamePath(string a, string b)
    {
        try
        {
            // So sánh sau khi phân giải: một bên có thể tương đối (catalog) và một bên
            // tuyệt đối (Model__OnnxPath do script dev truyền vào).
            return string.Equals(
                Path.GetFullPath(ResolvePath(a, b)),
                Path.GetFullPath(ResolvePath(b, a)),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
