using Xunit;
using YOLOByteTrack.App.Configuration;

namespace YOLOByteTrack.Tests;

public sealed class ModelCatalogTests
{
    private static ModelCatalogEntry Entry(string id, string path, string[]? classes = null) => new()
    {
        Id = id,
        Path = path,
        ClassNames = classes ?? [],
    };

    [Fact]
    public void Normalize_SkipsEntriesWithoutPath_DedupesIds_AndFillsNames()
    {
        var catalog = ModelCatalog.Normalize([
            new ModelCatalogEntry { Id = "a", Path = "models/a.onnx" },
            new ModelCatalogEntry { Id = "A", Path = "models/a2.onnx" },
            new ModelCatalogEntry { Id = "", Path = "models/b.onnx" },
            new ModelCatalogEntry { Id = "no-path", Path = "  " },
            null!,
        ]);

        Assert.Equal(2, catalog.Count);
        Assert.Equal("a", catalog[0].Id);
        Assert.Equal("a", catalog[0].Name);
        Assert.Equal("b", catalog[1].Id);
        Assert.Equal("b", catalog[1].Name);
    }

    [Fact]
    public void ResolveInitial_PrefersStoredId_ThenConfiguredPath_ThenDefault()
    {
        var catalog = ModelCatalog.Normalize([
            Entry("first", "models/first.onnx"),
            Entry("second", "models/second.onnx"),
        ]);
        var settings = new ModelSettings { OnnxPath = "models/second.onnx", ClassNames = ["x"] };

        Assert.Equal("second", ModelCatalog.ResolveInitial(catalog, null, settings).Id);
        Assert.Equal("first", ModelCatalog.ResolveInitial(catalog, "first", settings).Id);
        // Id đã lưu không còn trong danh mục: quay về model theo OnnxPath.
        Assert.Equal("second", ModelCatalog.ResolveInitial(catalog, "không-tồn-tại", settings).Id);

        var unknown = new ModelSettings { OnnxPath = "models/other.onnx", ClassNames = ["x"] };
        var fallback = ModelCatalog.ResolveInitial(catalog, "missing", unknown);
        Assert.Equal(ModelCatalog.ImplicitId, fallback.Id);
        Assert.Equal("other.onnx", fallback.Name);
    }

    [Fact]
    public void ToSettings_OverridesPathAndClasses_ButKeepsThresholdsAndDevice()
    {
        var baseSettings = new ModelSettings
        {
            OnnxPath = "models/base.onnx",
            ClassNames = ["product"],
            ConfidenceThreshold = 0.3f,
            OpenVinoDevice = "GPU",
        };
        var entry = Entry("moto", "models/moto.onnx", ["A", "B"]);

        var settings = ModelCatalog.ToSettings(baseSettings, entry);

        Assert.Equal("models/moto.onnx", settings.OnnxPath);
        Assert.Equal(new[] { "A", "B" }, settings.ClassNames);
        Assert.Equal(0.3f, settings.ConfidenceThreshold);
        Assert.Equal("GPU", settings.OpenVinoDevice);

        // Không sửa cấu hình gốc.
        Assert.Equal("models/base.onnx", baseSettings.OnnxPath);
        Assert.Equal(new[] { "product" }, baseSettings.ClassNames);
    }

    [Fact]
    public void ToSettings_KeepsBaseClasses_WhenEntryHasNone()
    {
        var baseSettings = new ModelSettings { ClassNames = ["product"] };

        var settings = ModelCatalog.ToSettings(baseSettings, Entry("x", "models/x.onnx"));

        Assert.Equal(new[] { "product" }, settings.ClassNames);
    }

    [Fact]
    public void ResolvePath_FindsFile_RelativeToHintDirectory_WhenCwdDiffers()
    {
        var root = Path.Combine(Path.GetTempPath(), "ybt-catalog-" + Guid.NewGuid().ToString("N"));
        var modelsDir = Path.Combine(root, "models");
        var workDir = Path.Combine(root, "src", "App", "bin", "Debug", "net8.0");
        Directory.CreateDirectory(modelsDir);
        Directory.CreateDirectory(workDir);
        var modelFile = Path.Combine(modelsDir, "moto.onnx");
        File.WriteAllText(modelFile, "x");

        try
        {
            // appsettings dùng đường dẫn tương đối từ thư mục project, còn app chạy từ bin/...:
            var hint = modelFile; // Model__OnnxPath tuyệt đối do script dev truyền vào
            var resolved = ModelCatalog.ResolvePath("../../models/moto.onnx", hint);

            Assert.Equal(modelFile, resolved);
            // File không tồn tại ở đâu: giữ nguyên chuỗi gốc.
            Assert.Equal("../../models/missing.onnx", ModelCatalog.ResolvePath("../../models/missing.onnx", hint));
            // Đường dẫn tuyệt đối giữ nguyên.
            Assert.Equal(modelFile, ModelCatalog.ResolvePath(modelFile));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ResolveInitial_MatchesCatalogEntry_WhenOnlyOneSideIsAbsolute()
    {
        var root = Path.Combine(Path.GetTempPath(), "ybt-catalog-" + Guid.NewGuid().ToString("N"));
        var modelsDir = Path.Combine(root, "models");
        Directory.CreateDirectory(modelsDir);
        var modelFile = Path.Combine(modelsDir, "moto.onnx");
        File.WriteAllText(modelFile, "x");

        try
        {
            var catalog = ModelCatalog.Normalize([Entry("moto", "../../models/moto.onnx")]);
            var settings = new ModelSettings { OnnxPath = modelFile };

            Assert.Equal("moto", ModelCatalog.ResolveInitial(catalog, null, settings).Id);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
